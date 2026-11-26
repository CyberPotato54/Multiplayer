using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class OpsThreadTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private CancellationTokenSource cts = null!;
    private readonly List<Thread> threads = [];
    private readonly List<ManualResetEventSlim> gates = [];
    private OpsLog log = null!;

    // M5 of the hardening review (P3 T2 minor 2): the thread under test reads the clock through OpsLog's delegate while
    // the test thread moves it, so the time is kept in a field read and written with a fence.
    private long nowTicks;

    private DateTime now
    {
        get => new(Volatile.Read(ref nowTicks), DateTimeKind.Utc);
        set => Volatile.Write(ref nowTicks, value.Ticks);
    }

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        cts = new CancellationTokenSource();
        threads.Clear();
        gates.Clear();
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        log = new OpsLog(() => now);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var g in gates) g.Set();
        cts.Cancel();
        foreach (var t in threads) t.Join(TimeSpan.FromSeconds(2));
        cts.Dispose();
        foreach (var g in gates) g.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private ManualResetEventSlim Gate()
    {
        var g = new ManualResetEventSlim();
        gates.Add(g);
        return g;
    }

    private Thread Start(string name, Action<CancellationToken> step, Func<int, TimeSpan>? wait = null)
    {
        var t = OpsThread.Start(name, step, cts.Token, log, wait);
        threads.Add(t);
        return t;
    }

    [Test]
    public void StepThatThrowsOnce_KeepsTheThreadAlive_AndLogsTypesAndFramesWithoutMessages()
    {
        var reached = Gate();
        var calls = 0;
        var t = Start("test", _ =>
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 1) throw new InvalidOperationException("OUTER-SECRET", new IOException("INNER-SECRET"));
            if (n >= 2) reached.Set();
            Thread.Yield();
        }, _ => TimeSpan.Zero);

        Assert.That(reached.Wait(Wait), Is.True);
        Assert.That(t.IsAlive, Is.True);
        var lines = errors.Snapshot();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.StartWith("Operations fault in test: InvalidOperationException."));
        Assert.That(lines[0], Does.Contain("  inner: IOException"));
        Assert.That(lines[0], Does.Contain(" at "));
        Assert.That(lines[0], Does.Not.Contain("OUTER-SECRET"));
        Assert.That(lines[0], Does.Not.Contain("INNER-SECRET"));
    }

    [Test]
    public void ThrowingLogSink_KeepsTheThreadAlive()
    {
        ServerLog.error = _ => throw new IOException("sink");
        // M5 of the hardening review (P3 T2 minor 4): the sink is restored in a finally block.
        try
        {
            var reached = Gate();
            var calls = 0;
            var t = Start("test", _ =>
            {
                var n = Interlocked.Increment(ref calls);
                if (n == 1) throw new InvalidOperationException("x");
                if (n >= 2) reached.Set();
                Thread.Yield();
            }, _ => TimeSpan.Zero);

            Assert.That(reached.Wait(Wait), Is.True);
            Assert.That(t.IsAlive, Is.True);
        }
        finally
        {
            ServerLog.error = errors.Add;
        }
    }

    [Test]
    public void Allow_AfterTheClockMovedBack_IsTrue()
    {
        var every = TimeSpan.FromMinutes(10);
        Assert.That(log.Allow("k", every), Is.True);
        now = now.AddMinutes(1);
        Assert.That(log.Allow("k", every), Is.False);
        now = now.AddHours(-1);
        Assert.That(log.Allow("k", every), Is.True);
    }

    [Test]
    public void DefaultWait_Is_5_10_20_40_60_60()
    {
        var seconds = Enumerable.Range(1, 6).Select(n => (int)OpsThread.DefaultWait(n).TotalSeconds).ToArray();
        Assert.That(seconds, Is.EqualTo(new[] { 5, 10, 20, 40, 60, 60 }));
    }

    [Test]
    public void AlwaysThrowing_AsksTheInjectedWaits_AndLogsOncePerTenMinutes()
    {
        var asked = new List<int>();
        var sixth = Gate();
        var seventh = Gate();
        var hold = Gate();
        Start("test", _ => throw new InvalidOperationException("x"), n =>
        {
            lock (asked) asked.Add(n);
            if (n == 6)
            {
                sixth.Set();
                hold.Wait(Wait);
            }

            if (n == 7) seventh.Set();
            // M5 of the hardening review (P3 T2 minor 1): after the seventh fault the thread waits instead of spinning
            // until TearDown cancels it.
            return n > 7 ? TimeSpan.FromMilliseconds(50) : TimeSpan.Zero;
        });

        Assert.That(sixth.Wait(Wait), Is.True);
        lock (asked) Assert.That(asked.Take(6), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
        Assert.That(errors.Snapshot(), Has.Count.EqualTo(1));
        now = now.AddMinutes(10);
        hold.Set();
        Assert.That(seventh.Wait(Wait), Is.True);
        Assert.That(errors.WaitFor("Operations fault in test", Wait, 2), Is.True);
    }

    [Test]
    public void NormalReturn_ResetsTheWait()
    {
        var asked = new List<int>();
        var done = Gate();
        var calls = 0;
        Start("test", _ =>
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 3) return;
            if (n > 4)
            {
                cts.Cancel();
                return;
            }

            throw new InvalidOperationException("x");
        }, n =>
        {
            lock (asked)
            {
                asked.Add(n);
                if (asked.Count == 3) done.Set();
            }

            return TimeSpan.Zero;
        });

        Assert.That(done.Wait(Wait), Is.True);
        lock (asked) Assert.That(asked.Take(3), Is.EqualTo(new[] { 1, 2, 1 }));
    }

    [Test]
    public void ThrowAfterStop_EndsTheThreadWithoutALogLine()
    {
        var t = Start("test", _ =>
        {
            cts.Cancel();
            throw new InvalidOperationException("x");
        });

        Assert.That(t.Join(TimeSpan.FromSeconds(1)), Is.True);
        Assert.That(errors.Snapshot(), Is.Empty);
    }

    [Test]
    public void Guard_CatchesAndLogs_AndTheNextCallRuns()
    {
        var calls = 0;
        var guarded = log.Guard("countdown", () =>
        {
            if (++calls == 1) throw new InvalidOperationException("x");
        });

        guarded();
        guarded();
        Assert.That(calls, Is.EqualTo(2));
        var lines = errors.Snapshot();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.StartWith("Operations fault in countdown:"));
    }

    [Test]
    public void Describe_NeverHoldsMessages()
    {
        var e = new InvalidOperationException("https://example.com/hook/SECRET", new IOException("http://x/y"));
        Assert.That(OpsLog.Describe(e), Does.Not.Contain("://"));
    }
}
