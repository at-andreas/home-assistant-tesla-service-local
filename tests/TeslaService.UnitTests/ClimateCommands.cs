using System.Text.Json;
using Xunit;

namespace TeslaService.UnitTests;

public class ClimateCommands {
    public static IEnumerable<TheoryDataRow<string,int,string,string,int>> Seats() {
        foreach (var (key, position, sensor) in new[] {
            ("sitzheizung_vorne_links", 0, "seat_heater_left"),
            ("sitzheizung_vorne_rechts", 1, "seat_heater_right"),
            ("rear_left_seat_heater", 2, "seat_heater_rear_left"),
            ("rear_center_seat_heater", 4, "seat_heater_rear_center"),
            ("rear_right_seat_heater", 5, "seat_heater_rear_right")
        }) {
            string[] levels = ["off", "low", "medium", "high"];
            for (int i = 0; i < levels.Length; i++)
                yield return new(key, position, sensor, levels[i], i);
        }
    }

    [Theory, MemberData(nameof(Seats))]
    public void SeatTargetsCorrectPositionAndWaitsForItsOwnReading(
        string key, int position, string sensor, string setting, int level) {
        var (command, args) = MqttBridge.TranslateCommand(key, setting);
        Assert.Equal("remote_seat_heater_request", command);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(
            new { seat_position = position, level }), args));
        CheckConfirmation(command, args, sensor, level.ToString());
    }

    [Theory]
    [InlineData("heat_cool", "auto_conditioning_start", "ON")]
    [InlineData("off", "auto_conditioning_stop", "OFF")]
    public void ClimateModeHasNoExtraParameters(string mode, string expected, string state) {
        var (command, args) = MqttBridge.TranslateCommand("hvac", mode);
        Assert.Equal(expected, command);
        Assert.Empty(args.EnumerateObject());
        CheckConfirmation(command, args, "climate_running", state);
    }

    [Theory]
    [InlineData("off",0)]
    [InlineData("low",1)]
    [InlineData("high",2)]
    public void WheelUsesSignedLevelCommand(string mode,int level) {
        var (command,args)=MqttBridge.TranslateCommand("steering_wheel_heater",mode);
        Assert.Equal("remote_steering_wheel_heat_level_request",command);
        Assert.Equal(level,args.GetProperty("level").GetInt32());
        CheckConfirmation(command,args,"steering_wheel_heat_level",level.ToString());
    }

    [Theory]
    [InlineData("on", true)]
    public void WheelUsesSignedBooleanCommand(string mode, bool enabled) {
        var (command, args) = MqttBridge.TranslateCommand("steering_wheel_heater", mode);
        Assert.Equal("remote_steering_wheel_heater_request", command);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(new { on = enabled }), args));
        CheckConfirmation(command, args, "steering_wheel_heater", enabled ? "ON" : "OFF");
    }

    [Theory]
    [InlineData("15", 15)]
    [InlineData("21.5", 21.5)]
    [InlineData("28", 28)]
    public void TemperatureTargetsBothSides(string input, double target) {
        var (command, args) = MqttBridge.TranslateCommand("temp", input);
        Assert.Equal("set_temps", command);
        Assert.Equal(target, args.GetProperty("driver_temp").GetDouble());
        Assert.Equal(target, args.GetProperty("passenger_temp").GetDouble());
    }

    [Theory]
    [InlineData("hvac", "on")]
    [InlineData("hvac", "")]
    [InlineData("temp", "14.99")]
    [InlineData("temp", "28.1")]
    [InlineData("temp", "NaN")]
    [InlineData("temp", "21,5")]
    [InlineData("rear_center_seat_heater", "4")]
    [InlineData("rear_left_seat_heater", "auto")]
    [InlineData("unknown_seat_heater", "high")]
    [InlineData("steering_wheel_heater", "medium")]
    public void InvalidCommandsNeverReachTransport(string topic, string payload) =>
        Assert.Throws<ServiceError>(() => MqttBridge.TranslateCommand(topic, payload));

    private static void CheckConfirmation(string command, JsonElement args, string sensor, string value) {
        var start = DateTimeOffset.UnixEpoch;
        var due = start.AddSeconds(12);
        var tracker = new ClimateCommandConfirmation();
        tracker.Track("A", command, args, start, start);
        tracker.Track("B", command, args, start, start);
        var readings = new Dictionary<string,VehicleReading> {
            [sensor] = new(sensor, sensor, value, null, null, false, null, start, "telemetry")
        };
        Assert.False(tracker.TryTakeDue("A", readings, due));
        Assert.True(tracker.TryTakeDue("B", new Dictionary<string,VehicleReading>(), due));
    }
}
