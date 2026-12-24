using System.Text.RegularExpressions;

// Track observed vehicle releases, not add-on versions or pending OTA downloads.
internal sealed record FirmwareHistory(string Current, string? Previous, DateTimeOffset Since) {
    internal static FirmwareHistory? Observe(FirmwareHistory? last,VehicleReading? reading) {
        if(reading is null || reading.ObservedAt<=last?.Since)return last;
        var version=reading.Value.Split(' ')[0];
        if(!Regex.IsMatch(version,@"^[0-9]{4}(\.[0-9]+){1,5}$") || last?.Current==version)return last;
        return new(version,last?.Current,reading.ObservedAt);
    }
}
