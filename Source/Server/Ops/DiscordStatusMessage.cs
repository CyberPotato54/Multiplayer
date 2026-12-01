using System.Net;
using System.Text;
using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Notes;
using Tomlyn.Model;

namespace Multiplayer.Server.Ops;

/// <summary>
/// One Discord message that the server posts once and then edits in place: who is up, on which build, who is online.
/// It runs on its own thread (<see cref="Step"/>), reads an immutable snapshot, and never touches game state. It posts
/// <c>url?wait=true</c> to get the message id, then patches <c>url/messages/id</c>; an edit is made at most once a minute
/// and only when the text changed; a 404 (the message was deleted) posts a new one, at most five new messages an hour.
/// The webhook URL and the message id are never logged, shown or put in an exception message; a log line names the host
/// only. The ids sit in status-message.toml (mode 600), and another numeric webhook id in the URL posts a new message.
/// </summary>
public sealed class DiscordStatusMessage
{
    public const string FileName = "status-message.toml";
    public const int EditEverySeconds = 60, MaxNewMessagesPerHour = 5, MaxFileBytes = 4096;

    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan FailureLogEvery = TimeSpan.FromMinutes(10);

    private enum Outcome { Ok, NotFound, Failed }

    private readonly record struct Response(Outcome Outcome, string Result, string Cause, string? MessageId);

    private readonly Func<OpsSettings> ops;
    private readonly Func<SocialSettings> social;
    private readonly Func<StatusBoardSnapshot?> snapshot;
    private readonly OpsLog log;
    private readonly WebhookTimings timings;
    private readonly HttpMessageHandler? handler;
    private readonly Func<DateTime> utcNow;
    private readonly SmallTomlStore store;
    private readonly object gate = new();
    private readonly CancellationTokenSource graceCts = new();
    private readonly Queue<DateTime> newMessages = new();
    private HttpClient? client;
    private volatile string lastResult = "none";
    private volatile bool stopping;

    private string webhookId = "", messageId = "";
    private string? lastBody;
    private DateTime lastAttempt = DateTime.MinValue;
    private DateTime notBefore = DateTime.MinValue;
    private string? lastServerName;
    private string? lastUrl;

    public DiscordStatusMessage(string dataDir, Func<OpsSettings> ops, Func<SocialSettings> social,
        Func<StatusBoardSnapshot?> snapshot, OpsLog log, Func<DateTime>? utcNow = null, WebhookTimings? timings = null,
        HttpMessageHandler? handler = null)
    {
        this.ops = ops;
        this.social = social;
        this.snapshot = snapshot;
        this.log = log;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.timings = timings ?? WebhookTimings.Default;
        this.handler = handler;
        store = new SmallTomlStore(Path.Combine(dataDir, FileName), MaxFileBytes, 1, Build, Apply,
            reset: () => (webhookId, messageId) = ("", ""), logPrefix: "Status message");
    }

    /// <summary>none, off, ok, http-&lt;status&gt;, timeout or error. Never a URL or an id.</summary>
    public string LastResult => lastResult;

    public bool HasMessage => messageId.Length > 0;

    /// <summary>True while the message is switched on: a discord webhook with a url and statusMessage = true.</summary>
    public bool IsOn => Enabled(ops());

    /// <summary>Reads the ids of the last run. Call once, before the thread starts.</summary>
    public void Load() => store.Load();

    private TomlTable Build() => new()
    {
        ["webhook"] = webhookId,
        ["message"] = messageId
    };

    private void Apply(TomlTable root)
    {
        var hook = Digits(root, "webhook", true);
        var message = Digits(root, "message", false);
        webhookId = hook;
        messageId = message;
    }

    private static string Digits(TomlTable t, string key, bool allowEmpty)
    {
        if (!t.TryGetValue(key, out var v)) return "";
        if (v is not string s || s.Length > 25) throw new FormatException(key);
        if (s.Length == 0 && allowEmpty) return "";
        foreach (var c in s)
            if (c < '0' || c > '9')
                throw new FormatException(key);
        return s;
    }

    /// <summary>The thread body: waits up to half a second, then runs <see cref="Tick"/>.</summary>
    public void Step(CancellationToken ct)
    {
        if (ct.WaitHandle.WaitOne(IdleWait)) return;
        Tick(ct);
    }

    private bool Enabled(OpsSettings o) =>
        o.WebhookUrl != null && o.WebhookFormat == WebhookFormatKind.Discord && social().StatusMessage;

