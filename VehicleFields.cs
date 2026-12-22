using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

public sealed record VehicleField(string Block,string Key,string Suffix,string Name,string? Unit=null,string? DeviceClass=null,
    string? Telemetry=null,double ApiScale=1,double TelemetryScale=1,bool Binary=false,string? LegacyId=null,int Interval=60);
public sealed record VehicleReading(string Suffix,string Name,string Value,string? Unit,string? DeviceClass,
    bool Binary,string? LegacyId,DateTimeOffset ObservedAt,string Source,JsonElement? Details=null);

public static class VehicleFields {
    public static readonly VehicleField[] Catalog = [
        new("charge_state","battery_level",LegacyIds.Suffix("battery_level"),L10n.GetEnglish("field_battery_level"),"%","battery","BatteryLevel"),
        new("charge_state","usable_battery_level","usable_battery_level",L10n.GetEnglish("field_usable_battery_level"),"%","battery","Soc",LegacyId:LegacyIds.EntityId("usable_battery_level")),
        new("charge_state","battery_range",LegacyIds.Suffix("battery_range"),L10n.GetEnglish("field_battery_range"),"km","distance","RatedRange",1.609344,1.609344),
        new("charge_state","est_battery_range","estimated_range",L10n.GetEnglish("field_est_battery_range"),"km","distance","EstBatteryRange",1.609344,1.609344),
        new("charge_state","ideal_battery_range","ideal_range",L10n.GetEnglish("field_ideal_battery_range"),"km","distance","IdealBatteryRange",1.609344,1.609344),
        new("charge_state","charging_state",LegacyIds.Suffix("charging_status"),L10n.GetEnglish("field_charging_state"),Telemetry:"DetailedChargeState",Interval:10),
        new("charge_state","charger_power",LegacyIds.Suffix("charger_power"),L10n.GetEnglish("field_charger_power"),"kW","power","ACChargingPower",Interval:30),
        new("charge_state","charger_voltage",LegacyIds.Suffix("charger_voltage"),L10n.GetEnglish("field_charger_voltage"),"V","voltage","ChargerVoltage",Interval:30),
        new("charge_state","charger_actual_current",LegacyIds.Suffix("charger_current"),L10n.GetEnglish("field_charger_actual_current"),"A","current","ChargeAmps",Interval:30),
        new("charge_state","charge_limit_soc",LegacyIds.Suffix("charge_limit"),L10n.GetEnglish("field_charge_limit_soc"),"%","battery","ChargeLimitSoc"),
        new("charge_state","charge_current_request",LegacyIds.Suffix("charge_current"),L10n.GetEnglish("field_charge_current_request"),"A","current","ChargeCurrentRequest"),
        new("charge_state","charge_current_request_max","charge_current_max",L10n.GetEnglish("field_charge_current_request_max"),"A","current","ChargeCurrentRequestMax"),
        new("charge_state","charge_energy_added",LegacyIds.Suffix("charge_energy"),L10n.GetEnglish("field_charge_energy_added"),"kWh","energy","DCChargingEnergyIn"),
        new("charge_state","charge_miles_added_rated","charge_distance_added",L10n.GetEnglish("field_charge_miles_added_rated"),"km","distance",ApiScale:1.609344),
        new("charge_state","charge_rate",LegacyIds.Suffix("charge_rate"),L10n.GetEnglish("field_charge_rate"),"km/h","speed","ChargeRateMilePerHour",1.609344,1.609344),
        new("charge_state","time_to_full_charge","time_to_full",L10n.GetEnglish("field_time_to_full_charge"),"h","duration","TimeToFullCharge"),
        new("charge_state","charger_phases","charger_phases",L10n.GetEnglish("field_charger_phases"),Telemetry:"ChargerPhases"),
        new("charge_state","charge_port_door_open","charge_port_open",L10n.GetEnglish("field_charge_port_door_open"),Telemetry:"ChargePortDoorOpen",Binary:true,Interval:10),
        new("charge_state","fast_charger_present","fast_charger_present",L10n.GetEnglish("field_fast_charger_present"),Telemetry:"FastChargerPresent",Binary:true),
        new("charge_state","fast_charger_type","fast_charger_type",L10n.GetEnglish("field_fast_charger_type"),Telemetry:"FastChargerType"),
        new("charge_state","conn_charge_cable","charge_cable",L10n.GetEnglish("field_conn_charge_cable"),Telemetry:"ChargingCableType"),
        new("charge_state","charge_enable_request","charge_enabled",L10n.GetEnglish("field_charge_enable_request"),Telemetry:"ChargeEnableRequest",Binary:true),
        new("charge_state","scheduled_charging_pending","scheduled_charging_pending",L10n.GetEnglish("field_scheduled_charging_pending"),Telemetry:"ScheduledChargingPending",Binary:true),
        new("climate_state","inside_temp",LegacyIds.Suffix("inside_temperature"),L10n.GetEnglish("field_inside_temp"),"°C","temperature","InsideTemp"),
        new("climate_state","outside_temp",LegacyIds.Suffix("outside_temperature"),L10n.GetEnglish("field_outside_temp"),"°C","temperature","OutsideTemp"),
        new("climate_state","driver_temp_setting","driver_temperature",L10n.GetEnglish("field_driver_temp_setting"),"°C","temperature","HvacLeftTemperatureRequest"),
        new("climate_state","passenger_temp_setting","passenger_temperature",L10n.GetEnglish("field_passenger_temp_setting"),"°C","temperature","HvacRightTemperatureRequest"),
        new("climate_state","is_climate_on","climate_running",L10n.GetEnglish("field_is_climate_on"),Telemetry:"HvacPower",Binary:true),
        new("climate_state","battery_heater_on","battery_heater",L10n.GetEnglish("field_battery_heater_on"),Telemetry:"BatteryHeaterOn",Binary:true),
        new("climate_state","is_preconditioning","preconditioning",L10n.GetEnglish("field_is_preconditioning"),Binary:true),
        new("climate_state","seat_heater_left","seat_heater_left",L10n.GetEnglish("field_seat_heater_left"),Telemetry:"SeatHeaterLeft"),
        new("climate_state","seat_heater_right","seat_heater_right",L10n.GetEnglish("field_seat_heater_right"),Telemetry:"SeatHeaterRight"),
        new("climate_state","seat_heater_rear_left","seat_heater_rear_left",L10n.GetEnglish("field_seat_heater_rear_left"),Telemetry:"SeatHeaterRearLeft"),
        new("climate_state","seat_heater_rear_center","seat_heater_rear_center",L10n.GetEnglish("field_seat_heater_rear_center"),Telemetry:"SeatHeaterRearCenter"),
        new("climate_state","seat_heater_rear_right","seat_heater_rear_right",L10n.GetEnglish("field_seat_heater_rear_right"),Telemetry:"SeatHeaterRearRight"),
        new("climate_state","steering_wheel_heater","steering_wheel_heater",L10n.GetEnglish("field_steering_wheel_heater"),Binary:true),
        new("climate_state","steering_wheel_heat_level","steering_wheel_heat_level",L10n.GetEnglish("field_steering_wheel_heat_level"),Telemetry:"HvacSteeringWheelHeatLevel"),
        new("climate_state","auto_seat_climate_left","auto_seat_left",L10n.GetEnglish("field_auto_seat_climate_left"),Telemetry:"AutoSeatClimateLeft",Binary:true),
        new("climate_state","auto_seat_climate_right","auto_seat_right",L10n.GetEnglish("field_auto_seat_climate_right"),Telemetry:"AutoSeatClimateRight",Binary:true),
        new("vehicle_state","odometer","odometer",L10n.GetEnglish("field_odometer"),"km","distance","Odometer",1.609344,1.609344,LegacyId:LegacyIds.EntityId("odometer")),
        // Tesla returns bar; legacy panel entity values expect psi.
        new("vehicle_state","tpms_pressure_fl","tpms_fl",L10n.GetEnglish("field_tpms_pressure_fl"),"psi","pressure","TpmsPressureFl",14.5037738,14.5037738,LegacyId:LegacyIds.EntityId("front_left_tire_pressure")),
        new("vehicle_state","tpms_pressure_fr","tpms_fr",L10n.GetEnglish("field_tpms_pressure_fr"),"psi","pressure","TpmsPressureFr",14.5037738,14.5037738,LegacyId:LegacyIds.EntityId("front_right_tire_pressure")),
        new("vehicle_state","tpms_pressure_rl","tpms_rl",L10n.GetEnglish("field_tpms_pressure_rl"),"psi","pressure","TpmsPressureRl",14.5037738,14.5037738,LegacyId:LegacyIds.EntityId("rear_left_tire_pressure")),
        new("vehicle_state","tpms_pressure_rr","tpms_rr",L10n.GetEnglish("field_tpms_pressure_rr"),"psi","pressure","TpmsPressureRr",14.5037738,14.5037738,LegacyId:LegacyIds.EntityId("rear_right_tire_pressure")),
        new("vehicle_state","locked","locked",L10n.GetEnglish("field_locked"),Telemetry:"Locked",Binary:true,Interval:10),
        new("vehicle_state","sentry_mode","sentry_mode",L10n.GetEnglish("field_sentry_mode"),Telemetry:"SentryMode",Binary:true),
        new("vehicle_state","is_user_present","user_present",L10n.GetEnglish("field_is_user_present"),Binary:true),
        new("vehicle_state","car_version","firmware",L10n.GetEnglish("field_car_version"),Telemetry:"Version"),
        new("vehicle_state","vehicle_name","vehicle_name",L10n.GetEnglish("field_vehicle_name"),Telemetry:"VehicleName"),
        new("vehicle_state","df","door_front_left",L10n.GetEnglish("field_df"),Binary:true),
        new("vehicle_state","dr","door_rear_left",L10n.GetEnglish("field_dr"),Binary:true),
        new("vehicle_state","pf","door_front_right",L10n.GetEnglish("field_pf"),Binary:true),
        new("vehicle_state","pr","door_rear_right",L10n.GetEnglish("field_pr"),Binary:true),
        new("vehicle_state","ft","front_trunk",L10n.GetEnglish("field_ft"),Binary:true),
        new("vehicle_state","rt","rear_trunk",L10n.GetEnglish("field_rt"),Binary:true),
        new("vehicle_state","fd_window","window_front_left",L10n.GetEnglish("field_fd_window"),Telemetry:"FdWindow",Binary:true),
        new("vehicle_state","fp_window","window_front_right",L10n.GetEnglish("field_fp_window"),Telemetry:"FpWindow",Binary:true),
        new("vehicle_state","rd_window","window_rear_left",L10n.GetEnglish("field_rd_window"),Telemetry:"RdWindow",Binary:true),
        new("vehicle_state","rp_window","window_rear_right",L10n.GetEnglish("field_rp_window"),Telemetry:"RpWindow",Binary:true),
        new("drive_state","speed","speed",L10n.GetEnglish("field_speed"),"km/h","speed","VehicleSpeed",1.609344,1.609344,LegacyId:LegacyIds.EntityId("speed"),Interval:15),
        new("drive_state","power","power",L10n.GetEnglish("field_power"),"kW","power",LegacyId:LegacyIds.EntityId("power")),
        new("drive_state","shift_state","gear",L10n.GetEnglish("field_shift_state"),Telemetry:"Gear"),
        new("drive_state","active_route_energy_at_arrival","arrival_soc",L10n.GetEnglish("field_active_route_energy_at_arrival"),"%","battery","ExpectedEnergyPercentAtTripArrival",LegacyId:LegacyIds.EntityId("arrival_soc")),
        new("drive_state","active_route_destination","destination",L10n.GetEnglish("field_active_route_destination"),Telemetry:"DestinationName"),
        new("drive_state","active_route_miles_to_arrival","distance_to_arrival",L10n.GetEnglish("field_active_route_miles_to_arrival"),"km","distance","MilesToArrival",ApiScale:1.609344,TelemetryScale:1.609344),
        new("drive_state","active_route_minutes_to_arrival","minutes_to_arrival",L10n.GetEnglish("field_active_route_minutes_to_arrival"),"min","duration","MinutesToArrival")
    ];
    // Additional REST fields preserve the previous automatically discovered suffixes.
    // They are published only when Tesla returns a valid value. Known nested objects
    // are expanded explicitly; arbitrary objects and private metadata are not exposed.
    /// <summary>
    /// Semantics and units for fields observed in Fleet API vehicle_data.
    /// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints#vehicle-data">Vehicle data</see>.
    /// <see href="https://www.home-assistant.io/integrations/sensor.mqtt/">MQTT sensor discovery</see>.
    /// </summary>
    private static VehicleField Rest(string block,string key,string name,string? unit=null,string? deviceClass=null,bool binary=false)
        => new(block,key,Slug(block+"_"+key.Replace('.','_')),name,unit,deviceClass,Binary:binary);
    private static readonly VehicleField[] AdditionalRestFields = [
        Rest("charge_state","charge_amps","Charging current setting","A","current"),
        Rest("charge_state","charger_pilot_current","Charger pilot current","A","current"),
        Rest("charge_state","charge_limit_soc_min","Minimum charge limit","%"),
        Rest("charge_state","charge_limit_soc_max","Maximum charge limit","%"),
        Rest("charge_state","charge_limit_soc_std","Standard charge limit","%"),
        Rest("charge_state","minutes_to_full_charge","Minutes until charged","min","duration"),
        Rest("charge_state","charge_miles_added_ideal","Ideal distance added","mi","distance"),
        Rest("charge_state","fast_charger_brand","Fast charger brand"),
        Rest("charge_state","battery_heater_on","Charging battery heater",binary:true),
        Rest("charge_state","charge_port_cold_weather_mode","Charge port cold weather mode",binary:true),
        Rest("climate_state","min_avail_temp","Minimum climate temperature","°C","temperature"),
        Rest("climate_state","max_avail_temp","Maximum climate temperature","°C","temperature"),
        Rest("climate_state","fan_status","Cabin fan level"),
        Rest("climate_state","seat_fan_front_left","Front left seat ventilation level"),
        Rest("climate_state","seat_fan_front_right","Front right seat ventilation level"),
        Rest("climate_state","defrost_mode","Defrost mode"),
        Rest("climate_state","is_front_defroster_on","Front defroster",binary:true),
        Rest("climate_state","is_rear_defroster_on","Rear defroster",binary:true),
        Rest("climate_state","battery_heater","Climate battery heater",binary:true),
        Rest("climate_state","wiper_blade_heater","Wiper blade heater",binary:true),
        Rest("climate_state","side_mirror_heaters","Side mirror heaters",binary:true),
        Rest("climate_state","auto_steering_wheel_heat","Automatic steering wheel heating",binary:true),
        Rest("climate_state","cabin_overheat_protection","Cabin overheat protection mode"),
        Rest("climate_state","cabin_overheat_protection_actively_cooling","Cabin overheat protection cooling",binary:true),
        Rest("vehicle_state","tpms_rcp_front_value","Recommended front tire pressure","bar","pressure"),
        Rest("vehicle_state","tpms_rcp_rear_value","Recommended rear tire pressure","bar","pressure"),
        Rest("vehicle_state","tpms_hard_warning_fl","Front left tire severe pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_hard_warning_fr","Front right tire severe pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_hard_warning_rl","Rear left tire severe pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_hard_warning_rr","Rear right tire severe pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_soft_warning_fl","Front left tire pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_soft_warning_fr","Front right tire pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_soft_warning_rl","Rear left tire pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_soft_warning_rr","Rear right tire pressure warning",deviceClass:"problem",binary:true),
        Rest("vehicle_state","tpms_last_seen_pressure_time_fl","Front left tire pressure last measured",deviceClass:"timestamp"),
        Rest("vehicle_state","tpms_last_seen_pressure_time_fr","Front right tire pressure last measured",deviceClass:"timestamp"),
        Rest("vehicle_state","tpms_last_seen_pressure_time_rl","Rear left tire pressure last measured",deviceClass:"timestamp"),
        Rest("vehicle_state","tpms_last_seen_pressure_time_rr","Rear right tire pressure last measured",deviceClass:"timestamp"),
        Rest("vehicle_state","media_info.audio_volume","Media volume"),
        Rest("vehicle_state","media_info.audio_volume_increment","Media volume step"),
        Rest("vehicle_state","media_info.audio_volume_max","Media maximum volume"),
        Rest("vehicle_state","media_info.media_playback_status","Media playback status"),
        Rest("vehicle_state","media_info.now_playing_album","Media album"),
        Rest("vehicle_state","media_info.now_playing_artist","Media artist"),
        Rest("vehicle_state","media_info.now_playing_title","Media title"),
        Rest("vehicle_state","media_info.now_playing_source","Media source"),
        Rest("vehicle_state","media_info.now_playing_station","Radio station"),
        Rest("vehicle_state","media_info.now_playing_duration","Media duration"),
        Rest("vehicle_state","media_info.now_playing_elapsed","Media elapsed time"),
        Rest("vehicle_state","media_state.remote_control_enabled","Media remote control enabled",binary:true),
        Rest("vehicle_state","software_update.download_perc","Software download progress","%"),
        Rest("vehicle_state","software_update.install_perc","Software installation progress","%"),
        Rest("vehicle_state","software_update.expected_duration_sec","Expected installation duration","s","duration"),
        Rest("vehicle_state","software_update.status","Software update status"),
        Rest("vehicle_state","software_update.version","Software update version"),
        Rest("vehicle_state","speed_limit_mode.active","Speed limit mode",binary:true),
        Rest("vehicle_state","speed_limit_mode.current_limit_mph","Current speed limit","mph","speed"),
        Rest("vehicle_state","speed_limit_mode.min_limit_mph","Minimum configurable speed limit","mph","speed"),
        Rest("vehicle_state","speed_limit_mode.max_limit_mph","Maximum configurable speed limit","mph","speed"),
        Rest("vehicle_state","speed_limit_mode.pin_code_set","Speed limit PIN configured",binary:true),
        Rest("vehicle_metadata","api_version","Vehicle API version"),
        Rest("vehicle_metadata","access_type","Vehicle access type"),
        Rest("vehicle_metadata","calendar_enabled","Vehicle calendar enabled",binary:true),
        Rest("vehicle_metadata","in_service","Vehicle in service",binary:true),
        Rest("vehicle_metadata","ble_autopair_enrolled","Bluetooth automatic pairing enrolled",binary:true),
        Rest("vehicle_metadata","supercharging_enabled","Supercharging enabled",binary:true),
        Rest("vehicle_metadata","supercharger_payment_needed","Supercharger payment needed",deviceClass:"problem",binary:true)
    ];
    private static readonly Dictionary<string,VehicleField> BySuffix=Catalog.Concat(AdditionalRestFields).ToDictionary(x=>x.Suffix,StringComparer.Ordinal);
    public static string DisplayName(string suffix,string fallback) => suffix=="status" ? L10n.GetEnglish("online_status") : BySuffix.GetValueOrDefault(suffix)?.Name ?? fallback;
    private static readonly Dictionary<string,VehicleField> ByRest=Catalog.Concat(AdditionalRestFields).ToDictionary(x=>x.Block+"."+x.Key);
    private static readonly Dictionary<string,VehicleField> MetadataFields=AdditionalRestFields
        .Where(x=>x.Block=="vehicle_metadata").ToDictionary(x=>x.Key,StringComparer.Ordinal);
    public static bool IsMetadataField(string name) => MetadataFields.ContainsKey(name);
    private static readonly Dictionary<string,VehicleField> ByTelemetry=Catalog.Where(x=>x.Telemetry!=null).ToDictionary(x=>x.Telemetry!,StringComparer.Ordinal);
    private static readonly HashSet<string> Blocks=new(["charge_state","climate_state","drive_state","vehicle_state","vehicle_config","gui_settings","closures_state","charge_schedule_data","preconditioning_schedule_data"],StringComparer.Ordinal);
    /// <summary>
    /// Location scopes and privacy exclusions must be updated if Tesla changes its field list.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry#configuring-a-vehicle">Location scope</see>.
    /// </summary>
    public static bool IsLocationField(string name) =>
        Regex.IsMatch(name,"location|latitude|longitude|gps|destination|route|heading|locatedat|arrival|triparrival",RegexOptions.IgnoreCase);
    public static bool IsPrivateField(string name) =>
        Regex.IsMatch(name,"token|password|secret|email|user_id|phone|access_token|refresh_token|(?:^|_)vin(?:$|_)",RegexOptions.IgnoreCase);
    public static Dictionary<string,int> DefaultTelemetry(bool location) => TelemetryCatalog.Everyday(location);
    /// <summary>
    /// Protocol enum values are not booleans. Unknown/invalid values must never
    /// be converted into a fabricated open/closed or on/off state.
    /// <see href="https://github.com/teslamotors/fleet-telemetry/blob/main/protos/vehicle_data.proto">Protocol definitions</see>.
    /// </summary>
    private static string? DecodeEnum(JsonElement value,string prefix,string[] labels) {
        string? text= value.ValueKind switch {
            JsonValueKind.String=>value.GetString(),
            JsonValueKind.Number when value.TryGetInt32(out int n) && n>=0 && n<labels.Length=>labels[n],
            _=>null
        };
        if(text==null)return null;
        if(int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var number))
            text=number>=0&&number<labels.Length?labels[number]:null;
        if(text==null)return null;
        if(text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))text=text[prefix.Length..];
        return labels.Skip(1).FirstOrDefault(label=>label.Equals(text,StringComparison.OrdinalIgnoreCase));
    }
    private static string? DecodeBinaryEnum(JsonElement value,string prefix,string[] labels,string[] active) {
        var label=DecodeEnum(value,prefix,labels);
        return label==null?null:active.Contains(label,StringComparer.OrdinalIgnoreCase)?"ON":"OFF";
    }
    private static string? TelemetryBinary(VehicleField field,JsonElement value) => field.Telemetry switch {
        "FdWindow" or "FpWindow" or "RdWindow" or "RpWindow" =>
            DecodeBinaryEnum(value,"WindowState",["Unknown","Closed","PartiallyOpen","Opened"],["PartiallyOpen","Opened"]),
        "HvacPower" => DecodeBinaryEnum(value,"HvacPowerState",["Unknown","Off","On","Precondition","OverheatProtect"],["On","Precondition","OverheatProtect"]),
        "SentryMode" => DecodeBinaryEnum(value,"SentryModeState",["Unknown","Off","Idle","Armed","Aware","Panic","Quiet"],["Idle","Armed","Aware","Panic","Quiet"]),
        _=>ToValue(value,true,field.TelemetryScale)
    };
    private static string? ToValue(JsonElement value,bool binary,double scale) {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array) return null;
        if(binary) {
            if(value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean()?"ON":"OFF";
            if(value.ValueKind==JsonValueKind.Number && value.TryGetInt32(out int n) && n>=0) return n>0?"ON":"OFF";
            if(value.ValueKind==JsonValueKind.String) {
                var state=value.GetString()?.ToLowerInvariant();
                if(state is "true" or "on" or "1")return "ON";
                if(state is "false" or "off" or "0")return "OFF";
            }
            return null;
        }
        if(value.ValueKind==JsonValueKind.Number && value.TryGetDouble(out double d))
            return double.IsFinite(d*scale)?(d*scale).ToString("0.####",CultureInfo.InvariantCulture):null;
        if(value.ValueKind==JsonValueKind.String) {
            var text=value.GetString()??"";
            if(string.IsNullOrWhiteSpace(text)||text.Length>255||
                text.Trim().ToLowerInvariant() is "invalid" or "<invalid>" or "unknown" or "<unknown>" or "unavailable") return null;
            if(scale!=1 && double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out d))
                return (d*scale).ToString("0.####",CultureInfo.InvariantCulture);
            return text;
        }
        return value.ValueKind==JsonValueKind.True?"true":"false";
    }
    private static string Slug(string key) => Regex.Replace(key.ToLowerInvariant(),"[^a-z0-9_]","_");
    private static DateTimeOffset Observed(JsonElement block,DateTimeOffset otherwise) {
        if(block.TryGetProperty("timestamp",out var ts)&&ts.ValueKind==JsonValueKind.Number&&ts.TryGetInt64(out long ms)&&ms>0) {
            try {return DateTimeOffset.FromUnixTimeMilliseconds(ms);}catch(ArgumentOutOfRangeException){}
        }
        return otherwise;
    }
    private static VehicleReading? Read(VehicleField field,JsonElement value,DateTimeOffset at,string source,bool telemetry) {
        string? v;
        if(!telemetry && field.DeviceClass=="timestamp") {
            if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt64(out var seconds) || seconds<=0)return null;
            try {v=DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("O",CultureInfo.InvariantCulture);}
            catch(ArgumentOutOfRangeException){return null;}
        } else v=telemetry&&field.Binary?TelemetryBinary(field,value):ToValue(value,field.Binary,telemetry?field.TelemetryScale:field.ApiScale);
        if(telemetry && field.Telemetry=="DetailedChargeState") {
            v=DecodeEnum(value,"DetailedChargeState",["Unknown","Disconnected","NoPower","Starting","Charging","Complete","Stopped"])
                ?? (v?.Equals("ChargeComplete",StringComparison.OrdinalIgnoreCase)==true?"Complete":null);
        }
        if(telemetry && field.Telemetry=="Gear") {
            v=DecodeEnum(value,"ShiftState",["Unknown","Invalid","P","R","N","D","SNA"]);
            if(v is not ("P" or "R" or "N" or "D"))return null;
        }
        if(v==null)return null;
        if(field.Unit!=null && (!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var numeric) || !double.IsFinite(numeric)))return null;
        if(field.Suffix==LegacyIds.Suffix("charging_status")) {
            v=v.Replace("DetailedChargeState","",StringComparison.OrdinalIgnoreCase).ToLowerInvariant();
            if(v=="chargecomplete")v="complete";
            if(v=="unknown")return null;
        }
        return new(field.Suffix,field.Name,v,field.Unit,field.DeviceClass,field.Binary,field.LegacyId,at,source);
    }
    public static IEnumerable<VehicleReading> FromSnapshot(VehicleSnapshot snapshot,bool location) {
        if(snapshot.Data.ValueKind!=JsonValueKind.Object)yield break;
        foreach(var block in snapshot.Data.EnumerateObject()) {
            if(MetadataFields.TryGetValue(block.Name,out var metadataField)) {
                var metadataReading=Read(metadataField,block.Value,snapshot.FetchedAt,snapshot.Source,false);
                if(metadataReading!=null)yield return metadataReading;
                continue;
            }
            if(!Blocks.Contains(block.Name)||block.Value.ValueKind!=JsonValueKind.Object)continue;
            var at=Observed(block.Value,snapshot.FetchedAt);
            foreach(var value in block.Value.EnumerateObject()) {
                if(value.Name is "timestamp" or "vin" or "id" or "vehicle_id" || IsPrivateField(value.Name) || (!location&&IsLocationField(value.Name)))continue;
                // Location is published through a GPS tracker, not duplicate scalar coordinates.
                if(value.Name is "latitude" or "longitude" or "native_latitude" or "native_longitude")continue;
                if(block.Name=="vehicle_state" && value.Value.ValueKind==JsonValueKind.Object &&
                    value.Name is ("media_info" or "media_state" or "software_update" or "speed_limit_mode")) {
                    foreach(var nested in value.Value.EnumerateObject()) {
                        if(!ByRest.TryGetValue(block.Name+"."+value.Name+"."+nested.Name,out var nestedField))continue;
                        var nestedReading=Read(nestedField,nested.Value,at,snapshot.Source,false);
                        if(nestedReading!=null)yield return nestedReading;
                    }
                    continue;
                }
                // Tesla returns battery_heater in climate_state on newer vehicles.
                // Keep the dynamic reading as well for existing automations.
                if(block.Name=="climate_state" && value.Name=="battery_heater") {
                    var alias=Read(ByRest["climate_state.battery_heater_on"],value.Value,at,snapshot.Source,false);
                    if(alias!=null)yield return alias;
                }
                var field=ByRest.GetValueOrDefault(block.Name+"."+value.Name) ??
                    new VehicleField(block.Name,value.Name,Slug(block.Name+"_"+value.Name),value.Name.Replace('_',' '),
                        Binary:value.Value.ValueKind is JsonValueKind.True or JsonValueKind.False);
                var reading=Read(field,value.Value,at,snapshot.Source,false);
                if(reading!=null)yield return reading;
            }
        }
    }
    /// <summary>
    /// Decode scalar signals using documented types rather than guessing from the
    /// first payload. Expand door objects into the six existing binary sensors.
    /// Unknown and malformed fields are not interpreted as valid vehicle states.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Telemetry signals</see>.
    /// </summary>
    public static IEnumerable<VehicleReading> FromTelemetry(string name,JsonElement value,DateTimeOffset time,bool location) {
        if((!location&&IsLocationField(name))||name=="Location"||IsPrivateField(name)||!Regex.IsMatch(name,"^[A-Za-z][A-Za-z0-9_]{0,80}$"))yield break;
        if(name=="DoorState" && value.ValueKind==JsonValueKind.Object) {
            var doors=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                ["DriverFront"]="df",["DriverRear"]="dr",["PassengerFront"]="pf",["PassengerRear"]="pr",
                ["TrunkFront"]="ft",["TrunkRear"]="rt"
            };
            foreach(var property in value.EnumerateObject()) {
                if(!doors.TryGetValue(property.Name.Replace("_",""),out var key))continue;
                // Require an explicit boolean field. A missing key is not proof of a closed door.
                if(property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))continue;
                var field=ByRest["vehicle_state."+key];
                var reading=Read(field,property.Value,time,"telemetry",true);
                if(reading!=null)yield return reading;
            }
            yield break;
        }
        var documented=TelemetryCatalog.Find(name);
        var units=SignalUnits(name);
        var fieldValue=ByTelemetry.GetValueOrDefault(name) ??
            new VehicleField("telemetry",name,"telemetry_"+Slug(name),SplitName(name),units.Unit,units.Class,TelemetryScale:units.Scale,
                Binary:documented?.Type=="boolean" || (documented==null && value.ValueKind is (JsonValueKind.True or JsonValueKind.False)));
        // Future structured signals are retained as attributes, not flattened into
        // invalid >255-character HA sensor states. Location remains opt-in.
        if(value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) {
            if(value.ValueKind==JsonValueKind.Object && value.EnumerateObject().Any(x=>x.Name.Equals("invalid",StringComparison.OrdinalIgnoreCase) && x.Value.ValueKind==JsonValueKind.True))yield break;
            if(documented==null || fieldValue.Binary || value.GetRawText().Length>12000)yield break;
            yield return new VehicleReading(fieldValue.Suffix,fieldValue.Name,"received",null,null,false,null,time,"telemetry",value.Clone());
            yield break;
        }
        var scalar=Read(fieldValue,value,time,"telemetry",true);
        if(scalar!=null)yield return scalar;
    }
    /// <summary>
    /// Long-term statistics are enabled only for documented cumulative energy
    /// meters. Energy remaining and session counters are separate measurements.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Energy signals and units</see>
    /// <see href="https://www.home-assistant.io/integrations/mqtt/#mqtt-sensor">MQTT discovery</see>.
    /// </summary>
    public static string? StateClass(string suffix,string? unit) => suffix switch {
        "telemetry_lifetimeenergyused" or "telemetry_lifetimeenergygainedregen" or
        "telemetry_lifetimeenergychargedkwh" or "telemetry_lifetimedcchargeenergykwh" or
        "telemetry_lifetimeenergyuseddrive" => "total_increasing",
        _ when unit is "W" or "kW" or "V" or "A" or "°C" or "%" or "psi" or "bar" or "km/h" => "measurement",
        _=>null
    };
    private static (string? Unit,string? Class,double Scale) SignalUnits(string name) => name switch {
        "LifetimeEnergyUsed" or "LifetimeEnergyGainedRegen" or "LifetimeEnergyChargedKwh" or
        "LifetimeDcChargeEnergyKwh" or "LifetimeEnergyUsedDrive" or "ACChargingEnergyIn" or
        "EnergyRemaining" or "NominalFullPackEnergyKwh" => ("kWh","energy",1),
        "DCChargingPower" or "PowershareInstantaneousPowerKW" => ("kW","power",1),
        "PackVoltage" or "BrickVoltageMax" or "BrickVoltageMin" => ("V","voltage",1),
        "PackCurrent" => ("A","current",1),
        "ModuleTempMax" or "ModuleTempMin" => ("°C","temperature",1),
        "MilesSinceReset" or "SelfDrivingMilesSinceReset" => ("km","distance",1.609344),
        _=>(null,null,1)
    };
    private static string SplitName(string name) =>
        Regex.Replace(Regex.Replace(name,"([A-Z]+)([A-Z][a-z])","$1 $2"),"([a-z0-9])([A-Z])","$1 $2");
}
