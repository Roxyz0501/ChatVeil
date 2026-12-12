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
    private readonly LogHost host;
    private readonly CommandInfo commandInfo;
    private readonly LocalizedFonts fonts;
    private readonly CancellationTokenRegistration shutdown, unloading;
    private readonly object lifecycle = new();
    private bool open, disposed, failureDisplayed;
    private volatile bool stopping;
    private long nextRefresh;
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
        settings = new ConfigurationStore(pi.ConfigFile.FullName, (key, ex) => log.Warning(ex, "Chat Veil {Status}", key));
        ResolveSettings();
        host = new LogHost(router);
        fonts = new LocalizedFonts(pi.UiBuilder.FontAtlas, []);
        commandInfo = new CommandInfo(OnCommand) { HelpMessage = T("Command") };
        if (!commands.AddHandler(Command, commandInfo))
        {
            fonts.Dispose();
            host.Dispose();
            router.Dispose();
            settings.Dispose();
            throw new InvalidOperationException("Chat Veil command already registered.");
        }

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
    private void OpenLog() => host.Request(true);
    private void OpenSettings() => open = true;
    private void Login() => host.Request(settings.Value.AutoShow);
    private void Logout(int _, int __)
    {
        open = false;
        host.Request(false);
        router.Clear();
        settings.Flush();
    }

    private void OnCommand(string _, string args)
    {
        if (stopping) return;
        switch (args.Trim().ToLowerInvariant())
        {
            case "": host.Request(!host.Requested); break;
            case "show": OpenLog(); break;
            case "hide": host.Request(false); open = false; break;
            case "clear": router.Clear(); break;
            default: OpenSettings(); break;
        }
    }

    private void Update(IFramework _)
    {
        if (stopping) return;
        settings.Tick();
        var failed = host.Failed || router.Stopped || !router.Compatible || settings.Notice == "ConfigSaveStopped";
        if (failed && !failureDisplayed) open = true;
        failureDisplayed = failed;
        if (!host.Requested) return;
        var now = Environment.TickCount64;
        if (now < nextRefresh) return;
        nextRefresh = now + 50;
        host.Update(pi.UiBuilder.WindowHandlePtr, !game.GameUiHidden && !client.IsGPosing,
            code, settings.Value.FontSize);
    }

    private void Draw()
    {
        if (!open || stopping || game.GameUiHidden || client.IsGPosing) return;
        using var font = fonts.Push(code);
        ImGui.SetNextWindowSize(new Vector2(700, 430), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(480, 270), new Vector2(float.MaxValue));
        if (ImGui.Begin("Chat Veil###ChatVeil", ref open))
        {
            if (ImGui.BeginTabBar("###ChatVeilTabs"))
            {
                StandardPluginTabs.DrawStandardTrailingTabs(T("Settings"), "Settings", DrawSettings,
                    T("Language"), DrawLanguage, T("Support"), DrawSupport,
                    StandardPluginInfo.Title(code), Dependencies.Length > 0 ? DrawInfo : null);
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
        if (ImGui.Button(T(host.Requested ? "Hide" : "Show") + "###Toggle", new Vector2(220, 32)))
            host.Request(!host.Requested);
        ImGui.SameLine();
        ImGui.BeginDisabled(router.Count == 0);
        if (ImGui.Button(T("Clear") + "###Clear", new Vector2(180, 32))) router.Clear();
        ImGui.EndDisabled();

        if (host.Showing) ImGui.TextWrapped(T("Protected"));
        if (host.Failed) ImGui.TextWrapped(T("WindowFailed"));
        if (router.Stopped) ImGui.TextWrapped(T("Stopped"));
        if (!router.Compatible) ImGui.TextWrapped(T("Unsupported"));
        if (settings.Notice.Length != 0) ImGui.TextWrapped(T(settings.Notice));
        if (host.Failed || router.Stopped || settings.Notice is "ConfigSaveFailed" or "ConfigSaveStopped")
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
                if (host.Failed) OpenLog();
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
            chat.CheckMessageHandled -= router.OnMessage;
            framework.Update -= Update;
            client.Login -= Login;
            client.Logout -= Logout;
            pi.UiBuilder.Draw -= Draw;
            pi.UiBuilder.OpenMainUi -= OpenLog;
            pi.UiBuilder.OpenConfigUi -= OpenSettings;
            commands.RemoveHandler(Command);
            host.Dispose();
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
