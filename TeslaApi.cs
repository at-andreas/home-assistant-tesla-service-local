// The same endpoint paths are used for HTTP requests and the public API catalogue.
// Versions describe Tesla's URL namespaces, not a separately negotiated API release.
public static class TeslaApi {
    public const string Audience = "https://fleet-api.prd.eu.vn.cloud.tesla.com";
    public const string OAuthVersion = "v3";
    public const string FleetVersion = "v1";
    public const string AuthorizePath = "/oauth2/v3/authorize";
    public const string TokenPath = "/oauth2/v3/token";
    public const string AuthorizeEndpoint = "https://auth.tesla.com" + AuthorizePath;
    public const string TokenEndpoint = "https://fleet-auth.prd.vn.cloud.tesla.com" + TokenPath;

    public const string PartnerAccounts = "/api/1/partner_accounts";
    public const string Vehicles = "/api/1/vehicles";
    public const string Vehicle = Vehicles + "/{vin}";
    public const string VehicleData = Vehicle + "/vehicle_data";
    public const string CachedVehicleData = Vehicle + "/vehicle_data_cached";
    public const string WakeUp = Vehicle + "/wake_up";

    // Callers validate the VIN before substituting it into a request path.
    public static string ForVehicle(string path,string vin) =>
        path.Replace("{vin}",vin,StringComparison.Ordinal);

    public static IReadOnlyList<ApiEndpoint> Implemented { get; } = Array.AsReadOnly(new ApiEndpoint[] {
        new("GET", AuthorizePath, OAuthVersion, "0.1.0", L10n.Get("api_desc_auth")),
        new("POST", TokenPath, OAuthVersion, "0.1.0", L10n.Get("api_desc_token")),
        new("POST", PartnerAccounts, FleetVersion, "0.1.0", L10n.Get("api_desc_register")),
        new("GET", Vehicles, FleetVersion, "0.1.0", L10n.Get("api_desc_vehicles")),
        new("GET", Vehicle, FleetVersion, "0.1.0", L10n.Get("api_desc_status")),
        new("GET", VehicleData, FleetVersion, "0.1.0", L10n.Get("api_desc_live")),
        new("GET", CachedVehicleData, FleetVersion, "0.1.0", L10n.Get("api_desc_cache")),
        new("POST", WakeUp, FleetVersion, "0.2.0", L10n.Get("api_desc_wake")),
        new("POST", Vehicles+"/fleet_status", FleetVersion,"0.3.0",L10n.Get("api_desc_fleet_status")),
        new("POST", Vehicles+"/fleet_telemetry_config", FleetVersion,"0.3.0",L10n.Get("api_desc_configure_telemetry",CommandProxy.UpstreamVersion)),
        new("DELETE", Vehicle+"/fleet_telemetry_config", FleetVersion,"0.3.0",L10n.Get("api_desc_remove_telemetry"))
    }.Concat(VehicleOperations.Reads.Select(x=>new ApiEndpoint("GET",x.Value,FleetVersion,VehicleOperations.AdditionalReads.Contains(x.Key)?"0.3.5":"0.3.0",x.Key)))
     .Concat(VehicleOperations.Commands.Select(x=>new ApiEndpoint("POST",Vehicle+"/command/"+x,FleetVersion,"0.3.0",L10n.Get("api_desc_command")))).ToArray());
}
public sealed record ApiEndpoint(string Method,string Path,string Version,string Since,string Description);
