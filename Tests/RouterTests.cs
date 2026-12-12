using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Lumina.Text.ReadOnly;

namespace ChatVeil;

internal static class RouterTests
{
    public static int Run()
    {
        var count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            count++;
        }

        using var installed = new ChatRouter();
        Check(installed.Compatible, "Installed Dalamud queue and dispatch metadata");
        var clock = new TestClock();
        using var missing = new ChatRouter(typeof(object), clock);
        var tagged = new Message("[Dalamud] game echo");
        new Dispatcher(missing).Queue(tagged);
        Check(!missing.Compatible && !tagged.IsHandled, "Unknown dispatcher passes through");
        using var router = new ChatRouter(typeof(Dispatcher), clock);
        var entry = new Dispatcher(router);
        Check(router.Enabled && router.Compatible && !router.Stopped, "Default enabled");
        entry.Native(tagged);
        Check(!tagged.IsHandled && tagged.Reads == 0, "Native lookalike unaffected");
        entry.Queue(tagged, nested: true);
        Check(!tagged.IsHandled && tagged.Reads == 0, "Nested native dispatch is not queue output");
        entry.Queue(new Message("handled") { IsHandled = true });
        var actor = new Message("actor") { SourceKind = (XivChatRelationKind)1 };
        var target = new Message("target") { TargetKind = (XivChatRelationKind)1 };
        entry.Queue(actor);
        entry.Queue(target);
        Check(actor.Reads == 0 && target.Reads == 0 && router.Count == 0, "Actor and handled events bypass decoding");
        router.Enabled = false;
        entry.Queue(tagged);
        Check(!tagged.IsHandled && router.Revision == 0, "Disabled bypasses all output");
        router.Enabled = true;
        var blank = new Message("   ");
        entry.Queue(blank);
        var large = new Message(new string('x', 65537));
        entry.Queue(large);
        Check(!blank.IsHandled && !large.IsHandled && router.Count == 0, "No suppression without a copy");

        var item = new Message("untagged ログ") { LogKind = XivChatType.Urgent };
        var copiedBeforePrevent = false;
        item.BeforePrevent = () => copiedBeforePrevent = router.Count == 1;
        entry.Queue(item);
        Check(item.IsHandled && copiedBeforePrevent && router.Revision == 1, "Copy before suppression");
        item.Text = "reused";
        entry.Queue(new Message("ready") { OriginalSender = "Sender" });
        var snapshot = router.Snapshot();
        Check(snapshot[0] == new LogLine("00:00:00", null, "untagged ログ", true) &&
            snapshot[1] == new LogLine("00:00:00", null, "<Sender> ready"), "Text, ordering, severity and sender");
        Check(ReferenceEquals(snapshot[0], router.Snapshot()[0]), "Reuse line references");
        snapshot[0] = new LogLine("", null, "outside");
        Check(router.Snapshot()[0].Text != "outside", "Snapshots cannot mutate the log");
        var bounded = new Message(new string('x', 4094) + "🐈more");
        entry.Queue(bounded);
        var truncated = router.Snapshot()[^1].Text;
        Check(bounded.IsHandled && truncated.Length <= 4096 && truncated.EndsWith("x…", StringComparison.Ordinal), "Unicode-safe length cap");
        router.Clear();
        var revision = router.Revision;
        router.Clear();
        Check(router.Count == 0 && router.Revision == revision, "No unnecessary clear refresh");
        for (var i = 0; i <= 500; i++) entry.Queue(new Message($"item {i}"));
        snapshot = router.Snapshot();
        Check(snapshot.Length == 500 && snapshot[0].Text.EndsWith("item 1", StringComparison.Ordinal)
            && snapshot[^1].Text.EndsWith("item 500", StringComparison.Ordinal), "Rolling history limit");

