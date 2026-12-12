using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace ChatVeil;

internal sealed class LogOverlay
{
    private static readonly Vector4 Ink = Rgb(0xEAF0F8), Muted = Rgb(0x92A7BE), Mint = Rgb(0x69E0C4);
    private static readonly Vector4[] Accents =
    [
        Rgb(0x8CB9FF), Rgb(0xF2AE80), Rgb(0xCAA4FF), Rgb(0x76D8F2),
        Rgb(0xF4CC70), Rgb(0xF599BA), Rgb(0xA0DB8E), Rgb(0x85D5B4)
    ];
    private sealed class Row(LogLine line)
    {
        internal readonly LogLine Line = line;
        internal readonly Vector4 Color = Accent(line.Source);
        internal float Top, Height, BadgeWidth;
        internal string Label = "";
    }

    private readonly List<Row> rows = new(500);
    private readonly List<Row> visible = new(500);
    private readonly SortedSet<string> sources = new(StringComparer.OrdinalIgnoreCase);
    private string? filter;
    private long revision = -1;
    private float height, width, fontSize, timeWidth, sourceWidth, textWidth;
    private ImFontPtr previousFont;
    private string language = "", countText = "", followButton = "";
    private bool jump = true, atBottom = true;
    private bool open;
    internal int VisibleCount => visible.Count;
    internal bool Following => atBottom;
    internal int PaintedRows { get; private set; }
    internal bool Open
    {
        get => open;
        set
        {
            open = value;
            if (!value) ResetView();
        }
    }

    internal void Clear()
    {
        filter = null;
        ResetView();
    }

    private void ResetView()
    {
        rows.Clear();
        visible.Clear();
        sources.Clear();
        revision = -1;
        jump = atBottom = true;
        height = 0;
    }

    private static Vector4 Rgb(int rgb, float alpha = 1) =>
        new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
    private static uint Color(Vector4 v) => ImGui.ColorConvertFloat4ToU32(v);
    private static Vector4 Accent(string? source)
    {
        if (source == null) return Muted;
        if (source == "Dalamud") return Mint;
        uint hash = 2166136261;
        foreach (var c in source) hash = unchecked((hash ^ char.ToUpperInvariant(c)) * 16777619);
        return Accents[hash % Accents.Length];
    }

