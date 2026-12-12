using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ChatVeil;

internal static class WindowTests
{
    // Exercise the real window handle and message loop without showing anything.
    private sealed class HiddenWindow(Action close, Func<nint, bool>? protect = null) : LogWindow(close, protect)
    {
        protected override void SetVisibleCore(bool value) => base.SetVisibleCore(false);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    public static int Run(string output)
    {
        var count = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            count++;
        }
        string[] demo =
        [
            "18:04:02  Dalamud の読み込みが完了しました。",
            "18:04:03  [Chat Veil] プラグインの通知をこのウィンドウに表示します。",
            "18:04:21  [Gil Ledger] 本日の取引履歴を更新しました。",
            "18:05:06  [Target Ledger] 記録を開始しました。",
            "18:05:14  [Target Ledger] 記録を終了しました。経過時間 8 秒",
            "18:05:48  [BGMPlayer] 次の曲を再生します。",
            "18:06:26  [Screenshot Sorter] スクリーンショットを保存しました。"
        ];
        using var form = new HiddenWindow(() => { });
        _ = form.Handle;
        Console.WriteLine($"OS {Environment.OSVersion}, capture exclusion: {form.IsProtected}");
        Check(form.IsProtected, "Real window, Windows did not confirm capture exclusion");
        Check(form.Present(demo, "ja", 16, false) && !form.Visible, "Present behind protection");
        Check(SetWindowDisplayAffinity(form.Handle, 0), "Clear protection on hidden test window");
        Check(!form.Present(demo, "ja", 16, false) && !form.Visible, "Block after protection is lost");

        using var surface = new LogSurface { Size = new Size(590, 279) };
        foreach (string code in Loc.Codes)
        {
            surface.Populate(demo, code, 16);
            using var image = new Bitmap(surface.Width, surface.Height);
            surface.DrawToBitmap(image, surface.ClientRectangle);
            Check(Enumerable.Range(0, 150).Any(y => Enumerable.Range(0, 150)
                .Any(x => image.GetPixel(x, y).G > 110)), "Off-screen log visible " + code);
            if (code == "ja") image.Save(Path.Combine(output, "log-sample.png"), ImageFormat.Png);
        }
        var longLines = Enumerable.Range(0, 500).Select(i => $"18:08:01  [{i}] " + new string('字', 95)).ToArray();
        surface.Populate(longLines, "ja", 16);
        var scroll = surface.Controls.OfType<VScrollBar>().Single();
        Check(scroll.Value > 0, "Follow newest");
        scroll.Value = 400;
        surface.Populate(longLines.Skip(1).Append("18:08:02  Next").ToArray(), "ja", 16);
        Check(scroll.Value < 400 && scroll.Value > 0, "Scrolled anchor survives rotation");
        surface.Size = new Size(380, 150);
        surface.Populate([], "de", 32);
        Check(scroll.Value == 0 && !scroll.Visible, "Clear and resize");
        surface.Forget();

        using var router = new ChatRouter();
        nint handle = 0;
        int starts = 0;
        using var host = new LogHost(router, close =>
        {
            var f = new HiddenWindow(close);
            Volatile.Write(ref handle, f.Handle);
            Interlocked.Increment(ref starts);
            return f;
        });
        var owner = form.Handle;
        host.Request(true);
        host.Update(owner, 0, "ja", 16);
        Check(!host.Showing && starts == 0, "Background does not start a window");
        host.Update(owner, owner, "ja", 16);
        Check(SpinWait.SpinUntil(() => host.Showing, 5000), "STA starts");
        for (var i = 0; i < 100; i++) host.Update(owner, owner, "de", 12 + i % 20);
        host.Update(owner, 0, "ja", 16);
        Check(SpinWait.SpinUntil(() => !host.Showing, 5000) && host.Requested, "Automatic concealment");
        host.Update(owner, owner, "ja", 16);
        Check(SpinWait.SpinUntil(() => host.Showing, 5000) && starts == 1, "Resume without second thread");
        Check(SetWindowDisplayAffinity(Volatile.Read(ref handle), 0), "Revoke exclusion while idle");
        Check(SpinWait.SpinUntil(() => host.Failed && !host.Showing, 5000), "Stop on protection loss");
        host.Dispose();

        using var blocked = new LogHost(router, close => new HiddenWindow(close, _ => false));
        blocked.Request(true);
        blocked.Update(owner, owner, "en", 16);
        Check(SpinWait.SpinUntil(() => blocked.Failed, 5000) && !blocked.Showing, "Fail closed");
        for (var i = 0; i < 12; i++)
        {
            using var race = new LogHost(router, close => new HiddenWindow(close));
            race.Request(true);
            race.Update(owner, owner, "ja", 16);
            if (i % 2 == 0) Check(SpinWait.SpinUntil(() => race.Showing, 5000), "Worker ready");
            race.Request(false);
            race.Dispose();
            Check(!race.Showing && !race.Requested, "Shutdown");
        }
        return count;
    }
}
