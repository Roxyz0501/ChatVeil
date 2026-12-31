using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Roxyz0501.Dalamud.CommonUi;

namespace ChatVeil;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/chatveil";
    internal static readonly StandardPluginCommands CommandTab = new(
        new PluginCommand(Command, new InfoText(
            "Toggle the log.", "ログの表示を切り替えます。", "Blendet das Protokoll ein oder aus.",
            "Affiche ou masque le journal.", "로그 표시를 전환합니다.", "切换日志显示。", "切換紀錄顯示。")),
        new PluginCommand(Command, new InfoText(
            "Show the log.", "ログを表示します。", "Zeigt das Protokoll an.",
            "Affiche le journal.", "로그를 표시합니다.", "显示日志。", "顯示紀錄。"), ["show"]),
        new PluginCommand(Command, new InfoText(
            "Hide the log and settings.", "ログと設定画面を隠します。", "Blendet Protokoll und Einstellungen aus.",
            "Masque le journal et les paramètres.", "로그와 설정 창을 숨깁니다.", "隐藏日志和设置窗口。", "隱藏紀錄和設定視窗。"), ["hide"]),
        new PluginCommand(Command, new InfoText(
            "Open settings.", "設定画面を開きます。", "Öffnet die Einstellungen.",
            "Ouvre les paramètres.", "설정 창을 엽니다.", "打开设置。", "開啟設定。"), ["config"]),
        new PluginCommand(Command, new InfoText(
            "Clear all log entries.", "ログの履歴をすべて消去します。", "Löscht alle Protokolleinträge.",
            "Efface tout le journal.", "로그 기록을 모두 지웁니다.", "清空全部日志记录。", "清除所有紀錄。"), ["clear"]));

    private static readonly PluginDependency[] Dependencies = [];
    private readonly StandardPluginInfo info = new(Dependencies);
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IGameGui game;
    private readonly ConfigurationStore settings;
    private readonly ChatRouter router = new();
    private readonly LogOverlay overlay = new();
    private readonly ScreenshotGuard shots = new();
    private volatile bool namesDirty = true;
    private long nextNames;
    private readonly CommandInfo commandInfo;
    private readonly Action openSettings, clearLog;
    private readonly LocalizedFonts fonts;
    private readonly CancellationTokenRegistration shutdown, unloading;
    private readonly object lifecycle = new();
    private bool open, disposed, failureDisplayed;
    private volatile bool stopping;
    private string code = "en";

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IChatGui chat, IClientState client, IGameGui game, IGameLifecycle lifetime, IPluginLog log)
    {
        this.pi = pi;
        this.commands = commands;
        this.framework = framework;
        this.chat = chat;
        this.client = client;
        this.game = game;
        openSettings = OpenSettings;
        clearLog = ClearLog;
        settings = new ConfigurationStore(pi.ConfigFile.FullName, (key, ex) => log.Warning(ex, "Chat Veil {Status}", key));
        ResolveSettings();
        fonts = new LocalizedFonts(pi.UiBuilder.FontAtlas, []);
        commandInfo = new CommandInfo(OnCommand) { HelpMessage = T("Command") };
        if (!commands.AddHandler(Command, commandInfo))
        {
            fonts.Dispose();
            overlay.Clear();
            router.Dispose();
            settings.Dispose();
            throw new InvalidOperationException("Chat Veil command already registered.");
        }

        pi.ActivePluginsChanged += OnPluginsChanged;
        chat.CheckMessageHandled += router.OnMessage;
        framework.Update += Update;
        client.Login += Login;
        client.Logout += Logout;
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += OpenLog;
        pi.UiBuilder.OpenConfigUi += OpenSettings;
        if (client.IsLoggedIn) Login();
        shutdown = lifetime.GameShuttingDownToken.Register(Stop);
        unloading = lifetime.DalamudUnloadingToken.Register(Stop);
    }

    private void ResolveSettings()
    {
        var c = settings.Value;
        code = Loc.Normalize(c.Language) ?? FirstLanguage();
        if (c.Language != code) settings.Edit(x => x.Language = code);
        router.Enabled = c.Enabled && !settings.IsReadOnly;
    }

    private string FirstLanguage()
    {
        Dalamud.Game.ClientLanguage? language;
        string? ui;
        try { language = client.ClientLanguage; } catch { language = null; }
        try { ui = pi.UiLanguage; } catch { ui = null; }
        return Loc.Resolve(null, language, ui);
    }

    private string T(string key) => Loc.Get(code, key);
    private void OpenLog() => overlay.Open = true;
    private void OpenSettings() => open = true;
    private void Login() => overlay.Open = settings.Value.AutoShow;
    private void Logout(int _, int __)
    {
        open = false;
        overlay.Open = false;
        ClearLog();
        settings.Flush();
    }

    private void ClearLog()
    {
        router.Clear();
        overlay.Clear();
    }

    private void OnPluginsChanged(IActivePluginsChangedEventArgs _) => namesDirty = true;

    private void RefreshNames()
    {
        // Only read local display names and identifiers. Coalesce installation bursts.
        var now = Environment.TickCount64;
        if (now < nextNames) return;
        namesDirty = false;
        nextNames = now + 1000;
        try
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pi.InstalledPlugins.Take(512))
            {
                var name = p.Name;
                if (name is not { Length: > 0 and <= 64 } || name.Contains("##") || name.Any(char.IsControl)) continue;
                map.TryAdd(name, name);
                if (p.InternalName is { Length: > 0 and <= 64 } id) map.TryAdd(id, name);
            }
            router.SetNames(map);
        }
        catch (Exception) { /* Keep the last good aliases until the next plugin change. */ }
    }

    private void OnCommand(string _, string args)
    {
        if (stopping) return;
        switch (args.Trim().ToLowerInvariant())
        {
            case "": overlay.Open = !overlay.Open; break;
            case "show": OpenLog(); break;
            case "hide": overlay.Open = false; open = false; break;
            case "clear": ClearLog(); break;
            case "config":
            default: OpenSettings(); break;
        }
    }

    private void Update(IFramework _)
    {
        if (stopping) return;
        settings.Tick();
        if (namesDirty) RefreshNames();
        var failed = router.Stopped || !router.Compatible || settings.Notice == "ConfigSaveStopped";
        if (failed && !failureDisplayed) open = true;
        failureDisplayed = failed;
    }

    private void Draw()
    {
        if (stopping || (!open && !overlay.Open) || game.GameUiHidden || client.IsGPosing || shots.Hide()) return;
        if (overlay.Open) overlay.Draw(router, fonts, code, settings.Value.FontSize, openSettings, clearLog);
        if (!open) return;
        using var font = fonts.Push(code);
        ImGui.SetNextWindowSize(new Vector2(700, 430), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(480, 270), new Vector2(float.MaxValue));
        if (ImGui.Begin("Chat Veil###ChatVeil", ref open))
        {
            if (ImGui.BeginTabBar("###ChatVeilTabs"))
            {
                StandardPluginTabs.DrawStandardTrailingTabs(T("Settings"), "Settings", DrawSettings,
                    T("Language"), DrawLanguage, T("Support"), DrawSupport,
                    StandardPluginInfo.Title(code), Dependencies.Length > 0 ? DrawInfo : null,
                    commandsLabel: StandardPluginCommands.Title(code), drawCommands: () => CommandTab.Draw(code));
                ImGui.EndTabBar();
            }
        }
        ImGui.End();
    }

    private void DrawSettings()
    {
        var cfg = settings.Value;
        var active = router.Enabled && router.Compatible && !router.Stopped;
        ImGui.Spacing();
        ImGui.TextColored(active ? new Vector4(0.47f, 0.88f, 0.75f, 1f) : new Vector4(1, 0.77f, 0.42f, 1),
            T(active ? "Active" : "Inactive"));
        ImGui.SameLine(0, 20);
        ImGui.TextUnformatted($"{T("Count")}   {router.Count} / 500");
        ImGui.Spacing();
        if (ImGui.Button(T(overlay.Open ? "Hide" : "Show") + "###Toggle", new Vector2(220, 32)))
            overlay.Open = !overlay.Open;
        ImGui.SameLine();
        ImGui.BeginDisabled(router.Count == 0);
        if (ImGui.Button(T("Clear") + "###Clear", new Vector2(180, 32))) ClearLog();
        ImGui.EndDisabled();

        if (router.Stopped) ImGui.TextWrapped(T("Stopped"));
        if (!router.Compatible) ImGui.TextWrapped(T("Unsupported"));
        if (settings.Notice.Length != 0) ImGui.TextWrapped(T(settings.Notice));
        if (router.Stopped || settings.Notice is "ConfigSaveFailed" or "ConfigSaveStopped")
        {
            if (ImGui.Button(T("Retry") + "###Retry"))
            {
                if (settings.Notice is "ConfigSaveFailed" or "ConfigSaveStopped")
                {
                    settings.Retry();
                    ResolveSettings();
                    commandInfo.HelpMessage = T("Command");
                }
                router.Retry();
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        var enabled = router.Enabled;
        var autoShow = cfg.AutoShow;
        var size = cfg.FontSize;
        ImGui.BeginDisabled(settings.IsReadOnly);
        if (ImGui.Checkbox(T("Enabled") + "###Enabled", ref enabled))
        {
            settings.Edit(c => c.Enabled = enabled);
            router.Enabled = cfg.Enabled;
        }
        if (ImGui.Checkbox(T("AutoShow") + "###AutoShow", ref autoShow)) settings.Edit(c => c.AutoShow = autoShow);
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderInt(T("FontSize") + "###FontSize", ref size, 12, 32)) settings.Edit(c => c.FontSize = size);
        ImGui.EndDisabled();
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextWrapped(T("Scope"));
        ImGui.Spacing();
        ImGui.TextWrapped(T("SourceHelp"));
        ImGui.Spacing();
        ImGui.TextWrapped(T("Capture"));
    }

    private void DrawLanguage()
    {
        var selected = StandardPluginTabs.DrawLanguageSelector(T("Language"), T("LanguageHelp"), code);
        if (selected == null) return;
        code = selected;
        settings.Edit(c => c.Language = selected);
        commandInfo.HelpMessage = T("Command");
    }

    private void DrawInfo() => info.Draw(pi, code);
    private void DrawSupport() => StandardPluginTabs.DrawSupportContent(
        T("SupportHeading"), T("SupportBody"), T("Recipient"), T("SupportButton"));

    private void Stop()
    {
        lock (lifecycle)
        {
            if (stopping) return;
            stopping = true;
            pi.ActivePluginsChanged -= OnPluginsChanged;
            chat.CheckMessageHandled -= router.OnMessage;
            framework.Update -= Update;
            client.Login -= Login;
            client.Logout -= Logout;
            pi.UiBuilder.Draw -= Draw;
            pi.UiBuilder.OpenMainUi -= OpenLog;
            pi.UiBuilder.OpenConfigUi -= OpenSettings;
            commands.RemoveHandler(Command);
            overlay.Clear();
            router.Dispose();
            settings.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        shutdown.Dispose();
        unloading.Dispose();
        Stop();
        fonts.Dispose();
        disposed = true;
    }
}
