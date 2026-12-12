using System.Reflection;
using ChatVeil;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Drawing.Imaging;

internal static unsafe class UiTests
{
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
        io.DisplaySize = new(1440, 900);
        io.DeltaTime = 1f / 60;
        io.ConfigInputTrickleEventQueue = false;
        var framework = Stub<IFramework>();
        using (var plugin = new Plugin(Stub<IDalamudPluginInterface>(), Stub<ICommandManager>(), framework,
            Stub<IChatGui>(), Stub<IClientState>(), Stub<IGameGui>(), Stub<IGameLifecycle>(), Stub<IPluginLog>()))
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            T Field<T>(string name) => (T)typeof(Plugin).GetField(name, flags)!.GetValue(plugin)!;
            var settings = Field<ConfigurationStore>("settings");
            var router = Field<ChatRouter>("router");
            var host = Field<LogHost>("host");
            var draw = (Action)Dummy.Events["Draw"]!;
            void Update() => Dummy.Events["Update"]!.DynamicInvoke(framework);
            void Frame() { ImGui.NewFrame(); draw(); ImGui.Render(); }
            void Click(float x, float y)
            {
                io.AddMousePosEvent(x, y); Frame(); io.AddMouseButtonEvent(0, true); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
            }
            void Command(string args) => Dummy.Commands["/chatveil"].Handler("/chatveil", args);
            Check(Dummy.Events["CheckMessageHandled"]?.Target == router, "Router subscribed");
            Check(settings.Value.Language == "ja" && router.Enabled && !host.Requested, "Private by default");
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
                using var area = bitmap.Clone(new Rectangle(50, 50, 720, 450), PixelFormat.Format24bppRgb);
                area.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            }
            Command(""); Check(host.Requested, "Command open");
            Command(""); Check(!host.Requested, "Command close");
            Command(" show "); Check(host.Requested, "Command show");
            Command("config"); Frame(); Frame();
            Check(ImGui.GetDrawData().TotalVtxCount > 0, "Settings visible");
            Dummy.Hidden = true; Frame(); Check(ImGui.GetDrawData().TotalVtxCount == 0, "Hidden UI");
            Dummy.Hidden = false; Dummy.Gpose = true; Frame(); Check(ImGui.GetDrawData().TotalVtxCount == 0, "Group pose");
            Dummy.Gpose = false; Command("hide"); Frame();
            Check(!host.Requested && ImGui.GetDrawData().TotalVtxCount == 0, "Command hide conceals both");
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
            Click(134, 103); Snapshot("language");
            Click(270, 130);
            Snapshot("selector");
            Click(100, 180);
            Check(settings.Value.Language == "en" && Dummy.Commands["/chatveil"].HelpMessage == Loc.Get("en", "Command"),
                "Language selector updates UI and command help");
            Click(270, 130);
            Click(100, 158);
            Check(settings.Value.Language == "ja", "Return to Japanese");
            Click(195, 103); Snapshot("support");
            Click(82, 103);
            for (int i = 0; i < 100; i++) { Frame(); Update(); }
            Check(settings.Writes == 0, "No settings writes on view");
            Click(78, 160);
            Check(host.Requested, "Open log button");
            Click(78, 160);
            Check(!host.Requested, "Hide log button");
            Click(80, 207);
            Check(!router.Enabled && !settings.Value.Enabled, "Disable routing via settings");
            Click(80, 207);
            Check(router.Enabled && settings.Value.Enabled, "Enable routing via settings");
            Click(80, 234);
            Check(settings.Value.AutoShow, "Auto-show checkbox");
            Dummy.Events["Login"]!.DynamicInvoke();
            Check(host.Requested && settings.Writes == 0, "Login preference");
            Dummy.Events["Logout"]!.DynamicInvoke(0, 0);
            Check(!host.Requested && settings.Writes == 1, "Logout hides and saves");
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

