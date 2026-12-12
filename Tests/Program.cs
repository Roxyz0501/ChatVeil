using ChatVeil;
using Dalamud.Plugin.Services;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        Console.WriteLine($"Router checks: {RouterTests.Run()}");
        Console.WriteLine($"Storage checks: {StorageTests.Run()}");
        Console.WriteLine($"Locale checks: {LocaleTests.Run()}");
        using var md = ModuleDefinition.ReadModule(typeof(IChatGui).Assembly.Location);
        var type = md.GetType("Dalamud.Game.Gui.ChatGui");
        var drain = type.Methods.Single(m => m.Name == "UpdateQueue");
        var dispatch = type.Methods.Single(m => m.Name == "HandlePrintMessageDetour");
        if (!drain.Body.Instructions.Any(i => i.OpCode.Code == Code.Call &&
            i.Operand is MethodReference mr && mr.MetadataToken == dispatch.MetadataToken))
            throw new InvalidOperationException("Unexpected installed Dalamud queue implementation");
        var welcome = md.Types.SelectMany(t => t.Methods)
            .Single(m => m.Name == "PrintWelcomeMessage" && m.DeclaringType.Name == "ChatHandlers");
        if (!welcome.Body.Instructions.Any(i => i.Operand is MethodReference mr
            && mr.DeclaringType.FullName == type.FullName && mr.Name == "Print"))
            throw new InvalidOperationException("Welcome message no longer goes through the chat API");
        Console.WriteLine("Installed queue calls dispatch directly. Welcome path calls ChatGui.Print.");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "ChatVeil", "ChatVeil.csproj"))) root = root.Parent;
        var output = Directory.CreateDirectory(Path.Combine(root!.FullName, "test-output")).FullName;
        Console.WriteLine($"Window checks: {WindowTests.Run(output)}");
        Console.WriteLine($"UI checks: {UiTests.Run(output)}");
    }
}

