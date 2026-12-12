using System;
using System.Collections.Generic;
using Dalamud.Utility;
using Lumina.Text;
using Lumina.Text.ReadOnly;

namespace ChatVeil;

internal static class SourceTests
{
    public static int Run()
    {
        var count = 0;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ExampleTools"] = "Example Tools",
            ["Example Tools"] = "Example Tools",
            ["Another"] = "Another",
            ["Invalid"] = "Unsafe##Label",
        };
        void Check(string text, string? expectedName, string? expectedBody = null,
            string sender = "", ReadOnlySeString original = default)
        {
            var (name, body) = MessageSource.Identify(text, sender, original, names);
            if (name != expectedName || body != (expectedBody ?? text))
                throw new InvalidOperationException($"Source test {count + 1}: got '{name}' and '{body}'");
            count++;
        }

        static ReadOnlySeString Links(params string[] plugins)
        {
            var builder = new SeStringBuilder();
            foreach (var plugin in plugins)
                builder.PushDalamudLink(123u, plugin, 0, 0, "").Append("Open").PopLink();
            return builder.ToReadOnlySeString();
        }

        Check("ready", null);
        Check("ready", null, sender: "Unrecognized Sender");
        Check("ready", "Example Tools", sender: "exampletools");
        Check("[ExampleTools] ready", "Example Tools", "ready");
        Check("[example tools] ready", "Example Tools", "ready");
        Check("  [Dalamud]   ready", "Dalamud", "ready");
        Check("【XIVLauncher】更新", "XIVLauncher", "更新");
        Check("［短縮名］動作中", "短縮名", "動作中");
        Check("[Alias] message", "Alias", "message");
        Check("[ExampleTools]", "Example Tools");
        Check("ExampleTools: a:b", "Example Tools", "a:b");
        Check("Example Tools：完了", "Example Tools", "完了");
        Check("Example Tools · complete", "Example Tools", "complete");
        Check("Something: complete", null);
        Check("prefix [ExampleTools] ready", null);
        Check("[ExampleTools] ready", null, sender: "Another");
        Check("[INFO] ready", "Example Tools", sender: "ExampleTools");
        Check("[warn] message", null);
        Check("[12:34] message", null);
        Check("[123] message", null);
        Check("[] message", null);
        Check("[[Abc]] message", null);
        Check("[Abc##hidden] message", null);
        Check("[Abc\nDef] message", null);
        Check("[Abc\u202eDef] message", null);
        Check("[" + new string('x', 65) + "] message", null);
        Check("ready", null, sender: "Invalid");
        Check("Open", "Example Tools", original: Links("ExampleTools"));
        Check("Open", "Unlisted", original: Links("Unlisted"));
        Check("Open", "Dalamud", original: Links("Dalamud"));
        Check("[ExampleTools] Open", "Example Tools", "Open", original: Links("ExampleTools"));
        Check("[Alias] Open", "Example Tools", original: Links("ExampleTools"));
        Check("[Another] Open", null, original: Links("ExampleTools"));
        Check("OpenOpen", "Example Tools", original: Links("ExampleTools", "ExampleTools"));
        Check("OpenOpen", null, original: Links("ExampleTools", "Another"));
        Check("Open", null, original: Links("Bad##Name"));
        Check("Open", null, original: Links(new string('x', 65)));
        Check("Open", null, original: new ReadOnlySeString(new byte[] { 2, 39, 9, 1, 3 }));

        Check("Dalamud 15.0.4.2 loaded. 9 plugin(s) loaded.", "Dalamud");
        Check("Dalamud 15.0.4.2 loaded. 3個のプラグインが読み込まれました。", "Dalamud");
        Check("Dalamud 15.0.4.2 loaded. 9 Plugin(s) geladen.", "Dalamud");
        Check("Dalamud 15.0.4.2 initialisé. 9 plugin(s) chargé(s).", "Dalamud");
        Check("달라무드 15.0.4.2 준비됨. 9개의 플러그인이 로드되었습니다.", "Dalamud");
        Check("Dalamud 15.0.4.2 已加载。 已加载 9 个插件。", "Dalamud");
        Check("Dalamud 15.0.4.2 loaded. 已加載 9 個插件。", "Dalamud");
        Check("    》 Example Tools v1.0.0.0 がロードされました。", "Dalamud");
        Check("    》 Example Tools v1.0.0.0 loaded.", "Dalamud");
        Check("Dalamud 15.0.4.2 loaded. More details", null);
        Check("Dalamud is installed", null);
        Check("Example Tools v1.0.0.0 loaded.", null);
        return count;
    }
}
