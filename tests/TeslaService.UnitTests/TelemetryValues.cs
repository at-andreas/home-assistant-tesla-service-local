using System.Globalization;
using System.Text.Json;
using Xunit;

namespace TeslaService.UnitTests;

public class TelemetryValues {
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(1);

    private static VehicleReading[] Decode(string name, string json, bool location = false) =>
        VehicleFields.FromTelemetry(name, JsonSerializer.Deserialize<JsonElement>(json), Time, location).ToArray();

    [Theory]
    [InlineData("VehicleSpeed", "60", "96.5606", "km/h", "speed")]
    [InlineData("RatedRange", "\"100.5\"", "161.7391", "km", "distance")]
    [InlineData("Odometer", "1000", "1609.344", "km", "distance")]
    [InlineData("ChargeRateMilePerHour", "10", "16.0934", "km/h", "speed")]
    [InlineData("TpmsPressureFl", "2.5", "36.2594", "psi", "pressure")]
    [InlineData("TpmsPressureRr", "\"2\"", "29.0075", "psi", "pressure")]
    [InlineData("InsideTemp", "-3.5", "-3.5", "°C", "temperature")]
    [InlineData("BatteryLevel", "42", "42", "%", "battery")]
    [InlineData("MilesSinceReset", "1", "1.6093", "km", "distance")]
    [InlineData("LifetimeEnergyUsed", "42", "42", "kWh", "energy")]
    [InlineData("DCChargingPower", "32.2", "32.2", "kW", "power")]
    [InlineData("PackVoltage", "350", "350", "V", "voltage")]
    [InlineData("PackCurrent", "-9", "-9", "A", "current")]
    [InlineData("ModuleTempMin", "0", "0", "°C", "temperature")]
    public void PhysicalUnitsAreIndependentOfLocale(string name, string raw, string expected, string unit, string kind) {
        var original = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-AT");
            var r = Assert.Single(Decode(name, raw));
            Assert.Equal((expected, unit, kind), (r.Value, r.Unit, r.DeviceClass));
            Assert.Equal(("telemetry", Time), (r.Source, r.ObservedAt));
        } finally { CultureInfo.CurrentCulture = original; }
    }

    [Theory]
    [InlineData("Locked","true","ON")]
    [InlineData("Locked","false","OFF")]
    [InlineData("Locked","0","OFF")]
    [InlineData("Locked","1","ON")]
    [InlineData("Locked","\"True\"","ON")]
    [InlineData("Locked","\"0\"","OFF")]
    [InlineData("FdWindow","1","OFF")]
    [InlineData("FpWindow","\"WindowStateOpened\"","ON")]
    [InlineData("RdWindow","\"2\"","ON")]
    [InlineData("RpWindow","3","ON")]
    [InlineData("SentryMode","\"SentryModeStateArmed\"","ON")]
    [InlineData("SentryMode","1","OFF")]
    [InlineData("DetailedChargeState","\"ChargeComplete\"","complete")]
    [InlineData("DetailedChargeState","4","charging")]
    [InlineData("Gear","\"ShiftStateD\"","D")]
    [InlineData("Gear","2","P")]
    public void DecodesDocumentedStates(string name, string raw, string expected) =>
        Assert.Equal(expected, Assert.Single(Decode(name, raw)).Value);

    [Theory]
    [InlineData("Gear","0")]
    [InlineData("Gear","1")]
    [InlineData("Gear","6")]
    [InlineData("Gear","-1")]
    [InlineData("Gear","99")]
    [InlineData("Gear","\"99\"")]
    [InlineData("HvacPower","true")]
    [InlineData("HvacPower","\"Unknown\"")]
    [InlineData("FdWindow","null")]
    [InlineData("Locked","-1")]
    [InlineData("Locked","\"maybe\"")]
    [InlineData("Locked","{}")]
    [InlineData("Odometer","\"NaN\"")]
    [InlineData("VehicleSpeed","1e999")]
    [InlineData("BatteryLevel","\"41 %\"")]
    [InlineData("OutsideTemp","null")]
    [InlineData("Other","\"  \"")]
    [InlineData("Other","\"<invalid>\"")]
    [InlineData("Other","\"unavailable\"")]
    [InlineData("Other","[]")]
    [InlineData("Gear","{\"invalid\":true}")]
    [InlineData("invalid/topic","42")]
    [InlineData("user_id","42")]
    [InlineData("access_token","42")]
    [InlineData("Location","{\"latitude\":1}")]
    [InlineData("DestinationLocation","{\"latitude\":1}")]
    [InlineData("RouteLine","\"example\"")]
    public void RejectsUnknownStatesAndRestrictedFields(string name, string raw) =>
        Assert.Empty(Decode(name, raw));

    [Fact]
    public void PreservesStructuredDataOnlyForKnownSignalsWithinLimits() {
        Assert.Empty(Decode("Location", "{}", true));
        var r = Assert.Single(Decode("RouteLine", "[1,2]", true));
        Assert.Equal("received", r.Value);
        Assert.Equal("[1,2]", r.Details!.Value.GetRawText());
        Assert.Empty(Decode("RouteLine", "[\"" + new string('a',12001) + "\"]", true));
        Assert.Empty(Decode("VehicleName", JsonSerializer.Serialize(new string('x',256))));
        Assert.Equal(255, Assert.Single(Decode("VehicleName", JsonSerializer.Serialize(new string('x',255)))).Value.Length);
    }

    [Fact]
    public void DoorPayloadDoesNotInventMissingOrMalformedStates() {
        var doors = Decode("DoorState", """{"driver_front":true,"PassengerRear":false,"DriverRear":1,"future":true}""");
        Assert.Collection(doors,
            d => Assert.Equal(("door_front_left","ON"), (d.Suffix,d.Value)),
            d => Assert.Equal(("door_rear_right","OFF"), (d.Suffix,d.Value)));
    }

    [Fact]
    public void SnapshotMetadataDoesNotIncludePrivateOrBlockFields() {
        Assert.True(VehicleFields.IsMetadataField("api_version"));
        Assert.False(VehicleFields.IsMetadataField("vin"));
        Assert.False(VehicleFields.IsMetadataField("drive_state"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"vehicle_state":{"tpms_last_seen_pressure_time_fl":9223372036854775807}}""")]
    [InlineData("""{"charge_state":{"charging_state":"DetailedChargeStateUnknown"}}""")]
    [InlineData("""{"drive_state":{"speed":true}}""")]
    public void InvalidSnapshotValuesDoNotCreateReadings(string json) {
        var data = JsonSerializer.Deserialize<JsonElement>(json);
        Assert.Empty(VehicleFields.FromSnapshot(new(Time,data),false));
    }

    [Fact]
    public void SnapshotUsesIndividualBlockTimesAndFiltersPrivateValues() {
        var json = JsonSerializer.Deserialize<JsonElement>("""
            {"api_version":42,"ignored":{"other":true},
             "drive_state":{"speed":60,"timestamp":1234000,"latitude":1,"longitude":2,"heading":80,"vin":"example"},
             "vehicle_state":{"timestamp":9223372036854775807,"tpms_pressure_fl":2.5,"email":"example",
                 "media_info":{"now_playing_title":"Test","unlisted":42},"df":0,"new_flag":true,
                 "tpms_last_seen_pressure_time_fl":1700000000},
             "climate_state":{"timestamp":0,"battery_heater":true,"inside_temp":-4.5},
             "charge_state":{"battery_level":"bad","user_id":42}}
            """);
        var rows = VehicleFields.FromSnapshot(new(Time,json,"live"),false).ToArray();
        Assert.All(rows, r => Assert.Equal("live", r.Source));
        var speed = Assert.Single(rows, r => r.Suffix=="speed");
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1234000),speed.ObservedAt);
        Assert.Equal("96.5606",speed.Value);
        Assert.Contains(rows, r => r.Suffix=="tpms_fl" && r.Value=="36.2594" && r.ObservedAt==Time);
        Assert.Contains(rows, r => r.Value=="Test");
        Assert.Contains(rows, r => r.Suffix=="battery_heater" && r.Value=="ON");
        Assert.Contains(rows, r => r.Suffix=="vehicle_state_new_flag" && r.Binary);
        Assert.Contains(rows, r => r.DeviceClass=="timestamp" && r.Value.StartsWith("2023-11-14"));
        Assert.Single(rows, r => r.Value=="42");
        Assert.DoesNotContain(rows, r => VehicleFields.IsLocationField(r.Suffix) || r.Value is "bad" or "example");
    }
}
