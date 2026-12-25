using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MQTTnet;
using MQTTnet.Protocol;

public sealed class MqttBridge(TeslaOptions options,TeslaClient tesla,VehicleOperations operations,
    SecureStore store,ILogger<MqttBridge> logger) : BackgroundService {
    private const string Base="tesla_service";
    private const string RawBase="tesla/telemetry";
    private readonly MqttClientFactory _factory=new();
    private readonly ConcurrentDictionary<string,VehicleReading> _incoming=new();
    private readonly ConcurrentQueue<(string Vin,string Key,string Payload,DateTimeOffset At)> _commands=new();
    private readonly Dictionary<string,string> _sent=new();
    private readonly Dictionary<string,VehicleReading> _last=new();
    private volatile string? _vin;
    private FirmwareHistory? _firmware;
    private GpsReading? _gps;
    private VehicleConnectivity? _telemetryConnection;
    private readonly SemaphoreSlim _refreshSignal=new(0);
    private DateTimeOffset _fastUntil;
    private DateTimeOffset _lastSnapshot=DateTimeOffset.MinValue;
    private bool _restored;
    private volatile bool _connected,_remoteConnected;
    private int _entityCount;
    private long _telemetryCount;
    private volatile bool _telemetrySubscribed;
    private long _telemetryPackets;
    private bool CheckSubscription(MqttClientSubscribeResult result) {
        var topics=result.Items.Where(item=>item.TopicFilter.Topic.StartsWith(RawBase+"/",StringComparison.Ordinal)).ToArray();
        bool ok=topics.Length==2 && topics.All(item=>(int)item.ResultCode<128);
        if(!ok) logger.LogWarning("Telemetry MQTT subscription rejected or incomplete. Check broker read permissions.");
        return ok;
    }
    private long _lastTelemetryUnixMs;
    private string _message=L10n.Get("mqtt_disabled");
    private IMqttClient? _local;
    private Task? _climateVerificationTask;

    public object Status() {
        var lastSignal=Interlocked.Read(ref _lastTelemetryUnixMs);
        var telemetrySource=options.UseLocalTelemetryMqtt?"local":
            options.UseRemoteTelemetryMqtt?"remote":"disabled";
        return new {enabled=options.MqttEnabled,connected=_connected,
            telemetryConnected=_telemetrySubscribed && (options.UseLocalTelemetryMqtt?_connected:_remoteConnected),
            telemetryPackets=Interlocked.Read(ref _telemetryPackets),telemetryVehicleSelected=_vin!=null,
            telemetrySource,telemetryVehicleState=_telemetryConnection?.State??"unknown",
            telemetryLastSignalAt=lastSignal>0?(DateTimeOffset?)DateTimeOffset.FromUnixTimeMilliseconds(lastSignal):null,
            entities=Volatile.Read(ref _entityCount),telemetrySignals=Interlocked.Read(ref _telemetryCount),message=_message};
    }

    private string? ChooseVin() {
        var known=tesla.KnownVehicles();
        if(TeslaClient.ValidVin(options.MqttVin))
            return known.Any(v=>v.Vin==options.MqttVin)?options.MqttVin:null;
        return known.Count==1?known[0].Vin:null;
    }
    private string Prefix=>Regex.IsMatch(options.EntityPrefix,"^[a-z][a-z0-9_]{0,60}$")?options.EntityPrefix:"carport_tesla_my2026";
    private string Topic(string suffix)=>Base+"/"+_vin+"/"+suffix;
    private string Discovery(string component,string key)=>"homeassistant/"+component+"/tesla_service_"+_vin+"/"+key+"/config";
    private Dictionary<string,object> Config(string component,string suffix,string name) => new(){
        ["name"]=name,["unique_id"]="tesla_service_"+_vin+"_"+suffix,
        ["default_entity_id"]=LegacyIds.DefaultEntityId(component,Prefix,suffix),
        ["device"]=new {identifiers=new[]{"tesla_service_"+_vin},name="Tesla Model Y",manufacturer="Tesla",model="Model Y",sw_version=ServiceStatusPage.Version},
        ["availability_topic"]=Base+"/availability",
        ["payload_available"]="online",["payload_not_available"]="offline"
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        if(!options.MqttEnabled)return;
        using var local=_factory.CreateMqttClient();
        using var remote=_factory.CreateMqttClient();
        local.ApplicationMessageReceivedAsync+=args=>{
            var msg=args.ApplicationMessage;
            if(msg.Topic=="homeassistant/status") {
                if(Encoding.UTF8.GetString(msg.Payload.ToArray())=="online")_republish=true;
            } else if(options.UseLocalTelemetryMqtt && msg.Topic.StartsWith(RawBase+"/",StringComparison.Ordinal)) {
                HandleTelemetry(msg);
            } else if(options.MqttControls && !msg.Retain && !msg.Dup && _vin!=null &&
                msg.Topic.StartsWith(Topic("set/"),StringComparison.Ordinal) &&
                msg.Payload.Length<=128 && _commands.Count<16) {
                _commands.Enqueue((_vin,msg.Topic[Topic("set/").Length..],Encoding.UTF8.GetString(msg.Payload.ToArray()),DateTimeOffset.UtcNow));
                _refreshSignal.Release();
            }
            return Task.CompletedTask;
        };
        remote.ApplicationMessageReceivedAsync+=args=>{
            HandleTelemetry(args.ApplicationMessage);
            return Task.CompletedTask;
        };
        // Remote receiver management runs independently; when unavailable
        // the local MQTT/REST integration continues uninterrupted.
        var remoteTask=RemoteLoop(remote,stoppingToken);
        try {
            while(!stoppingToken.IsCancellationRequested) {
                try {
                    await RunOnceAsync(local,stoppingToken);
                } catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
                  catch(Exception) {
                    _message=L10n.Get("mqtt_failed");
                    _connected=false;
                    logger.LogWarning("MQTT bridge operation failed; retrying.");
                    if(local.IsConnected) {try{await local.DisconnectAsync();}catch{}}
                }
                await _refreshSignal.WaitAsync(TimeSpan.FromSeconds(DateTimeOffset.UtcNow<_fastUntil?1:5),stoppingToken);
            }
            await remoteTask;
        } catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
        finally {
            try {await remoteTask;} catch(OperationCanceledException){}
            if(local.IsConnected)try {
                await Publish(Base+"/availability","offline",CancellationToken.None);
                await local.DisconnectAsync();
            }catch{}
            _connected=false;_remoteConnected=false;
        }
    }
    // A single serialized pass keeps vehicle selection, restoration and publication together.
    internal async Task RunOnceAsync(IMqttClient local,CancellationToken stoppingToken) {
        _local=local;
        var vin=ChooseVin();
        if(_vin!=vin) {
            _vin=null;
            _last.Clear();_incoming.Clear();_lastSnapshot=DateTimeOffset.MinValue;
            _gps=null;_savedGps=null;_chargingGps=null;_telemetryConnection=null;_restored=false;_sent.Clear();
            Interlocked.Exchange(ref _lastTelemetryUnixMs,0);
            Interlocked.Exchange(ref _telemetryCount,0);
            _vin=vin;
        }
        if(!local.IsConnected) {
            var builder=new MqttClientOptionsBuilder().WithTcpServer(options.MqttHost,options.MqttPort)
                .WithClientId("tesla-service-ha").WithCleanSession()
                .WithWillTopic(Base+"/availability").WithWillPayload("offline").WithWillRetain(true)
                .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce);
            if(!string.IsNullOrEmpty(options.MqttUsername))builder.WithCredentials(options.MqttUsername,options.MqttPassword);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await local.ConnectAsync(builder.Build(),timeout.Token);
            if(!local.IsConnected)throw new InvalidOperationException("MQTT rejected");
            var sub=_factory.CreateSubscribeOptionsBuilder().WithTopicFilter(x=>x.WithTopic("homeassistant/status"));
            if(options.MqttControls)sub.WithTopicFilter(x=>x.WithTopic(Base+"/+/set/#").WithAtLeastOnceQoS());
            if(options.UseLocalTelemetryMqtt) {
                sub.WithTopicFilter(x=>x.WithTopic(RawBase+"/+/v/+").WithAtLeastOnceQoS());
                sub.WithTopicFilter(x=>x.WithTopic(RawBase+"/+/connectivity").WithAtLeastOnceQoS());
            }
            var result=await local.SubscribeAsync(sub.Build(),timeout.Token);
            if(options.UseLocalTelemetryMqtt)_telemetrySubscribed=CheckSubscription(result);
            _sent.Clear();_connected=true;
            await Publish(Base+"/availability","online",timeout.Token);
        }
        if(vin==null) {
            _message=L10n.Get("mqtt_vehicle_required");
        } else {
            if(!_restored) {
                var saved=store.Get<List<VehicleReading>>("mqtt-cache:"+vin);
                if(saved!=null)foreach(var r in saved)_last[r.Suffix]=r;
                _firmware=FirmwareHistory.Observe(store.Get<FirmwareHistory>("firmware:"+vin),
                    _last.GetValueOrDefault("firmware"));
                if(options.LocationEnabled) {
                    _gps=store.Get<GpsReading>("mqtt-gps:"+vin);
                    _chargingGps=store.Get<GpsReading>("mqtt-charging-gps:"+vin);
                }
                _restored=true;
            }
            if(_republish){_sent.Clear();_republish=false;}
            await Refresh(vin,stoppingToken);
            _message=L10n.Get("mqtt_active");
        }
    }

    private volatile bool _republish;
    private async Task RemoteLoop(IMqttClient remote,CancellationToken stop) {
        if(!options.UseRemoteTelemetryMqtt)return;
        while(!stop.IsCancellationRequested) {
            try {
                if(!remote.IsConnected) {
                    var opts=new MqttClientOptionsBuilder().WithTcpServer(options.TelemetryMqttHost,options.TelemetryMqttPort)
                        .WithClientId("tesla-service-telemetry").WithCleanSession()
                        .WithCredentials(options.TelemetryMqttUsername,options.TelemetryMqttPassword)
                        .WithTlsOptions(t=>t.UseTls()).Build();
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    await remote.ConnectAsync(opts,timeout.Token);
                    if(!remote.IsConnected)throw new InvalidOperationException("Telemetry MQTT rejected");
                    var result=await remote.SubscribeAsync(_factory.CreateSubscribeOptionsBuilder()
                        .WithTopicFilter(x=>x.WithTopic(RawBase+"/+/v/+").WithAtLeastOnceQoS())
                        .WithTopicFilter(x=>x.WithTopic(RawBase+"/+/connectivity").WithAtLeastOnceQoS()).Build(),timeout.Token);
                    _telemetrySubscribed=CheckSubscription(result);
                }
                _remoteConnected=remote.IsConnected;
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
             catch(Exception){
                _remoteConnected=false;
                if(remote.IsConnected)try{await remote.DisconnectAsync();}catch{}
                logger.LogWarning("Remote telemetry MQTT not available.");}
            try{await Task.Delay(TimeSpan.FromSeconds(10),stop);}catch(OperationCanceledException){break;}
        }
        if(remote.IsConnected)try{await remote.DisconnectAsync();}catch{}
    }
    internal static bool IsClimateUpdate(string suffix) =>
        suffix is "climate_running" or "driver_temperature" or "passenger_temperature"
            or "steering_wheel_heat_level" or "steering_wheel_heater"
        || ClimateCommandConfirmation.SeatSensors.Values.Contains(suffix);

    internal void HandleTelemetry(MqttApplicationMessage msg) {
        if(!msg.Retain)Interlocked.Increment(ref _telemetryPackets);
        var parts=msg.Topic.Split('/');
        if(msg.Retain||parts.Length<4||parts[0]!="tesla"||parts[1]!="telemetry"||parts[2]!=_vin||msg.Payload.Length>16384)return;
        try {
            using var doc=JsonDocument.Parse(msg.Payload.ToArray());
            var value=doc.RootElement;
            var at=DateTimeOffset.UtcNow;
            if(parts.Length==4&&parts[3]=="connectivity"&&value.ValueKind==JsonValueKind.Object&&value.TryGetProperty("Status",out var status)&&status.ValueKind==JsonValueKind.String) {
                var state=status.GetString()?.ToLowerInvariant();
                if(state is "connected" or "online" or "disconnected" or "offline")
                    _telemetryConnection=new(state is "connected" or "online"?"online":"offline",at);
                return;
            }
            if(parts.Length!=5||parts[3]!="v")return;
            if(parts[4]=="Location"&&options.LocationEnabled) {
                var gps=ParseGps(value,at);
                if(gps!=null){_gps=gps;NoteTelemetrySignal(at);}
                return;
            }
            bool accepted=false;
            foreach(var reading in VehicleFields.FromTelemetry(parts[4],value,at,options.LocationEnabled)) {
                if(_incoming.Count>=512&&!_incoming.ContainsKey(reading.Suffix))continue;
                _incoming[reading.Suffix]=reading;
                // Automatic changes can arrive without a local command. Coalesce bursts.
                if(IsClimateUpdate(reading.Suffix) && _refreshSignal.CurrentCount==0)
                    _refreshSignal.Release();
                accepted=true;
            }
            if(accepted)NoteTelemetrySignal(at);
        }catch(JsonException){}
    }
    private void NoteTelemetrySignal(DateTimeOffset at) {
        Interlocked.Increment(ref _telemetryCount);
        Interlocked.Exchange(ref _lastTelemetryUnixMs,at.ToUnixTimeMilliseconds());
    }
    private static GpsReading? ParseGps(JsonElement o,DateTimeOffset at) {
        if(o.ValueKind!=JsonValueKind.Object)return null;
        static bool Coordinate(JsonElement o,string name,out double d) {
            d=0;
            foreach(var p in o.EnumerateObject())if(p.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
                return p.Value.ValueKind==JsonValueKind.Number&&p.Value.TryGetDouble(out d)&&double.IsFinite(d);
            return false;
        }
        if(!Coordinate(o,"latitude",out var lat)||!Coordinate(o,"longitude",out var lon)||Math.Abs(lat)>90||Math.Abs(lon)>180)return null;
        return new(lat,lon,at);
    }
    private async Task Refresh(string vin,CancellationToken stop) {
        bool changed=false;
        var snapshots=tesla.GetMqttSnapshots(vin).Where(x=>x.FetchedAt>_lastSnapshot).ToArray();
        foreach(var snapshot in snapshots) {
            foreach(var r in VehicleFields.FromSnapshot(snapshot,options.LocationEnabled))changed|=Merge(r);
            if(options.LocationEnabled&&snapshot.Source=="live") {
                foreach(var block in new[]{"drive_state","location_data"})
                    if(snapshot.Data.TryGetProperty(block,out var obj)){
                        var gps=ParseGps(obj,snapshot.FetchedAt);
                        if(gps!=null&&(_gps==null||gps.ObservedAt>_gps.ObservedAt))_gps=gps;
                    }
            }
        }
        // Multiple blocks from one request share a timestamp; advance only after all
        // have been processed so that no block is skipped.
        if(snapshots.Length>0)_lastSnapshot=snapshots[^1].FetchedAt;
        foreach(var entry in _incoming.ToArray())if(_incoming.TryRemove(entry.Key,out var r))changed|=Merge(r);
        // Fleet Telemetry reports the actual level, not a separate on/off signal.
        // Merge also handles restored levels and preserves newer explicit REST readings.
        if(_last.TryGetValue("steering_wheel_heat_level",out var level) &&
            int.TryParse(level.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var heat) &&
            heat is >=0 and <=2 &&
            (!_last.TryGetValue("steering_wheel_heater",out var heater) || heater.ObservedAt<level.ObservedAt))
            changed|=Merge(new("steering_wheel_heater",L10n.GetEnglish("field_steering_wheel_heater"),
                heat==0?"OFF":"ON",null,null,true,null,level.ObservedAt,level.Source));
        var status=tesla.GetConnectivity(vin);
        var telemetry=_telemetryConnection;
        if(telemetry!=null&&(status==null||telemetry.ObservedAt>status.ObservedAt))status=telemetry;
        if(status!=null)changed|=Merge(new("status",L10n.GetEnglish("online_status"),status.State=="online"?"ON":"OFF",null,"connectivity",true,null,status.ObservedAt,"status"));
        var history=FirmwareHistory.Observe(_firmware,_last.GetValueOrDefault("firmware"));
        if(history!=null && history!=_firmware) {
            store.Put("firmware:"+vin,history);
            _firmware=history;
        }
        if(changed)store.Put("mqtt-cache:"+vin,_last.Values.ToList());
        if(tesla.PendingFailure is { } failure) {
            var known=failure.Vehicle==vin ? history : null;
            var payload=JsonSerializer.Serialize(new {
                source=failure.Source, at=failure.At, current=known?.Current,
                previous=known?.Previous, since=known?.Since
            });
            await Publish(Base+"/errors/400",payload,stop,false);
            tesla.Acknowledge(failure);
        }
        if(!options.LocationEnabled) {
            foreach(var key in _last.Where(x=>VehicleFields.IsLocationField(x.Key)).Select(x=>x.Key).ToList())_last.Remove(key);
            _gps=null;
        }
        foreach(var field in VehicleFields.Catalog) {
            if(!options.LocationEnabled && VehicleFields.IsLocationField(field.Key))continue;
            await PublishReadingConfig(field.Suffix,field.Name,field.Unit,field.DeviceClass,field.Binary,stop);
        }
        foreach(var r in _last.Values.ToArray())await PublishReading(r,stop);
        var gpsValue=_gps;
        if(options.LocationEnabled&&gpsValue!=null) {
            var c=Config("device_tracker",LegacyIds.Suffix("location"),L10n.GetEnglish("location"));
            c["source_type"]="gps";c["json_attributes_topic"]=Topic("gps");
            await PublishOnce(Discovery("device_tracker",LegacyIds.Suffix("location")),JsonSerializer.Serialize(c),stop);
            await PublishOnce(Topic("gps"),JsonSerializer.Serialize(new{latitude=gpsValue.Latitude,longitude=gpsValue.Longitude,observed_at=gpsValue.ObservedAt}),stop);
            if(_savedGps!=gpsValue){store.Put("mqtt-gps:"+vin,gpsValue);_savedGps=gpsValue;}
        }
        await PublishChargingDetails(vin,stop);
        if(options.MqttControls)await PublishControls(stop);
        Volatile.Write(ref _entityCount,_sent.Keys.Count(x=>x.StartsWith("homeassistant/",StringComparison.Ordinal)&&x.EndsWith("/config",StringComparison.Ordinal)));
        if (options.VerifyClimateCommands &&
            (_climateVerificationTask is null || _climateVerificationTask.IsCompleted) &&
            operations.ClimateConfirmation.TryTakeDue(vin, _last, DateTimeOffset.UtcNow))
            _climateVerificationTask = VerifyClimateAsync(vin, stop);
        if(options.MqttControls&&_commands.TryDequeue(out var command)){
            if(command.Vin!=vin || DateTimeOffset.UtcNow-command.At>TimeSpan.FromSeconds(30))return;
            try{await HandleCommand(vin,command.Key,command.Payload);_fastUntil=DateTimeOffset.UtcNow.AddSeconds(25);await Publish(Topic("command_result"),"OK",stop,false);}
            catch(ServiceError e){await Publish(Topic("command_result"),e.Message,stop,false);}
            catch(Exception){await Publish(Topic("command_result"),L10n.Get("command_failed"),stop,false);}
        }
    }
    private async Task VerifyClimateAsync(string vin, CancellationToken stop) {
        if (stop.IsCancellationRequested) return;
        try {
            logger.LogInformation("Climate command state not yet confirmed; requesting a targeted climate snapshot.");
            // Do not block the MQTT publishing loop or queued vehicle commands.
            await tesla.FetchLiveVehicle(vin, "climate_state");
        } catch (Exception) {
            // A failed, offline or busy read must not resend a command,
            // schedule another paid read, or overwrite authoritative state.
            if (!stop.IsCancellationRequested)
                logger.LogWarning("Climate confirmation snapshot unavailable; waiting for vehicle telemetry.");
        }
    }
    private GpsReading? _chargingGps;
    /// <summary>
    /// Record AC/DC type only from actual charging measurements. The last
    /// charging location is an opt-in HA tracker, captured from fresh GPS data
    /// while charging. Recorder owns the history; only the last point is cached.
    /// <see href="https://developer.tesla.com/docs/fleet-api/fleet-telemetry/available-data">Charging and location signals</see>.
    /// </summary>
    private async Task PublishChargingDetails(string vin,CancellationToken stop) {
        var status=_last.GetValueOrDefault(LegacyIds.Suffix("charging_status"));
        if(status==null)return;
        string? chargeType=null;
        if(status.Value=="charging") {
            var fast=_last.GetValueOrDefault("fast_charger_present");
            // Do not infer AC from stale data or a missing DC value.
            bool PositiveRecentPower(string key) {
                var reading=_last.GetValueOrDefault(key);
                return reading!=null && (DateTimeOffset.UtcNow-reading.ObservedAt).Duration()<=TimeSpan.FromMinutes(2) &&
                    double.TryParse(reading.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var power) && power>0;
            }
            if(PositiveRecentPower("telemetry_dcchargingpower"))chargeType="DC";
            else if(PositiveRecentPower(LegacyIds.Suffix("charger_power")))chargeType="AC";
            else if(fast!=null && (fast.ObservedAt-status.ObservedAt).Duration()<=TimeSpan.FromMinutes(10)) {
                if(fast.Value=="ON")chargeType="DC";
                else if(fast.Value=="OFF")chargeType="AC";
            }
        } else if(status.Value is "disconnected" or "complete" or "stopped" or "nopower")chargeType="not_charging";
        {
            var c=Config("sensor","charging_type","Charging type");
            c["state_topic"]=Topic("charging_type");
            await PublishOnce(Discovery("sensor","charging_type"),JsonSerializer.Serialize(c),stop);
            await PublishOnce(Topic("charging_type"),chargeType??"unknown",stop);
        }
        var gps=_gps;
        if(options.LocationEnabled && status.Value=="charging" && gps!=null &&
            (DateTimeOffset.UtcNow-gps.ObservedAt).Duration()<=TimeSpan.FromMinutes(5) &&
            (DateTimeOffset.UtcNow-status.ObservedAt).Duration()<=TimeSpan.FromMinutes(30) &&
            (_chargingGps==null || _chargingGps.Latitude!=gps.Latitude || _chargingGps.Longitude!=gps.Longitude)) {
            _chargingGps=gps;store.Put("mqtt-charging-gps:"+vin,gps);
        }
        if(options.LocationEnabled && _chargingGps is GpsReading point) {
            var c=Config("device_tracker","charging_location","Last charging location");
            c["source_type"]="gps";c["json_attributes_topic"]=Topic("charging_gps");
            await PublishOnce(Discovery("device_tracker","charging_location"),JsonSerializer.Serialize(c),stop);
            await PublishOnce(Topic("charging_gps"),JsonSerializer.Serialize(new{latitude=point.Latitude,longitude=point.Longitude,observed_at=point.ObservedAt}),stop);
        }
    }
    private GpsReading? _savedGps;
    private bool Merge(VehicleReading reading) {
        if(_last.TryGetValue(reading.Suffix,out var old) && (old.ObservedAt>=reading.ObservedAt || old==reading))return false;
        _last[reading.Suffix]=reading;return true;
    }
    private async Task PublishReadingConfig(string suffix,string name,string? unit,string? deviceClass,bool binary,CancellationToken stop) {
        var component=binary?"binary_sensor":"sensor";
        var config=Config(component,suffix,VehicleFields.DisplayName(suffix,name));
        var topic=Topic("state/"+suffix);
        config["state_topic"]=topic;config["value_template"]="{{ value_json.value }}";
        config["json_attributes_topic"]=topic;
        if(unit!=null)config["unit_of_measurement"]=unit;
        if(deviceClass!=null)config["device_class"]=deviceClass;
        var stateClass=VehicleFields.StateClass(suffix,unit);
        if(!binary&&stateClass!=null)config["state_class"]=stateClass;
        if(binary){config["payload_on"]="ON";config["payload_off"]="OFF";}
        await PublishOnce(Discovery(component,suffix),JsonSerializer.Serialize(config),stop);
    }
    private async Task PublishReading(VehicleReading r,CancellationToken stop) {
        await PublishReadingConfig(r.Suffix,r.Name,r.Unit,r.DeviceClass,r.Binary,stop);
        await PublishOnce(Topic("state/"+r.Suffix),JsonSerializer.Serialize(new {value=r.Value,source=r.Source,observed_at=r.ObservedAt,details=r.Details}),stop);
    }
    private async Task PublishControl(string component,string key,string title,Dictionary<string,object> spec,CancellationToken stop) {
        var config=Config(component,key,title);foreach(var kv in spec)config[kv.Key]=kv.Value;
        await PublishOnce(Discovery(component,key),JsonSerializer.Serialize(config),stop);
    }
    private async Task PublishControls(CancellationToken stop) {
        string? Value(string key)=>_last.GetValueOrDefault(key)?.Value;
        // Never publish an invented control state; wait for telemetry or a real snapshot.
        foreach(var b in new[]{(LegacyIds.Suffix("wake"),L10n.GetEnglish("control_wake")),(LegacyIds.Suffix("refresh"),L10n.GetEnglish("control_refresh"))})
            await PublishControl("button",b.Item1,b.Item2,new(){["command_topic"]=Topic("set/"+b.Item1),["payload_press"]="PRESS"},stop);
        foreach(var b in new[]{("open_charge_port","Open charge port"),("close_charge_port","Close charge port"),
            ("honk_horn","Honk horn"),("flash_lights","Flash lights"),("open_front_trunk","Open front trunk"),("toggle_rear_trunk","Toggle rear trunk")})
            await PublishControl("button",b.Item1,b.Item2,new(){["command_topic"]=Topic("set/"+b.Item1),["payload_press"]="PRESS"},stop);
        var wheel=_last.GetValueOrDefault("steering_wheel_heater");
        var wheelLevel=_last.GetValueOrDefault("steering_wheel_heat_level");
        // A boolean alone cannot distinguish low from high.
        var wheelState=wheel?.Value=="OFF" ? "off" : wheelLevel?.Value switch {
            "1"=>"low", "2"=>"high", _=>null
        };
        await PublishControl("select","steering_wheel_heater","Steering wheel heater",new(){
            ["state_topic"]=Topic("control/steering_wheel_heater"),["command_topic"]=Topic("set/steering_wheel_heater"),
            ["options"]=new[]{"off","low","high"}},stop);
        if(wheelState!=null)await PublishOnce(Topic("control/steering_wheel_heater"),wheelState,stop);
        if(Value("locked") is string locked) {
            await PublishControl("lock",LegacyIds.Suffix("lock"),L10n.GetEnglish("control_lock"),new(){["state_topic"]=Topic("control/lock"),["command_topic"]=Topic("set/lock"),["state_locked"]="LOCKED",["state_unlocked"]="UNLOCKED",["payload_lock"]="LOCK",["payload_unlock"]="UNLOCK"},stop);
            await PublishOnce(Topic("control/lock"),locked=="ON"?"LOCKED":"UNLOCKED",stop);
        }
        if(Value("charge_port_open") is string port) {
            await PublishControl("cover",LegacyIds.Suffix("charge_port"),L10n.GetEnglish("control_port"),new(){["state_topic"]=Topic("control/port"),["command_topic"]=Topic("set/port"),["payload_open"]="OPEN",["payload_close"]="CLOSE",["state_open"]="open",["state_closed"]="closed"},stop);
            await PublishOnce(Topic("control/port"),port=="ON"?"open":"closed",stop);
        }
        if(Value(LegacyIds.Suffix("charging_status")) is string status) {
            await PublishControl("switch",LegacyIds.Suffix("charging"),L10n.GetEnglish("control_charging"),new(){["state_topic"]=Topic("control/charge"),["command_topic"]=Topic("set/charge"),["payload_on"]="ON",["payload_off"]="OFF"},stop);
            await PublishOnce(Topic("control/charge"),status=="charging"?"ON":"OFF",stop);
        }
        if(Value("sentry_mode") is string sentry) {
            await PublishControl("switch",LegacyIds.Suffix("sentry"),L10n.GetEnglish("control_sentry"),new(){["state_topic"]=Topic("control/sentry"),["command_topic"]=Topic("set/sentry")},stop);
            await PublishOnce(Topic("control/sentry"),sentry,stop);
        }
        foreach(var item in new[]{(LegacyIds.Suffix("charge_limit"),L10n.GetEnglish("control_charge_limit"),"charge_limit",50,100,"%"),(LegacyIds.Suffix("charge_current"),L10n.GetEnglish("control_charge_amps"),"charge_amps",1,48,"A")})
            if(Value(item.Item1) is string number) {
                await PublishControl("number",item.Item1,item.Item2,new(){["state_topic"]=Topic("control/"+item.Item3),["command_topic"]=Topic("set/"+item.Item3),["min"]=item.Item4,["max"]=item.Item5,["step"]=1,["unit_of_measurement"]=item.Item6},stop);
                await PublishOnce(Topic("control/"+item.Item3),number,stop);
            }
        foreach(var (key,position) in SeatControls) {
            var sensor=ClimateCommandConfirmation.SeatSensors[position];
            var title=L10n.GetEnglish(position switch {0=>"control_seat_left",1=>"control_seat_right",_=>"field_"+sensor});
            await PublishControl("select",key,title,new(){["state_topic"]=Topic("control/"+key),
                ["command_topic"]=Topic("set/"+key),["options"]=SeatLevels},stop);
            if(int.TryParse(Value(sensor),out int level) && level is >=0 and <=3)
                await PublishOnce(Topic("control/"+key),SeatLevels[level],stop);
        }
        if(Value("climate_running") is string hvac&&Value("driver_temperature") is string target&&Value(LegacyIds.Suffix("inside_temperature")) is string current) {
            await PublishControl("climate",LegacyIds.Suffix("climate"),L10n.GetEnglish("control_climate"),new(){
                ["mode_state_topic"]=Topic("control/hvac"),["mode_command_topic"]=Topic("set/hvac"),["modes"]=new[]{"off","heat_cool"},
                ["temperature_state_topic"]=Topic("control/temp"),["temperature_command_topic"]=Topic("set/temp"),
                ["current_temperature_topic"]=Topic("control/inside"),["min_temp"]=15,["max_temp"]=28,["temp_step"]=0.5,["temperature_unit"]="C"
            },stop);
            await PublishOnce(Topic("control/hvac"),hvac=="ON"?"heat_cool":"off",stop);
            await PublishOnce(Topic("control/temp"),target,stop);
            await PublishOnce(Topic("control/inside"),current,stop);
        }
    }
    private static readonly Dictionary<string,int> SeatControls = new() {
        [LegacyIds.Suffix("front_left_seat_heater")]=0,
        [LegacyIds.Suffix("front_right_seat_heater")]=1,
        ["rear_left_seat_heater"]=2, ["rear_center_seat_heater"]=4, ["rear_right_seat_heater"]=5
    };
    private static readonly string[] SeatLevels = ["off","low","medium","high"];

    private async Task HandleCommand(string vin,string key,string payload) {
        if(key==LegacyIds.Suffix("wake")&&payload=="PRESS"){await tesla.WakeVehicle(vin);return;}
        if(key==LegacyIds.Suffix("refresh")&&payload=="PRESS"){await tesla.FetchLiveVehicle(vin);return;}
        var (command,parameters)=TranslateCommand(key,payload);
        await operations.Command(vin,command,new(parameters,true));
    }

    internal static (string Command, JsonElement Parameters) TranslateCommand(string key,string payload) {
        string command;object parameters=new{};
        switch(key) {
            case "open_charge_port" when payload=="PRESS":command="charge_port_door_open";break;
            case "close_charge_port" when payload=="PRESS":command="charge_port_door_close";break;
            case "honk_horn" when payload=="PRESS":command="honk_horn";break;
            case "flash_lights" when payload=="PRESS":command="flash_lights";break;
            case "open_front_trunk" when payload=="PRESS":command="actuate_trunk";parameters=new{which_trunk="front"};break;
            case "toggle_rear_trunk" when payload=="PRESS":command="actuate_trunk";parameters=new{which_trunk="rear"};break;
            case "steering_wheel_heater" when payload is "off" or "low" or "high":
                command="remote_steering_wheel_heat_level_request";
                parameters=new{level=payload switch {"low"=>1,"high"=>2,_=>0}};break;
            case "steering_wheel_heater" when payload=="on":
                command="remote_steering_wheel_heater_request";parameters=new{on=payload=="on"};break;
            case "lock" when payload is "LOCK" or "UNLOCK":command=payload=="LOCK"?"door_lock":"door_unlock";break;
            case "port" when payload is "OPEN" or "CLOSE":command=payload=="OPEN"?"charge_port_door_open":"charge_port_door_close";break;
            case "charge" when payload is "ON" or "OFF":command=payload=="ON"?"charge_start":"charge_stop";break;
            case "sentry" when payload is "ON" or "OFF":command="set_sentry_mode";parameters=new{on=payload=="ON"};break;
            case "hvac" when payload is "off" or "heat_cool":command=payload=="off"?"auto_conditioning_stop":"auto_conditioning_start";break;
            case "temp" when double.TryParse(payload,NumberStyles.Float,CultureInfo.InvariantCulture,out double t)&&t is >=15 and <=28:
                command="set_temps";parameters=new{driver_temp=t,passenger_temp=t};break;
            case "charge_limit" when int.TryParse(payload,out int pct)&&pct is >=50 and <=100:command="set_charge_limit";parameters=new{percent=pct};break;
            case "charge_amps" when int.TryParse(payload,out int amps)&&amps is >=1 and <=48:command="set_charging_amps";parameters=new{charging_amps=amps};break;
            case var seatKey when SeatControls.TryGetValue(seatKey,out int position) && SeatLevels.Contains(payload):
                command="remote_seat_heater_request";
                parameters=new{seat_position=position,level=Array.IndexOf(SeatLevels,payload)};
                break;
            default:throw new ServiceError(L10n.Get("mqtt_command_invalid"));
        }
        return (command,JsonSerializer.SerializeToElement(parameters));
    }
    private async Task PublishOnce(string topic,string payload,CancellationToken stop) {
        if(_sent.TryGetValue(topic,out var previous)&&previous==payload)return;
        await Publish(topic,payload,stop);_sent[topic]=payload;
    }
    private async Task Publish(string topic,string payload,CancellationToken stop,bool retain=true) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var result=await _local!.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload)
            .WithRetainFlag(retain).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(),timeout.Token);
        if(!result.IsSuccess)throw new InvalidOperationException("MQTT publish rejected.");
    }
    private sealed record GpsReading(double Latitude,double Longitude,DateTimeOffset ObservedAt);
}
