using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Dalamud.Game.Chat;
using Dalamud.Plugin.Services;

namespace ChatVeil;

internal sealed record LogLine(string Time, string? Source, string Text, bool IsError = false);

internal sealed class ChatRouter : IDisposable
{
    private const int Capacity = 500;
    private const int FailureLimit = 3;
    private readonly object gate = new();
    private readonly Queue<LogLine> lines = new(Capacity);
    private IReadOnlyDictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly MethodInfo? dispatch;
    private readonly MethodInfo? drain;
    private readonly TimeProvider clock;
    private long revision;
    private int failures;
    private long failedAt;
    private bool enabled = true;
    private bool disposed;

    public ChatRouter()
        : this(typeof(IChatGui).Assembly.GetType("Dalamud.Game.Gui.ChatGui"), TimeProvider.System) { }

    internal ChatRouter(Type? dispatcher, TimeProvider clock)
    {
        this.clock = clock;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        try
        {
            dispatch = dispatcher?.GetMethod("HandlePrintMessageDetour", flags);
            drain = dispatcher?.GetMethod("UpdateQueue", flags);
        }
        catch (AmbiguousMatchException)
        {
            // An overload was added. Leave chat untouched until we can identify the exact call path.
        }
    }

    public bool Compatible => dispatch != null && drain != null;
    public bool Enabled
    {
        get { lock (gate) return enabled; }
        set { lock (gate) if (!disposed) enabled = value; }
    }

    public bool Stopped { get { lock (gate) return failures >= FailureLimit; } }
    public int Count { get { lock (gate) return lines.Count; } }
    public long Revision => Interlocked.Read(ref revision);

    public void SetNames(IReadOnlyDictionary<string, string> snapshot)
    {
        lock (gate) if (!disposed) names = snapshot;
    }

    public LogLine[] Snapshot()
    {
        lock (gate) return lines.ToArray();
    }

    public void Clear()
    {
        lock (gate)
        {
            if (lines.Count == 0) return;
            lines.Clear();
            Interlocked.Increment(ref revision);
        }
    }

    public void Retry()
    {
        lock (gate) failures = 0;
    }

    public void OnMessage(IHandleableChatMessage message)
    {
        lock (gate)
        {
            if (!enabled || !Compatible || failures >= FailureLimit) return;
            if (failures > 0 && clock.GetElapsedTime(failedAt) < TimeSpan.FromSeconds(failures)) return;

            try
            {
                // The queue sets LogKind only. Avoid stack inspection for actor-related game events.
                if (message.IsHandled || message.SourceKind != 0 || message.TargetKind != 0 || !FromQueue()) return;

                // Dalamud reuses the message object. Only copied display strings may leave this callback.
                var body = message.OriginalMessage;
                var sender = message.OriginalSender;
                if (body.IsEmpty || body.ByteLength > 65536 || sender.ByteLength > 4096) return;
                var text = Limit(body.ExtractText(), 4096);
                if (string.IsNullOrWhiteSpace(text)) return;

                var name = Limit(sender.ExtractText(), 128);
                var (source, content) = MessageSource.Identify(text, name, body, names);
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, source, StringComparison.OrdinalIgnoreCase))
                    content = $"<{name}> {content}";
                var line = new LogLine(clock.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    source, content, message.LogKind == Dalamud.Game.Text.XivChatType.Urgent);
                if (lines.Count == Capacity) lines.Dequeue();
                lines.Enqueue(line);
                Interlocked.Increment(ref revision);
                message.PreventOriginal();
                failures = 0;
            }
            catch (Exception)
            {
                // Do not log chat content or retry a failed suppression against a reused message.
                failures++;
                failedAt = clock.GetTimestamp();
            }
        }
    }

    private bool FromQueue()
    {
        // Match the nearest dispatch and its direct caller. A nested game message can have an
        // unrelated UpdateQueue further up the stack. Tags, sender names and channels are ambiguous.
        var trace = new StackTrace(fNeedFileInfo: false);
        for (var i = 0; i + 1 < trace.FrameCount; i++)
        {
            if (trace.GetFrame(i)?.GetMethod() == dispatch)
                return trace.GetFrame(i + 1)?.GetMethod() == drain;
        }

        return false;
    }

    private static string Limit(string text, int length)
    {
        if (text.Length > length)
        {
            var end = length - 1;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            text = string.Concat(text.AsSpan(0, end), "…");
        }

        return text.Replace('\0', '\uFFFD');
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            enabled = false;
            Clear();
        }
    }
}
