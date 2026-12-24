using System.Text.Json.Serialization;

public sealed record TelemetrySignal(
    [property:JsonPropertyName("name")] string Name,
    [property:JsonPropertyName("category")] string Category,
    [property:JsonPropertyName("type")] string Type,
    [property:JsonPropertyName("rest")] string? Rest = null);
public sealed record TelemetryDocumentation(
    [property:JsonPropertyName("source")] string Source,
    [property:JsonPropertyName("retrieved")] string Retrieved,
    [property:JsonPropertyName("fields")] TelemetrySignal[] Fields);

/// <summary>
/// Snapshot of the documented Fleet Telemetry signals. The receiver can also
/// process future signal names without updating this catalogue. Refresh the
/// embedded JSON when Tesla adds fields, and check enum, unit and vehicle
/// applicability changes before modifying the typed mappings.
/// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Available data</see>.
/// </summary>
public static class TelemetryCatalog {
    private static readonly TelemetryDocumentation Documentation =
        EmbeddedAssets.ReadJson<TelemetryDocumentation>("telemetry-catalog.json");
    public static Dictionary<string,int> BaseClimate(bool location) {
        var signals=new Dictionary<string,int>(StringComparer.Ordinal) {
            ["ACChargingPower"]=60,
            ["BatteryLevel"]=60,
            ["ChargeAmps"]=60,
            ["DetailedChargeState"]=30,
            ["InsideTemp"]=60,
            ["Locked"]=30,
            ["Odometer"]=60,
            ["OutsideTemp"]=60,
            ["RatedRange"]=60,
            ["Soc"]=60,
            ["TpmsPressureFl"]=60,
            ["TpmsPressureFr"]=60,
            ["TpmsPressureRl"]=60,
            ["TpmsPressureRr"]=60,
            ["HvacPower"]=10,
            ["HvacLeftTemperatureRequest"]=10,
            ["HvacRightTemperatureRequest"]=10,
            ["SeatHeaterLeft"]=10,
            ["SeatHeaterRight"]=10,
            ["SeatHeaterRearLeft"]=10,
            ["SeatHeaterRearCenter"]=10,
            ["SeatHeaterRearRight"]=10,
            ["HvacSteeringWheelHeatLevel"]=10,
        };
        if(location) signals["Location"]=60;
        return signals;
    }

    internal static void Validate(Dictionary<string,int> selected,bool location) {
        if(selected.Count is <1 or >300 || selected.Any(x=>
            !System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^[A-Za-z][A-Za-z0-9_]{0,80}\z") ||
            x.Value is <1 or >3600))
            throw new ServiceError(L10n.Get("telemetry_fields_invalid"));
        if(!location && selected.Keys.Any(VehicleFields.IsLocationField))
            throw new ServiceError(L10n.Get("location_disabled"));
    }

    // Tesla requires an explicit distance threshold for this signal, even with an interval.
    internal static Dictionary<string,object> WireFields(Dictionary<string,int> selected) =>
        selected.ToDictionary(x=>x.Key,x=>x.Key=="SelfDrivingMilesSinceReset"
            ? (object)new { interval_seconds=x.Value, minimum_delta=1 }
            : new { interval_seconds=x.Value });

