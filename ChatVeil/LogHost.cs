using System.Runtime.InteropServices;

namespace ChatVeil;

// The window thread takes a snapshot only when there is a change. It never calls
// Dalamud or waits for the game. Closing the view keeps the bounded session log.
internal sealed class LogHost(ChatRouter router, Func<Action, LogWindow>? create = null) : IDisposable
{
    private readonly record struct View(nint Game, long Revision, string? Language, int Size);
    private readonly object gate = new();
    private Thread? thread;
    private WindowsFormsSynchronizationContext? dispatcher;
    private LogWindow? window;
    private System.Windows.Forms.Timer? protectionCheck;
    private View latest;
    private nint handle;
    private bool posted, disposed;
    private volatile bool requested, failed, showing;

    public bool Requested => requested;
    public bool Failed => failed;
    public bool Showing => showing;

    public void Request(bool open)
    {
        lock (gate)
        {
            if (disposed) return;
            requested = open;
            if (!open) Queue(default);
            else failed = false;
        }
    }

    public void Update(nint game, bool gameUiVisible, string language, int size)
        => Update(game, gameUiVisible ? GetForegroundWindow() : 0, language, size);

    internal void Update(nint game, nint foreground, string language, int size)
    {
        lock (gate)
        {
            if (!requested || disposed || failed) return;
            var show = game != 0 && foreground != 0 && (foreground == game || foreground == handle);
            Queue(show ? new View(game, router.Revision, language, size) : default);
        }
    }

    private void Queue(View next)
    {
        if (next == latest) return;
        latest = next;
        if (thread == null)
        {
            if (next.Game == 0) return;
            thread = new Thread(Run) { IsBackground = true, Name = "Chat Veil" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        else if (dispatcher != null && !posted) Post();
    }

    private void Post()
    {
        posted = true;
        dispatcher!.Post(RenderLatest, null);
    }

    private void Run()
    {
        try
        {
            using var context = new WindowsFormsSynchronizationContext();
            var dismiss = () => Request(false);
            using var form = create?.Invoke(dismiss) ?? new LogWindow(dismiss);
            using var timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += (_, _) =>
            {
                if (!form.IsProtected) Fail();
            };
            form.HandleCreated += (_, _) => { lock (gate) handle = form.Handle; };
            _ = form.Handle;
            lock (gate)
            {
                if (disposed) return;
                window = form;
                protectionCheck = timer;
                dispatcher = context;
                Post();
            }
            try { Application.Run(); }
            finally
            {
                lock (gate)
                {
                    dispatcher = null;
                    window = null;
                    protectionCheck = null;
                    showing = posted = false;
                    handle = 0;
                }
            }
        }
        catch (Exception) { SetFailed(); }
        finally
        {
            lock (gate)
            {
                latest = default;
                thread = null;
            }
        }
    }

    private void RenderLatest(object? _)
    {
        View view;
        lock (gate)
        {
            posted = false;
            if (disposed) { Application.ExitThread(); return; }
            view = latest;
        }
        try
        {
            var form = window!;
            if (view.Game == 0 || !requested)
            {
                protectionCheck!.Stop();
                form.Conceal();
                showing = false;
                return;
            }
            if (!form.Placed) form.Place(view.Game);
            if (!form.Present(router.Snapshot(), view.Language!, view.Size))
            {
                Fail();
                return;
            }
            showing = true;
            protectionCheck!.Start();
        }
        catch (Exception) { Fail(); }
    }

    private void SetFailed()
    {
        lock (gate)
        {
            failed = true;
            requested = showing = false;
            latest = default;
        }
    }

    private void Fail()
    {
        SetFailed();
        try { window?.Conceal(); }
        finally { Application.ExitThread(); }
    }

    public void Dispose()
    {
        Thread? worker;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            requested = false;
            worker = thread;
            // The dispatcher does not depend on the form's HWND, which may
            // already be gone. It stays alive until the message pump exits.
            dispatcher?.Post(_ => Application.ExitThread(), null);
        }
        if (worker != Thread.CurrentThread) worker?.Join();
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}
