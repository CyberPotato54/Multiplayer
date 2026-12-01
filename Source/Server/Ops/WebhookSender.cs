using System.Diagnostics;
using System.Net;
using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

public sealed record WebhookTimings(TimeSpan Attempt, TimeSpan Spacing, TimeSpan FirstRetry, TimeSpan SecondRetry,
    TimeSpan TooManyDefault, TimeSpan StopGrace, Func<TimeSpan, CancellationToken, bool> Delay)
{
    // 10 s, 2 s, 2 s, 8 s, 5 s, 0.5 s; Delay waits on the token and returns false when it fired.
    public static readonly WebhookTimings Default = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(0.5),
        (span, token) => !token.WaitHandle.WaitOne(span));
}

/// <summary>LastResult: none, ok, http-&lt;status&gt;, timeout, error.</summary>
public readonly record struct WebhookCounters(bool Enabled, string? Host, string Format, int Kinds, int Queued,
    long Sent, long Failed, long Dropped, string LastResult, DateTime? LastUtc);

/// <summary>
/// The webhook sink and sender. The sink runs on the server thread; Step runs on the sender's own thread. One request
/// is in flight at a time. The URL is a secret: log lines name the host only.
/// </summary>
public sealed class WebhookSender
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan FullQueueEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FailureEvery = TimeSpan.FromMinutes(10);

    private enum Outcome { Ok, Retry, RateLimited, Fail }

    private readonly record struct AttemptResult(Outcome Outcome, string Result, string Cause, TimeSpan? RetryAfter);

    private readonly OpsLog log;
    private readonly WebhookTimings timings;
    private readonly HttpMessageHandler? handler;
    private readonly Func<DateTime> utcNow;
    private readonly object clientGate = new();
    private readonly object sendGate = new();
    private readonly object dropGate = new();
    private readonly CancellationTokenSource graceCts = new();
    private HttpClient? client;
    private volatile OpsSettings settings;
    private volatile bool stopping;

    private long sent, failed, extraDropped;
    private volatile string lastResult = "none";
    private long lastUtcTicks;
    private long reportedDropped;
    private int consecutiveFailures;
    private DateTime? lastStart;

    public WebhookSender(WebhookQueue queue, OpsSettings settings, OpsLog log, WebhookTimings? timings = null,
        HttpMessageHandler? handler = null, Func<DateTime>? utcNow = null)
    {
        Queue = queue;
        this.settings = settings;
        this.log = log;
        this.timings = timings ?? WebhookTimings.Default;
        this.handler = handler;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public WebhookQueue Queue { get; }

    public OpsSettings Settings => settings;

    public void Reconfigure(OpsSettings newSettings) => settings = newSettings;

    public WebhookCounters Counters
    {
        get
        {
            var s = settings;
            var ticks = Interlocked.Read(ref lastUtcTicks);
            return new WebhookCounters(s.WebhookUrl != null, s.WebhookHost,
                s.WebhookFormat == WebhookFormatKind.Discord ? "discord" : "json", s.WebhookEvents.Count, Queue.Count,
                Interlocked.Read(ref sent), Interlocked.Read(ref failed),
                Queue.Dropped + Interlocked.Read(ref extraDropped), lastResult,
                ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc));
        }
    }

    /// <summary>The sink, on the server thread.</summary>
    public void OnEvent(ServerEvent e, string serverName, bool stopping,
        Func<ServerEvent, IReadOnlyList<string>?>? resolveMentions = null)
    {
        var s = settings;
        if (s.WebhookUrl == null || !s.WantsEvent(e.Kind)) return;
        if (stopping && e.Kind == "player.left") return;

        // The Discord ids are looked up here, on the server thread, and travel only in the message.
        Queue.Add(WebhookMessage.From(e, serverName, resolveMentions?.Invoke(e)));

        long count;
        lock (dropGate)
        {
            var dropped = Queue.Dropped;
            if (dropped <= reportedDropped) return;
            if (!log.Allow("webhook-full", FullQueueEvery)) return;
            count = dropped - reportedDropped;
            reportedDropped = dropped;
        }

        ServerLog.Error($"Webhook: queue full, {count} notifications dropped.");
    }

    /// <summary>Waits up to 0.5 s; handles at most one message; never takes server.stopping (deviation 15).</summary>
    public void Step(CancellationToken stop)
    {
        var s = settings;
        if (s.WebhookUrl == null)
        {
            var n = Queue.DropAll();
            lock (dropGate) reportedDropped = Queue.Dropped;
            if (n == 0) Queue.WaitForMessage(IdleWait, stop);
            return;
        }

        if (!Queue.WaitForMessage(IdleWait, stop)) return;
        if (!Queue.TryTake(out var m)) return;
        Handle(m, stop);
    }

    private void Handle(WebhookMessage m, CancellationToken stop)
    {
        var s = settings;
        var wait = SpacingLeft();
        if (wait > TimeSpan.Zero && !timings.Delay(wait, stop))
        {
            Queue.PutBack(m);
            return;
        }

        var attempts = 0;
        var rateRetried = false;
        var first = true;
        while (true)
        {
            AttemptResult r;
            lock (sendGate)
            {
                if (first && (stopping || stop.IsCancellationRequested))
                {
                    Queue.PutBack(m);
                    return;
                }

                if (first)
                {
                    // A reload during the spacing wait applies to this message. An off URL puts it back so the next Step drops it.
                    s = settings;
                    if (s.WebhookUrl == null)
                    {
                        Queue.PutBack(m);
                        return;
                    }
                }

                r = Attempt(m, s, timings.Attempt, graceCts.Token);
            }

            first = false;
            switch (r.Outcome)
            {
                case Outcome.Ok:
                    Succeeded();
                    return;
                case Outcome.Retry when ++attempts < MaxAttempts:
                    if (!timings.Delay(attempts == 1 ? timings.FirstRetry : timings.SecondRetry, stop))
                    {
                        Failed(m, s, new AttemptResult(Outcome.Fail, "error", "stopped", null));
                        return;
                    }

                    continue;
                case Outcome.RateLimited when !rateRetried:
                    rateRetried = true;
                    if (!timings.Delay(r.RetryAfter ?? timings.TooManyDefault, stop))
                    {
                        Failed(m, s, new AttemptResult(Outcome.Fail, "error", "stopped", null));
                        return;
                    }

                    continue;
                default:
                    Failed(m, s, r);
                    return;
            }
        }
    }

    /// <summary>Spec 3.5 "At stop", on the calling thread.</summary>
    public void Stop(TimeSpan budget)
    {
        var sw = Stopwatch.StartNew();
        stopping = true;
        // Close first, on every branch, so that a message the sender thread holds is counted when it comes back.
        Queue.Close();
        graceCts.CancelAfter(timings.StopGrace);
        var s = settings;
        if (s.WebhookUrl == null)
        {
            if (Monitor.TryEnter(sendGate, budget))
            {
                try { Queue.DropAll(); }
                finally { Monitor.Exit(sendGate); }
            }
            else
                Queue.DropAll();
            return;
        }

        if (!Monitor.TryEnter(sendGate, budget))
        {
            // A request still holds the gate past the budget: nothing more is sent, so the queue counts as dropped.
            Queue.DropAll();
            return;
        }

        try
        {
            var messages = Queue.TakeAllForStop();
            for (var i = 0; i < messages.Count; i++)
            {
                var left = budget - sw.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    Interlocked.Add(ref extraDropped, messages.Count - i);
                    return;
                }

                var r = Attempt(messages[i], s, left < timings.Attempt ? left : timings.Attempt,
                    CancellationToken.None);
                if (r.Outcome == Outcome.Ok) Succeeded();
                else Failed(messages[i], s, r);
            }
        }
        finally
        {
            Monitor.Exit(sendGate);
        }
    }

    private TimeSpan SpacingLeft()
    {
        if (lastStart is not { } at) return TimeSpan.Zero;
        var left = timings.Spacing - (utcNow() - at);
        if (left < TimeSpan.Zero) return TimeSpan.Zero;
        return left > timings.Spacing ? timings.Spacing : left;
    }

    private HttpClient Client()
    {
        lock (clientGate)
        {
            if (client != null) return client;
            var h = handler ?? new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = timings.Attempt
            };
            client = new HttpClient(h, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
            return client;
        }
    }

    private AttemptResult Attempt(WebhookMessage m, OpsSettings s, TimeSpan timeout, CancellationToken extra)
    {
        try
        {
            var body = WebhookFormat.Body(m, s.WebhookFormat);
            using var request = new HttpRequestMessage(HttpMethod.Post, s.WebhookUrl!.Reveal())
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("User-Agent", "rimworld-mp-server/" + MpVersion.Version);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(extra);
            cts.CancelAfter(timeout);
            lastStart = utcNow();
            using var response = Client().Send(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var status = (int)response.StatusCode;
            if (status is >= 200 and < 300) return new AttemptResult(Outcome.Ok, "ok", "", null);
            var result = "http-" + status;
            var cause = "HTTP " + status;
            if (status >= 500) return new AttemptResult(Outcome.Retry, result, cause, null);
            if (status == 429)
            {
                TimeSpan? after = null;
                if (response.Headers.TryGetValues("Retry-After", out var values) &&
                    int.TryParse(values.FirstOrDefault(), out var seconds) && seconds is >= 0 and <= 30)
                    after = TimeSpan.FromSeconds(seconds);
                return new AttemptResult(Outcome.RateLimited, result, cause, after);
            }

            return new AttemptResult(Outcome.Fail, result, cause, null);
        }
        catch (OperationCanceledException)
        {
            if (extra.IsCancellationRequested) return new AttemptResult(Outcome.Fail, "error", "stopped", null);
            return new AttemptResult(Outcome.Retry, "timeout", "timeout after 10 s", null);
        }
        catch (HttpRequestException e)
        {
            return new AttemptResult(Outcome.Retry, "error", e.GetType().Name, null);
        }
        catch (Exception e)
        {
            return new AttemptResult(Outcome.Fail, "error", e.GetType().Name, null);
        }
    }

    private void Succeeded()
    {
        Interlocked.Increment(ref sent);
        lastResult = "ok";
        Interlocked.Exchange(ref lastUtcTicks, utcNow().Ticks);
        var before = Interlocked.Exchange(ref consecutiveFailures, 0);
        if (before > 0)
            ServerLog.Log($"Webhook: delivering to {settings.WebhookHost} again after {before} failures.");
    }

    private void Failed(WebhookMessage m, OpsSettings s, AttemptResult r)
    {
        var total = Interlocked.Increment(ref failed);
        Interlocked.Increment(ref consecutiveFailures);
        lastResult = r.Result;
        Interlocked.Exchange(ref lastUtcTicks, utcNow().Ticks);
        if (!log.Allow("webhook:" + r.Cause, FailureEvery)) return;
        var dropped = Queue.Dropped + Interlocked.Read(ref extraDropped);
        ServerLog.Error(
            $"Webhook: {m.Kind} was not delivered to {s.WebhookHost}: {r.Cause}. {total} failed and {dropped} dropped since start.");
    }
}
