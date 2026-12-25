using System.Text.Json;
using NSubstitute;
using Xunit;

namespace TeslaService.UnitTests;

public class VehicleCommands {
    private const string Vin = "TEST0000000000001";
    private const string Prefix = "/api/1/vehicles/" + Vin + "/command/";
    private readonly ICommandProxy proxy = Substitute.For<ICommandProxy>();
    private readonly TeslaOptions options = new() { MqttEnabled=true, VerifyClimateCommands=true };
    private readonly VehicleOperations service;
    private static readonly JsonElement Accepted = JsonSerializer.Deserialize<JsonElement>(
        """{"response":{"result":true}}""");
    private static readonly VehicleCommandRequest Start = new(JsonSerializer.SerializeToElement(new {}),true);

    public VehicleCommands() {
        service = new VehicleOperations(null!,proxy,options);
        proxy.Post(Arg.Any<string>(),Arg.Any<object>()).Returns(Accepted);
    }

    private bool NeedsSnapshot() => service.ClimateConfirmation.TryTakeDue(Vin,
        new Dictionary<string,VehicleReading>(),DateTimeOffset.UtcNow.AddSeconds(15));

    [Theory]
    [InlineData("hvac","heat_cool","auto_conditioning_start","{}")]
    [InlineData("hvac","off","auto_conditioning_stop","{}")]
    [InlineData("temp","21.5","set_temps","""{"driver_temp":21.5,"passenger_temp":21.5}""")]
    [InlineData("steering_wheel_heater","on","remote_steering_wheel_heater_request","""{"on":true}""")]
    [InlineData("steering_wheel_heater","off","remote_steering_wheel_heat_level_request","""{"level":0}""")]
    [InlineData("steering_wheel_heater","low","remote_steering_wheel_heat_level_request","""{"level":1}""")]
    [InlineData("steering_wheel_heater","high","remote_steering_wheel_heat_level_request","""{"level":2}""")]
    public async Task ClimateUsesSignedVehicleRouteOnce(string key,string input,string name,string expected) {
        var (command,args) = MqttBridge.TranslateCommand(key,input);
        var result = await service.Command(Vin,command,new(args,true));
        Assert.True(result.GetProperty("response").GetProperty("result").GetBoolean());
        var body = JsonSerializer.Deserialize<JsonElement>(expected);
        await proxy.Received(1).Post(Prefix+name,Arg.Is<object>(o=>JsonElement.DeepEquals((JsonElement)o,body)));
        Assert.Single(proxy.ReceivedCalls());
        Assert.True(NeedsSnapshot());
        Assert.False(NeedsSnapshot());
    }

    [Theory, MemberData(nameof(ClimateCommands.Seats),MemberType=typeof(ClimateCommands))]
    public async Task SeatCommandMatchesLiveTelemetryWithoutFallback(
        string key,int position,string sensor,string setting,int level) {
        var (command,args) = MqttBridge.TranslateCommand(key,setting);
        await service.Command(Vin,command,new(args,true));
        var payload = JsonSerializer.SerializeToElement(new { seat_position=position,level });
        await proxy.Received(1).Post(Prefix+"remote_seat_heater_request",
            Arg.Is<object>(o=>JsonElement.DeepEquals((JsonElement)o,payload)));
        var now = DateTimeOffset.UtcNow;
        var reading = new VehicleReading(sensor,sensor,level.ToString(),null,null,false,null,now,"live");
        Assert.False(service.ClimateConfirmation.TryTakeDue(Vin,
            new Dictionary<string,VehicleReading> { [sensor]=reading },now));
        Assert.False(NeedsSnapshot());
    }

    [Theory]
    [InlineData("bad","auto_conditioning_start","{}",true,400)]
    [InlineData(Vin,"auto_conditioning_start","{}",false,400)]
    [InlineData(Vin,"not_a_command","{}",true,404)]
    [InlineData(Vin,"set_temps","[]",true,400)]
    [InlineData(Vin,"set_temps","null",true,400)]
    public async Task InvalidRequestsStopBeforeSigning(string vin,string name,string json,bool confirmed,int status) {
        var request = new VehicleCommandRequest(JsonSerializer.Deserialize<JsonElement>(json),confirmed);
        var error = await Assert.ThrowsAsync<ServiceError>(()=>service.Command(vin,name,request));
        Assert.Equal(status,error.Status);
        Assert.Empty(proxy.ReceivedCalls());
        Assert.False(NeedsSnapshot());
    }

