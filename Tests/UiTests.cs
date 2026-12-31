using System.Reflection;
using ChatVeil;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Drawing.Imaging;

internal static unsafe class UiTests
{
    private static string? copied;

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Capture(void* data, byte* text) =>
        copied = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)text);

    private static T Stub<T>() where T : class => DispatchProxy.Create<T, Dummy>();
    public static int Run(string output)
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }
        Dummy.CacheDirectory = Directory.CreateDirectory(Path.Combine(output, "ui-" + Guid.NewGuid().ToString("N"))).FullName;
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.IniFilename = null;
        io.SetClipboardTextFn = (delegate* unmanaged[Cdecl]<void*, byte*, void>)&Capture;
        io.DisplaySize = new(1440, 900);
        io.DeltaTime = 1f / 60;
        io.ConfigInputTrickleEventQueue = false;
        LogLine[] sample =
        [
            new("18:04:02", "Dalamud", "プラグインを読み込みました。"),
            new("18:04:09", "Gil Ledger", "本日の取引履歴を更新しました。"),
            new("18:04:21", "Target Ledger", "ターゲットの記録を開始しました。"),
            new("18:04:36", "BGMPlayer", "次の曲を再生します。"),
            new("18:05:06", "Target Ledger", "ターゲットの記録を終了しました。経過時間 45 秒"),
            new("18:05:14", "Screenshot Sorter", "スクリーンショットを保存しました。"),
            new("18:05:26", null, "通知の送信先が設定されていません。", true)
        ];
        var glyphs = (Loc.FontText + string.Concat(sample.Select(x => x.Text)) + "…" +
            new string(Enumerable.Range(32, 95).Select(c => (char)c).ToArray())).ToGlyphRange();
        var asset = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
             "XIVLauncher/dalamudAssets/dev/UIRes/NotoSansCJK-Regular.ttc");
        fixed (ushort* ranges = glyphs)
        {
            io.Fonts.AddFontFromFileTTF(asset, 17, default, ranges);
        }
        var framework = Stub<IFramework>();
        using (var plugin = new Plugin(Stub<IDalamudPluginInterface>(), Stub<ICommandManager>(), framework,
            Stub<IChatGui>(), Stub<IClientState>(), Stub<IGameGui>(), Stub<IGameLifecycle>(), Stub<IPluginLog>()))
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            T Field<T>(string name) => (T)typeof(Plugin).GetField(name, flags)!.GetValue(plugin)!;
            var settings = Field<ConfigurationStore>("settings");
            var router = Field<ChatRouter>("router");
            var overlay = Field<LogOverlay>("overlay");
            var draw = (Action)Dummy.Events["Draw"]!;
            void Update() => Dummy.Events["Update"]!.DynamicInvoke(framework);
            void Frame() { ImGui.NewFrame(); draw(); ImGui.Render(); }
            void Click(float x, float y)
            {
                io.AddMousePosEvent(x, y); Frame(); Frame(); Frame(); io.AddMouseButtonEvent(0, true); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
            }
            void Command(string args) => Dummy.Commands["/chatveil"].Handler("/chatveil", args);
            Check(Dummy.Events["CheckMessageHandled"]?.Target == router, "Router subscribed");
            Check(settings.Value.Language == "ja" && router.Enabled && !overlay.Open, "Private by default");
            io.Fonts.Build();
            foreach (var font in Dummy.Fonts)
                foreach (var c in Loc.FontText.Distinct().Where(c => !char.IsControl(c)))
                    Check(font.FindGlyphNoFallback(c) != null, "Missing glyph " + c);
            var textures = new Dictionary<ulong, (nint, int, int)>();
            for (int i = 0; i < io.Fonts.Textures.Size; i++)
            {
                byte* pixels; int w = 0, h = 0, bpp = 0;
                io.Fonts.GetTexDataAsRGBA32(i, &pixels, &w, &h, &bpp);
                io.Fonts.SetTexID(i, new ImTextureID((ulong)i + 1));
                textures[(ulong)i + 1] = ((nint)pixels, w, h);
            }
            void Snapshot(string name)
            {
                var file = Path.Combine(output, name + ".bmp");
                Renderer.Render(ImGui.GetDrawData(), textures, file);
                using var bitmap = new Bitmap(file);
                using var area = bitmap.Clone(name.StartsWith("log-") ? new Rectangle(50, 50, 698, 342) : new Rectangle(50, 50, 720, 450), PixelFormat.Format24bppRgb);
                area.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            }
            Command(""); Check(overlay.Open, "Command open");
            Command(""); Check(!overlay.Open, "Command close");
            Command(" show "); Check(overlay.Open, "Command show");
            void Seed(IEnumerable<LogLine> items)
            {
                var queue = (Queue<LogLine>)typeof(ChatRouter).GetField("lines", flags)!.GetValue(router)!;
                queue.Clear();
                foreach (var line in items) queue.Enqueue(line);
                typeof(ChatRouter).GetField("revision", flags)!.SetValue(router, router.Revision + 1);
            }
            Frame(); Frame();
            Check(overlay.VisibleCount == 0 && ImGui.GetDrawData().TotalVtxCount > 0, "Empty log");
            Seed(sample); Frame(); Frame(); Frame();
            Check(overlay.VisibleCount == 7 && overlay.PaintedRows == 7, "All visible");
            Snapshot("log-overlay");
            Click(175, 356); Frame(); Snapshot("log-picker");
            Click(155, 520); Frame(); Frame();
            Check(overlay.VisibleCount == 2, "Filter by plugin");
            Click(175, 356); Frame();
            Click(155, 410); Frame(); Frame();
            Check(overlay.VisibleCount == 1, "Filter by unknown");
            overlay.Select(null);
            foreach (var code in Loc.Codes)
            {
                typeof(Plugin).GetField("code", flags)!.SetValue(plugin, code);
                Frame(); Frame();
                Check(overlay.VisibleCount == sample.Length && overlay.PaintedRows == sample.Length, "Overlay " + code);
                if (code == "de") Snapshot("log-de");
            }
            typeof(Plugin).GetField("code", flags)!.SetValue(plugin, "ja");
            var many = Enumerable.Range(0, 500).Select(i => new LogLine("00:00:00", "Example Tools", i + " test ## 50%")).ToArray();
            Seed(many); Frame(); Frame(); Frame();
            Check(overlay.VisibleCount == 500 && overlay.PaintedRows is > 0 and < 20 && overlay.Following, "Clipped to viewport");
            for (int i = 0; i < 40; i++) Frame();
            var startBytes = GC.GetAllocatedBytesForCurrentThread();
            var startTick = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 1000; i++) Frame();
            var us = System.Diagnostics.Stopwatch.GetElapsedTime(startTick).TotalMicroseconds / 1000;
            var perFrame = (GC.GetAllocatedBytesForCurrentThread() - startBytes) / 1000;
            Console.WriteLine($"500 rows, unchanged: {overlay.PaintedRows} painted, {us:F2} us, {perFrame} B/frame (test host)");
            io.AddMousePosEvent(300, 204); Frame();
            io.AddMouseWheelEvent(0, 3); Frame(); Frame();
            Check(!overlay.Following, "Wheel up suspends following");
            Seed(many.Skip(1).Append(sample[0])); Frame(); Frame();
            Check(!overlay.Following, "Reading position preserved on rotation");
            Click(607, 356); Frame();
            Check(overlay.Following, "Jump to latest");
            Seed([new LogLine("20:10:40", "Example name that needs clipping", new string('字', 180)), sample[0]]);
            Frame(); Frame();
            Check(overlay.VisibleCount == 2 && overlay.PaintedRows > 0, "Multi-line row");
            Click(711, 356); Frame();
            Check(router.Count == 0 && overlay.VisibleCount == 0, "Clear releases overlay content");
            Seed(sample); Frame(); Frame();
            var shots = Field<ScreenshotGuard>("shots");
            var now = Environment.TickCount64;
            Check(shots.Hide(true, now) && shots.Hide(false, now + 499) && !shots.Hide(false, now + 500), "Capture guard");
            shots.Hide(true, Environment.TickCount64 + 1000); Frame();
            Check(ImGui.GetDrawData().TotalVtxCount == 0 && overlay.Open && router.Count == 7, "SS concealment retains history");
            shots.Hide(true, Environment.TickCount64 - 1000);
            Frame(); Check(ImGui.GetDrawData().TotalVtxCount > 0, "SS resumes drawing");
            Click(671, 355); Frame();
            Check(Field<bool>("open") && ImGui.GetDrawData().TotalVtxCount > 0, "Settings button");
            Command("config"); Frame(); Frame();
            Dummy.Hidden = true; Frame(); Check(ImGui.GetDrawData().TotalVtxCount == 0, "Hidden UI");
            Dummy.Hidden = false; Dummy.Gpose = true; Frame(); Check(ImGui.GetDrawData().TotalVtxCount == 0, "Group pose");
            Dummy.Gpose = false; Command("hide"); Frame();
            Check(!overlay.Open && ImGui.GetDrawData().TotalVtxCount == 0, "Command hide conceals both");
            Command("clear"); Check(router.Count == 0, "Clear");
            Command("config");
            foreach (var language in Loc.Codes)
            {
                typeof(Plugin).GetField("code", flags)!.SetValue(plugin, language);
                Frame(); Frame();
                Check(ImGui.GetDrawData().TotalVtxCount > 0, "Native UI " + language);
                Snapshot(language);
            }
            typeof(Plugin).GetField("code", flags)!.SetValue(plugin, "ja");
            Frame(); Frame();
            Click(134, 103); Snapshot("commands");
            string[] inputs = ["/chatveil", "/chatveil show", "/chatveil hide", "/chatveil config", "/chatveil clear"];
            Seed(sample);
            for (int i = 0; i < inputs.Length; i++)
            {
                copied = null;
                Click(710, 150 + 21 * i);
                Check(copied == inputs[i], "Clipboard mismatch: " + inputs[i]);
                Check(!overlay.Open && Field<bool>("open") && router.Count == sample.Length, "Copy must not execute");
            }
            Command("clear");
            var table = Plugin.CommandTab;
            foreach (var language in Loc.Codes)
            {
                typeof(Plugin).GetField("code", flags)!.SetValue(plugin, language);
                Frame(); Frame();
                Snapshot("commands-" + language);
                var headers = (string[])table.GetType().GetField("syntaxHeaders", flags)!.GetValue(table)!;
                Check(headers.Length == 2 && headers[1].EndsWith(" 1"), "One subcommand column");
                Check((string?)table.GetType().GetField("layoutLanguage", flags)!.GetValue(table) == language,
                    "Command layout language " + language);
            }
            typeof(Plugin).GetField("code", flags)!.SetValue(plugin, "ja");
            Frame(); Frame();
            Click(205, 103); Snapshot("language");
            Click(270, 130);
            Snapshot("selector");
            Click(100, 180);
            Check(settings.Value.Language == "en" && Dummy.Commands["/chatveil"].HelpMessage == Loc.Get("en", "Command"),
                "Language selector updates UI and command help");
            Click(270, 130);
            Click(100, 158);
            Check(settings.Value.Language == "ja", "Return to Japanese");
            Click(240, 103); Snapshot("support");
            Click(82, 103);
            for (int i = 0; i < 100; i++) { Frame(); Update(); }
            Check(settings.Writes == 0 && Dummy.CatalogReads == 1, "No settings writes or repeated scans on view");
            Click(78, 160);
            Check(overlay.Open, "Open log button");
            Click(78, 160);
            Check(!overlay.Open, "Hide log button");
            Click(80, 207);
            Check(!router.Enabled && !settings.Value.Enabled, "Disable routing via settings");
            Click(80, 207);
            Check(router.Enabled && settings.Value.Enabled, "Enable routing via settings");
            Click(80, 234);
            Check(settings.Value.AutoShow, "Auto-show checkbox");
            Dummy.Events["Login"]!.DynamicInvoke();
            Check(overlay.Open && settings.Writes == 0, "Login preference");
            Seed(sample); Frame(); Frame();
            Dummy.Events["Logout"]!.DynamicInvoke(0, 0);
            Check(router.Count == 0 && overlay.VisibleCount == 0, "Logout releases all cached log content");
            Check(!overlay.Open && settings.Writes == 1, "Logout hides and saves");
            Command("hide");
            var update = Dummy.Events["Update"] as IFramework.OnUpdateDelegate;
            if (update is null) throw new InvalidOperationException("Missing update");
            for (int i = 0; i < 10000; i++) { update(framework); draw(); }
            long baseline = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) { update(framework); draw(); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - baseline;
            Console.WriteLine($"100000 hidden updates + draws: {allocated} allocated bytes.");
            Check(allocated == 0 && settings.Writes == 1, "Idle overhead");
            Dummy.Shutdown.Cancel();
            Dummy.Unloading.Cancel();
            Check(!router.Enabled && settings.Writes == 1, "Shutdown and unload");
        }
        Check(Dummy.Commands.Count == 0, "Command cleanup");
        Check(Dummy.Events.Values.All(e => e is null), "Event cleanup");
        ImGui.DestroyContext();
        foreach (var pin in Dummy.Pins) pin.Free();
        return checks;
    }
}
