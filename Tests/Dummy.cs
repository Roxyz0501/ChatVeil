using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.ManagedFontAtlas;

public unsafe class Dummy : DispatchProxy
{
    public static Dictionary<string, Delegate?> Events = new();
    public static CancellationTokenSource Shutdown = new(), Unloading = new();
    public static string CacheDirectory = "";
    public static Dictionary<string, IReadOnlyCommandInfo> Commands = new();
    public static List<ImFontPtr> Fonts = [];
    public static List<GCHandle> Pins = [];
    public static bool Gpose, Hidden;
    public static int CatalogReads;
    public ImFontPtr Font;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name.StartsWith("add_")) { var key = method.Name[4..]; Events[key] = Delegate.Combine(Events.GetValueOrDefault(key), (Delegate)args![0]!); return null; }
        if (method.Name.StartsWith("remove_")) { var key = method.Name[7..]; Events[key] = Delegate.Remove(Events.GetValueOrDefault(key), (Delegate)args![0]!); return null; }
        switch (method.Name)
        {
            case "get_GameShuttingDownToken": return Shutdown.Token;
            case "get_DalamudUnloadingToken": return Unloading.Token;
            case "get_IsGPosing": return Gpose;
            case "get_GameUiHidden": return Hidden;
            case "get_ConfigFile": return new FileInfo(Path.Combine(CacheDirectory, "ChatVeil.json"));
            case "get_InstalledPlugins": CatalogReads++; return Array.Empty<Dalamud.Plugin.IExposedPlugin>();
            case "Print": case "PrintError": case "SavePluginConfig":
                throw new InvalidOperationException("Unexpected call " + method.Name);
            case "AddHandler": return Commands.TryAdd((string)args![0]!, (CommandInfo)args[1]!);
            case "RemoveHandler": return Commands.Remove((string)args![0]!);
            case "get_UiBuilder": case "get_FontAtlas": return DispatchProxy.Create(method.ReturnType, typeof(Dummy));
            case "get_BuildStep": return FontAtlasBuildStep.PreBuild;
            case "NewDelegateFontHandle":
                var toolkit = DispatchProxy.Create<IFontAtlasBuildToolkitPreBuild, Dummy>();
                ((FontAtlasBuildStepDelegate)args![0]!)(toolkit);
                var handle = DispatchProxy.Create<IFontHandle, Dummy>(); ((Dummy)(object)handle).Font = Fonts.Last(); return handle;
            case "AddDalamudAssetFont":
                var safe = (SafeFontConfig)args![1]!;
                var pin = GCHandle.Alloc(safe.GlyphRanges, GCHandleType.Pinned); Pins.Add(pin);
                var native = ImGui.ImFontConfig();
                native.FontDataOwnedByAtlas = true; native.OversampleH = 2; native.OversampleV = 1; native.RasterizerMultiply = 1; native.GlyphMaxAdvanceX = float.MaxValue; native.FontNo = safe.FontNo;
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher/dalamudAssets/dev/UIRes/NotoSansCJK-Regular.ttc");
                var font = ImGui.GetIO().Fonts.AddFontFromFileTTF(path, safe.SizePx, native, (ushort*)pin.AddrOfPinnedObject());
                native.Destroy(); Fonts.Add(font); return font;
            case "Push": ImGui.PushFont(Font); return new PopFont();
        }
        return method.ReturnType == typeof(void) ? null : method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null;
    }
    private sealed class PopFont : IDisposable { public void Dispose() => ImGui.PopFont(); }
}