    /// <summary>One pass: posts or edits when the text changed and the time is right.</summary>
    public void Tick(CancellationToken ct)
    {
        lock (gate)
        {
            if (stopping || ct.IsCancellationRequested) return;
            var o = ops();
            if (!Enabled(o))
            {
                Retire(o, null);
                lastResult = "off";
                return;
            }

            var snap = snapshot();
            if (snap == null) return;

            var now = utcNow();
            if (now < notBefore) return;

            var id = WebhookIdOf(o.WebhookUrl!.Reveal());
            var body = StatusBoardText.Body(snap);
            lastServerName = snap.ServerName;

            // Another webhook than the one that holds the message: that message is not ours to edit.
            if (id != webhookId && messageId.Length > 0)
            {
                Retire(o, id);
                lastBody = null;
            }

            var haveMessage = messageId.Length > 0;
            if (haveMessage && body == lastBody) return;
            if (haveMessage && (now - lastAttempt).TotalSeconds < EditEverySeconds) return;

            lastAttempt = now;
            var text = StatusBoardText.Build(snap);
            Response r = default;
            if (haveMessage)
            {
                r = Send(o, HttpMethod.Patch, o.WebhookUrl!.Reveal(), "messages/" + messageId, text, timings.Attempt, ct);
                if (r.Outcome == Outcome.NotFound)
                {
                    messageId = "";
                    haveMessage = false;
                }
            }

            if (!haveMessage)
            {
                if (!MayPostNew(now))
                {
                    lastResult = "capped";
                    if (log.Allow("status-message:capped", FailureLogEvery))
                        ServerLog.Error($"Status message: not posting a new message, {MaxNewMessagesPerHour} were posted in the last hour.");
                    return;
                }
                newMessages.Enqueue(now);
                r = Send(o, HttpMethod.Post, o.WebhookUrl!.Reveal(), null, text, timings.Attempt, ct);
                if (r.Outcome == Outcome.Ok && r.MessageId == null)
                    r = new Response(Outcome.Failed, "error", "no message id", null);
                if (r.Outcome == Outcome.Ok)
                {
                    messageId = r.MessageId!;
                    webhookId = id;
                    lastUrl = o.WebhookUrl!.Reveal();
                    store.MarkDirty();
                    store.Flush();
                }
            }

            Finish(r, o, body, now);
        }
    }

    private bool MayPostNew(DateTime now)
    {
        while (newMessages.Count > 0 && now - newMessages.Peek() >= TimeSpan.FromHours(1)) newMessages.Dequeue();
        return newMessages.Count < MaxNewMessagesPerHour;
    }

    private void Finish(Response r, OpsSettings o, string body, DateTime now)
    {
        lastResult = r.Result;
        if (r.Outcome == Outcome.Ok)
        {
            lastBody = body;
            notBefore = DateTime.MinValue;
            lastUrl = o.WebhookUrl!.Reveal();
            return;
        }

        // A failed attempt waits a full edit window before the next, so a broken hook is asked once a minute at most.
        notBefore = now.AddSeconds(EditEverySeconds);
        if (log.Allow("status-message:" + r.Cause, FailureLogEvery))
            ServerLog.Error($"Status message: could not update the message at {o.WebhookHost}: {r.Cause}.");
    }

