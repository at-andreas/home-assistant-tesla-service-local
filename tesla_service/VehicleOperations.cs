using System.Text.Json;
using System.Text.RegularExpressions;

public sealed record VehicleCommandRequest(JsonElement Parameters,bool Confirmed);
public sealed record TelemetryRequest(Dictionary<string,int>? Fields,bool Confirmed);
/// <summary>
/// Vehicle-level Fleet API requests. Signed commands must be routed through the
/// official proxy; the list is a snapshot of the published vehicle command API.
/// Never expose this interface or parameter payloads on the public listener.
/// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-commands">Vehicle commands</see>
/// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints">Vehicle endpoints</see>
/// </summary>
public sealed class VehicleOperations(TeslaClient tesla,ICommandProxy signer,TeslaOptions options) {
    private readonly SemaphoreSlim _commandGate=new(1,1);
    internal ClimateCommandConfirmation ClimateConfirmation { get; } = new();
    // REST commands documented by Tesla. The official SDK decides whether a
    // specific vehicle and firmware can execute each command.
    public static readonly string[] Commands = """
        actuate_trunk add_charge_schedule add_precondition_schedule adjust_volume
        auto_conditioning_start auto_conditioning_stop cancel_software_update
        charge_max_range charge_port_door_close charge_port_door_open charge_standard charge_start charge_stop
        clear_pin_to_drive_admin door_lock door_unlock erase_user_data flash_lights guest_mode honk_horn
        media_next_fav media_next_track media_prev_fav media_prev_track media_toggle_playback media_volume_down media_volume_up
        navigation_gps_request navigation_request navigation_sc_request navigation_waypoints_request
        parental_controls_activate parental_controls_clear_pin_admin parental_controls_deactivate
        parental_controls_enable_setting parental_controls_set_speed_limit
        remote_auto_seat_climate_request remote_auto_steering_wheel_heat_climate_request remote_boombox
        remote_seat_cooler_request remote_seat_heater_request remote_start_drive
        remote_steering_wheel_heat_level_request remote_steering_wheel_heater_request
        remove_charge_schedule remove_precondition_schedule reset_pin_to_drive_pin reset_valet_pin
        schedule_software_update set_bioweapon_mode set_cabin_overheat_protection set_charge_limit
        set_charging_amps set_climate_keeper_mode set_cop_temp set_pin_to_drive set_preconditioning_max
        set_scheduled_charging set_scheduled_departure set_sentry_mode set_temps set_valet_mode set_vehicle_name
        speed_limit_activate speed_limit_clear_pin speed_limit_clear_pin_admin speed_limit_deactivate speed_limit_set_limit
        sun_roof_control trigger_homelink upcoming_calendar_entries window_control
        """.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
    private static readonly HashSet<string> CommandSet=new(Commands,StringComparer.Ordinal);
    public static IReadOnlyDictionary<string,string> Reads {get;}=new Dictionary<string,string>{
        ["drivers"]=TeslaApi.Vehicle+"/drivers",
        ["mobile_enabled"]=TeslaApi.Vehicle+"/mobile_enabled",
        ["fleet_telemetry_config"]=TeslaApi.Vehicle+"/fleet_telemetry_config",
        ["fleet_telemetry_errors"]=TeslaApi.Vehicle+"/fleet_telemetry_errors",
        ["nearby_charging_sites"]=TeslaApi.Vehicle+"/nearby_charging_sites",
        ["recent_alerts"]=TeslaApi.Vehicle+"/recent_alerts",
        ["release_notes"]=TeslaApi.Vehicle+"/release_notes",
        ["service_data"]=TeslaApi.Vehicle+"/service_data",
        ["service_history"]=TeslaApi.Vehicle+"/service_history",
        ["service_history_visit"]=TeslaApi.Vehicle+"/service_history/{visit_id}",
        ["share_invites"]=TeslaApi.Vehicle+"/invitations"
    };
    public static readonly string[] AdditionalReads = ["nearby_charging_sites","recent_alerts","release_notes","service_data","service_history","service_history_visit","share_invites"];
    public Task<JsonElement> Read(string vin,string name,string? itemId=null,int? page=null) {
        TeslaClient.CheckVin(vin);
        if (!Reads.TryGetValue(name,out var path)) throw new ServiceError(L10n.Get("read_endpoint_unknown"),404);
        if(name=="nearby_charging_sites"&&!options.LocationEnabled)throw new ServiceError(L10n.Get("location_disabled"));
        if(name=="service_history_visit") {
            if(string.IsNullOrWhiteSpace(itemId)||!Regex.IsMatch(itemId,"^[A-Za-z0-9_-]{1,128}$"))throw new ServiceError(L10n.Get("item_id_invalid"));
            path=path.Replace("{visit_id}",Uri.EscapeDataString(itemId),StringComparison.Ordinal);
        }
        if(page!=null && name is ("service_history" or "share_invites")) {
            if(page is <1 or >1000)throw new ServiceError(L10n.Get("page_invalid"));
            path+="?page="+page.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return tesla.Fleet(TeslaApi.ForVehicle(path,vin));
    }
    public Task<JsonElement> FleetStatus(string vin) {
        TeslaClient.CheckVin(vin);
        return tesla.Fleet(TeslaApi.Vehicles+"/fleet_status",HttpMethod.Post,new{vins=new[]{vin}});
    }
    public async Task<JsonElement> Command(string vin,string command,VehicleCommandRequest request) {
        TeslaClient.CheckVin(vin);
        if (!request.Confirmed) throw new ServiceError(L10n.Get("command_confirmation_required"));
        if (!CommandSet.Contains(command)) throw new ServiceError(L10n.Get("command_unknown"),404);
        if (request.Parameters.ValueKind != JsonValueKind.Object) throw new ServiceError(L10n.Get("command_parameters_required"));
        await _commandGate.WaitAsync();
        try {
            // The proxy performs signing; no automatic wake or retry for control commands.
            var sentAt = DateTimeOffset.UtcNow;
            var response = await SignedPost(vin,TeslaApi.ForVehicle(TeslaApi.Vehicle,vin)+"/command/"+command,request.Parameters);
            if (options.MqttEnabled && options.VerifyClimateCommands &&
                response.ValueKind == JsonValueKind.Object &&
                response.TryGetProperty("response", out var result) && result.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("result", out var accepted) && accepted.ValueKind == JsonValueKind.True)
                ClimateConfirmation.Track(vin, command, request.Parameters, sentAt, DateTimeOffset.UtcNow);
            return response;
        } finally {_commandGate.Release();}
    }
    private async Task<JsonElement> SignedPost(string vin,string path,object body) {
        try { return await signer.Post(path,body); }
        catch(ServiceError error) when(error.Status==400) {
            tesla.ReportBadRequest(path.EndsWith("/fleet_telemetry_config",StringComparison.Ordinal)
                ? "Fleet Telemetry" : "Command Proxy",vin);
            throw;
        }
    }

    public object Capabilities() => new {
        commands=Commands.OrderBy(x=>x), reads=Reads.Keys,
        telemetryFields=VehicleFields.DefaultTelemetry(options.LocationEnabled),
        telemetryProfiles=new {
            baseClimate=TelemetryCatalog.BaseClimate(options.LocationEnabled),
            everyday=TelemetryCatalog.Everyday(options.LocationEnabled),
            extended=TelemetryCatalog.Extended(options.LocationEnabled,false),
            all=TelemetryCatalog.Extended(options.LocationEnabled,true)
        },
        fieldCatalogCount=TelemetryCatalog.Fields.Count,
        confirmActions=options.ConfirmActions, confirmSensitiveActions=options.ConfirmSensitiveActions,
        virtualKeyUrl= options.Configured ? "https://tesla.com/_ak/"+options.AppDomain : "",
        signerReady=signer.Ready, telemetryConfigured=!string.IsNullOrWhiteSpace(options.TelemetryHost),
        mqttEnabled=options.MqttEnabled
    };
    /// <summary>
    /// The official proxy signs the target configuration. A successful response
    /// does not guarantee that the car has synced it; inspect config and errors.
    /// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints#fleet_telemetry_config-create">Configure telemetry</see>.
    /// </summary>
    public async Task<JsonElement> ConfigureTelemetry(string vin,TelemetryRequest request) {
        TeslaClient.CheckVin(vin);
        if (!request.Confirmed) throw new ServiceError(L10n.Get("telemetry_confirmation_required"));
        if (Uri.CheckHostName(options.TelemetryHost)!=UriHostNameType.Dns || options.TelemetryPort is <1 or >65535)
            throw new ServiceError(L10n.Get("telemetry_host_required"));
        var file=options.TelemetryCaFile;
        if (string.IsNullOrWhiteSpace(file)||Path.GetFileName(file)!=file) throw new ServiceError(L10n.Get("telemetry_ca_filename"));
        var caPath=Path.Combine("/ssl",file);
        if (!File.Exists(caPath) || new FileInfo(caPath).Length>65536) throw new ServiceError(L10n.Get("telemetry_ca_missing"));
        var ca=await File.ReadAllTextAsync(caPath);
        if (!ca.Contains("-----BEGIN CERTIFICATE-----",StringComparison.Ordinal) || ca.Contains("PRIVATE KEY",StringComparison.Ordinal))
            throw new ServiceError(L10n.Get("telemetry_ca_invalid"));
        var selected=request.Fields ?? VehicleFields.DefaultTelemetry(options.LocationEnabled);
        TelemetryCatalog.Validate(selected,options.LocationEnabled);
        var fields=TelemetryCatalog.WireFields(selected);
        var config=new {hostname=options.TelemetryHost,port=options.TelemetryPort,ca,fields};
        return await SignedPost(vin,TeslaApi.Vehicles+"/fleet_telemetry_config",new{vins=new[]{vin},config});
    }
    public Task<JsonElement> DeleteTelemetry(string vin,bool confirmed) {
        TeslaClient.CheckVin(vin);
        if (!confirmed) throw new ServiceError(L10n.Get("telemetry_remove_confirmation"));
        return tesla.Fleet(TeslaApi.ForVehicle(Reads["fleet_telemetry_config"],vin),HttpMethod.Delete);
    }
}