    [Theory]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(false,false)]
    public async Task DisabledVerificationNeverSchedulesReads(bool mqtt,bool verify) {
        options.MqttEnabled=mqtt;
        options.VerifyClimateCommands=verify;
        await service.Command(Vin,"auto_conditioning_start",Start);
        Assert.False(NeedsSnapshot());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"response":null}""")]
    [InlineData("""{"response":{}}""")]
    [InlineData("""{"response":{"result":"true"}}""")]
    [InlineData("""{"response":{"result":false}}""")]
    public async Task OnlyExplicitAcceptanceCanStartVerification(string json) {
        proxy.Post(Arg.Any<string>(),Arg.Any<object>()).Returns(JsonSerializer.Deserialize<JsonElement>(json));
        await service.Command(Vin,"auto_conditioning_start",Start);
        Assert.False(NeedsSnapshot());
    }

    [Fact]
    public async Task RejectionReleasesQueueWithoutRetryOrWake() {
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        proxy.Post(Prefix+"auto_conditioning_start",Arg.Any<object>()).Returns(completion.Task);
        var first = service.Command(Vin,"auto_conditioning_start",Start);
        var second = service.Command(Vin,"flash_lights",Start);
        Assert.False(second.IsCompleted);
        Assert.Single(proxy.ReceivedCalls());
        completion.SetException(new ServiceError("rejected",409));
        await Assert.ThrowsAsync<ServiceError>(()=>first);
        await second.WaitAsync(TimeSpan.FromSeconds(3),TestContext.Current.CancellationToken);
        Assert.Equal(2,proxy.ReceivedCalls().Count());
        await proxy.Received(1).Post(Prefix+"flash_lights",Arg.Any<object>());
        Assert.False(NeedsSnapshot());
    }

    [Theory]
    [InlineData("open_charge_port","PRESS","charge_port_door_open","{}")]
    [InlineData("close_charge_port","PRESS","charge_port_door_close","{}")]
    [InlineData("port","OPEN","charge_port_door_open","{}")]
    [InlineData("port","CLOSE","charge_port_door_close","{}")]
    [InlineData("honk_horn","PRESS","honk_horn","{}")]
    [InlineData("flash_lights","PRESS","flash_lights","{}")]
    [InlineData("open_front_trunk","PRESS","actuate_trunk","""{"which_trunk":"front"}""")]
    [InlineData("toggle_rear_trunk","PRESS","actuate_trunk","""{"which_trunk":"rear"}""")]
    [InlineData("lock","LOCK","door_lock","{}")]
    [InlineData("lock","UNLOCK","door_unlock","{}")]
    [InlineData("charge","ON","charge_start","{}")]
    [InlineData("charge","OFF","charge_stop","{}")]
    [InlineData("sentry","ON","set_sentry_mode","""{"on":true}""")]
    [InlineData("sentry","OFF","set_sentry_mode","""{"on":false}""")]
    [InlineData("charge_limit","50","set_charge_limit","""{"percent":50}""")]
    [InlineData("charge_limit","100","set_charge_limit","""{"percent":100}""")]
    [InlineData("charge_amps","1","set_charging_amps","""{"charging_amps":1}""")]
    [InlineData("charge_amps","48","set_charging_amps","""{"charging_amps":48}""")]
    public void MapsSupportedVehicleCommands(string key,string input,string expected,string payload) {
        var (name,args) = MqttBridge.TranslateCommand(key,input);
        Assert.Equal(expected,name);
        Assert.Contains(name,VehicleOperations.Commands);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(payload),args));
    }

    [Theory]
    [InlineData("charge_limit","49")]
    [InlineData("charge_limit","101")]
    [InlineData("charge_amps","0")]
    [InlineData("charge_amps","49")]
    [InlineData("charge_amps","2.5")]
    [InlineData("charge_limit","bad")]
    [InlineData("lock","OPEN")]
    [InlineData("port","UNLOCK")]
    [InlineData("charge","yes")]
    [InlineData("sentry","true")]
    [InlineData("open_front_trunk","ON")]
    [InlineData("toggle_rear_trunk","")]
    public void InvalidPayloadsCannotCreateCommands(string key,string payload) =>
        Assert.Throws<ServiceError>(()=>MqttBridge.TranslateCommand(key,payload));
}
