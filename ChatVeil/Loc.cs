using System.Text.Json;
using Dalamud.Game;
using Roxyz0501.Dalamud.CommonUi;

namespace ChatVeil;

internal static class Loc
{
    // Keep the resource columns in the canonical seven-language order.
    internal static readonly string[] Codes = ["ja", "en", "de", "fr", "ko", "zh-Hans", "zh-Hant"];
    internal static readonly IReadOnlyDictionary<string, string[]> Messages = Load();

    private static Dictionary<string, string[]> Load()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("ChatVeil.Locales.json")
            ?? throw new InvalidDataException("Missing Chat Veil language resources.");
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(stream)
            ?? throw new InvalidDataException("Empty Chat Veil language resources.");
    }

    public static string FontText => string.Concat(Messages.Values.SelectMany(row => row))
        + string.Concat(StandardPluginTabs.Languages.Select(lang => lang.SelfName))
        + string.Concat(Codes.Select(StandardPluginInfo.Title))
        + string.Concat(Codes.Select(Plugin.CommandTab.GetFontText));

    public static string Get(string? code, string key)
    {
        if (!Messages.TryGetValue(key, out var translations)) return key;
        int index = Array.IndexOf(Codes, code);
        if ((uint)index < translations.Length && !string.IsNullOrWhiteSpace(translations[index]))
            return translations[index];
        return translations.Length > 1 && !string.IsNullOrWhiteSpace(translations[1]) ? translations[1] : key;
    }

    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var parts = code.Trim().Replace('_', '-').ToLowerInvariant().Split('-');
        if (parts[0] != "zh")
            return parts[0] is "ja" or "en" or "de" or "fr" or "ko" ? parts[0] : null;
        if (parts.Length < 2) return null;
        return parts[1] switch
        {
            "hans" or "cn" or "sg" => "zh-Hans",
            "hant" or "tw" or "hk" or "mo" => "zh-Hant",
            _ => null,
        };
    }

    public static string Resolve(string? saved, ClientLanguage? game, string? ui) => Normalize(saved) ?? game switch
    {
        ClientLanguage.Japanese => "ja",
        ClientLanguage.English => "en",
        ClientLanguage.German => "de",
        ClientLanguage.French => "fr",
        _ => Normalize(ui) ?? "en",
    };
}
