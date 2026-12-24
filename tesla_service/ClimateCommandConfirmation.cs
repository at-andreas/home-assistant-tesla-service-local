using System.Globalization;
using System.Text.Json;

/// <summary>
/// A command acknowledgement is not proof of a vehicle state change.
/// Wait for reported values before requesting a single targeted climate snapshot.
/// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Climate telemetry</see>
/// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints#vehicle-data">Live vehicle data</see>
/// </summary>
internal sealed class ClimateCommandConfirmation {
    // Seat positions in tesla/vehicle-command v0.4.1, pkg/proxy/command.go.
    internal static readonly IReadOnlyDictionary<int,string> SeatSensors = new Dictionary<int,string> {
        [0]="seat_heater_left", [1]="seat_heater_right", [2]="seat_heater_rear_left",
        [4]="seat_heater_rear_center", [5]="seat_heater_rear_right"
    };
    internal static readonly TimeSpan GracePeriod = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(90);
    private sealed record Pending(string Expected, DateTimeOffset SentAt, DateTimeOffset AcknowledgedAt);
    private readonly object _gate = new();
    private readonly Dictionary<(string Vin, string Suffix), Pending> _pending = new();

    public void Track(string vin, string command, JsonElement parameters,
        DateTimeOffset sentAt, DateTimeOffset acknowledgedAt) {
        lock (_gate) {
            Prune(acknowledgedAt);
            foreach (var (suffix, expected) in ExpectedReadings(command, parameters))
                _pending[(vin, suffix)] = new(expected, sentAt, acknowledgedAt);
        }
    }

    /// <summary>
    /// Consume a batch only once. Fresh matching readings suppress fallback requests;
    /// incomplete or conflicting readings trigger one snapshot for the whole batch.
    /// No state is ever published from an expected value.
    /// </summary>
    public bool TryTakeDue(string vin, IReadOnlyDictionary<string, VehicleReading> readings,
        DateTimeOffset now) {
        lock (_gate) {
            Prune(now);
            foreach (var key in _pending.Keys.Where(key => key.Vin == vin).ToArray()) {
                var pending = _pending[key];
                if (readings.TryGetValue(key.Suffix, out var reading)
                    && reading.ObservedAt >= pending.SentAt
                    && reading.Source is ("live" or "telemetry")
                    && Matches(reading.Value, pending.Expected))
                    _pending.Remove(key);
            }
            var remaining = _pending.Where(entry => entry.Key.Vin == vin).ToArray();
            if (remaining.Length == 0 ||
                remaining.Any(entry => now - entry.Value.AcknowledgedAt < GracePeriod))
                return false;
            foreach (var entry in remaining) _pending.Remove(entry.Key);
            return true;
        }
    }

    private void Prune(DateTimeOffset now) {
        foreach (var key in _pending.Where(entry => now - entry.Value.AcknowledgedAt > Lifetime)
                     .Select(entry => entry.Key).ToArray())
            _pending.Remove(key);
    }

    private static bool Matches(string actual, string expected) {
        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
        return double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
            && Math.Abs(a - b) < 0.001;
    }

    private static IEnumerable<(string Suffix, string Expected)> ExpectedReadings(string command, JsonElement parameters) {
        if (command == "auto_conditioning_start") yield return ("climate_running", "ON");
        else if (command == "auto_conditioning_stop") yield return ("climate_running", "OFF");
        else if (command == "remote_seat_heater_request" &&
                 parameters.TryGetProperty("seat_position", out var heater) && heater.ValueKind == JsonValueKind.Number && heater.TryGetInt32(out int seat) &&
                 parameters.TryGetProperty("level", out var level) && level.ValueKind == JsonValueKind.Number && level.TryGetInt32(out int seatLevel) &&
                 seatLevel is >= 0 and <= 3 && SeatSensors.TryGetValue(seat, out var sensor))
            yield return (sensor, seatLevel.ToString(CultureInfo.InvariantCulture));
        else if (command == "remote_steering_wheel_heater_request" &&
                 parameters.TryGetProperty("on", out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
            yield return ("steering_wheel_heater", enabled.GetBoolean() ? "ON" : "OFF");
        else if (command == "remote_steering_wheel_heat_level_request" &&
                 parameters.TryGetProperty("level", out var wheel) && wheel.ValueKind == JsonValueKind.Number && wheel.TryGetInt32(out int wheelLevel) &&
                 wheelLevel is >= 0 and <= 2)
            yield return ("steering_wheel_heat_level", wheelLevel.ToString(CultureInfo.InvariantCulture));
        else if (command == "set_temps") {
            if (parameters.TryGetProperty("driver_temp", out var driver) && driver.ValueKind == JsonValueKind.Number && driver.TryGetDouble(out double driverTemp) && double.IsFinite(driverTemp))
                yield return ("driver_temperature", driverTemp.ToString(CultureInfo.InvariantCulture));
            if (parameters.TryGetProperty("passenger_temp", out var passenger) && passenger.ValueKind == JsonValueKind.Number && passenger.TryGetDouble(out double passengerTemp) && double.IsFinite(passengerTemp))
                yield return ("passenger_temperature", passengerTemp.ToString(CultureInfo.InvariantCulture));
        }
    }
}
