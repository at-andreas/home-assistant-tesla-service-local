using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

public sealed class TeslaClient {
    private readonly TeslaOptions _options;
    private readonly SecureStore _store;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false }) {
        Timeout = TimeSpan.FromSeconds(25)
    };
    private readonly SemaphoreSlim _tokenGate = new(1,1);
    private readonly object _stateGate = new();
    private readonly object _keyGate = new();
    private readonly object _pollLock = new();
    private readonly SemaphoreSlim _wakeGate = new(1,1);
    private readonly SemaphoreSlim _vehicleGate = new(1,1);
    private readonly Dictionary<string,DateTimeOffset> _lastWake = new();
    private PollPlan _pollPlan = new();
    private DateTimeOffset _nextPollAt = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastPollAt;
    private string _pollMessage = L10n.Get("poll_disabled");
    private long _apiRequests;
    private TokenSet? _tokens;
    private string? _pendingState;
    private DateTimeOffset _stateExpires;
    private bool _requiresLogin;
    private string _message = L10n.Get("auth_missing");
    private string? _privateKey;
    private readonly string _credentialBinding;

    private readonly ILogger<TeslaClient>? _logger;
    internal sealed record Failure(string Source, DateTimeOffset At, string? Vehicle);
    private Failure? _failure;
    internal Failure? PendingFailure => Volatile.Read(ref _failure);
    internal void Acknowledge(Failure failure) => Interlocked.CompareExchange(ref _failure,null,failure);
    internal void ReportBadRequest(string source,string? vehicle) {
        _logger?.LogWarning("Tesla {Source} returned HTTP 400. Request rejected.",source);
        // Coalesce bursts while MQTT is reconnecting. Never publish the VIN or upstream response.
        Interlocked.Exchange(ref _failure,new Failure(source,DateTimeOffset.UtcNow,vehicle));
    }

    public TeslaClient(TeslaOptions options, SecureStore store, ILogger<TeslaClient>? logger=null) {
        _logger=logger;
        _options = options;
        _store = store;
        _credentialBinding = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(options.ClientId)));
        _tokens = _store.Get<TokenSet>("tokens:" + _credentialBinding);
        _requiresLogin = _store.Get<bool>("reauth:" + _credentialBinding);
        if (_tokens is not null) _message = L10n.Get("auth_saved");
        var savedPlan = _store.Get<PollPlan>("poll:" + _credentialBinding);
        if(savedPlan is { Enabled:true, IntervalMinutes: >=1 and <30, Mode:"cache_only" or "live_when_online" }) {
            savedPlan=savedPlan with { IntervalMinutes=30 };
            _store.Put("poll:" + _credentialBinding,savedPlan);
        }
        if (savedPlan is not null && savedPlan.Enabled && ValidVin(savedPlan.Vin) && ValidPollSettings(savedPlan)) {
            _pollPlan = savedPlan;
            _nextPollAt = DateTimeOffset.UtcNow.AddMinutes(savedPlan.IntervalMinutes);
            _pollMessage = L10n.Get("poll_prepared");
        }
    }
    public object Status() {
        var token = _tokens;
        PollPlan plan; DateTimeOffset next; DateTimeOffset? last; string pollMessage;
        lock (_pollLock) { plan = _pollPlan; next = _nextPollAt; last = _lastPollAt; pollMessage = _pollMessage; }
        return new {
            version = ServiceStatusPage.Version, configured = _options.Configured, authenticated = token is not null && !_requiresLogin,
            requiresLogin = _requiresLogin, expiresAt = token?.ExpiresAt,
            message = _message, redirectUri = _options.RedirectUri,
            appDomain = _options.AppDomain, scope = _options.Scope, region = "Europe",
            locationEnabled = _options.LocationEnabled,
            registered = _store.Get<bool>("registered:" + _credentialBinding),
            requestsSinceStart = Interlocked.Read(ref _apiRequests), poll = plan,
            lastPollAt = last, nextPollAt = plan.Enabled ? (DateTimeOffset?)next : null, pollMessage
        };
    }
    private void CheckOptions() {
        if (!_options.Configured) throw new ServiceError(L10n.Get("configuration_required"));
    }
    public string PublicKey() {
        lock(_keyGate) {
            if (_privateKey is null) {
                _privateKey = _store.Get<string>("private-key");
                if (_privateKey is null) {
                    using var generated = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    var pem = generated.ExportPkcs8PrivateKeyPem();
                    _store.Put("private-key", pem);
                    _privateKey = pem;
                }
            }
            using var ec = ECDsa.Create();
            ec.ImportFromPem(_privateKey);
            return ec.ExportSubjectPublicKeyInfoPem();
        }
    }
    internal string CommandKeyPem() {
        lock (_keyGate) {
            _ = PublicKey();
            using var ec = ECDsa.Create();
            ec.ImportFromPem(_privateKey!);
            return ec.ExportECPrivateKeyPem();
        }
    }
    public string BeginLogin() {
        CheckOptions();
        string state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock(_stateGate) {
            _pendingState = state;
            _stateExpires = DateTimeOffset.UtcNow.AddMinutes(10);
        }
        return QueryHelpers.AddQueryString(TeslaApi.AuthorizeEndpoint, new Dictionary<string,string?> {
            ["client_id"] = _options.ClientId, ["response_type"] = "code",
            ["redirect_uri"] = _options.RedirectUri, ["scope"] = _options.Scope,
            ["state"] = state, ["prompt_missing_scopes"] = "true"
        });
    }
    public async Task CompleteLogin(string state, string code, string error) {
        CheckOptions();
        lock (_stateGate) {
            if (_pendingState is null || DateTimeOffset.UtcNow > _stateExpires ||
               state.Length != _pendingState.Length || !CryptographicOperations.FixedTimeEquals(
                   Encoding.ASCII.GetBytes(state), Encoding.ASCII.GetBytes(_pendingState)))
                throw new ServiceError(L10n.Get("auth_expired"));
            _pendingState = null;
        }
        if (!string.IsNullOrEmpty(error) || string.IsNullOrWhiteSpace(code) || code.Length > 8192)
            throw new ServiceError(L10n.Get("auth_cancelled"));
        await _tokenGate.WaitAsync();
        try {
            var json = await PostToken(new Dictionary<string,string> {
                ["grant_type"] = "authorization_code", ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret, ["code"] = code,
                ["audience"] = TeslaApi.Audience, ["redirect_uri"] = _options.RedirectUri
            });
            PersistToken(ParseToken(json));
            _message = L10n.Get("auth_success");
        } finally { _tokenGate.Release(); }
    }
    private static TokenSet ParseToken(JsonElement json) {
        string access = Text(json,"access_token"), refresh = Text(json,"refresh_token");
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh) ||
            !json.TryGetProperty("expires_in", out var expires) ||
            (expires.ValueKind != JsonValueKind.Number || !expires.TryGetInt32(out int seconds)) || seconds <= 0 || seconds > 604800)
            throw new ServiceError(L10n.Get("auth_incomplete_tokens"),502);
        return new(access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds));
    }
    private void PersistToken(TokenSet token) {
        // Keep the new rotated refresh token in memory even if storage fails.
        _tokens = token;
        _store.Put("tokens:" + _credentialBinding, token);
        _store.Put("reauth:" + _credentialBinding, false);
        _requiresLogin = false;
    }
    public async Task<string> AccessToken(bool force = false) {
        CheckOptions();
        await _tokenGate.WaitAsync();
        try {
            if (_tokens is null || _requiresLogin) throw new ServiceError(L10n.Get("auth_required"),401);
            if (!force && _tokens.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(90))
                return _tokens.AccessToken;
            try {
                var response = await PostToken(new Dictionary<string,string> {
                    ["grant_type"] = "refresh_token", ["client_id"] = _options.ClientId,
                    ["refresh_token"] = _tokens.RefreshToken
                });
                PersistToken(ParseToken(response));
                _message = L10n.Get("auth_refreshed");
                return _tokens!.AccessToken;
            } catch (ReLoginError) {
                _requiresLogin = true;
                _store.Put("reauth:" + _credentialBinding, true);
                _message = L10n.Get("auth_relogin");
                throw new ServiceError(_message,401);
            }
        } finally { _tokenGate.Release(); }
    }
    public async Task RefreshIfDue() {
        if (_options.Configured && _tokens is not null && !_requiresLogin &&
            _tokens.ExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(90))
            await AccessToken();
    }
    public async Task<object> RegisterPartner() {
        CheckOptions();
        var tokenJson = await PostToken(new Dictionary<string,string> {
            ["grant_type"] = "client_credentials", ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret, ["audience"] = TeslaApi.Audience,
            ["scope"] = "openid vehicle_device_data"
        });
        string token = Text(tokenJson,"access_token");
        if (string.IsNullOrEmpty(token)) throw new ServiceError(L10n.Get("partner_token_missing"),502);
        using var req = new HttpRequestMessage(HttpMethod.Post, TeslaApi.Audience + TeslaApi.PartnerAccounts);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(new { domain = _options.AppDomain });
        _ = await Send(req);
        _store.Put("registered:" + _credentialBinding,true);
        _message = L10n.Get("partner_registered");
        return new { message = _message };
    }
    public async Task<List<VehicleInfo>> ListVehicles() {
        var data = await Fleet(TeslaApi.Vehicles);
        if (!data.TryGetProperty("response",out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new ServiceError(L10n.Get("vehicle_list_invalid"),502);
        var vehicles = arr.EnumerateArray().Select(v =>
            new VehicleInfo(Text(v,"vin"),Text(v,"display_name"),Text(v,"state")))
            .Where(v => ValidVin(v.Vin)).ToList();
        _store.Put("vehicles:" + _credentialBinding,vehicles);
        foreach (var vehicle in vehicles)
            if(!string.IsNullOrEmpty(vehicle.State))
                _store.Put("connectivity:" + _credentialBinding + ":" + vehicle.Vin,new VehicleConnectivity(vehicle.State,DateTimeOffset.UtcNow));
        return vehicles;
    }
    public static bool ValidVin(string vin) =>
        !string.IsNullOrEmpty(vin) && Regex.IsMatch(vin, "^[A-HJ-NPR-Z0-9]{17}$", RegexOptions.CultureInvariant);
    internal static void CheckVin(string vin) {
        if (!ValidVin(vin)) throw new ServiceError(L10n.Get("vin_invalid"));
    }
    private string CacheKey(string vin) => "vehicle:" + _credentialBinding + ":" + vin;
    public IReadOnlyList<VehicleInfo> KnownVehicles() =>
        _store.Get<List<VehicleInfo>>("vehicles:" + _credentialBinding) ?? new List<VehicleInfo>();
    public VehicleSnapshot? GetSnapshot(string vin) {
        CheckVin(vin);
        return _store.Get<VehicleSnapshot>(CacheKey(vin));
    }
    private string BlockCacheKey(string vin) => CacheKey(vin) + ":blocks";
    public IReadOnlyList<VehicleSnapshot> GetMqttSnapshots(string vin) {
        CheckVin(vin);
        var blocks = _store.Get<Dictionary<string,VehicleSnapshot>>(BlockCacheKey(vin));
        if (blocks is { Count: > 0 }) return blocks.Values.OrderBy(x => x.FetchedAt).ToArray();
        var legacy = GetSnapshot(vin);
        return legacy is null ? [] : [legacy];
    }
    private static void RememberBlocks(Dictionary<string,VehicleSnapshot> blocks, VehicleSnapshot snapshot) {
        var metadata = snapshot.Data.EnumerateObject()
            .Where(x => VehicleFields.IsMetadataField(x.Name))
            .ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
        if (metadata.Count > 0)
            blocks[snapshot.Source + ":vehicle_metadata"] = new(snapshot.FetchedAt,
                JsonSerializer.SerializeToElement(metadata), snapshot.Source);
        foreach (var block in snapshot.Data.EnumerateObject()) {
            if (!LiveDataBlocks.Contains(block.Name) || block.Value.ValueKind != JsonValueKind.Object) continue;
            var data = JsonSerializer.SerializeToElement(new Dictionary<string,JsonElement> { [block.Name] = block.Value });
            blocks[snapshot.Source + ":" + block.Name] = new(snapshot.FetchedAt, data, snapshot.Source);
        }
    }
    public object LocalCache(string vin) {
        var data = GetSnapshot(vin);
        return new { available = data is not null, snapshot = data };
    }
    public async Task<object> FetchCachedVehicle(string vin) {
        CheckVin(vin);
        if (!await _vehicleGate.WaitAsync(0))
            throw new ServiceError(L10n.Get("vehicle_query_busy"),409);
        try { return await SaveSnapshot(vin, "cached"); }
        finally { _vehicleGate.Release(); }
    }
    private async Task<string> ReadVehicleStatus(string vin) {
        CheckVin(vin);
        var status = await Fleet(TeslaApi.ForVehicle(TeslaApi.Vehicle,vin));
        var state = status.TryGetProperty("response",out var vehicle) ? Text(vehicle,"state") : "";
        if (!string.IsNullOrEmpty(state))
            _store.Put("connectivity:" + _credentialBinding + ":" + vin,new VehicleConnectivity(state,DateTimeOffset.UtcNow));
        return state;
    }
    public VehicleConnectivity? GetConnectivity(string vin) => _store.Get<VehicleConnectivity>("connectivity:" + _credentialBinding + ":" + vin);
    public async Task<object> VehicleStatus(string vin) => new { state = await ReadVehicleStatus(vin) };
    /// <summary>
    /// Request a diagnostic subset without extra automatic live calls or wake-up.
    /// <see href="https://developer.tesla.com/docs/fleet-api/endpoints/vehicle-endpoints#vehicle-data">Fleet API vehicle_data</see>.
    /// </summary>
    public async Task<object> FetchLiveVehicle(string vin, string? block = null) {
        CheckVin(vin);
        if (block is not (null or "" or "default" or "combined") && !LiveDataBlocks.Contains(block))
            throw new ServiceError(L10n.Get("live_block_invalid"));
        if (!_options.LocationEnabled && block is ("location_data" or "default"))
            throw new ServiceError(L10n.Get("location_disabled"));
        if (!await _vehicleGate.WaitAsync(0))
            throw new ServiceError(L10n.Get("vehicle_query_busy"),409);
        try {
            if (await ReadVehicleStatus(vin) != "online")
                throw new ServiceError(L10n.Get("vehicle_not_online"),409);
            return await SaveSnapshot(vin, "live", block);
        } finally { _vehicleGate.Release(); }
    }
    private static readonly string[] LiveDataBlocks = [
        "charge_state", "climate_state", "drive_state", "gui_settings", "vehicle_config",
        "vehicle_state", "closures_state", "charge_schedule_data", "preconditioning_schedule_data", "location_data"
    ];
    private async Task<object> SaveSnapshot(string vin, string source, string? block = null) {
        var path = TeslaApi.ForVehicle(source == "live" ? TeslaApi.VehicleData : TeslaApi.CachedVehicleData,vin);
        string[]? requestedBlocks = null;
        if (source == "live") {
            // The unfiltered response is the normal live request. Some vehicles
            // return only the first block of a combined endpoints query.
            // Retain the restricted query when location access is disabled.
            if (block == "combined" || (string.IsNullOrEmpty(block) && !_options.LocationEnabled))
                requestedBlocks = LiveDataBlocks.Where(x => _options.LocationEnabled || x != "location_data").ToArray();
            else if (!string.IsNullOrEmpty(block) && block != "default")
                requestedBlocks = [block];
            if (requestedBlocks != null)
                path = QueryHelpers.AddQueryString(path,"endpoints",string.Join(";",requestedBlocks));
        }
        var response = await Fleet(path);
        if (!response.TryGetProperty("response",out var body) || body.ValueKind != JsonValueKind.Object)
            throw new ServiceError(L10n.Get("vehicle_data_missing"),502);
        var snapshot = new VehicleSnapshot(DateTimeOffset.UtcNow, body.Clone(), source, requestedBlocks);
        // Keep only the latest block per source. A targeted response must not erase
        // unrelated data or race the slower MQTT publishing loop.
        var blocks = _store.Get<Dictionary<string,VehicleSnapshot>>(BlockCacheKey(vin));
        if (blocks is null) {
            blocks = new(StringComparer.Ordinal);
            if (GetSnapshot(vin) is { } previous) RememberBlocks(blocks, previous);
        }
        RememberBlocks(blocks, snapshot);
        _store.Put(BlockCacheKey(vin), blocks);
        // The UI must show the exact last API response, not a synthetic merged response.
        _store.Put(CacheKey(vin),snapshot);
        return new { available = true, snapshot };
    }
    public async Task<object> WakeVehicle(string vin) {
        CheckVin(vin);
        await _wakeGate.WaitAsync();
        try {
            // Explicit manual wake uses the same cooldown and sender as scheduled wake.
            var state = await ReadVehicleStatus(vin);
            if (state == "online") return new { state, wakeRequested = false, message = L10n.Get("vehicle_already_online") };
            if (_lastWake.TryGetValue(vin,out var last) && DateTimeOffset.UtcNow - last < TimeSpan.FromSeconds(60))
                throw new ServiceError(L10n.Get("wake_rate_limit"),429);
            state = await SendWake(vin,state);
            return new { state, wakeRequested = true, message = L10n.Get("wake_requested") };
        } finally { _wakeGate.Release(); }
    }
    // Caller holds _wakeGate. Record even unsuccessful attempts to prevent retries.
    private async Task<string> SendWake(string vin,string state,DateTimeOffset? requestedAt = null) {
        _lastWake[vin] = requestedAt ?? DateTimeOffset.UtcNow;
        var result = await Fleet(TeslaApi.ForVehicle(TeslaApi.WakeUp,vin),HttpMethod.Post);
        if (result.TryGetProperty("response",out var vehicle)) {
            var nextState = Text(vehicle,"state");
            if (!string.IsNullOrEmpty(nextState)) state = nextState;
        }
        return state;
    }
    internal static bool ValidPollSettings(PollPlan plan) =>
        (plan.Mode is "cache_only" or "live_when_online" or "wake_and_live") &&
        plan.IntervalMinutes is >=30 and <=1440;
    private bool IsCurrentPoll(PollPlan plan) {
        lock (_pollLock) return ReferenceEquals(plan,_pollPlan);
    }
    private async Task<string> WakeForPolling(PollPlan plan,string state,CancellationToken stoppingToken) {
        // Only one explicit wake per cycle, and at least 30 minutes between
        // automatic wake requests even if the plan is changed during that period.
        await _wakeGate.WaitAsync(stoppingToken);
        try {
            if (!IsCurrentPoll(plan) || stoppingToken.IsCancellationRequested) return state;
            if (_lastWake.TryGetValue(plan.Vin,out var last) &&
                DateTimeOffset.UtcNow - last < TimeSpan.FromMinutes(30))
                return state;
            var requestedAt = DateTimeOffset.UtcNow;
            lock (_pollLock) {
                if (!ReferenceEquals(plan,_pollPlan)) return state;
                _pollMessage = L10n.Get("waking_vehicle");
                // Schedule the next poll from the scheduled wake attempt, not
                // the earlier status request, so the 30-minute cooldown does
                // not accidentally skip every second 30-minute cycle.
                _nextPollAt = requestedAt.AddMinutes(plan.IntervalMinutes);
            }
            state = await SendWake(plan.Vin,state,requestedAt);
        } finally { _wakeGate.Release(); }
        // Keep checking connectivity without sending a second wake request.
        for (int attempt = 0; state != "online" && attempt < 6; attempt++) {
            await Task.Delay(TimeSpan.FromSeconds(10),stoppingToken);
            if (!IsCurrentPoll(plan)) return state;
            state = await ReadVehicleStatus(plan.Vin);
        }
        return state;
    }
    public object ConfigurePolling(PollPlan plan) {
        if (plan.Enabled) {
            CheckOptions(); CheckVin(plan.Vin);
            if (_tokens is null || _requiresLogin) throw new ServiceError(L10n.Get("auth_required_first"),401);
            if (!ValidPollSettings(plan))
                throw new ServiceError(L10n.Get("poll_interval_invalid"));
        } else {
            plan = new PollPlan();
        }
        lock (_pollLock) {
            _store.Put("poll:" + _credentialBinding,plan);
            _pollPlan = plan;
            _nextPollAt = plan.Enabled ? DateTimeOffset.UtcNow : DateTimeOffset.MinValue;
            _pollMessage = plan.Enabled ? L10n.Get("poll_enabled") : L10n.Get("poll_disabled");
        }
        return Status();
    }
    public async Task PollIfDue(CancellationToken stoppingToken) {
        PollPlan plan;
        lock (_pollLock) {
            plan = _pollPlan;
            if (!plan.Enabled || DateTimeOffset.UtcNow < _nextPollAt) return;
            _nextPollAt = DateTimeOffset.UtcNow.AddMinutes(plan.IntervalMinutes);
        }
        if (!_options.Configured || _tokens is null || _requiresLogin) {
            lock (_pollLock) { if (ReferenceEquals(plan,_pollPlan)) _pollMessage = L10n.Get("poll_waiting_for_auth"); }
            return;
        }
        // A manual read has priority; skip this cycle instead of queuing another paid request.
        if (!await _vehicleGate.WaitAsync(0)) return;
        try {
            string source = "cached";
            if (!IsCurrentPoll(plan) || stoppingToken.IsCancellationRequested) return;
            if (plan.Mode != "cache_only") {
                var state = await ReadVehicleStatus(plan.Vin);
                if (plan.Mode == "wake_and_live" && state is ("asleep" or "offline") &&
                    IsCurrentPoll(plan) && !stoppingToken.IsCancellationRequested) {
                    try { state = await WakeForPolling(plan,state,stoppingToken); }
                    catch (ServiceError e) when (e.Status is 408 or 504) {
                        // An unreachable car may still have usable historical data.
                        state = "offline";
                    }
                }
                if (state == "online") source = "live";
            }
            if (!IsCurrentPoll(plan) || stoppingToken.IsCancellationRequested) return;
            await SaveSnapshot(plan.Vin,source);
            lock (_pollLock) {
                if (!ReferenceEquals(plan, _pollPlan)) return;
                _lastPollAt = DateTimeOffset.UtcNow;
                _pollMessage = source == "live" ? L10n.Get("poll_live_updated") : plan.Mode == "wake_and_live"
                    ? L10n.Get("poll_offline_cache")
                    : L10n.Get("poll_cache_updated");
            }
        } catch (ServiceError e) {
            lock (_pollLock) {
                if (!ReferenceEquals(plan, _pollPlan)) return;
                _pollMessage = e.Message;
                if (e.Status is 401 or 402 or 403 or 429)
                    _nextPollAt = DateTimeOffset.UtcNow.AddMinutes(Math.Max(plan.IntervalMinutes,15));
            }
        } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
            // Expected on service shutdown.
        } catch (Exception) {
            lock (_pollLock) { if (ReferenceEquals(plan, _pollPlan)) _pollMessage = L10n.Get("poll_failed"); }
        } finally { _vehicleGate.Release(); }
    }
    internal async Task<JsonElement> Fleet(string path,HttpMethod? method = null,object? body = null) {
        string token = await AccessToken();
        using var req = new HttpRequestMessage(method ?? HttpMethod.Get, TeslaApi.Audience + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (method == HttpMethod.Post)
            req.Content = JsonContent.Create(body ?? new { });
        Interlocked.Increment(ref _apiRequests);
        return await Send(req);
    }
    private async Task<JsonElement> PostToken(Dictionary<string,string> form) {
        using var req = new HttpRequestMessage(HttpMethod.Post,TeslaApi.TokenEndpoint) {
            Content = new FormUrlEncodedContent(form)
        };
        try { return await Send(req, tokenEndpoint: true); }
        catch (ReLoginError) when (form["grant_type"] != "refresh_token") {
            throw new ServiceError(L10n.Get("auth_rejected"),401);
        }
    }
    internal void CountFleetRequest() => Interlocked.Increment(ref _apiRequests);
    private async Task<JsonElement> Send(HttpRequestMessage req,bool tokenEndpoint = false) {
        HttpResponseMessage response;
        try { response = await _http.SendAsync(req); }
        catch (HttpRequestException) { throw new ServiceError(L10n.Get("api_unreachable"),503); }
        catch (TaskCanceledException) { throw new ServiceError(L10n.Get("api_timeout"),504); }
        using(response) {
            int status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) {
                if(status==400 && !tokenEndpoint)
                    ReportBadRequest("Fleet API",req.RequestUri?.AbsolutePath.Split('/').FirstOrDefault(ValidVin));
                if(tokenEndpoint && status is 400 or 401) {
                    // Inspect only the OAuth error code, not the response text.
                    var parsed = await TryJson(response);
                    var error = Text(parsed,"error");
                    if (status == 401 || error is "invalid_grant" or "login_required") throw new ReLoginError();
                }
                string message = status switch {
                    401 => L10n.Get("api_unauthorized"),
                    402 => L10n.Get("api_payment"),
                    403 => L10n.Get("api_permission"),
                    404 => L10n.Get("api_not_found"),
                    408 => L10n.Get("api_vehicle_unreachable"),
                    412 => L10n.Get("api_precondition"),
                    429 => L10n.Get("api_rate_limit"),
                    _ => L10n.Get("api_http_error",status)
                };
                throw new ServiceError(message,status is >=400 and <500 ? status : 502);
            }
            var json = await TryJson(response);
            if (json.ValueKind != JsonValueKind.Object)
                throw new ServiceError(L10n.Get("api_invalid_response"),502);
            return json;
        }
    }
    private static async Task<JsonElement> TryJson(HttpResponseMessage response) {
        try {
            // HTTP response bodies are intentionally never logged.
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.Clone();
        } catch(JsonException) { return default; }
    }
    private static string Text(JsonElement json,string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key,out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private sealed class ReLoginError : Exception { }
}
public sealed class TokenRefreshWorker(TeslaClient service,ILogger<TokenRefreshWorker> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while(await timer.WaitForNextTickAsync(stoppingToken)) {
            try { await service.RefreshIfDue(); }
            catch(ServiceError e) { logger.LogWarning("Automatic token refresh: HTTP {Status}",e.Status); }
            catch(Exception) { logger.LogWarning("Automatic token refresh failed."); }
        }
    }
}

public sealed class VehiclePollWorker(TeslaClient service,ILogger<VehiclePollWorker> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while(await timer.WaitForNextTickAsync(stoppingToken)) {
            try { await service.PollIfDue(stoppingToken); }
            catch(Exception) { logger.LogWarning("Automatic vehicle polling failed."); }
        }
    }
}
