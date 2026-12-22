using System.Text;

internal static class UiAssets
{
    public static void Map(WebApplication app)
    {
        var version = ServiceStatusPage.Version;
        var htmlTemplate = EmbeddedAssets.Read("TeslaUi.html");
        var script = EmbeddedAssets.Read("TeslaUi.js");
        var style = EmbeddedAssets.Read("TeslaUi.css");
        if (!Encoding.UTF8.GetString(htmlTemplate).Contains($"name=\"tesla-ui-version\" content=\"{version}\"", StringComparison.Ordinal) ||
            !Encoding.UTF8.GetString(script).Contains($"const UI_VERSION=\"{version}\";", StringComparison.Ordinal))
            throw new InvalidOperationException("Tesla Service UI assets do not match the assembly version.");

        var html = Encoding.UTF8.GetBytes(L10n.RenderHtml(Encoding.UTF8.GetString(htmlTemplate)));
        var translations = Encoding.UTF8.GetBytes(L10n.JavaScript());
        app.MapGet($"/tesla-resources-{version}.js", () => Results.Bytes(translations, "text/javascript; charset=utf-8"));
        app.MapGet("/", () => Results.Bytes(html, "text/html; charset=utf-8"));
        app.MapGet("/index.html", () => Results.Bytes(html, "text/html; charset=utf-8"));
        app.MapGet($"/tesla-ui-{version}.js", () => Results.Bytes(script, "text/javascript; charset=utf-8"));
        app.MapGet($"/tesla-ui-{version}.css", () => Results.Bytes(style, "text/css; charset=utf-8"));
        app.Logger.LogInformation("Tesla Service UI and backend release {Version} loaded.", version);
    }

}