    public void Draw(ChatRouter router, LocalizedFonts fonts, string code, int size,
        Action settings, Action clear)
    {
        var scale = MathF.Max(.75f, ImGui.GetFontSize() / 17f);
        ImGui.SetNextWindowSize(new Vector2(678, 322) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(412, 160) * scale, new Vector2(float.MaxValue));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(13, 7) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(9, 7) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 9 * scale);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Rgb(0x101924, .95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, Rgb(0x1C2C3F, .98f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, Rgb(0x20334A));
        ImGui.PushStyleColor(ImGuiCol.Border, Rgb(0x496378, .72f));
        ImGui.PushStyleColor(ImGuiCol.Text, Ink);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Rgb(0x223348));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Rgb(0x2F475E));
        ImGui.PushStyleColor(ImGuiCol.Button, Rgb(0x223348));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Rgb(0x365671));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Rgb(0x32605F));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Rgb(0x49677E));
        ImGui.PushStyleColor(ImGuiCol.Separator, Rgb(0x304257));
        var show = ImGui.Begin("###ChatVeilLog", ref open, ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        try
        {
            if (!show || !open) return;
            var changed = revision != router.Revision;
            if (changed)
            {
                revision = router.Revision;
                UpdateRows(router.Snapshot());
            }
            var available = ImGui.GetContentRegionAvail().Y;
            var body = ImGui.BeginChild("###ChatVeilMessages", new Vector2(0, MathF.Max(32, available - 45 * scale)),
                false, ImGuiWindowFlags.AlwaysVerticalScrollbar);
            try
            {
                if (body) DrawRows(fonts, code, size * scale, scale, changed);
            }
            finally { ImGui.EndChild(); }
            var messageFont = ImGui.GetFont();
            using var font = fonts.Push(code);
            Header(code, scale, router.Enabled && !router.Stopped && router.Compatible);
            Toolbar(code, scale, settings, clear, messageFont);
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleColor(13);
            ImGui.PopStyleVar(6);
            if (!open) ResetView();
        }
    }

    private void Header(string code, float scale, bool live)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetWindowPos();
        float right = pos.X + ImGui.GetWindowSize().X;
        float mid = pos.Y + ImGui.GetFrameHeight() / 2;
        draw.PushClipRect(pos, new Vector2(right, mid + 14 * scale), false);
        var mark = new Vector2(pos.X + 14 * scale, mid - 9 * scale);
        draw.AddRectFilled(mark, mark + new Vector2(16, 11) * scale, Color(Mint), 3 * scale);
        var p = mark + new Vector2(6, 5) * scale;
        draw.AddRectFilled(p - Vector2.One * scale, p + new Vector2(17, 12) * scale, Color(Rgb(0x1D3044)), 4 * scale);
        draw.AddRectFilled(p, p + new Vector2(16, 11) * scale, Color(Ink), 3 * scale);
        draw.AddTriangleFilled(p + new Vector2(8, 10) * scale, p + new Vector2(13, 14) * scale,
            p + new Vector2(13, 10) * scale, Color(Ink));
        float x = pos.X + 45 * scale;
        draw.AddText(new Vector2(x, mid - ImGui.GetFontSize() / 2), Color(Ink), "Chat Veil");
        float badge = x + ImGui.CalcTextSize("Chat Veil").X + 18 * scale;
        var state = Loc.Get(code, live ? "Live" : "Inactive");
        float end = right - 42 * scale - ImGui.CalcTextSize(countText).X;
        if (badge + ImGui.CalcTextSize(state).X + 22 * scale < end)
        {
            var color = live ? Mint : Muted;
            draw.AddCircleFilled(new Vector2(badge, mid), 3.5f * scale, Color(color));
            draw.AddText(new Vector2(badge + 10 * scale, mid - ImGui.GetFontSize() / 2), Color(color), state);
        }
        draw.AddText(new Vector2(end, mid - ImGui.GetFontSize() / 2), Color(Muted), countText);
        draw.PopClipRect();
    }

    private void UpdateRows(LogLine[] lines)
    {
        var first = -1;
        if (lines.Length != 0)
            for (int i = 0; i < rows.Count; i++)
                if (ReferenceEquals(rows[i].Line, lines[0])) { first = i; break; }
        if (first < 0) rows.Clear();
        else if (first > 0) rows.RemoveRange(0, first);
        for (var i = rows.Count; i < lines.Length; i++) rows.Add(new Row(lines[i]));
        sources.Clear();
        foreach (var row in rows) sources.Add(row.Line.Source ?? "");
        if (filter != null && !sources.Contains(filter)) { filter = null; jump = true; }
    }

    private static float Measure(ImFontPtr font, float size, string text) =>
        ImGui.CalcTextSizeA(font, size, float.MaxValue, 0, text, out _).X;

    private void Layout(string code, float size, float scale, float available, bool resize)
    {
        var font = ImGui.GetFont();
        previousFont = font;
        fontSize = size;
        width = available;
        if (language != code) followButton = Loc.Get(code, "Latest") + "###Follow";
        language = code;
        float labelSize = MathF.Min(size, 15 * scale);
        timeWidth = MathF.Ceiling(Measure(font, labelSize, "00:00:00")) + 16 * scale;
        sourceWidth = MathF.Min(146 * scale, available * .265f);
        textWidth = MathF.Max(40, available - timeWidth - sourceWidth - 12 * scale);
        height = 0;
        visible.Clear();
        foreach (var row in rows)
        {
            if (resize || row.Height == 0)
            {
                row.Label = row.Line.Source ?? Loc.Get(code, "Unknown");
                float max = sourceWidth - 26 * scale;
                if (Measure(font, labelSize, row.Label) > max)
                {
                    int end = row.Label.Length;
                    while (end > 1 && Measure(font, labelSize, row.Label[..end] + "…") > max) end--;
                    row.Label = row.Label[..end] + "…";
                }
                row.BadgeWidth = Measure(font, labelSize, row.Label) + 15 * scale;
                var text = ImGui.CalcTextSizeA(font, size, float.MaxValue, textWidth, row.Line.Text, out _);
                row.Height = MathF.Ceiling(MathF.Max(labelSize + 6 * scale, text.Y) + 10 * scale);
            }
            if (filter != null && !StringComparer.OrdinalIgnoreCase.Equals(filter, row.Line.Source ?? "")) continue;
            row.Top = height;
            height += row.Height;
            visible.Add(row);
        }
        countText = filter == null ? $"{rows.Count} / 500" : $"{visible.Count} / {rows.Count}";
    }

    private int FirstAt(float y)
    {
        int start = 0, end = visible.Count;
        while (start < end)
        {
            var mid = (start + end) / 2;
            var item = visible[mid];
            if (item.Top + item.Height > y) end = mid;
            else start = mid + 1;
        }
        return start;
    }

    private void DrawRows(LocalizedFonts fonts, string code, float size, float scale, bool changed)
    {
        var area = ImGui.GetContentRegionAvail();
        var scroll = ImGui.GetScrollY();
        var max = ImGui.GetScrollMaxY();
        bool follow = jump || ImGui.IsWindowAppearing() || scroll >= max - 1;
        bool resize = width != area.X || fontSize != size || language != code || !previousFont.Equals(ImGui.GetFont());
        if (changed || resize || jump)
        {
            int index = FirstAt(scroll);
            var anchor = !follow && index < visible.Count ? visible[index] : null;
            var offset = scroll - (anchor?.Top ?? 0);
            Layout(code, size, scale, area.X, resize);
            if (anchor != null) ImGui.SetScrollY(visible.Contains(anchor) ? MathF.Max(0, anchor.Top + offset) : 0);
        }

        PaintedRows = 0;
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        if (visible.Count == 0)
        {
            using var emptyFont = fonts.Push(code);
            var text = Loc.Get(code, "Empty");
            var center = origin + (area - ImGui.CalcTextSize(text)) * .5f;
            draw.AddText(center, Color(Muted), text);
        }
        else
        {
            float labelSize = MathF.Min(size, 15 * scale);
            float bottom = scroll + ImGui.GetWindowSize().Y;
            var font = ImGui.GetFont();
            for (int i = FirstAt(scroll); i < visible.Count && visible[i].Top < bottom; i++)
            {
                PaintedRows++;
                var row = visible[i];
                var pos = origin + new Vector2(0, row.Top);
                var badge = pos + new Vector2(timeWidth, 5 * scale);
                var edge = badge + new Vector2(row.BadgeWidth, labelSize + 6 * scale);
                var color = row.Color;
                draw.AddText(font, labelSize, pos + new Vector2(1, 8 * scale), Color(Muted), row.Line.Time, 0);
                draw.AddRectFilled(badge, edge, Color(color with { W = .135f }), 5 * scale);
                draw.AddText(font, labelSize, badge + new Vector2(7 * scale, 3 * scale), Color(color), row.Label, 0);
                if (row.Line.Source is { } full && row.Label != full && ImGui.IsMouseHoveringRect(badge, edge))
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(full);
                    ImGui.EndTooltip();
                }
                var body = pos + new Vector2(timeWidth + sourceWidth, 5 * scale + MathF.Max(0, (labelSize + 6 * scale - size) / 2));
                draw.AddText(font, size, body, Color(row.Line.IsError ? Rgb(0xFF9C9B) : Ink), row.Line.Text, textWidth);
                if (i + 1 < visible.Count)
                {
                    var start = pos + new Vector2(0, row.Height - 1);
                    draw.AddLine(start, start + new Vector2(area.X - 6 * scale, 0), Color(Rgb(0x94B4D0, .12f)));
                }
            }
        }
        ImGui.Dummy(new Vector2(0, height));
        if (follow && (changed || resize || jump || ImGui.IsWindowAppearing())) ImGui.SetScrollHereY(1);
        atBottom = follow;
        jump = false;
    }

    private void Toolbar(string code, float scale, Action settings, Action clear, ImFontPtr messageFont)
    {
        ImGui.Separator();
        var text = Loc.Get(code, "Source");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, text);
        ImGui.SameLine();
        var all = Loc.Get(code, "All");
        var unknown = Loc.Get(code, "Unknown");
        var selected = filter == null ? all : filter.Length == 0 ? unknown : filter;
        var latest = Loc.Get(code, "Latest");
        var latestWidth = ImGui.CalcTextSize(latest).X + 25 * scale;
        var buttons = latestWidth + 2 * ImGui.GetFrameHeight() + 3 * ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X - buttons, 65 * scale, 200 * scale));
        // The settings font only includes translated UI labels. Render arbitrary
        // plugin names with the user's full Dalamud font instead.
        var uiFont = ImGui.GetFont();
        bool previewName = !string.IsNullOrEmpty(filter);
        if (previewName) ImGui.PushFont(messageFont);
        if (ImGui.BeginCombo("###SourceFilter", selected))
        {
            if (previewName) ImGui.PushFont(uiFont);
            if (ImGui.Selectable(all + "###AllSources", filter == null)) Select(null);
            var i = 0;
            foreach (var name in sources)
            {
                ImGui.PushID(i++);
                if (name.Length != 0) ImGui.PushFont(messageFont);
                ImGui.PushStyleColor(ImGuiCol.Text, Accent(name.Length == 0 ? null : name));
                if (ImGui.Selectable(name.Length == 0 ? unknown : name, filter == name)) Select(name);
                ImGui.PopStyleColor();
                if (name.Length != 0) ImGui.PopFont();
                ImGui.PopID();
            }
            if (previewName) ImGui.PopFont();
            ImGui.EndCombo();
        }
        if (previewName) ImGui.PopFont();
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, ImGui.GetContentRegionAvail().X - buttons + ImGui.GetStyle().ItemSpacing.X));
        ImGui.BeginDisabled(atBottom);
        if (ImGui.Button(followButton, new Vector2(latestWidth, 0))) jump = true;
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (IconButton("###ChatVeilConfig", Loc.Get(code, "Settings"), false)) settings();
        ImGui.SameLine();
        ImGui.BeginDisabled(rows.Count == 0);
        if (IconButton("###ChatVeilClear", Loc.Get(code, "Clear"), true)) clear();
        ImGui.EndDisabled();
    }

    internal void Select(string? name)
    {
        filter = name;
        jump = true;
    }

    private static bool IconButton(string id, string tooltip, bool trash)
    {
        var side = ImGui.GetFrameHeight();
        var center = ImGui.GetCursorScreenPos() + new Vector2(side / 2);
        var clicked = ImGui.Button(id, new Vector2(side));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        var draw = ImGui.GetWindowDrawList();
        var color = Color(trash && ImGui.IsItemHovered() ? Rgb(0xFF9C9B) : Ink);
        float s = side / 32;
        Vector2 P(int x, int y) => center + new Vector2(x, y) * s;
        if (trash)
        {
            draw.AddLine(P(-7, -5), P(7, -5), color, 1.5f * s);
            draw.AddLine(P(-2, -7), P(2, -7), color, 1.5f * s);
            draw.AddRect(P(-5, -3), P(5, 7), color, 1 * s);
            draw.AddLine(P(-2, -1), P(-2, 5), color);
            draw.AddLine(P(2, -1), P(2, 5), color);
        }
        else
        {
            draw.AddLine(P(-8, -4), P(8, -4), color, 1.5f * s);
            draw.AddLine(P(-8, 4), P(8, 4), color, 1.5f * s);
            draw.AddCircleFilled(P(-3, -4), 2.7f * s, color);
            draw.AddCircleFilled(P(3, 4), 2.7f * s, color);
        }
        return clicked;
    }
}