        var malformed = new Message("invalid") { FailReading = true };
        entry.Queue(malformed);
        entry.Queue(malformed);
        Check(malformed.Reads == 1 && !malformed.IsHandled, "Read failure passes through and waits");
        clock.Advance(1);
        entry.Queue(malformed);
        clock.Advance(2);
        entry.Queue(malformed);
        clock.Advance(3);
        entry.Queue(malformed);
        Check(router.Stopped && malformed.Reads == 3 && !malformed.IsHandled, "Stop after three failures");
        router.Retry();
        entry.Queue(tagged);
        Check(tagged.IsHandled && !router.Stopped, "Explicit retry resumes routing");
        Check(router.Snapshot()[^1].Source == "Dalamud" && router.Snapshot()[^1].Text == "game echo",
            "The same tag on real queue traffic is split from the body");
        router.SetNames(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["TargetLedger"] = "Target Ledger" });
        entry.Queue(new Message("[TargetLedger] active"));
        Check(router.Snapshot()[^1] == new LogLine("00:00:06", "Target Ledger", "active"), "Plugin alias");
        router.Clear();
        Parallel.For(0, 64, i =>
        {
            entry.Queue(new Message($"concurrent {i}"));
            _ = router.Snapshot();
        });
        Check(router.Count == 64, "Concurrent callbacks and snapshots");
        router.Dispose();
        router.Enabled = true;
        var late = new Message("late");
        entry.Queue(late);
        Check(!late.IsHandled && !router.Enabled && router.Count == 0, "Disposal clears and stops callbacks");
        using var timed = new ChatRouter(typeof(Dispatcher), clock);
        var samples = new Dispatcher(timed);
        var plain = new Message("Example notification");
        static void Measure(string scenario, Action run)
        {
            const int n = 10000;
            for (int i = 0; i < 1000; i++) run();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) run();
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"{scenario}: {elapsed.TotalMicroseconds / n:F3} us, {allocated / n} B/event");
        }
        Measure("Actor", () => samples.Native(actor));
        Measure("Unattributed native", () => samples.Native(plain));
        Check(plain.Reads == 0 && timed.Count == 0, "No native message content read");
        Measure("Queued", () => { plain.IsHandled = false; samples.Queue(plain); });
        Check(timed.Count == 500 && plain.IsHandled, "Sustained traffic bounded");
        return count;
    }

    private sealed class TestClock : TimeProvider
    {
        private long seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(seconds);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(long delta) => seconds += delta;
    }

    private sealed class Dispatcher(ChatRouter router)
    {
        public void Queue(Message message, bool nested = false) => UpdateQueue(message, nested);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Native(Message message)
        {
            HandlePrintMessageDetour(message, false);
            GC.KeepAlive(message);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UpdateQueue(Message message, bool nested)
        {
            HandlePrintMessageDetour(message, nested);
            GC.KeepAlive(message);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HandlePrintMessageDetour(Message message, bool nested)
        {
            if (nested) Native(message);
            else router.OnMessage(message);
            GC.KeepAlive(message);
        }
    }

    private sealed class Message(string body) : IHandleableChatMessage
    {
        public string Text { get; set; } = body;
        public XivChatType LogKind { get; init; } = XivChatType.Echo;
        public XivChatRelationKind SourceKind { get; init; }
        public XivChatRelationKind TargetKind { get; init; }
        public int Timestamp => 0;
        public bool IsHandled { get; set; }
        public SeString Sender { get; set; } = null!;
        SeString IMutableChatMessage.Message { get; set; } = null!;
        SeString IChatMessage.Message => throw new NotSupportedException();
        public bool SenderModified => false;
        public bool MessageModified => false;
        public bool FailReading { get; init; }
        public int Reads { get; private set; }
        public ReadOnlySeString OriginalSender { get; init; }
        public ReadOnlySeString OriginalMessage
        {
            get
            {
                Reads++;
                return FailReading ? throw new FormatException() : new ReadOnlySeString(Text);
            }
        }
        public Action? BeforePrevent { get; set; }
        public void PreventOriginal()
        {
            BeforePrevent?.Invoke();
            IsHandled = true;
        }
    }
}
