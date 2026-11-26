using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class WebhookSenderTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private DateTime now;
    private OpsLog log = null!;
    private LoopbackHook hook = null!;
    private readonly List<LoopbackHook> hooks = [];
    private readonly List<TimeSpan> delays = [];
    private CancellationTokenSource cts = null!;
    private Thread? thread;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        log = new OpsLog(() => now);
        hooks.Clear();
        delays.Clear();
        hook = new LoopbackHook();
        cts = new CancellationTokenSource();
        thread = null;
    }

    [TearDown]
    public void TearDown()
    {
        cts.Cancel();
        thread?.Join(TimeSpan.FromSeconds(3));
        cts.Dispose();
        hook.Dispose();
        foreach (var h in hooks) h.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private LoopbackHook NewHook()
    {
        var h = new LoopbackHook();
        hooks.Add(h);
        return h;
    }

    private WebhookTimings FastTimings() => WebhookTimings.Default with
    {
        Attempt = TimeSpan.FromMilliseconds(200),
        Delay = (span, _) =>
        {
            lock (delays) delays.Add(span);
            return true;
        }
    };

    private List<TimeSpan> Delays()
    {
        lock (delays) return [..delays];
    }

    private static OpsSettings Settings(string url, WebhookFormatKind format = WebhookFormatKind.Json,
        IReadOnlyList<string>? events = null) => new(new Secret(url), format, events ?? ["*"]);

    private WebhookSender Sender(OpsSettings settings, WebhookTimings? timings = null, HttpMessageHandler? handler = null)
        => new(new WebhookQueue(), settings, log, timings ?? FastTimings(), handler, () => now);

    private ServerEvent Ev(string kind, string text = "text", string? player = null) =>
        new() { Kind = kind, Utc = now, Text = text, Player = player };

    private static void Send(WebhookSender s, ServerEvent e, bool stopping = false) => s.OnEvent(e, "Server", stopping);

    private sealed class ThrowOnceHandler : DelegatingHandler
    {
        private int thrown;

        public ThrowOnceHandler(string url)
        {
            Url = url;
            InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
        }

        private string Url { get; }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref thrown, 1) == 0) throw new InvalidOperationException(Url);
            return base.Send(request, cancellationToken);
        }
    }

    [Test]
    public void NoContent_CountsAsSent()
    {
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(s.Counters.Sent, Is.EqualTo(1));
        Assert.That(s.Counters.LastResult, Is.EqualTo("ok"));
        Assert.That(s.Counters.LastUtc, Is.EqualTo(now));
    }

    [Test]
    public void ServerErrorThenOk_IsOneSentAfterOneRetry()
    {
        hook.Respond(500);
        hook.Respond(204);
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(s.Counters.Sent, Is.EqualTo(1));
        Assert.That(s.Counters.Failed, Is.EqualTo(0));
        Assert.That(Delays(), Does.Contain(TimeSpan.FromSeconds(2)));
        Assert.That(hook.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public void ThreeServerErrors_FailTheMessage()
    {
        hook.Respond(500);
        hook.Respond(500);
        hook.Respond(500);
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Is.EqualTo(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8) }));
        Assert.That(s.Counters.Failed, Is.EqualTo(1));
        Assert.That(s.Counters.Sent, Is.EqualTo(0));
        Assert.That(errors.Snapshot(), Does.Contain(
            "Webhook: server.started was not delivered to 127.0.0.1: HTTP 500. 1 failed and 0 dropped since start."));
    }

    [Test]
    public void NotFound_FailsWithoutRetry()
    {
        hook.Respond(404);
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
        Assert.That(s.Counters.LastResult, Is.EqualTo("http-404"));
        Assert.That(s.Counters.Failed, Is.EqualTo(1));
    }

    [Test]
    public void TooManyRequests_HonoursRetryAfter()
    {
        hook.Respond(429, ("Retry-After", "1"));
        hook.Respond(204);
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Does.Contain(TimeSpan.FromSeconds(1)));
        Assert.That(s.Counters.Sent, Is.EqualTo(1));

        lock (delays) delays.Clear();
        hook.Respond(429, ("Retry-After", "soon"));
        hook.Respond(204);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Does.Contain(TimeSpan.FromSeconds(5)));
        Assert.That(s.Counters.Sent, Is.EqualTo(2));
    }

    [Test]
    public void SilentHook_EndsEachAttemptAtTheTimeout()
    {
        hook.Hang();
        hook.Hang();
        hook.Hang();
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(s.Counters.Failed, Is.EqualTo(1));
        Assert.That(s.Counters.LastResult, Is.EqualTo("timeout"));
        Assert.That(errors.Snapshot(), Has.Some.Contains("timeout after 10 s"));
    }

    [Test]
    public void Redirect_IsNotFollowed()
    {
        var other = NewHook();
        hook.Respond(302, ("Location", other.Url()));
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
        Assert.That(other.Requests, Is.Empty);
        Assert.That(s.Counters.LastResult, Is.EqualTo("http-302"));
    }

    [Test]
    public void Requests_StartTwoSecondsApart()
    {
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Is.Empty);
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Is.EqualTo(new[] { TimeSpan.FromSeconds(2) }));
        Assert.That(s.Counters.Sent, Is.EqualTo(2));
    }

    [Test]
    public void KindsOutsideEvents_AreNotQueued_WebhookTestAlwaysIs()
    {
        var s = Sender(new OpsSettings(new Secret(hook.Url())));
        Send(s, Ev("lag.caught_up"));
        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Send(s, Ev("webhook.test"));
        Assert.That(s.Queue.Count, Is.EqualTo(1));
    }

    [Test]
    public void PlayerLeft_IsSkippedWhileStopping()
    {
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("player.left"), stopping: true);
        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Send(s, Ev("player.left"));
        Assert.That(s.Queue.Count, Is.EqualTo(1));
    }

    [Test]
    public void Reconfigure_ChangesTheTargetForTheNextMessage()
    {
        var second = NewHook();
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        s.Reconfigure(Settings(second.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
        Assert.That(second.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void ThrowingHandler_FailsThatMessage_LogsTheType_AndTheNextIsDelivered()
    {
        var s = Sender(Settings(hook.Url()), handler: new ThrowOnceHandler(hook.Url()));
        Send(s, Ev("server.started"));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(s.Counters.Failed, Is.EqualTo(1));
        Assert.That(errors.Snapshot(), Has.Some.Contains("InvalidOperationException"));
        s.Step(CancellationToken.None);
        Assert.That(s.Counters.Sent, Is.EqualTo(1));
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void NetworkError_IsRetried_ThenFails()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var s = Sender(Settings($"http://127.0.0.1:{port}/x"));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Is.EqualTo(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8) }));
        Assert.That(s.Counters.Failed, Is.EqualTo(1));
        Assert.That(errors.Snapshot(), Has.Some.Contains("HttpRequestException"));
    }

    [Test]
    public void QueueFull_LogsL313OncePerMinute()
    {
        var s = Sender(Settings(hook.Url()));
        for (var i = 0; i < WebhookQueue.Capacity; i++) Send(s, Ev("server.started"));
        Assert.That(errors.Snapshot(), Is.Empty);
        Send(s, Ev("server.started"));
        Send(s, Ev("server.started"));
        Assert.That(errors.Snapshot(), Is.EqualTo(new[] { "Webhook: queue full, 1 notifications dropped." }));
        now += TimeSpan.FromMinutes(1);
        Send(s, Ev("server.started"));
        Assert.That(errors.Snapshot(), Is.EqualTo(new[]
        {
            "Webhook: queue full, 1 notifications dropped.", "Webhook: queue full, 2 notifications dropped."
        }));
    }

    [Test]
    public void ClockMovingBack_DoesNotStretchTheSpacing()
    {
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        now -= TimeSpan.FromHours(1);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(Delays(), Is.Not.Empty);
        Assert.That(Delays().Max(), Is.LessThanOrEqualTo(TimeSpan.FromSeconds(2)));
    }

    [Test]
    public void ServerStopping_IsLeftForStop_EvenWithTheThreadRunning()
    {
        var timings = WebhookTimings.Default with { Attempt = TimeSpan.FromMilliseconds(200) };
        var s = Sender(Settings(hook.Url()), timings);
        thread = OpsThread.Start("webhook", s.Step, cts.Token, log);
        Send(s, Ev("server.started", "a"));
        Assert.That(hook.WaitForRequests(1, Wait));
        Send(s, Ev("server.stopping"));
        Send(s, Ev("server.started", "b"));
        // The thread has delivered "a" and holds "b" for the spacing wait; only server.stopping is left queued.
        Assert.That(SpinWait.SpinUntil(() => s.Counters.Sent == 1 && s.Queue.Count == 1, Wait), Is.True);
        cts.Cancel();
        Assert.That(thread.Join(Wait));
        s.Stop(TimeSpan.FromSeconds(1.5));
        var requests = hook.Requests;
        Assert.That(requests, Has.Count.EqualTo(3));
        Assert.That(requests[1].Body, Does.Contain("server.stopping"));
        Assert.That(requests[2].Body, Does.Contain("\"text\":\"b\""));
        Assert.That(s.Counters.Failed, Is.EqualTo(0));
    }

    [Test]
    public void Stop_DeliversServerStoppingFirst_WithinTheBudget()
    {
        var s = Sender(Settings(hook.Url()), WebhookTimings.Default with { Attempt = TimeSpan.FromMilliseconds(200) });
        for (var i = 0; i < 20; i++) Send(s, Ev("server.started", "m" + i));
        Send(s, Ev("server.stopping"));
        var sw = Stopwatch.StartNew();
        s.Stop(TimeSpan.FromSeconds(1.5));
        // The 1.5 s budget plus a 0.3 s margin for a loaded test machine (M5 of the hardening review, P3 T9 r0 M6).
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1.8)));
        Assert.That(hook.Requests[0].Body, Does.Contain("server.stopping"));
    }

    [Test]
    public void Stop_ReturnsByTheBudget_WhenTheHookHangs()
    {
        for (var i = 0; i < 10; i++) hook.Hang();
        var s = Sender(Settings(hook.Url()), WebhookTimings.Default with { Attempt = TimeSpan.FromSeconds(10) });
        for (var i = 0; i < 5; i++) Send(s, Ev("server.started"));
        Send(s, Ev("server.stopping"));
        var sw = Stopwatch.StartNew();
        s.Stop(TimeSpan.FromSeconds(1.5));
        // The 1.5 s budget plus a 0.3 s margin for a loaded test machine.
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1.8)));
    }

    [Test]
    public void Stop_WhenAHungHookHoldsTheSendGatePastTheBudget_ClosesAndCountsTheQueue()
    {
        hook.Hang();
        var s = Sender(Settings(hook.Url()), WebhookTimings.Default with { Attempt = TimeSpan.FromSeconds(10) });
        thread = OpsThread.Start("webhook", s.Step, cts.Token, log);
        Send(s, Ev("server.started", "held"));
        Assert.That(hook.WaitForRequests(1, Wait), Is.True);
        for (var i = 0; i < 2; i++) Send(s, Ev("server.started", "queued" + i));
        Send(s, Ev("server.stopping"));
        Assert.That(s.Queue.Count, Is.EqualTo(3));

        s.Stop(TimeSpan.FromMilliseconds(100));

        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Assert.That(s.Counters.Dropped, Is.EqualTo(3));
        // A message the sender thread puts back later is counted too, and stays out.
        s.Queue.PutBack(WebhookMessage.From(Ev("server.started", "late"), "Server"));
        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Assert.That(s.Counters.Dropped, Is.EqualTo(4));
    }

    [Test]
    public void Stop_WithTheUrlOff_CountsTheQueueAsDropped()
    {
        var s = Sender(Settings(hook.Url()));
        for (var i = 0; i < 3; i++) Send(s, Ev("server.started"));
        Send(s, Ev("server.stopping"));
        s.Reconfigure(new OpsSettings());

        s.Stop(TimeSpan.FromSeconds(1));

        Assert.That(hook.Requests, Is.Empty);
        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Assert.That(s.Counters.Dropped, Is.EqualTo(4));
    }

    [Test]
    public void Stop_PastTheBudget_CountsTheMessagesItDidNotSend()
    {
        for (var i = 0; i < 10; i++) hook.Hang();
        var s = Sender(Settings(hook.Url()), WebhookTimings.Default with { Attempt = TimeSpan.FromSeconds(10) });
        for (var i = 0; i < 5; i++) Send(s, Ev("server.started"));
        Send(s, Ev("server.stopping"));

        s.Stop(TimeSpan.FromMilliseconds(300));

        Assert.That(s.Queue.Count, Is.EqualTo(0));
        Assert.That(s.Counters.Sent + s.Counters.Failed + s.Counters.Dropped, Is.EqualTo(6));
    }

    [Test]
    public void FailureLines_HoldTheHostAndNeverThePathOrQuery()
    {
        hook.Respond(500);
        hook.Respond(500);
        hook.Respond(500);
        hook.Hang();
        hook.Hang();
        hook.Hang();
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);

        var s2 = Sender(Settings(hook.Url()), handler: new ThrowOnceHandler(hook.Url()));
        Send(s2, Ev("server.started"));
        s2.Step(CancellationToken.None);

        var lines = errors.Snapshot();
        Assert.That(lines, Has.Count.EqualTo(3));
        foreach (var line in lines)
        {
            Assert.That(line, Does.Contain("127.0.0.1"));
            Assert.That(line, Does.Not.Contain("SECRETPATH"));
            Assert.That(line, Does.Not.Contain("SECRETQUERY"));
        }
    }

    [Test]
    public void ReloadDuringSpacingWait_SendsToTheNewHook()
    {
        var second = NewHook();
        WebhookSender? s = null;
        var timings = FastTimings() with
        {
            Delay = (_, _) =>
            {
                s!.Reconfigure(Settings(second.Url()));
                return true;
            }
        };
        s = Sender(Settings(hook.Url()), timings);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
        Assert.That(second.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void ReloadToOffDuringSpacingWait_SendsNothingAndDropsTheMessage()
    {
        WebhookSender? s = null;
        var timings = FastTimings() with
        {
            Delay = (_, _) =>
            {
                s!.Reconfigure(new OpsSettings());
                return true;
            }
        };
        s = Sender(Settings(hook.Url()), timings);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Has.Count.EqualTo(1));
        Assert.That(s.Counters.Dropped, Is.EqualTo(1));
        Assert.That(s.Queue.Count, Is.EqualTo(0));
    }

    [Test]
    public void RunningThread_ReconfiguredThenEvent_GoesToTheNewHook()
    {
        var second = NewHook();
        var s = Sender(Settings(hook.Url()), WebhookTimings.Default with { Attempt = TimeSpan.FromMilliseconds(200) });
        thread = OpsThread.Start("webhook", s.Step, cts.Token, log);
        // The thread waits for a message inside the queue.
        Assert.That(SpinWait.SpinUntil(() => (thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0, Wait), Is.True);
        s.Reconfigure(Settings(second.Url()));
        Send(s, Ev("settings.reloaded"));
        Assert.That(second.WaitForRequests(1, Wait));
        Assert.That(hook.Requests, Is.Empty);
    }

    [Test]
    public void ReloadToOff_DropsTheQueueWithoutRequests()
    {
        var s = Sender(Settings(hook.Url()));
        for (var i = 0; i < 3; i++) Send(s, Ev("server.started"));
        s.Reconfigure(new OpsSettings());
        s.Step(CancellationToken.None);
        Assert.That(hook.Requests, Is.Empty);
        Assert.That(s.Counters.Dropped, Is.EqualTo(3));
        Assert.That(s.Counters.Enabled, Is.False);
    }

    [Test]
    public void Headers()
    {
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        var r = hook.Requests.Single();
        Assert.That(r.Method, Is.EqualTo("POST"));
        Assert.That(r.Headers["Content-Type"], Does.StartWith("application/json"));
        Assert.That(r.Headers["User-Agent"], Is.EqualTo("rimworld-mp-server/" + MpVersion.Version));
    }

    [Test]
    public void RecoveryAfterFailures_LogsL312()
    {
        hook.Respond(404);
        hook.Respond(204);
        var s = Sender(Settings(hook.Url()));
        Send(s, Ev("server.started"));
        Send(s, Ev("server.started"));
        s.Step(CancellationToken.None);
        s.Step(CancellationToken.None);
        Assert.That(info.Snapshot(), Does.Contain("Webhook: delivering to 127.0.0.1 again after 1 failures."));
    }
}
