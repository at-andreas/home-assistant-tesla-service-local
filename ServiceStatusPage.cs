using System.Net;
using System.Text;
using System.Text.Json;

public static class ServiceStatusPage {
    public static string Version { get; } =
        typeof(ServiceStatusPage).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    // This page reports local liveness and build capabilities only.
    // It deliberately has no dependency on TeslaClient, tokens or the vehicle store.
    public static async Task WriteAsync(HttpContext context) {
        bool json = context.Request.Path == "/health";
        if (!json) {
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
        }
        var body = json
            ? JsonSerializer.Serialize(new { status = "ok", version = Version })
            : RenderHtml();
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Response.ContentType = json ? "application/json; charset=utf-8" : "text/html; charset=utf-8";
        context.Response.ContentLength = bytes.Length;
        context.Response.StatusCode = 200;
        if (!HttpMethods.IsHead(context.Request.Method))
            await context.Response.Body.WriteAsync(bytes.AsMemory(),context.RequestAborted);
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string RenderHtml() {
        var rows = string.Join("\n", TeslaApi.Implemented.Select(endpoint =>
            $"<tr><td><span class=\"method\">{Encode(endpoint.Method)}</span> <code>{Encode(endpoint.Path)}</code></td>" +
            $"<td>{Encode(endpoint.Version)}</td><td>{Encode(endpoint.Description)}</td><td>{Encode(endpoint.Since)}</td></tr>"));

        var signals = string.Join("\n", TelemetryCatalog.Fields.Select(field =>
            $"<tr><td><code>{Encode(field.Name)}</code></td><td>{Encode(field.Category)}</td>" +
            $"<td>{Encode(field.Type)}</td><td><code>{Encode(field.Rest??"")}</code></td></tr>"));
        return L10n.RenderHtml($$"""
        <!doctype html>
        <html lang="[[loc:language_code]]">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>[[loc:status_page_title]]</title>
          <style>
            :root {color-scheme:dark;--bg:#111820;--card:#1b2731;--line:#334753;--ink:#edf3f6;--muted:#a9bac5;--accent:#77c8d3;--green:#8ce4b5}
            * {box-sizing:border-box} body {margin:0;background:var(--bg);color:var(--ink);font:15px/1.5 system-ui,sans-serif}
            main {max-width:980px;margin:0 auto;padding:32px 20px}
            header {display:flex;justify-content:space-between;align-items:center;gap:12px;margin-bottom:24px}
            h1 {font-size:28px;margin:0} h2 {font-size:18px;margin:0 0 14px} p {margin:4px 0;color:var(--muted)}
            .pill {color:var(--green);border:1px solid #47765f;background:#1a302b;padding:7px 12px;border-radius:20px;white-space:nowrap}
            .dot {display:inline-block;width:9px;height:9px;border-radius:50%;background:var(--green);margin-right:7px}
            section {background:var(--card);border:1px solid var(--line);border-radius:12px;padding:20px;margin-bottom:16px}
            .metrics {display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:16px}
            small {color:var(--muted);display:block;margin-bottom:4px} strong {font-size:20px}
            .scroll {overflow-x:auto} table {width:100%;border-collapse:collapse;text-align:left}
            th,td {padding:12px 10px;border-bottom:1px solid var(--line);vertical-align:top}
            th {color:var(--muted);font-size:12px;font-weight:600} tr:last-child td {border:0} code {font-size:12px;overflow-wrap:anywhere}
            .method {display:inline-block;color:var(--accent);font-size:11px;font-weight:700;min-width:36px}
            a {color:var(--accent)} .quiet {font-size:13px;color:var(--muted)}
            ul {padding-left:20px;margin:4px 0;color:var(--muted)}
            @media(max-width:600px){main{padding:18px 12px}section{padding:14px}h1{font-size:24px}th,td{padding:10px 6px} }
          </style>
        </head>
        <body><main>
          <header><div><h1>Tesla Service</h1><p>[[loc:status_page_subtitle]]</p></div><span class="pill"><span class="dot"></span>Online</span></header>
          <section><h2>[[loc:service]]</h2><div class="metrics">
            <div><small>[[loc:service_version]]</small><strong>{{Encode(Version)}}</strong></div>
            <div><small>Fleet API</small><strong>{{TeslaApi.FleetVersion}}</strong></div>
            <div><small>[[loc:oauth_endpoints]]</small><strong>{{TeslaApi.OAuthVersion}}</strong></div>
            <div><small>[[loc:region]]</small><strong>[[loc:europe]]</strong></div>
          </div><p class="quiet" style="margin-top:16px">[[loc:liveness_help]]</p></section>
          <section><h2>[[loc:implemented_endpoints]]</h2>
            <div class="scroll"><table><thead><tr><th>[[loc:endpoint]]</th><th>[[loc:api_version]]</th><th>[[loc:function]]</th><th>[[loc:since_release]]</th></tr></thead><tbody>
            {{rows}}
            </tbody></table></div>
            <p class="quiet">[[loc:api_catalog_help]]</p>
          </section>
          <section><h2>[[loc:telemetry_catalogue]] ({{TelemetryCatalog.Fields.Count}})</h2>
            <p class="quiet">[[loc:telemetry_catalogue_help]] <a href="{{Encode(TelemetryCatalog.Source)}}">[[loc:api_documentation]]</a> ({{Encode(TelemetryCatalog.Retrieved)}})</p>
            <details><summary>[[loc:telemetry_catalogue]]</summary><div class="scroll"><table>
              <thead><tr><th>Signal</th><th>Category</th><th>Type</th><th>REST field</th></tr></thead><tbody>{{signals}}</tbody>
            </table></div></details>
          </section>
          <section><h2>[[loc:components]]</h2>
            <div class="metrics">
              <div><small>Vehicle Command Proxy</small><strong>{{CommandProxy.UpstreamVersion}}</strong></div>
              <div><small>Remote Fleet Telemetry</small><strong>v0.9.4</strong></div>
              <div><small>MQTTnet</small><strong>5.2.0.1603</strong></div>
            </div><p class="quiet">[[loc:telemetry_status_help]]</p>
          </section>
          <footer class="quiet"><a href="/health">JSON-Health</a> · <a href="https://developer.tesla.com/docs/fleet-api">[[loc:api_documentation]]</a></footer>
        </main></body></html>
        """);
    }
}
