using System.Text.Json;
using Xunit;

namespace TeslaService.UnitTests;

public class ClimateFeedback {
    private static readonly DateTimeOffset Sent = DateTimeOffset.UnixEpoch;
    private static readonly Dictionary<string,VehicleReading> Empty = new();
    private readonly ClimateCommandConfirmation tracker = new();

    private void Track(string command, string json = "{}", int seconds = 0) =>
        tracker.Track("A", command, JsonSerializer.Deserialize<JsonElement>(json),
            Sent.AddSeconds(seconds), Sent.AddSeconds(seconds + 1));

    private bool Due(int seconds, params VehicleReading[] readings) =>
        tracker.TryTakeDue("A", readings.Length == 0 ? Empty : readings.ToDictionary(r => r.Suffix),
            Sent.AddSeconds(seconds));

    private static VehicleReading Read(string name, string value, int seconds = 1, string source = "telemetry") =>
        new(name, name, value, null, null, false, null, Sent.AddSeconds(seconds), source);

    [Fact]
    public void GracePeriodStartsAtAcknowledgementAndFallbackRunsOnce() {
        Track("auto_conditioning_start");
        Assert.False(Due(12));
        Assert.True(Due(13));
        Assert.False(Due(14));
    }

    [Fact]
    public void ExpiredRequestsDoNotCauseLateReads() {
        Track("auto_conditioning_stop");
        Assert.False(Due(92));
    }

    [Theory]
    [InlineData("live", "on", 0, false)]
    [InlineData("telemetry", "ON", -1, true)]
    [InlineData("cache", "ON", 3, true)]
    [InlineData("telemetry", "OFF", 3, true)]
    [InlineData("live", "unknown", 3, true)]
    public void OnlyFreshMatchingMeasurementsConfirm(string source, string value, int offset, bool needsRead) {
        Track("auto_conditioning_start");
        Assert.Equal(needsRead, Due(13, Read("climate_running", value, offset, source)));
    }

    [Fact]
    public void NewerSettingSupersedesEarlierRequest() {
        Track("auto_conditioning_start");
        Track("auto_conditioning_stop", seconds: 2);
        Assert.False(Due(15, Read("climate_running", "OFF", 3)));
    }

    [Fact]
    public void MultipleSeatsShareOneFallbackAfterLatestAcknowledgement() {
        Track("remote_seat_heater_request", """{"seat_position":2,"level":3}""");
        Track("remote_seat_heater_request", """{"seat_position":5,"level":1}""", 4);
        Assert.False(Due(13));
        Assert.True(Due(17));
        Assert.False(Due(18));
    }

    [Theory]
    [InlineData("21.5000", false)]
    [InlineData("21.0", true)]
    [InlineData("unavailable", true)]
    public void BothCabinTemperaturesMustMatch(string passenger, bool needsRead) {
        Track("set_temps", """{"driver_temp":20,"passenger_temp":21.5}""");
        Assert.False(Due(2, Read("driver_temperature","20.0")));
        Assert.Equal(needsRead, Due(13, Read("passenger_temperature",passenger)));
    }

    [Theory]
    [InlineData("OFF", false)]
    [InlineData("ON", true)]
    public void LegacyWheelOffRequiresMeasuredOff(string measured, bool needsFallback) {
        Track("remote_steering_wheel_heater_request", """{"on":false}""");
        Assert.Equal(needsFallback, Due(13, Read("steering_wheel_heater", measured)));
    }

    [Fact]
    public void WheelLevelUsesMeasuredLevel() {
        Track("remote_steering_wheel_heat_level_request", """{"level":2}""");
        Assert.False(Due(13, Read("steering_wheel_heat_level","2")));
        Track("remote_steering_wheel_heat_level_request", """{"level":0}""", 15);
        Assert.True(Due(28));
    }

    [Theory]
    [InlineData("other", "{}")]
    [InlineData("remote_seat_heater_request", """{"heater":0,"level":1}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":"0"}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":0.5}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":0}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":0,"level":null}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":0,"level":1.5}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":0,"level":-1}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":1,"level":4}""")]
    [InlineData("remote_seat_heater_request", """{"seat_position":3,"level":2}""")]
    [InlineData("remote_steering_wheel_heater_request", "{}")]
    [InlineData("remote_steering_wheel_heater_request", """{"on":1}""")]
    [InlineData("remote_steering_wheel_heat_level_request", "{}")]
    [InlineData("remote_steering_wheel_heat_level_request", """{"level":"low"}""")]
    [InlineData("remote_steering_wheel_heat_level_request", """{"level":0.5}""")]
    [InlineData("remote_steering_wheel_heat_level_request", """{"level":3}""")]
    [InlineData("set_temps", "{}")]
    [InlineData("set_temps", """{"driver_temp":null,"passenger_temp":"21"}""")]
    [InlineData("set_temps", """{"driver_temp":1e999,"passenger_temp":1e999}""")]
    public void InvalidOrUnrelatedCommandsNeverTriggerPaidRead(string command, string json) {
        Track(command, json);
        Assert.False(Due(13));
    }
}
