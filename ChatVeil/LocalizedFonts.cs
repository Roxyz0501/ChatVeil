using Dalamud;
using Dalamud.Interface.ManagedFontAtlas;

namespace ChatVeil;

internal sealed class LocalizedFonts : IDisposable
{
    private readonly IFontHandle[] fonts;

    public LocalizedFonts(IFontAtlas atlas, IEnumerable<string> extraText)
    {
        // Include every label in every face so switching language works within the same frame.
        var glyphs = (Loc.FontText + string.Concat(extraText)
            + new string(Enumerable.Range(32, 95).Select(c => (char)c).ToArray())).ToGlyphRange();
        fonts = Enumerable.Range(0, 4).Select(face => atlas.NewDelegateFontHandle(step => step.OnPreBuild(tk =>
            tk.AddDalamudAssetFont(DalamudAsset.NotoSansCjkRegular,
                new SafeFontConfig { SizePx = 17, FontNo = face, GlyphRanges = glyphs })))).ToArray();
    }

    // NotoSansCJK-Regular.ttc uses JP, KR, SC, TC in this order.
    internal static int Face(string? code) => code switch { "ko" => 1, "zh-Hans" => 2, "zh-Hant" => 3, _ => 0 };
    public IDisposable Push(string? code) => fonts[Face(code)].Push();

    public void Dispose()
    {
        foreach (var font in fonts) font.Dispose();
    }
}