    /// <summary>
    /// The numeric webhook id of a Discord webhook URL (the segment after "webhooks"), or "" for any other shape. The
    /// token after it is never kept.
    /// </summary>
    public static string WebhookIdOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "";
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < parts.Length; i++)
            if (parts[i] == "webhooks")
            {
                var id = parts[i + 1];
                return id.Length is > 0 and <= 25 && id.All(c => c is >= '0' and <= '9') ? id : "";
            }

        return "";
    }

    private static string RequestUrl(string url, HttpMethod method, string? tail)
    {
        var cut = url.IndexOfAny(new[] { '?', '#' });
        var bare = (cut >= 0 ? url.Substring(0, cut) : url).TrimEnd('/');
        return method == HttpMethod.Post ? bare + "?wait=true" : bare + "/" + tail;
    }

    private static string JsonBody(string content)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("content", content);
            w.WriteStartObject("allowed_mentions");
            w.WriteStartArray("parse");
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private HttpClient Client()
    {
        if (client != null) return client;
        var h = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = timings.Attempt
        };
        client = new HttpClient(h, handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        return client;
    }

    /// <summary>One request with the sender's retry rules: a 5xx or a timeout twice more, a 429 once after Retry-After.</summary>
    private Response Send(OpsSettings o, HttpMethod method, string url, string? tail, string content, TimeSpan timeout,
        CancellationToken ct)
    {
        var attempts = 0;
        var rateRetried = false;
        while (true)
        {
            var (response, retry, wait) = Attempt(method, RequestUrl(url, method, tail), content, timeout, ct);
            if (response.Outcome != Outcome.Failed || retry == Retry.None) return response;

            if (retry == Retry.Server)
            {
                if (++attempts >= 3) return response;
                if (!timings.Delay(attempts == 1 ? timings.FirstRetry : timings.SecondRetry, ct))
                    return new Response(Outcome.Failed, "error", "stopped", null);
            }
            else
            {
                if (rateRetried) return response;
                rateRetried = true;
                if (!timings.Delay(wait ?? timings.TooManyDefault, ct))
                    return new Response(Outcome.Failed, "error", "stopped", null);
            }
        }
    }

    private enum Retry { None, Server, RateLimit }

    private (Response, Retry, TimeSpan?) Attempt(HttpMethod method, string url, string content, TimeSpan timeout,
        CancellationToken extra)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = new StringContent(JsonBody(content), Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("User-Agent", "rimworld-mp-server/" + MpVersion.Version);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(extra, graceCts.Token);
            cts.CancelAfter(timeout);
            using var response = Client().Send(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var status = (int)response.StatusCode;
            if (status is >= 200 and < 300)
            {
                string? id = null;
                if (method == HttpMethod.Post) id = ReadId(response, cts.Token);
                return (new Response(Outcome.Ok, "ok", "", id), Retry.None, null);
            }

            var result = "http-" + status;
            var cause = "HTTP " + status;
            if (status == 404 && method == HttpMethod.Patch)
                return (new Response(Outcome.NotFound, result, cause, null), Retry.None, null);
            if (status >= 500) return (new Response(Outcome.Failed, result, cause, null), Retry.Server, null);
            if (status == 429)
            {
                TimeSpan? after = null;
                if (response.Headers.TryGetValues("Retry-After", out var values) &&
                    int.TryParse(values.FirstOrDefault(), out var seconds) && seconds is >= 0 and <= 30)
                    after = TimeSpan.FromSeconds(seconds);
                return (new Response(Outcome.Failed, result, cause, null), Retry.RateLimit, after);
            }

            return (new Response(Outcome.Failed, result, cause, null), Retry.None, null);
        }
        catch (OperationCanceledException)
        {
            if (extra.IsCancellationRequested || stopping)
                return (new Response(Outcome.Failed, "error", "stopped", null), Retry.None, null);
            return (new Response(Outcome.Failed, "timeout", "timeout", null), Retry.Server, null);
        }
        catch (HttpRequestException e)
        {
            return (new Response(Outcome.Failed, "error", e.GetType().Name, null), Retry.Server, null);
        }
        catch (Exception e)
        {
            return (new Response(Outcome.Failed, "error", e.GetType().Name, null), Retry.None, null);
        }
    }

    private static string? ReadId(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            // The body read has the same token as the request, so a server that stalls mid-body ends at the timeout.
            using var stream = response.Content.ReadAsStreamAsync(token).GetAwaiter().GetResult();
            var buffer = new byte[4096];
            var read = 0;
            int n;
            while (read < buffer.Length &&
                   (n = stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), token).AsTask().GetAwaiter().GetResult()) > 0)
                read += n;
            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(buffer, 0, read));
            if (!doc.RootElement.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) return null;
            var text = id.GetString();
            return text is { Length: > 0 and <= 25 } && text.All(c => c is >= '0' and <= '9') ? text : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The message will not be updated any more (the switch was turned off, or the url went to another webhook): one last
    /// edit that says so, on the url that holds it, one call and no retry, then the id is forgotten so a later start posts a
    /// new message. newId is the id of the url now set, or null when there is none to compare.
    /// </summary>
    private void Retire(OpsSettings o, string? newId)
    {
        if (messageId.Length == 0) return;

        var url = lastUrl;
        if (url == null && o.WebhookUrl != null && WebhookIdOf(o.WebhookUrl.Reveal()) == webhookId)
            url = o.WebhookUrl.Reveal();
        if (url != null && !stopping)
        {
            var r = Attempt(HttpMethod.Patch, RequestUrl(url, HttpMethod.Patch, "messages/" + messageId),
                StatusBoardText.Retired(lastServerName), timings.Attempt, CancellationToken.None).Item1;
            if (r.Outcome == Outcome.Failed && log.Allow("status-message:retire", FailureLogEvery))
                ServerLog.Error("Status message: the old message could not be marked as retired" + HostPhrase(url) + $": {r.Cause}.");
        }

        messageId = "";
        webhookId = "";
        lastUrl = null;
        store.MarkDirty();
        store.Flush();
    }

    /// <summary>" at host" for a url, or nothing. Only the host, never the path or the token.</summary>
    private static string HostPhrase(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? " at " + uri.Host : "";

    /// <summary>At stop: one edit to the stopped text within the budget, then the ids are written.</summary>
    public void Stop(TimeSpan budget)
    {
        stopping = true;
        graceCts.CancelAfter(budget);
        if (!Monitor.TryEnter(gate, budget)) return;
        try
        {
            var o = ops();
            // Only the webhook that holds the message gets the stopped text.
            if (Enabled(o) && messageId.Length > 0 && lastServerName != null && budget > TimeSpan.Zero &&
                WebhookIdOf(o.WebhookUrl!.Reveal()) == webhookId)
            {
                var timeout = budget < timings.Attempt ? budget : timings.Attempt;
                var r = Attempt(HttpMethod.Patch, RequestUrl(o.WebhookUrl!.Reveal(), HttpMethod.Patch, "messages/" + messageId),
                    StatusBoardText.Stopped(lastServerName, utcNow()), timeout, CancellationToken.None).Item1;
                lastResult = r.Result;
            }

            store.Flush();
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }
}
