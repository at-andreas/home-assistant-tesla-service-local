using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class EmbeddedAssets
{
    public static byte[] Read(string name)
    {
        using var stream = typeof(EmbeddedAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded resource: {name}");
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }

    public static T ReadJson<T>(string name) => JsonSerializer.Deserialize<T>(Read(name))
        ?? throw new InvalidOperationException($"Invalid JSON resource: {name}");
}

internal static class L10n
{
    private static readonly Dictionary<string, string> English = EmbeddedAssets.ReadJson<Dictionary<string, string>>("resources-en.json");
    private static IReadOnlyDictionary<string, string> _strings = English;

    public static void Initialize(string language)
    {
        var selected = string.Equals(language, "de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        var localized = EmbeddedAssets.ReadJson<Dictionary<string, string>>($"resources-{selected}.json");
        if (!English.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(localized.Keys))
            throw new InvalidOperationException("Language resource keys do not match the English resource.");
        _strings = localized;
    }

    public static string Get(string key, params object[] args)
    {
        if (!_strings.TryGetValue(key, out var template))
            throw new InvalidOperationException($"Unknown translation key: {key}");
        return args.Length == 0 ? template : string.Format(CultureInfo.InvariantCulture, template, args);
    }

    public static string GetEnglish(string key) => English.TryGetValue(key, out var value)
        ? value : throw new InvalidOperationException($"Unknown translation key: {key}");

    public static string RenderHtml(string template) => Regex.Replace(template, @"\[\[loc:([a-z0-9_]+)\]\]",
        match => WebUtility.HtmlEncode(Get(match.Groups[1].Value)));

    public static string JavaScript() => "globalThis.TeslaResources = " + JsonSerializer.Serialize(_strings) + ";\n";
}

internal static class LegacyIds
{
    // These are externally visible compatibility identifiers, not translated display text.
    private static readonly Dictionary<string, Dictionary<string, string>> Ids =
        EmbeddedAssets.ReadJson<Dictionary<string, Dictionary<string, string>>>("legacy-entity-ids.json");
    public static string Suffix(string key) => Ids["suffixes"][key];
    public static string EntityId(string key) => Ids["entity_ids"][key];

    // Established topic/unique-ID suffixes remain stable across upgrades. New registry IDs are English.
    private static readonly Dictionary<string,string> EnglishSuffixes = Ids["suffixes"]
        .ToDictionary(entry => entry.Value, entry => entry.Key, StringComparer.Ordinal);
    public static string EnglishSuffix(string suffix) => suffix switch {
        "tpms_fl" => "tire_pressure_front_left",
        "tpms_fr" => "tire_pressure_front_right",
        "tpms_rl" => "tire_pressure_rear_left",
        "tpms_rr" => "tire_pressure_rear_right",
        _ => EnglishSuffixes.GetValueOrDefault(suffix, suffix)
    };
    public static string DefaultEntityId(string component,string prefix,string suffix) =>
        component + "." + prefix + "_" + EnglishSuffix(suffix);
}
