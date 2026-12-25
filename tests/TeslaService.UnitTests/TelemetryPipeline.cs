using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using MQTTnet.Protocol;
using NSubstitute;
using Xunit;

namespace TeslaService.UnitTests;

// Real parsing, protected SQLite cache and discovery payloads. Only MQTT transport is simulated.
public sealed class TelemetryPipeline : IDisposable {
    private const string Vin = "TEST0000000000001";
    private const string Other = "TEST0000000000002";
    private const string Root = "tesla_service/" + Vin + "/";
    private readonly string binding = Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()));
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("tesla-tests-");
    private readonly TeslaOptions options = new() {
        MqttEnabled=true, MqttControls=true, EntityPrefix="test_car", VerifyClimateCommands=false
    };
    private readonly SecureStore store;
    private readonly TeslaClient client;
    private readonly IMqttClient mqtt = Substitute.For<IMqttClient>();
    private readonly Dictionary<string,string> sent = new();
    private readonly MqttBridge bridge;
    private bool connected;
    private bool denySubscriptions;

    public TelemetryPipeline() {
        store = new(new(dir.FullName),new EphemeralDataProtectionProvider());
        client = new(options,store);
        Vehicles(Vin);
        bridge = CreateBridge();
        mqtt.IsConnected.Returns(_ => connected);
        mqtt.ConnectAsync(Arg.Any<MqttClientOptions>(),Arg.Any<CancellationToken>())
            .Returns(_ => { connected=true; return Task.FromResult(new MqttClientConnectResult()); });
        mqtt.SubscribeAsync(Arg.Any<MqttClientSubscribeOptions>(),Arg.Any<CancellationToken>())
            .Returns(call => {
                var filters = call.Arg<MqttClientSubscribeOptions>().TopicFilters;
                var replies = filters.Select(f => new MqttClientSubscribeResultItem(f,
                    (MqttClientSubscribeResultCode)(denySubscriptions ? 128 : 1))).ToArray();
                return Task.FromResult(new MqttClientSubscribeResult(1,replies,"",[]));
            });
        mqtt.PublishAsync(Arg.Any<MqttApplicationMessage>(),Arg.Any<CancellationToken>())
            .Returns(call => {
                var packet = call.Arg<MqttApplicationMessage>();
                Assert.Equal(packet.Topic!="tesla_service/errors/400",packet.Retain);
                Assert.Equal(MqttQualityOfServiceLevel.AtLeastOnce,packet.QualityOfServiceLevel);
                sent[packet.Topic] = Encoding.UTF8.GetString(packet.Payload.ToArray());
                return Task.FromResult(new MqttClientPublishResult(1,MqttClientPublishReasonCode.Success,"",[]));
            });
    }

    private MqttBridge CreateBridge() =>
        new(options,client,new VehicleOperations(client,null!,options),store,NullLogger<MqttBridge>.Instance);
    private void Vehicles(params string[] ids) =>
        store.Put("vehicles:"+binding,ids.Select(id => new VehicleInfo(id,"Test","online")).ToList());
    private Task Run() => bridge.RunOnceAsync(mqtt,TestContext.Current.CancellationToken);
    private JsonElement Status => JsonSerializer.SerializeToElement(bridge.Status());
    private void Receive(string field, string json, bool retained=false, string vehicle=Vin) {
        string topic = field=="connectivity" ? field : "v/"+field;
        bridge.HandleTelemetry(new MqttApplicationMessageBuilder()
            .WithTopic($"tesla/telemetry/{vehicle}/{topic}").WithRetainFlag(retained).WithPayload(json).Build());
    }
    private JsonElement State(string key) => JsonSerializer.Deserialize<JsonElement>(sent[Root+"state/"+key]);
    private JsonElement Discovery(string component,string key) =>
        JsonSerializer.Deserialize<JsonElement>(sent[$"homeassistant/{component}/tesla_service_{Vin}/{key}/config"]);

    [Fact]
    public async Task DiscoveryAndLiveStatePreserveUnitsIdentityAndProvenance() {
        await Run();
        Assert.True(Status.GetProperty("telemetryConnected").GetBoolean());
        Assert.DoesNotContain(Root+"state/speed",sent.Keys);
        var config = Discovery("sensor","speed");
        Assert.Equal("km/h",config.GetProperty("unit_of_measurement").GetString());
        Assert.Equal("measurement",config.GetProperty("state_class").GetString());
        Assert.Equal("sensor.test_car_speed",config.GetProperty("default_entity_id").GetString());
        Assert.Equal(Root+"state/speed",config.GetProperty("state_topic").GetString());
        Receive("VehicleSpeed","60");
        Receive("connectivity","""{"Status":"CONNECTED"}""");
        await Run();
        var value = State("speed");
        Assert.Equal("96.5606",value.GetProperty("value").GetString());
        Assert.Equal("telemetry",value.GetProperty("source").GetString());
        Assert.Equal("ON",State("status").GetProperty("value").GetString());
        Assert.Equal("online",Status.GetProperty("telemetryVehicleState").GetString());
        Assert.Equal(1,Status.GetProperty("telemetrySignals").GetInt32());
        sent.Clear();
        await Run();
        Assert.Empty(sent);
    }

    [Fact]
    public async Task AutomaticHeatingUpdatesPublishSelectsAndClimateTogether() {
        await Run();
        Receive("SeatHeaterLeft","3");
        Receive("SeatHeaterRight","0");
        Receive("SeatHeaterRearLeft","1");
        Receive("SeatHeaterRearCenter","2");
        Receive("SeatHeaterRearRight","3");
        Receive("HvacSteeringWheelHeatLevel","2");
        Receive("HvacPower","\"HvacPowerStatePrecondition\"");
        Receive("HvacLeftTemperatureRequest","21.5");
        Receive("InsideTemp","9");
        await Run();
        Assert.Equal("high",sent[Root+"control/sitzheizung_vorne_links"]);
        Assert.Equal("off",sent[Root+"control/sitzheizung_vorne_rechts"]);
        Assert.Equal("low",sent[Root+"control/rear_left_seat_heater"]);
        Assert.Equal("medium",sent[Root+"control/rear_center_seat_heater"]);
        Assert.Equal("high",sent[Root+"control/rear_right_seat_heater"]);
        Assert.Equal("high",sent[Root+"control/steering_wheel_heater"]);
        Assert.Equal(new[]{"off","low","high"},Discovery("select","steering_wheel_heater")
            .GetProperty("options").Deserialize<string[]>());
        Assert.Equal("heat_cool",sent[Root+"control/hvac"]);
        Assert.Equal("21.5",sent[Root+"control/temp"]);
        Assert.Equal("select.test_car_front_left_seat_heater",
            Discovery("select","sitzheizung_vorne_links").GetProperty("default_entity_id").GetString());
        Receive("HvacSteeringWheelHeatLevel","0");
        Receive("HvacPower","1");
        await Run();
        Assert.Equal("off",sent[Root+"control/steering_wheel_heater"]);
        Assert.Equal("off",sent[Root+"control/hvac"]);
    }

    [Fact]
    public async Task WrongVehicleRetainedMalformedAndOversizedPacketsCannotUpdateState() {
        options.LocationEnabled=false;
        options.MqttControls=false;
        await Run();
        Receive("VehicleSpeed","12",true);
        Receive("VehicleSpeed","13",vehicle:Other);
        Receive("VehicleSpeed","{");
        Receive("VehicleSpeed",new string('1',16385));
        Receive("Location","""{"Latitude":1,"Longitude":2}""");
        Receive("Gear","\"Invalid\"");
        Receive("connectivity","""{"Status":"UNKNOWN"}""");
        await Run();
        Assert.Equal(6,Status.GetProperty("telemetryPackets").GetInt32());
        Assert.Equal(0,Status.GetProperty("telemetrySignals").GetInt32());
        Assert.Equal("unknown",Status.GetProperty("telemetryVehicleState").GetString());
        Assert.DoesNotContain(sent.Keys,k=>k.StartsWith(Root,StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingSubscriptionPermissionsDoNotLookLikeAWorkingStream() {
        denySubscriptions=true;
        await Run();
        Assert.True(Status.GetProperty("connected").GetBoolean());
        Assert.False(Status.GetProperty("telemetryConnected").GetBoolean());
    }

    [Fact]
    public async Task MultipleVehiclesRequireSelectionAndSwitchingClearsPriorReadings() {
        Vehicles(Vin,Other);
        await Run();
        Assert.False(Status.GetProperty("telemetryVehicleSelected").GetBoolean());
        options.MqttVin=Vin;
        await Run();
        Receive("BatteryLevel","64");
        await Run();
        Assert.Equal("64",State("batteriestand").GetProperty("value").GetString());
        options.MqttVin=Other;
        sent.Clear();
        await Run();
        Assert.Equal(0,Status.GetProperty("telemetrySignals").GetInt32());
        Assert.DoesNotContain(sent.Keys,k=>k.Contains("/state/batteriestand"));
        options.MqttVin=Vin;
        await Run();
        Assert.Equal("64",State("batteriestand").GetProperty("value").GetString());
    }

    [Theory]
    [InlineData("ACChargingPower", "7.4", "AC")]
    [InlineData("DCChargingPower", "90", "DC")]
    [InlineData("ACChargingPower", "0", "unknown")]
    [InlineData("FastChargerPresent", "true", "DC")]
    [InlineData("FastChargerPresent", "false", "AC")]
    public async Task ChargingTypeRequiresEvidence(string field,string raw,string expected) {
        await Run();
        Receive("DetailedChargeState","4");
        Receive(field,raw);
        Receive("Location","""{"Latitude":1,"Longitude":2}""");
        await Run();
        Assert.Equal(expected,sent[Root+"charging_type"]);
        Assert.Equal(sent[Root+"gps"],sent[Root+"charging_gps"]);
        Receive("DetailedChargeState","1");
        await Run();
        Assert.Equal("not_charging",sent[Root+"charging_type"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"latitude":0}""")]
    [InlineData("""{"latitude":91,"longitude":1}""")]
    [InlineData("""{"latitude":1,"longitude":181}""")]
    [InlineData("""{"latitude":"bad","longitude":2}""")]
    public async Task RejectsInvalidGps(string json) {
        await Run();
        Receive("Location",json);
        await Run();
        Assert.DoesNotContain(Root+"gps",sent.Keys);
        Assert.Equal(0,Status.GetProperty("telemetrySignals").GetInt32());
    }

    [Fact]
    public async Task OlderSnapshotCannotOverwriteTelemetryAndOtherBlocksStillMerge() {
        await Run();
        Receive("VehicleSpeed","60");
        await Run();
        var old = DateTimeOffset.UnixEpoch.AddDays(1);
        VehicleSnapshot Block(string json) => new(old,JsonSerializer.Deserialize<JsonElement>(json),"live");
        store.Put($"vehicle:{binding}:{Vin}:blocks",new Dictionary<string,VehicleSnapshot> {
            ["drive_state"]=Block("""{"drive_state":{"speed":0,"latitude":1,"longitude":2}}"""),
            ["charge_state"]=Block("""{"charge_state":{"charge_limit_soc":80,"charge_current_request":12,"charge_port_door_open":true}}"""),
            ["vehicle_state"]=Block("""{"vehicle_state":{"locked":true,"sentry_mode":false}}""")
        });
        await Run();
        Assert.Equal("96.5606",State("speed").GetProperty("value").GetString());
        Assert.Equal("80",sent[Root+"control/charge_limit"]);
        Assert.Equal("12",sent[Root+"control/charge_amps"]);
        Assert.Equal("open",sent[Root+"control/port"]);
        Assert.Equal("LOCKED",sent[Root+"control/lock"]);
        Assert.Equal("OFF",sent[Root+"control/sentry"]);
        Assert.Contains(Root+"gps",sent.Keys);
    }

    [Fact]
    public void ProfilesPersistAndRespectLocationPermission() {
        var profiles=new TelemetryProfilesStore(store,options);
        var catalogue=profiles.Available;
        var fields=catalogue.Models["Model Y"].SelectMany(k=>catalogue.Packages[k]).ToDictionary();
        Assert.Equal(219,fields.Count);
        Assert.All(fields.Keys,k=>Assert.NotNull(TelemetryCatalog.Find(k)));
        var wire=JsonSerializer.SerializeToElement(TelemetryCatalog.WireFields(fields));
        Assert.Equal(1,wire.GetProperty("SelfDrivingMilesSinceReset").GetProperty("minimum_delta").GetInt32());
        Assert.Equal(5,wire.GetProperty("VehicleSpeed").GetProperty("interval_seconds").GetInt32());
        Assert.False(wire.GetProperty("VehicleSpeed").TryGetProperty("minimum_delta",out _));
        var request=new ProfileRequest("Model Y","Test",fields);
        profiles.Change(request,false);
        Assert.Throws<ServiceError>(()=>profiles.Change(request,false));
        var restricted=new TelemetryProfilesStore(store,new TeslaOptions{LocationEnabled=false});
        Assert.Empty(restricted.Saved("Model 3"));
        Assert.DoesNotContain(restricted.Saved("Model Y")["Test"].Keys,VehicleFields.IsLocationField);
        Assert.DoesNotContain(restricted.Available.Packages.Values.SelectMany(p=>p.Keys),VehicleFields.IsLocationField);
        Assert.Throws<ServiceError>(()=>restricted.Change(request with { Name="New" },false));
        Assert.Equal(219,profiles.Saved("Model Y")["Test"].Count);
        profiles.Change(request,true);
        Assert.Empty(profiles.Saved("Model Y"));
    }

    [Fact]
    public async Task RejectionPublishesObservedFirmwareChangeOnceWithoutVehicleId() {
        await Run();
        Receive("Version", JsonSerializer.Serialize("2026.1.1 abc"));
        await Run();
        Receive("Version", JsonSerializer.Serialize("2026.2.3 def"));
        var proxy=Substitute.For<ICommandProxy>();
        proxy.Post(Arg.Any<string>(),Arg.Any<object>()).Returns(Task.FromException<JsonElement>(new ServiceError("private",400)));
        var service=new VehicleOperations(client,proxy,options);
        await Assert.ThrowsAsync<ServiceError>(()=>service.Command(Vin,"flash_lights",new(JsonSerializer.SerializeToElement(new {}),true)));
        await Run();
        const string topic="tesla_service/errors/400";
        var data=JsonSerializer.Deserialize<JsonElement>(sent[topic]);
        Assert.Equal("2026.1.1",data.GetProperty("previous").GetString());
        Assert.Equal("2026.2.3",data.GetProperty("current").GetString());
        Assert.DoesNotContain(Vin,sent[topic]);
        Assert.DoesNotContain("private",sent[topic]);
        sent.Clear();
        await Run();
        Assert.DoesNotContain(topic,sent.Keys);
    }

    [Theory]
    [InlineData("cache_only")]
    [InlineData("live_when_online")]
    [InlineData("wake_and_live")]
    public void PollingBounds(string mode) {
        Assert.False(TeslaClient.ValidPollSettings(new(true,Vin,29,mode)));
        Assert.True(TeslaClient.ValidPollSettings(new(true,Vin,30,mode)));
        Assert.True(TeslaClient.ValidPollSettings(new(true,Vin,1440,mode)));
        Assert.False(TeslaClient.ValidPollSettings(new(true,Vin,1441,mode)));
    }

    [Fact]
    public void ActiveShortPollIsMigrated() {
        var key="poll:"+binding;
        store.Put(key,new PollPlan(true,Vin,5,"live_when_online"));
        _=new TeslaClient(options,store);
        Assert.Equal(new PollPlan(true,Vin,30,"live_when_online"),store.Get<PollPlan>(key));
    }

    [Fact]
    public async Task WheelLevelUpdatesBinarySensorAndControlWithoutRest() {
        await Run();
        foreach(var level in new[] {0,1,2,0}) {
            Receive("HvacSteeringWheelHeatLevel",level.ToString());
            await Run();
            var heater=State("steering_wheel_heater");
            Assert.Equal(level==0?"OFF":"ON",heater.GetProperty("value").GetString());
            Assert.Equal("telemetry",heater.GetProperty("source").GetString());
            Assert.Equal(new[]{"off","low","high"}[level],sent[Root+"control/steering_wheel_heater"]);
        }
        Receive("HvacSteeringWheelHeatLevel","-1");
        await Run();
        Assert.Equal("OFF",State("steering_wheel_heater").GetProperty("value").GetString());
    }

    public void Dispose() {
        bridge.Dispose();
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=Path.Combine(dir.FullName,"tesla_service.db")
        }.ToString());
        SqliteConnection.ClearPool(db);
        dir.Delete(recursive:true);
    }
}