    public static string Source => Documentation.Source;
    public static string Retrieved => Documentation.Retrieved;
    public static IReadOnlyList<TelemetrySignal> Fields => Documentation.Fields;
    private static readonly Dictionary<string,TelemetrySignal> ByName =
        Documentation.Fields.ToDictionary(x=>x.Name,StringComparer.Ordinal);
    public static TelemetrySignal? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>
    /// Minimum transmission intervals, not a periodic polling schedule.
    /// Tesla emits changed values only, plus initial values when streaming starts.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry#system-behavior">System behavior</see>.
    /// </summary>
    public static Dictionary<string,int> Everyday(bool location) {
        var signals=new Dictionary<string,int>(StringComparer.Ordinal) {
            ["BatteryLevel"]=60, ["Soc"]=60, ["DetailedChargeState"]=10, ["ACChargingPower"]=30,
            ["DCChargingPower"]=30, ["ACChargingEnergyIn"]=60, ["DCChargingEnergyIn"]=60,
            ["ChargeAmps"]=30, ["ChargerVoltage"]=120, ["ChargeCurrentRequest"]=30, ["ChargeCurrentRequestMax"]=60,
            ["ChargeLimitSoc"]=15, ["ChargeEnableRequest"]=15, ["ChargeRateMilePerHour"]=60,
            ["ChargerPhases"]=60, ["ChargePortDoorOpen"]=5, ["ChargePortLatch"]=15, ["ChargingCableType"]=30,
            ["TimeToFullCharge"]=60, ["ScheduledChargingPending"]=60, ["FastChargerPresent"]=30,
            ["Odometer"]=120, ["RatedRange"]=120, ["EstBatteryRange"]=120, ["IdealBatteryRange"]=120,
            ["EnergyRemaining"]=120, ["LifetimeEnergyUsed"]=120, ["LifetimeEnergyGainedRegen"]=120,
            ["LifetimeEnergyChargedKwh"]=120, ["LifetimeDcChargeEnergyKwh"]=120, ["NominalFullPackEnergyKwh"]=600,
            ["InsideTemp"]=120, ["OutsideTemp"]=120, ["Locked"]=5,
            ["TpmsPressureFl"]=120, ["TpmsPressureFr"]=120, ["TpmsPressureRl"]=120, ["TpmsPressureRr"]=120,
            ["FdWindow"]=10, ["FpWindow"]=10, ["RdWindow"]=10, ["RpWindow"]=10, ["DoorState"]=5,
            ["HvacPower"]=10, ["HvacLeftTemperatureRequest"]=10, ["HvacRightTemperatureRequest"]=10,
            ["SeatHeaterLeft"]=10, ["SeatHeaterRight"]=10, ["SeatHeaterRearLeft"]=10, ["SeatHeaterRearCenter"]=10,
            ["SeatHeaterRearRight"]=10, ["HvacSteeringWheelHeatLevel"]=10, ["HvacSteeringWheelHeatAuto"]=10,
            ["AutoSeatClimateLeft"]=10, ["AutoSeatClimateRight"]=10, ["BatteryHeaterOn"]=60,
            ["RearDefrostEnabled"]=10, ["SentryMode"]=15, ["DriverSeatOccupied"]=15, ["Gear"]=10,
            ["VehicleSpeed"]=60, ["Version"]=600, ["VehicleName"]=600, ["SoftwareUpdateAvailable"]=600
        };
        if(location) {
            signals["Location"]=60;
            signals["LocatedAtHome"]=30;
            signals["ExpectedEnergyPercentAtTripArrival"]=120;
        }
        return signals;
    }

    /// <summary>
    /// Broad discovery profile. Keep high-frequency diagnostics slow and omit
    /// model-specific semi-truck/Cybertruck measurements and documented broken
    /// fields unless the operator explicitly selects the full catalogue.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Signal applicability</see>.
    /// </summary>
    public static Dictionary<string,int> Extended(bool location,bool all) {
        var result=Everyday(location);
        foreach(var field in Fields) {
            if(!location && VehicleFields.IsLocationField(field.Name))continue;
            if(!all && (field.Name.StartsWith("Semi",StringComparison.Ordinal) ||
                field.Name.StartsWith("Tonneau",StringComparison.Ordinal) ||
                field.Name is "Cabin12vPortKeepOn" or "Cabin48vPortKeepOn" or "LifetimeEnergyUsedDrive" or "RouteLastUpdated" or "OffroadLightbarPresent" ||
                field.Name.StartsWith("Powershare",StringComparison.Ordinal)))continue;
            // Do not automatically publish high-resolution navigation history in the everyday/extended profile.
            if(!all && field.Name is ("RouteLine" or "OriginLocation" or "DestinationLocation"))continue;
            result.TryAdd(field.Name,field.Category switch {
                "Powertrain"=>300, "Service"=>300, "Driving"=>120, "Location"=>120,
                "Vehicle Configuration"=>1800, "User Preference"=>600, "Media"=>120, _=>300
            });
        }
        return result;
    }
}
