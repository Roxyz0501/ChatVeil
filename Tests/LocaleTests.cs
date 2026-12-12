using System.Text;
using Dalamud.Game;
using Roxyz0501.Dalamud.CommonUi;

namespace ChatVeil;

internal static class LocaleTests
{
    public static int Run()
    {
        var count = 0;
        void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            ++count;
        }

        string[] keys =
        [
            "Settings", "Language", "LanguageHelp", "Support", "SupportHeading", "SupportBody",
            "Recipient", "SupportButton", "ConfigSaveStopped", "ConfigRecovered", "ConfigDamaged",
            "ConfigSaveFailed", "ConfigUnsupported", "Command", "Enabled", "AutoShow", "FontSize",
            "Show", "Hide", "Clear", "Retry", "Count", "Empty", "Scope", "Capture", "Unsupported",
            "Stopped", "Unknown", "SourceHelp", "Latest", "All", "Source", "Live", "Title", "Active", "Inactive",
        ];
        Check(keys.ToHashSet(StringComparer.Ordinal).SetEquals(Loc.Messages.Keys), "Chat Veil translation keys");
        Check(Loc.Codes.SequenceEqual(StandardPluginTabs.Languages.Select(entry => entry.Code)), "Language order");
        var glyphs = Loc.FontText.ToHashSet();
        foreach (var (key, row) in Loc.Messages)
        {
            Check(row.Length == 7, key + " language count");
            for (int i = 0; i < row.Length; i++)
            {
                var code = Loc.Codes[i];
                var text = row[i];
                Check(!string.IsNullOrWhiteSpace(text) && text == Loc.Get(code, key), key + "/" + code);
                Check(CompositeFormat.Parse(text).MinimumArgumentCount == 0 && !text.Contains("##"), key + " format");
                Check(text.All(glyphs.Contains), key + " glyph set");
            }
            Check(Loc.Get("xx", key) == row[1], key + " English fallback");
        }

        foreach (var (code, name) in StandardPluginTabs.Languages)
        {
            Check(name.All(glyphs.Contains) && StandardPluginInfo.Title(code).All(glyphs.Contains), name);
            Check(Loc.Resolve(code, ClientLanguage.French, "de") == code, "Saved " + code);
            Check(Loc.Resolve(null, null, code) == code, "Dalamud " + code);
            Check(Loc.Get(code, "Recipient").Contains("Roxyz0501"), "Recipient " + code);
            foreach (string command in new[] { "config", "show", "hide", "clear" })
                Check(Loc.Get(code, "Command").Contains("/chatveil " + command), "Command " + command);
            var capture = Loc.Get(code, "Capture");
            Check(capture.Contains("Dalamud") && capture.Contains("/chatveil hide")
                && capture.LastIndexOf("/chatveil", StringComparison.Ordinal) > capture.IndexOf("/chatveil hide", StringComparison.Ordinal),
                "Overlay and hide/reopen commands " + code);
            Check(Loc.Get(code, "SourceHelp").Contains(Loc.Get(code, "Unknown")), "Unknown source badge " + code);
            Check(Loc.Get(code, "Scope").Contains("500"), "History limit " + code);
        }

        Check(Loc.Get("de", "_Debug") == "_Debug", "Missing resource fallback");
        Check(Loc.Resolve(null, ClientLanguage.Japanese, "en") == "ja", "Japanese game");
        Check(Loc.Resolve("Auto", ClientLanguage.English, "ja") == "en", "English game");
        Check(Loc.Resolve("", ClientLanguage.German, "fr") == "de", "German game");
        Check(Loc.Resolve("zh", ClientLanguage.French, "de") == "fr", "French game");
        Check(Loc.Resolve(null, (ClientLanguage)99, "KO-kr") == "ko", "Unknown game");
        Check(Loc.Resolve("xx", null, "zh") == "en" && Loc.Resolve(null, null, null) == "en", "Last fallback");
        (string? Input, string? Expected)[] examples =
        [
            (null, null), ("", null), ("Auto", null), ("zh", null), ("zh-XX", null), ("ja-JP", "ja"),
            ("EN_us", "en"), ("fr-CA", "fr"), ("de-DE", "de"), ("ko-KR", "ko"), ("zh-Hans-TW", "zh-Hans"),
            ("zh-Hant-CN", "zh-Hant"), ("zh-CN", "zh-Hans"), ("zh_SG", "zh-Hans"), ("zh-TW", "zh-Hant"),
            ("zh-HK", "zh-Hant"), ("zh-MO", "zh-Hant"),
        ];
        foreach (var (input, expected) in examples)
            Check(Loc.Normalize(input) == expected, "Locale " + input);

        int[] faceIndices = [0, 0, 0, 0, 1, 2, 3];
        Check(Loc.Codes.Select(LocalizedFonts.Face).SequenceEqual(faceIndices), "Noto CJK font faces");
        return count;
    }
}

