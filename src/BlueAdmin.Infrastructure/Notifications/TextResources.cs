using System.Collections.Frozen;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>Reads web/src/i18n/{lang}.json (embedded at build) so email and server text share the translations of the UI.</summary>
public sealed class TextResources : ITextResources
{
    private static readonly Lazy<FrozenDictionary<string, FrozenDictionary<string, string>>> All = new(Load);

    public string Get(string? locale, string key, IReadOnlyDictionary<string, string>? args = null)
    {
        var lang = (locale ?? "en").Split('-')[0].ToLowerInvariant();
        var table = All.Value.GetValueOrDefault(lang) ?? All.Value["en"];
        var text = table.GetValueOrDefault(key) ?? All.Value["en"].GetValueOrDefault(key) ?? key;
        if (args is null) return text;
        foreach (var (k, v) in args) text = text.Replace("{{" + k + "}}", v, StringComparison.Ordinal);
        return text;
    }

    private static FrozenDictionary<string, FrozenDictionary<string, string>> Load()
    {
        var asm = typeof(TextResources).Assembly;
        var result = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("i18n.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            using var doc = JsonDocument.Parse(stream);
            var flat = new Dictionary<string, string>(StringComparer.Ordinal);
            Flatten(doc.RootElement, "", flat);
            result[name["i18n.".Length..^".json".Length]] = flat.ToFrozenDictionary(StringComparer.Ordinal);
        }
        if (!result.ContainsKey("en")) throw new InvalidOperationException("Embedded i18n/en.json is missing.");
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void Flatten(JsonElement e, string prefix, Dictionary<string, string> into)
    {
        foreach (var p in e.EnumerateObject())
        {
            var key = prefix.Length == 0 ? p.Name : prefix + "." + p.Name;
            if (p.Value.ValueKind == JsonValueKind.Object) Flatten(p.Value, key, into);
            else if (p.Value.ValueKind == JsonValueKind.String) into[key] = p.Value.GetString()!;
        }
    }
}
