using Xunit;

namespace TeslaService.UnitTests;

public class TelemetryProfiles {
    [Fact]
    public void EmbeddedCatalogueIsTraceableAndHasUniqueSignalNames() {
        Assert.Equal("https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data",
            TelemetryCatalog.Source);
        Assert.True(DateOnly.TryParseExact(TelemetryCatalog.Retrieved,"yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out _));
        Assert.Distinct(TelemetryCatalog.Fields.Select(f => f.Name));
        Assert.Contains("TonneauOpenPercent",TelemetryCatalog.Extended(false,true).Keys);
    }

    [Theory]
    [InlineData(true,24)]
    [InlineData(false,23)]
    public void CompactProfileKeepsClimateAndHeaters(bool location,int count) {
        var signals = TelemetryCatalog.BaseClimate(location);
        Assert.Equal(count,signals.Count);
        Assert.Equal(location,signals.ContainsKey("Location"));
        Assert.Equal(60,signals["BatteryLevel"]);
        Assert.Equal(30,signals["Locked"]);
        foreach (var name in new[] {"HvacPower","HvacLeftTemperatureRequest","HvacRightTemperatureRequest",
            "SeatHeaterLeft","SeatHeaterRight","SeatHeaterRearLeft","SeatHeaterRearCenter","SeatHeaterRearRight",
            "HvacSteeringWheelHeatLevel"})
            Assert.Equal(10,signals[name]);
        Assert.All(signals.Keys, key => Assert.NotNull(TelemetryCatalog.Find(key)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfileExpansionRetainsIntervalsAndHonorsLocationPermission(bool location) {
        var basic = VehicleFields.DefaultTelemetry(location);
        var extended = TelemetryCatalog.Extended(location,false);
        var all = TelemetryCatalog.Extended(location,true);
        Assert.True(basic.Count < extended.Count && extended.Count < all.Count);
        foreach (var (name,interval) in basic) {
            Assert.Equal(interval,extended[name]);
            Assert.Equal(interval,all[name]);
        }
        foreach (var p in new[] {basic,extended,all}) {
            Assert.Equal(location,p.ContainsKey("Location"));
            if (!location) Assert.DoesNotContain(p.Keys,VehicleFields.IsLocationField);
            Assert.All(p.Values, seconds => Assert.InRange(seconds,1,3600));
        }
        Assert.DoesNotContain("RouteLine",extended.Keys);
        Assert.Equal(location,all.ContainsKey("RouteLine"));
        Assert.DoesNotContain("TonneauOpenPercent",extended.Keys);
        Assert.Equal(60,all["VehicleSpeed"]);
        Assert.Equal(10,all["Gear"]);
        Assert.All(TelemetryCatalog.Fields, field => {
            Assert.Equal(field,TelemetryCatalog.Find(field.Name));
            Assert.False(string.IsNullOrWhiteSpace(field.Type));
            if (location || !VehicleFields.IsLocationField(field.Name))
                Assert.Contains(field.Name,all.Keys);
        });
    }

    [Theory]
    [InlineData("telemetry_lifetimeenergyused","kWh","total_increasing")]
    [InlineData("telemetry_energyremaining","kWh",null)]
    [InlineData("ladeenergie","kWh",null)]
    [InlineData("tpms_fl","psi","measurement")]
    [InlineData("odometer","km",null)]
    [InlineData("status",null,null)]
    public void StatisticsDistinguishLifetimeAndSessionCounters(string key,string? unit,string? stateClass) =>
        Assert.Equal(stateClass,VehicleFields.StateClass(key,unit));

    [Theory]
    [InlineData("local","broker.example",true,false)]
    [InlineData("remote","broker.example",false,true)]
    [InlineData("remote","",true,false)]
    [InlineData("disabled","",false,false)]
    public void OnlyOneBrokerSuppliesTelemetry(string source,string host,bool local,bool remote) {
        var options = new TeslaOptions {TelemetryMqttSource=source,TelemetryMqttHost=host};
        Assert.Equal(local,options.UseLocalTelemetryMqtt);
        Assert.Equal(remote,options.UseRemoteTelemetryMqtt);
    }
}
