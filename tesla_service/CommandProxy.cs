using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

public interface ICommandProxy {
    bool Ready { get; }
    Task<JsonElement> Post(string path, object body);
}

public sealed class CommandProxy(TeslaClient tesla,TeslaOptions options,ILogger<CommandProxy> logger) : BackgroundService, ICommandProxy {
    public const string UpstreamVersion = "0.4.1";
    private readonly object _gate = new();
    private Process? _process;
    private HttpClient? _http;
    public bool Ready { get { lock (_gate) return _http is not null && _process is { HasExited:false }; } }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        if (!options.Configured) return;
        // The bundled signer and private key permissions require a Unix host.
        if (OperatingSystem.IsWindows()) {
            logger.LogWarning("The bundled Tesla command proxy is unavailable on Windows.");
            return;
        }
        var folder = Directory.CreateTempSubdirectory("tesla-sign-").FullName;
        try {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=localhost",key,HashAlgorithmName.SHA256);
            var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("localhost"); san.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(san.Build());
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddYears(5));
            var certPath=Path.Combine(folder,"tls.crt"); var tlsKey=Path.Combine(folder,"tls.key");
            var commandKey=Path.Combine(folder,"command.key");
            File.WriteAllText(certPath,certificate.ExportCertificatePem());
            File.WriteAllText(tlsKey,key.ExportECPrivateKeyPem());
            File.WriteAllText(commandKey,tesla.CommandKeyPem());
            foreach (var path in new[]{certPath,tlsKey,commandKey})
                File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            var pin=certificate.GetCertHash(HashAlgorithmName.SHA256);
            using var handler=new HttpClientHandler {
                AllowAutoRedirect=false,
                UseProxy=false,
                ServerCertificateCustomValidationCallback=(_,cert,_,_) =>
                    cert is not null && CryptographicOperations.FixedTimeEquals(pin,cert.GetCertHash(HashAlgorithmName.SHA256))
            };
            using var http=new HttpClient(handler){BaseAddress=new Uri("https://127.0.0.1:4443"),Timeout=TimeSpan.FromSeconds(35)};
            while (!stoppingToken.IsCancellationRequested) {
                try {
                    var start=new ProcessStartInfo("/usr/local/bin/tesla-http-proxy"){
                        UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
                    };
                    start.Environment["TESLA_HTTP_PROXY_HOST"]="127.0.0.1";
                    start.Environment["TESLA_HTTP_PROXY_PORT"]="4443";
                    start.Environment["TESLA_HTTP_PROXY_TLS_CERT"]=certPath;
                    start.Environment["TESLA_HTTP_PROXY_TLS_KEY"]=tlsKey;
                    start.Environment["TESLA_KEY_FILE"]=commandKey;
                    start.Environment["TESLA_HTTP_PROXY_TIMEOUT"]="25s";
                    start.Environment["TESLA_VERBOSE"]="false";
                    using var proc=Process.Start(start) ?? throw new InvalidOperationException();
                    // Drain SDK output without forwarding URLs, VINs or payloads into logs.
                    proc.OutputDataReceived+=(_,_)=>{}; proc.ErrorDataReceived+=(_,_)=>{};
                    proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                    lock (_gate) {_process=proc;_http=http;}
                    try { await proc.WaitForExitAsync(stoppingToken); }
                    finally {
                        lock (_gate) {_process=null;_http=null;}
                        if (!proc.HasExited) {proc.Kill(entireProcessTree:true);await proc.WaitForExitAsync();}
                    }
                } catch (OperationCanceledException) when(stoppingToken.IsCancellationRequested) {break;}
                  catch (Exception) {logger.LogWarning("Tesla command proxy unavailable; retry in 15 seconds.");}
                if (!stoppingToken.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);
            }
        } catch (OperationCanceledException) when(stoppingToken.IsCancellationRequested) {}
          catch (Exception) {logger.LogError("Tesla command proxy initialization failed.");}
        finally {Directory.Delete(folder,true);}
    }
    // Tesla proxy v0.4.1 can return vehicle rejections in response.reason even on HTTP 500.
    // Never echo arbitrary payloads, identifiers, URLs or credentials to HA/MQTT.
    internal static string FailureKey(int status, string body) {
        bool vehicle=false;
        try {
            using var doc=JsonDocument.Parse(body);
            var root=doc.RootElement;
            static string Field(JsonElement obj,string key) =>
                obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(key,out var v) &&
                v.ValueKind==JsonValueKind.String ? v.GetString() ?? "" : "";
            string reason=root.ValueKind==JsonValueKind.Object && root.TryGetProperty("response",out var r)
                ? Field(r,"reason") : "";
            vehicle=!string.IsNullOrWhiteSpace(reason);
            body=vehicle ? reason : Field(root,"error")+" "+Field(root,"error_description");
        } catch(JsonException) { /* Plain text is classified locally only. */ }
        var text=body.ToLowerInvariant().Replace('_',' ').Replace('-',' ');
        bool Has(params string[] values)=>values.Any(v=>text.Contains(v,StringComparison.Ordinal));
        if(Has("not in whitelist","unknown key","key not authorized","invalid signature","invalidsignature","unknown issuer","not paired"))return "key";
        if(Has("low battery","battery too low","low soc","insufficient charge","low power mode"))return "battery";
        if(Has("asleep","vehicle offline","vehicle unavailable","vehicle is offline","vehicle not online") || status==408)return "offline";
        if(Has("deadline exceeded","timeout","timed out"))return "timeout";
        if(Has("insufficient scope","unauthorized","access token","forbidden") || status is 401 or 403)return "access";
        if(Has("rate limit","too many requests") || status==429)return "limit";
        if(Has("not supported","unsupported","not implemented"))return "unsupported";
        if(Has("invalid parameter","invalid field","invalid argument"))return "parameters";
        if(Has("handshake","start session","session info"))return "session";
        return vehicle ? "vehicle" : "unknown";
    }
    public async Task<JsonElement> Post(string path,object body) {
        HttpClient http;
        lock (_gate) http=_http ?? throw new ServiceError(L10n.Get("signer_not_ready"),503);
        using var req=new HttpRequestMessage(HttpMethod.Post,path) {Content=JsonContent.Create(body)};
        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",await tesla.AccessToken());
        tesla.CountFleetRequest();
        return await SendAsync(http,req);
    }

    internal static async Task<JsonElement> SendAsync(HttpClient http,HttpRequestMessage req) {
        try {
            using var response=await http.SendAsync(req);
            var statusCode=(int)response.StatusCode;
            if (!response.IsSuccessStatusCode) {
                var cause=FailureKey(statusCode,await response.Content.ReadAsStringAsync());
                throw new ServiceError(L10n.Get("command_http_error",statusCode,L10n.Get("proxy_cause_"+cause)),
                    statusCode is >=400 and <500?statusCode:502);
            }
            var body=await response.Content.ReadAsStringAsync();
            using var doc=JsonDocument.Parse(body);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)
                throw new ServiceError(L10n.Get("signer_invalid_response"),502);
            if (doc.RootElement.TryGetProperty("response",out var result) && result.ValueKind==JsonValueKind.Object &&
                result.TryGetProperty("result",out var ok) && ok.ValueKind==JsonValueKind.False) {
                // A rejection can contain identifiers even when the HTTP status is 200.
                var cause=FailureKey(statusCode,body);
                throw new ServiceError(L10n.Get("command_rejected",": "+L10n.Get("proxy_cause_"+cause)),409);
            }
            return doc.RootElement.Clone();
        } catch (HttpRequestException) {throw new ServiceError(L10n.Get("signer_unreachable"),503);}
          catch (TaskCanceledException) {throw new ServiceError(L10n.Get("command_timeout"),504);}
          catch (JsonException) {throw new ServiceError(L10n.Get("signer_invalid_response"),502);}
    }
}
