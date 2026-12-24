using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

var dataDir = Environment.GetEnvironmentVariable("TESLA_DATA_DIR") ?? "/data";
Directory.CreateDirectory(dataDir);
var optionsPath = Path.Combine(dataDir, "options.json");
var options = File.Exists(optionsPath)
    ? JsonSerializer.Deserialize<TeslaOptions>(File.ReadAllText(optionsPath)) ?? new()
    : new TeslaOptions();

L10n.Initialize(options.UiLanguage);

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);
builder.WebHost.ConfigureKestrel(k => {
    k.ListenAnyIP(8099);
    k.ListenAnyIP(8100);
    k.Limits.MaxRequestBodySize = 16384;
    k.Limits.MaxRequestLineSize = 16384;
});
var keysDir = Directory.CreateDirectory(Path.Combine(dataDir, "tesla_keys"));
if (OperatingSystem.IsLinux())
    File.SetUnixFileMode(keysDir.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
builder.Services.AddDataProtection().SetApplicationName("TeslaService")
    .PersistKeysToFileSystem(keysDir);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(new StorageLocation(dataDir));
builder.Services.AddSingleton<SecureStore>();
builder.Services.AddSingleton<TelemetryProfilesStore>();
builder.Services.AddSingleton<TeslaClient>();
builder.Services.AddHostedService<TokenRefreshWorker>();
builder.Services.AddHostedService<VehiclePollWorker>();
builder.Services.AddSingleton<CommandProxy>();
builder.Services.AddSingleton<ICommandProxy>(sp=>sp.GetRequiredService<CommandProxy>());
builder.Services.AddHostedService<CommandProxy>(sp=>sp.GetRequiredService<CommandProxy>());
builder.Services.AddSingleton<VehicleOperations>();
builder.Services.AddSingleton<MqttBridge>();
builder.Services.AddHostedService<MqttBridge>(sp=>sp.GetRequiredService<MqttBridge>());
var app = builder.Build();

// Separate public callback listener from the authenticated HA ingress listener.
app.Use(async (ctx, next) => {
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Tesla-Service-Version"] = ServiceStatusPage.Version;
    bool publicKeyRequest = false;
    bool publicHealthRequest = false;
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (ctx.Connection.LocalPort == 8100) {
        ctx.Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
        bool callback = ctx.Request.Path == "/oauth/callback" &&
            HttpMethods.IsGet(ctx.Request.Method);
        publicKeyRequest = string.Equals(ctx.Request.Path.Value,
            "/.well-known/appspecific/com.tesla.3p.public-key.pem", StringComparison.Ordinal) &&
            (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method));
        publicHealthRequest = (ctx.Request.Path == "/" || ctx.Request.Path == "/status" || ctx.Request.Path == "/health") &&
            (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method));
        if (!callback && !publicKeyRequest && !publicHealthRequest) {
            ctx.Response.StatusCode = 404;
            return;
        }
    } else {
        var peer = ctx.Connection.RemoteIpAddress;
        if (ctx.Connection.LocalPort != 8099 || peer is null ||
            !peer.MapToIPv4().Equals(IPAddress.Parse("172.30.32.2"))) {
            ctx.Response.StatusCode = 403;
            return;
        }
        ctx.Response.Headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; frame-ancestors 'self'; base-uri 'none'; object-src 'none'";
        if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Headers["X-Tesla-Service"] != "1") {
            ctx.Response.StatusCode = 403;
            return;
        }
        if (ctx.Request.Path == "/oauth/callback") {
            ctx.Response.StatusCode = 404;
            return;
        }
    }
    try {
        // Public liveness and build catalogue, with no vehicle/account data.
        if (publicHealthRequest) {
            await ServiceStatusPage.WriteAsync(ctx);
            return;
        }
        // Serve the exact public PEM path before static file middleware and routing.
        if (publicKeyRequest) {
            var service = ctx.RequestServices.GetRequiredService<TeslaClient>();
            var bytes = System.Text.Encoding.ASCII.GetBytes(service.PublicKey().TrimEnd() + "\n");
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/x-pem-file";
            ctx.Response.ContentLength = bytes.Length;
            if (!HttpMethods.IsHead(ctx.Request.Method))
                await ctx.Response.Body.WriteAsync(bytes.AsMemory(), ctx.RequestAborted);
            return;
        }
        await next(ctx);
    }
    catch (ServiceError e) {
        if (ctx.Response.HasStarted) throw;
        ctx.Response.StatusCode = e.Status;
        await ctx.Response.WriteAsJsonAsync(new { error = e.Message });
    }
    catch (Exception) {
        if (ctx.Response.HasStarted) throw;
        // Never place request URLs, OAuth codes, secrets or token response bodies in logs.
        app.Logger.LogError("Tesla Service request failed (details suppressed).");
        ctx.Response.StatusCode = 500;
        await ctx.Response.WriteAsJsonAsync(new { error = L10n.Get("internal_error") });
    }
});

