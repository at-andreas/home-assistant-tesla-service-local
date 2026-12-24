using System.Text.Json;
using Xunit;

namespace TeslaService.UnitTests;

public class ClimateTelemetry {
    [Theory]
    [InlineData("SeatHeaterLeft", "seat_heater_left", 3)]
    [InlineData("SeatHeaterRight", "seat_heater_right", 1)]
    [InlineData("SeatHeaterRearLeft", "seat_heater_rear_left", 2)]
    [InlineData("SeatHeaterRearCenter", "seat_heater_rear_center", 0)]
    [InlineData("SeatHeaterRearRight", "seat_heater_rear_right", 3)]
    [InlineData("HvacSteeringWheelHeatLevel", "steering_wheel_heat_level", 2)]
    [InlineData("HvacSteeringWheelHeatLevel", "steering_wheel_heat_level", 0)]
    public void AutomaticHeatChangesRequestImmediatePublish(string field, string suffix, int level) {
        var time = DateTimeOffset.UnixEpoch;
        var reading = Assert.Single(VehicleFields.FromTelemetry(field,
            JsonSerializer.SerializeToElement(level), time, false));
        Assert.Equal(suffix, reading.Suffix);
        Assert.Equal(level.ToString(), reading.Value);
        Assert.Equal("telemetry", reading.Source);
        Assert.Equal(time, reading.ObservedAt);
        Assert.True(MqttBridge.IsClimateUpdate(reading.Suffix));
    }

    [Theory]
    [InlineData("HvacPowerStateOn","ON")]
    [InlineData("HvacPowerStatePrecondition","ON")]
    [InlineData("HvacPowerStateOff","OFF")]
    public void VehicleClimatePowerIsPublishedImmediately(string state,string expected) {
        var reading = Assert.Single(VehicleFields.FromTelemetry("HvacPower",
            JsonSerializer.SerializeToElement(state), DateTimeOffset.UnixEpoch, false));
        Assert.Equal(expected,reading.Value);
        Assert.True(MqttBridge.IsClimateUpdate(reading.Suffix));
    }

    [Fact]
    public void UnrelatedTelemetryKeepsNormalSchedule() =>
        Assert.False(MqttBridge.IsClimateUpdate("odometer"));
}
