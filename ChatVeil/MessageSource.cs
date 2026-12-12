using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Lumina.Text.ReadOnly;

namespace ChatVeil;

// Display hints only. Dalamud's queue does not retain the calling plugin.
// Attribution must never decide whether a message is hidden from the game.
internal static partial class MessageSource
{
    private const int MaxNameLength = 64;

    public static (string? Name, string Body) Identify(string text, string sender,
        ReadOnlySeString original, IReadOnlyDictionary<string, string> names)
    {
        var start = text.AsSpan().TrimStart(' ');
        if (start.Length is > 0 and <= 256 && start[0] is 'D' or '달' or '》' && Welcome().IsMatch(start))
            return ("Dalamud", text);

        var link = LinkName(original, names);
        var from = Known(sender.Trim(' '), names);
        var (prefix, tag, consumed) = Prefix(start, names);
        // A link may point to another plugin. Do not pick a winner between conflicting identities.
        if (Conflict(link, from) || Conflict(link, prefix) || Conflict(prefix, from))
            return (null, text);

        var name = link ?? prefix ?? from ?? tag;
        if (name == null || !string.Equals(name, prefix ?? tag, StringComparison.OrdinalIgnoreCase))
            return (name, text);

        var rest = start[consumed..].TrimStart(' ');
        return (name, rest.IsWhiteSpace() ? text : rest.ToString());
    }

    private static bool Conflict(string? left, string? right) =>
        left != null && right != null && !string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string? LinkName(ReadOnlySeString original, IReadOnlyDictionary<string, string> names)
    {
        if (original.IsEmpty || original.ByteLength > 65536) return null;
        string? result = null;
        try
        {
            // Decode through the same SeString reader that consumes game chat.
            // Plain messages need no second parse; 0x02 opens a payload.
            var data = original.Data.Span;
            if (data.IndexOf((byte)2) < 0) return null;
            foreach (var payload in SeString.Parse(data).Payloads)
            {
                if (payload is not DalamudLinkPayload link) continue;
                if (!Safe(link.Plugin)) return null;
                var next = Known(link.Plugin, names) ?? link.Plugin;
                if (Conflict(result, next)) return null;
                result = next;
            }
        }
        catch (Exception)
        {
            // Corrupt link metadata should not discard otherwise readable chat text.
            return null;
        }
        return result;
    }

    private static (string? Known, string? Tag, int Consumed) Prefix(ReadOnlySpan<char> start,
        IReadOnlyDictionary<string, string> names)
    {
        if (start.IsEmpty) return default;
        var close = start[0] switch { '[' => ']', '【' => '】', '［' => '］', _ => '\0' };
        var head = start[..Math.Min(start.Length, MaxNameLength + 2)];
        var end = close == '\0' ? head.IndexOfAny(':', '：', '·') : head.IndexOf(close);
        if (end <= 0) return default;
        var candidate = head[(close == '\0' ? 0 : 1)..end].Trim(' ').ToString();
        var known = Known(candidate, names);
        if (known != null) return (known, null, end + 1);

        // Print(message, messageTag) also allows short aliases absent from the installed catalog.
        if (close == '\0' || !Safe(candidate) || candidate.AsSpan().IndexOfAny(':', '：', '/') >= 0) return default;
        return candidate.ToUpperInvariant() switch
        {
            "INFO" or "DEBUG" or "WARN" or "WARNING" or "ERROR" or "TRACE" or "FATAL" or
            "NOTICE" or "SYSTEM" or "OK" or "SUCCESS" or "FAIL" or "FAILED" or "UNKNOWN" or
            "情報" or "警告" or "エラー" or "通知" or "注意" or "错误" or "錯誤" or "오류" => default,
            _ => (null, candidate, end + 1),
        };
    }

    private static string? Known(string value, IReadOnlyDictionary<string, string> names)
    {
        if (!Safe(value)) return null;
        if (value.Equals("Dalamud", StringComparison.OrdinalIgnoreCase)) return "Dalamud";
        if (value.Equals("XIVLauncher", StringComparison.OrdinalIgnoreCase)) return "XIVLauncher";
        return names.TryGetValue(value, out var display) && Safe(display) ? display : null;
    }

    private static bool Safe(string? name)
    {
        if (name is not { Length: > 0 and <= MaxNameLength } || name.Contains("##", StringComparison.Ordinal))
            return false;
        var letter = false;
        foreach (var c in name)
        {
            if (c is '[' or ']' or '【' or '】' or '［' or '］' or '<' or '>' ||
                char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or
                    UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate)
                return false;
            letter |= char.IsLetter(c);
        }
        return letter;
    }

    // Startup summaries and individual plugin-load notices are printed by Dalamud itself.
    private const string Version = @"[0-9]+(?:\.[0-9]+){2,3}(?:[-+][a-zA-Z0-9.-]+)?";
    [GeneratedRegex(@"\A(?:(?:Dalamud|달라무드) " + Version +
        @" (?:loaded\.|initialisé\.|已加载。|준비됨\.) (?:[0-9]+(?: plugin\(s\) loaded\.| Plugin\(s\) geladen\.| plugin\(s\) chargé\(s\)\.|個のプラグインが読み込まれました。|개의 플러그인이 로드되었습니다\.)|已加载 [0-9]+ 个插件。|已加載 [0-9]+ 個插件。)" +
        @"|》 [^\r\n]+ v" + Version + @" (?:loaded\.|geladen\.|initialisé\.|がロードされました。|로드됨\.|已加载。|已加載))\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Welcome();
}