// UI resources ship inside the assembly, never from a leftover wwwroot directory.
UiAssets.Map(app);
app.MapGet("/api/status", (TeslaClient service) => service.Status());
app.MapGet("/api/public-key", (TeslaClient service) =>
    Results.File(System.Text.Encoding.ASCII.GetBytes(service.PublicKey()),
        "application/x-pem-file", "com.tesla.3p.public-key.pem"));
app.MapPost("/api/register", async (TeslaClient service) => await service.RegisterPartner());
app.MapPost("/api/auth/start", (TeslaClient service) => new { url = service.BeginLogin() });
app.MapPost("/api/auth/refresh", async (TeslaClient service) => {
    await service.AccessToken(force: true);
    return service.Status();
});
app.MapGet("/oauth/callback", async (HttpContext ctx, TeslaClient service) => {
    try {
        await service.CompleteLogin(ctx.Request.Query["state"].ToString(),
            ctx.Request.Query["code"].ToString(), ctx.Request.Query["error"].ToString());
        return Results.Content(L10n.RenderHtml("<!doctype html><meta charset=utf-8><title>Tesla Service</title><h1>[[loc:auth_success]]</h1><p>[[loc:callback_success_body]]</p>"),
            "text/html; charset=utf-8");
    } catch (ServiceError e) {
        return Results.Content(L10n.RenderHtml("<!doctype html><meta charset=utf-8><title>Tesla Service</title><h1>[[loc:callback_failed]]</h1><p>" +
            WebUtility.HtmlEncode(e.Message) + "</p><p>[[loc:callback_retry]]</p>"),
            "text/html; charset=utf-8", statusCode:e.Status);
    }
});
app.MapPost("/api/vehicles", async (TeslaClient service) => await service.ListVehicles());
app.MapGet("/api/vehicles/{vin}/cache", (string vin, TeslaClient service) => service.LocalCache(vin));
app.MapPost("/api/vehicles/{vin}/fetch", async (string vin, TeslaClient service) =>
    await service.FetchCachedVehicle(vin));
app.MapPost("/api/vehicles/{vin}/live", async (string vin, string? block, TeslaClient service) => await service.FetchLiveVehicle(vin, block));
app.MapPost("/api/vehicles/{vin}/status", async (string vin, TeslaClient service) => await service.VehicleStatus(vin));
app.MapPost("/api/vehicles/{vin}/wake", async (string vin, TeslaClient service) => await service.WakeVehicle(vin));
app.MapPost("/api/poll", (PollPlan plan, TeslaClient service) => service.ConfigurePolling(plan));
app.MapGet("/api/profiles",(TelemetryProfilesStore profiles)=>profiles.Available);
app.MapGet("/api/profiles/saved",(string model,TelemetryProfilesStore profiles)=>profiles.Saved(model));
app.MapPost("/api/profiles/save",(ProfileRequest request,TelemetryProfilesStore profiles)=>{
    profiles.Change(request,false);
    return profiles.Saved(request.Model);
});
app.MapPost("/api/profiles/delete",(ProfileRequest request,TelemetryProfilesStore profiles)=>{
    profiles.Change(request,true);
    return profiles.Saved(request.Model);
});
app.MapGet("/api/capabilities",(VehicleOperations service)=>service.Capabilities());
app.MapGet("/api/mqtt/status",(MqttBridge bridge)=>bridge.Status());
app.MapGet("/api/vehicles/{vin}/detail/{name}",async(string vin,string name,string? itemId,int? page,VehicleOperations service)=>await service.Read(vin,name,itemId,page));
app.MapPost("/api/vehicles/{vin}/fleet-status",async(string vin,VehicleOperations service)=>await service.FleetStatus(vin));
app.MapPost("/api/vehicles/{vin}/commands/{command}",async(string vin,string command,VehicleCommandRequest request,VehicleOperations service)=>await service.Command(vin,command,request));
app.MapPost("/api/vehicles/{vin}/telemetry/configure",async(string vin,TelemetryRequest request,VehicleOperations service)=>await service.ConfigureTelemetry(vin,request));
app.MapPost("/api/vehicles/{vin}/telemetry/delete",async(string vin,TelemetryRequest request,VehicleOperations service)=>await service.DeleteTelemetry(vin,request.Confirmed));
app.Run();
