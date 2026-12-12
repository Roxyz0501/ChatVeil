using System.Runtime.InteropServices;

namespace ChatVeil;

// Only this independent top-level window ever receives chat content.
// Never set display affinity on the game's HWND or paint the log into ImGui.
internal class LogWindow : Form
{
    private const uint ExcludeFromCapture = 0x11;
    private readonly LogSurface surface = new() { Dock = DockStyle.Fill };
    private readonly Action dismissed;
    private readonly Func<nint, bool> protect;
    private bool protectedHandle;

    public LogWindow(Action dismissed, Func<nint, bool>? protect = null)
    {
        this.dismissed = dismissed;
        this.protect = protect ?? Protect;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(350, 140);
        Size = new Size(590, 300);
        BackColor = LogSurface.Background;
        Controls.Add(surface);
        TopMost = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        protectedHandle = protect(Handle);
        surface.Visible = protectedHandle;
        int enabled = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        protectedHandle = false;
        base.OnHandleDestroyed(e);
    }

    // Check before the first paint and each subsequent presentation. Do not
    // fall back to a normal, capturable window if the desktop declines.
    internal bool IsProtected => IsHandleCreated && protectedHandle
        && GetWindowDisplayAffinity(Handle, out var mode) && mode == ExcludeFromCapture;

    private static bool Protect(nint hwnd) => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
        && DwmIsCompositionEnabled(out bool enabled) == 0 && enabled
        && SetWindowDisplayAffinity(hwnd, ExcludeFromCapture);

    public bool Placed { get; private set; }

    public void Place(nint game)
    {
        var bounds = Screen.FromHandle(game).WorkingArea;
        if (game != 0 && GetWindowRect(game, out var r))
        {
            var area = Rectangle.Intersect(bounds, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            if (area.Width >= Width && area.Height >= Height) bounds = area;
        }
        Placed = true;
        Location = new Point(bounds.Left + 24, Math.Max(bounds.Top, bounds.Bottom - Height - 72));
    }

    public bool Present(string[] lines, string code, int size, bool show = true)
    {
        if (!IsProtected)
        {
            Conceal();
            return false;
        }
        Text = $"Chat Veil   ·   {Loc.Get(code, "Title")}   ({lines.Length})";
        surface.Populate(lines, code, size);
        if (show && !Visible) Show();
        return true;
    }

    public void Conceal()
    {
        Hide();
        surface.Forget();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Conceal();
            dismissed();
        }
        base.OnFormClosing(e);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("dwmapi.dll")] private static extern int DwmIsCompositionEnabled(out bool enabled);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}

// Keep layout work off the game's thread. Reuse measurements for retained
// messages. Explicit scrolling keeps the current line anchored on new arrivals.
internal sealed class LogSurface : Control
{
    internal static readonly Color Background = Color.FromArgb(19, 26, 36);
    private static readonly Color Ink = Color.FromArgb(232, 239, 247);
    private static readonly Color Clock = Color.FromArgb(110, 205, 191);
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
        | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
    private readonly VScrollBar scroll = new() { Dock = DockStyle.Right, Visible = false };
    private readonly Pen rule = new(Color.FromArgb(36, 49, 65));
    private readonly List<Row> rows = [];
    private Font? textFont, clockFont;
    private string? language;
    private int size, measuredWidth, timeWidth, total;
    private string empty = "";

    private sealed class Row(string raw)
    {
        public readonly string Raw = raw;
        public readonly string Time = raw.Length >= 10 ? raw[..8] : "";
        public readonly string Text = raw.Length >= 10 ? raw[10..] : raw;
        public int Top, Height;
    }

    public LogSurface()
    {
        DoubleBuffered = true;
        BackColor = Background;
        ResizeRedraw = true;
        Controls.Add(scroll);
        scroll.ValueChanged += (_, _) => Invalidate();
    }

    public void Forget()
    {
        rows.Clear();
        total = 0;
        scroll.Visible = false;
        scroll.Value = 0;
        Invalidate();
    }

    public void Populate(string[] lines, string code, int pixels)
    {
        var follow = scroll.Value >= MaxOffset - 2;
        var anchor = follow ? null : rows.Find(row => row.Top + row.Height > scroll.Value);
        var offset = scroll.Value - (anchor?.Top ?? 0);

        if (language != code || size != pixels)
        {
            language = code;
            empty = Loc.Get(code, "Empty");
            size = pixels;
            var family = code switch
            {
                "ja" => "Yu Gothic UI", "ko" => "Malgun Gothic",
                "zh-Hans" => "Microsoft YaHei UI", "zh-Hant" => "Microsoft JhengHei UI", _ => "Segoe UI"
            };
            textFont?.Dispose();
            clockFont?.Dispose();
            textFont = new Font(family, size, GraphicsUnit.Pixel);
            clockFont = new Font("Consolas", Math.Max(12, size - 2), GraphicsUnit.Pixel);
            timeWidth = TextRenderer.MeasureText("00:00:00", clockFont).Width;
            measuredWidth = -1;
        }

        int first = lines.Length == 0 ? -1 : rows.FindIndex(r => ReferenceEquals(r.Raw, lines[0]));
        if (first < 0) rows.Clear();
        else if (first > 0) rows.RemoveRange(0, first);
        for (int i = rows.Count; i < lines.Length; i++) rows.Add(new Row(lines[i]));
        LayoutRows(follow);
        if (anchor != null)
            scroll.Value = rows.Contains(anchor) ? Math.Clamp(anchor.Top + offset, 0, MaxOffset) : 0;
    }

    private int MaxOffset => Math.Max(0, total - ClientSize.Height);
    private int TextLeft => timeWidth + 28;
    private int BodyWidth => Math.Max(48, ClientSize.Width - TextLeft - 14 - scroll.Width);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (textFont != null) LayoutRows(scroll.Value >= scroll.Maximum - scroll.LargeChange - 1);
    }

    private void LayoutRows(bool follow)
    {
        var width = BodyWidth;
        int y = 4;
        foreach (var row in rows)
        {
            if (row.Height == 0 || width != measuredWidth)
                row.Height = TextRenderer.MeasureText(row.Text, textFont, new Size(width, int.MaxValue), Flags).Height + 14;
            row.Top = y;
            y += row.Height;
        }
        measuredWidth = width;
        total = y + 4;
        scroll.Visible = MaxOffset > 0;
        scroll.Maximum = Math.Max(0, total - 1);
        scroll.LargeChange = Math.Max(1, ClientSize.Height);
        scroll.SmallChange = Math.Max(1, size + 14);
        scroll.Value = follow ? MaxOffset : Math.Min(scroll.Value, MaxOffset);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        scroll.Value = Math.Clamp(scroll.Value - e.Delta * scroll.SmallChange / 60, 0, MaxOffset);
        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (rows.Count == 0)
            TextRenderer.DrawText(e.Graphics, empty, textFont, ClientRectangle, Clock,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        foreach (var row in rows)
        {
            var y = row.Top - scroll.Value;
            if (y >= Height) break;
            if (y + row.Height <= 0) continue;
            TextRenderer.DrawText(e.Graphics, row.Time, clockFont, new Point(12, y + 9), Clock, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, row.Text, textFont,
                new Rectangle(TextLeft, y + 7, BodyWidth, row.Height - 10), Ink, Flags);
            e.Graphics.DrawLine(rule, 12, y + row.Height, Width - 14, y + row.Height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            textFont?.Dispose();
            clockFont?.Dispose();
            rule.Dispose();
        }
        base.Dispose(disposing);
    }
}
