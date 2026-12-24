using System.Text.Json.Serialization;

public sealed class TeslaOptions {
    [JsonPropertyName("client_id")] public string ClientId { get; set; } = "";
    [JsonPropertyName("client_secret")] public string ClientSecret { get; set; } = "";
    [JsonPropertyName("redirect_uri")] public string RedirectUri { get; set; } = "";
    [JsonPropertyName("app_domain")] public string AppDomain { get; set; } = "";
    [JsonPropertyName("mqtt_enabled")] public bool MqttEnabled { get; set; }
    [JsonPropertyName("mqtt_host")] public string MqttHost { get; set; } = "core-mosquitto";
    [JsonPropertyName("mqtt_port")] public int MqttPort { get; set; } = 1883;
    [JsonPropertyName("mqtt_username")] public string MqttUsername { get; set; } = "";
    [JsonPropertyName("mqtt_password")] public string MqttPassword { get; set; } = "";
    [JsonPropertyName("mqtt_vin")] public string MqttVin { get; set; } = "";
    [JsonPropertyName("entity_prefix")] public string EntityPrefix { get; set; } = "carport_tesla_my2026";
    [JsonPropertyName("mqtt_controls")] public bool MqttControls { get; set; }
    [JsonPropertyName("verify_climate_commands")] public bool VerifyClimateCommands { get; set; } = true;
    [JsonPropertyName("location_enabled")] public bool LocationEnabled { get; set; } = true;
    [JsonPropertyName("telemetry_host")] public string TelemetryHost { get; set; } = "";
    [JsonPropertyName("telemetry_port")] public int TelemetryPort { get; set; } = 443;
    [JsonPropertyName("telemetry_ca_file")] public string TelemetryCaFile { get; set; } = "tesla-telemetry-ca.pem";
    [JsonPropertyName("telemetry_mqtt_source")] public string TelemetryMqttSource { get; set; } = "local";
    // Existing HA installations retain the old remote + empty host defaults.
    public bool UseLocalTelemetryMqtt => string.Equals(TelemetryMqttSource, "local", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(TelemetryMqttSource, "remote", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(TelemetryMqttHost));
    public bool UseRemoteTelemetryMqtt => string.Equals(TelemetryMqttSource, "remote", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(TelemetryMqttHost);
    [JsonPropertyName("telemetry_mqtt_host")] public string TelemetryMqttHost { get; set; } = "";
    [JsonPropertyName("telemetry_mqtt_port")] public int TelemetryMqttPort { get; set; } = 8883;
    [JsonPropertyName("telemetry_mqtt_username")] public string TelemetryMqttUsername { get; set; } = "";
    [JsonPropertyName("telemetry_mqtt_password")] public string TelemetryMqttPassword { get; set; } = "";
    [JsonPropertyName("ui_language")] public string UiLanguage { get; set; } = "de";
    [JsonPropertyName("confirm_actions")] public bool ConfirmActions { get; set; } = true;
    [JsonPropertyName("confirm_sensitive_actions")] public bool ConfirmSensitiveActions { get; set; } = true;
    public string Scope => "openid offline_access vehicle_device_data vehicle_cmds vehicle_charging_cmds" +
        (LocationEnabled ? " vehicle_location" : "");
    public bool Configured => !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret) &&
        Uri.TryCreate(RedirectUri, UriKind.Absolute, out var u) &&
        u.Scheme == "https" && u.AbsolutePath == "/oauth/callback" &&
        string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment) &&
        string.IsNullOrEmpty(u.UserInfo) &&
        Uri.CheckHostName(AppDomain) == UriHostNameType.Dns;
}
public sealed record StorageLocation(string Directory);
public sealed class ServiceError(string message, int status = 400) : Exception(message) {
    public int Status { get; } = status;
}
public sealed record TokenSet(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);
public sealed record VehicleInfo(string Vin, string Name, string State);
public sealed record VehicleSnapshot(DateTimeOffset FetchedAt, System.Text.Json.JsonElement Data, string Source = "cached", string[]? RequestedBlocks = null);

public sealed record PollPlan(bool Enabled = false, string Vin = "", int IntervalMinutes = 30, string Mode = "live_when_online");

public sealed record VehicleConnectivity(string State,DateTimeOffset ObservedAt);
