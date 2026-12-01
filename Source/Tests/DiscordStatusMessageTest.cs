using System.Net;
using System.Text;
using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class DiscordStatusMessageTest
{
    private const string Token = "tokentokentoken987";
    private const string Url = "https://discord.example/api/webhooks/123456789/" + Token;
    private const string Settings = "[webhook]\nurl = \"" + Url + "\"\nformat = \"discord\"\n[social]\nstatusMessage = true\n";

    private sealed record Sent(string Method, string Url, string Body);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public readonly List<Sent> Requests = [];
        public readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> Script = new();
        public int NextId = 555;
        public int? PatchStatus;

        public static HttpResponseMessage Status(int code, string? body = null, (string, string)? header = null)
        {
            var response = new HttpResponseMessage((HttpStatusCode)code);
            if (body != null) response.Content = new StringContent(body, Encoding.UTF8, "application/json");
            if (header is { } h) response.Headers.TryAddWithoutValidation(h.Item1, h.Item2);
            return response;
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(new Sent(request.Method.Method, request.RequestUri!.ToString(),
                request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult()));
            if (Script.Count > 0) return Script.Dequeue()(request);
            if (PatchStatus is { } code && request.Method == HttpMethod.Patch) return Status(code);
            return request.Method == HttpMethod.Post
                ? Status(200, "{\"id\":\"" + NextId++ + "\",\"content\":\"x\"}")
                : Status(200, "{}");
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Send(request, ct));
    }

    private TempDataDir dir = null!;
    private FakeHandler http = null!;
    private DateTime now;
    private List<string> info = null!;
    private List<string> errors = null!;
    private List<TimeSpan> delays = null!;
    private StatusBoardSnapshot? snap;
    private string settingsText = Settings;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        http = new FakeHandler();
        now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        info = [];
        errors = [];
        delays = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        settingsText = Settings;
        snap = Snapshot(3);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        http.Dispose();
        dir.Dispose();
    }

    private StatusBoardSnapshot Snapshot(int online, string name = "Test") => new(name, now.AddHours(-3), now, "0.1.2+abc1234",
        Enumerable.Range(0, online).Select(i => new StatusBoardPlayer("p" + i, i == 2 ? null : "p" + i + "'s colony")).ToList());

    private DiscordStatusMessage New(string? settings = null)
    {
        var read = SettingsFile.Read(settings ?? settingsText);
        Assert.That(read.Problem, Is.Null);
        var timings = new WebhookTimings(TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(0.5), (span, _) =>
            {
                delays.Add(span);
                return true;
            });
        var message = new DiscordStatusMessage(dir.Path, () => read.Tables.Ops, () => read.Tables.Social,
            () => snap == null ? null : snap with { NowUtc = now }, new OpsLog(() => now), () => now, timings, http);
        message.Load();
        return message;
    }

    private static void Tick(DiscordStatusMessage m) => m.Tick(CancellationToken.None);

    private static string ContentOf(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("content").GetString()!;

    // ---- post and edit ----

    [Test]
    public void TheFirstCall_IsAPostWithWait_AndTheReturnedIdIsStored()
    {
        var m = New();

        Tick(m);

        var post = http.Requests.Single();
        Assert.That((post.Method, post.Url), Is.EqualTo(("POST", Url + "?wait=true")));
        Assert.That(m.HasMessage, Is.True);
        Assert.That(m.LastResult, Is.EqualTo("ok"));
        var file = File.ReadAllText(dir.File(DiscordStatusMessage.FileName));
        Assert.That(file, Does.Contain("555").And.Contain("123456789"));
    }

    [Test]
    public void TheBody_IsTheContentAndAnEmptyParseList_AndNothingElse()
    {
        var m = New();
        Tick(m);

        using var doc = JsonDocument.Parse(http.Requests.Single().Body);
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.That(names, Is.EqualTo(new[] { "content", "allowed_mentions" }));
        var mentions = doc.RootElement.GetProperty("allowed_mentions");
        Assert.That(mentions.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "parse" }));
        Assert.That(mentions.GetProperty("parse").GetArrayLength(), Is.EqualTo(0));
    }

    [Test]
    public void TheContent_HasTheLinesOfTheDesign()
    {
        var m = New();
        Tick(m);

        Assert.That(ContentOf(http.Requests.Single().Body), Is.EqualTo(
            "**Test**: up since 2026-11-29 09:00 UTC. Build 0.1.2+abc1234.\n" +
            "Online (3): p0 (p0's colony), p1 (p1's colony), p2 (no colony yet).\n" +
            "Updated 2026-11-29 12:00 UTC."));
    }

    [Test]
    public void TheNextCall_IsAPatchOfTheMessage_WithTheExactBody()
    {
        var m = New();
        Tick(m);
        snap = Snapshot(1);
        now = now.AddSeconds(60);

        Tick(m);

        var patch = http.Requests[1];
        Assert.That((patch.Method, patch.Url), Is.EqualTo(("PATCH", Url + "/messages/555")));
        var expected = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["content"] = StatusBoardText.Build(snap! with { NowUtc = now }),
            ["allowed_mentions"] = new Dictionary<string, object> { ["parse"] = Array.Empty<string>() }
        });
        Assert.That(patch.Body, Is.EqualTo(expected));
    }

    [Test]
    public void NoEdit_WhenTheTextIsUnchanged_EvenAfterAWhile()
    {
        var m = New();
        Tick(m);

        now = now.AddMinutes(10);
        Tick(m);

        Assert.That(http.Requests, Has.Count.EqualTo(1), "only the Updated line differs");
    }

    [Test]
    public void AtMostOneEditEverySixtySeconds()
    {
        var m = New();
        Tick(m);
        snap = Snapshot(1);

        now = now.AddSeconds(59);
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(1));

        now = now.AddSeconds(1);
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(2));

        snap = Snapshot(2);
        now = now.AddSeconds(30);
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public void ARestart_EditsTheMessageItHolds_NoNewPost()
    {
        Tick(New());
        http.Requests.Clear();

        var again = New();
        Tick(again);

        Assert.That(http.Requests.Single().Method, Is.EqualTo("PATCH"));
        Assert.That(http.Requests.Single().Url, Does.EndWith("/messages/555"));
    }

    // ---- failures ----

    [Test]
    public void A404OnTheEdit_PostsANewMessage_AndKeepsItsId()
    {
        var m = New();
        Tick(m);
        snap = Snapshot(1);
        now = now.AddSeconds(60);
        http.Script.Enqueue(_ => FakeHandler.Status(404, "{\"message\":\"Unknown Webhook\"}"));

        Tick(m);

        Assert.That(http.Requests.Select(r => r.Method), Is.EqualTo(new[] { "POST", "PATCH", "POST" }));
        Assert.That(File.ReadAllText(dir.File(DiscordStatusMessage.FileName)), Does.Contain("556"));
        Assert.That(m.LastResult, Is.EqualTo("ok"));
    }

    [Test]
    public void RepeatedDeletedMessages_AreCapped_AtFiveNewMessagesAnHour()
    {
        var m = New();
        http.PatchStatus = 404;
        for (var i = 0; i < 12; i++)
        {
            snap = Snapshot(i % 5 + 1, "T" + i);
            now = now.AddSeconds(61);
            Tick(m);
        }

        Assert.That(http.Requests.Count(r => r.Method == "POST"), Is.EqualTo(DiscordStatusMessage.MaxNewMessagesPerHour));
        Assert.That(m.LastResult, Is.EqualTo("capped"));
        Assert.That(errors.Count(e => e.Contains("not posting a new message")), Is.EqualTo(1), "logged once");

        now = now.AddHours(1);
        snap = Snapshot(2, "later");
        Tick(m);
        Assert.That(http.Requests.Count(r => r.Method == "POST"), Is.EqualTo(DiscordStatusMessage.MaxNewMessagesPerHour + 1));
    }

    [Test]
    public void A429_WaitsRetryAfter_Once()
    {
        http.Script.Enqueue(_ => FakeHandler.Status(429, "{}", ("Retry-After", "3")));
        var m = New();

        Tick(m);

        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(3) }));
        Assert.That(http.Requests, Has.Count.EqualTo(2));
        Assert.That(m.LastResult, Is.EqualTo("ok"));
    }

    [Test]
    public void A429_WithALongRetryAfter_WaitsTheDefault_AndASecond429Fails()
    {
        http.Script.Enqueue(_ => FakeHandler.Status(429, "{}", ("Retry-After", "999")));
        http.Script.Enqueue(_ => FakeHandler.Status(429, "{}"));
        var m = New();

        Tick(m);

        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(5) }));
        Assert.That(m.LastResult, Is.EqualTo("http-429"));
        Assert.That(m.HasMessage, Is.False);
    }

    [Test]
    public void A5xx_IsRetriedTwice_WithTheSendersSpacing()
    {
        http.Script.Enqueue(_ => FakeHandler.Status(500));
        http.Script.Enqueue(_ => FakeHandler.Status(502));
        var m = New();

        Tick(m);

        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8) }));
        Assert.That(http.Requests, Has.Count.EqualTo(3));
        Assert.That(m.LastResult, Is.EqualTo("ok"));
    }

    [Test]
    public void ThreeFailures_GiveUpForAWindow_AndLogOnceWithTheHostOnly()
    {
        for (var i = 0; i < 6; i++) http.Script.Enqueue(_ => FakeHandler.Status(500));
        var m = New();

        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(3));
        Assert.That(m.LastResult, Is.EqualTo("http-500"));

        now = now.AddSeconds(59);
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(3), "no sooner than a window");

        now = now.AddSeconds(1);
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(6));

        Assert.That(errors, Has.Count.EqualTo(1), "one line for the same cause");
        Assert.That(errors[0], Does.Contain("discord.example"));
    }

    [Test]
    public void ARefusal_IsNotRetried()
    {
        http.Script.Enqueue(_ => FakeHandler.Status(401, "{}"));
        var m = New();
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(1));
        Assert.That(m.LastResult, Is.EqualTo("http-401"));
    }

    [Test]
    public void APostWithoutAnId_IsAFailure_NotAStoredMessage()
    {
        http.Script.Enqueue(_ => FakeHandler.Status(200, "{\"nope\":1}"));
        var m = New();
        Tick(m);
        Assert.That(m.HasMessage, Is.False);
        Assert.That(m.LastResult, Is.EqualTo("error"));
    }

    // ---- switches ----

    [Test]
    public void ADifferentWebhookId_PostsANewMessage()
    {
        Tick(New());
        http.Requests.Clear();
        var other = Settings.Replace("123456789", "987654321");
        snap = Snapshot(1);
        now = now.AddSeconds(61);

        Tick(New(other));

        var post = http.Requests.Single();
        Assert.That((post.Method, post.Url), Is.EqualTo(("POST", other.Split('"')[1] + "?wait=true")));
    }

    [Test]
    public void AJsonFormatWebhook_AnAbsentUrl_AndASwitchOff_DoNothing()
    {
        Tick(New(Settings.Replace("format = \"discord\"", "format = \"json\"")));
        Tick(New("[social]\nstatusMessage = true\n"));
        Tick(New(Settings.Replace("statusMessage = true", "statusMessage = false")));
        Tick(New("gameName = \"x\"\n"));

        Assert.That(http.Requests, Is.Empty);
        Assert.That(File.Exists(dir.File(DiscordStatusMessage.FileName)), Is.False);
    }

    [Test]
    public void WithNoSnapshot_NothingIsSent()
    {
        snap = null;
        Tick(New());
        Assert.That(http.Requests, Is.Empty);
    }

    // ---- the URL and the id are secret ----

    [Test]
    public void TheUrlToken_IsInNoLogLine_NoFile_NoResultAndNoException()
    {
        var thrower = new ThrowingHandler();
        var read = SettingsFile.Read(Settings);
        var m = new DiscordStatusMessage(dir.Path, () => read.Tables.Ops, () => read.Tables.Social,
            () => snap, new OpsLog(() => now), () => now,
            new WebhookTimings(TimeSpan.FromSeconds(1), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
                TimeSpan.Zero, (_, _) => true), thrower);

        Tick(m);
        now = now.AddSeconds(61);
        Tick(m);

        var everything = string.Join("\n", info.Concat(errors)) + m.LastResult;
        Assert.That(everything, Does.Not.Contain(Token));
        Assert.That(everything, Does.Not.Contain("123456789"));
        Assert.That(errors, Is.Not.Empty);
        Assert.That(m.LastResult, Is.AnyOf("error", "timeout"));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("failed to reach " + request.RequestUri);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("failed to reach " + request.RequestUri);
    }

    [Test]
    public void TheStateFile_HoldsNoToken_AndIsWrittenSecret()
    {
        var seen = new List<string>();
        AtomicFile.RestrictToOwner = seen.Add;

        Tick(New());

        Assert.That(seen.Single(), Does.EndWith(DiscordStatusMessage.FileName + ".tmp"));
        Assert.That(File.ReadAllText(dir.File(DiscordStatusMessage.FileName)), Does.Not.Contain(Token));
    }

    [Test]
    public void TheStateFile_HasMode600_OnLinux()
    {
        Assume.That(OperatingSystem.IsLinux());
        AtomicFile.RestrictToOwner = Multiplayer.Server.Modules.ServerFileMode.RestrictToOwner;
        Tick(New());
        Assert.That(File.GetUnixFileMode(dir.File(DiscordStatusMessage.FileName)),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void ADamagedStateFile_IsSetAside_AndTheMessageIsPostedAgain()
    {
        File.WriteAllText(dir.File(DiscordStatusMessage.FileName), "version = 1\nmessage = \"12x\"\n");

        var m = New();
        Tick(m);

        Assert.That(File.Exists(dir.File(DiscordStatusMessage.FileName + ".bad")), Is.True);
        Assert.That(http.Requests.Single().Method, Is.EqualTo("POST"));
        Assert.That(errors.Single(), Does.Contain(DiscordStatusMessage.FileName).And.Not.Contain("12x"));
    }

    [Test]
    public void WebhookIdOf_ReadsTheSegmentAfterWebhooks_AndNothingElse()
    {
        Assert.That(DiscordStatusMessage.WebhookIdOf(Url), Is.EqualTo("123456789"));
        Assert.That(DiscordStatusMessage.WebhookIdOf("http://127.0.0.1:8080/hook"), Is.EqualTo(""));
        Assert.That(DiscordStatusMessage.WebhookIdOf("https://x/api/webhooks/abc/tok"), Is.EqualTo(""));
        Assert.That(DiscordStatusMessage.WebhookIdOf("nonsense"), Is.EqualTo(""));
    }

    // ---- stop ----

    [Test]
    public void Stop_EditsOnceToTheStoppedText_AndFlushes()
    {
        var m = New();
        Tick(m);
        now = now.AddMinutes(5);

        m.Stop(TimeSpan.FromSeconds(1));

        var patch = http.Requests[1];
        Assert.That(patch.Method, Is.EqualTo("PATCH"));
        Assert.That(ContentOf(patch.Body), Is.EqualTo("**Test**: stopped at 2026-11-29 12:05 UTC."));
        Tick(m);
        Assert.That(http.Requests, Has.Count.EqualTo(2), "nothing after the stop");
    }

    [Test]
    public void Stop_WithNoMessage_OrNoBudget_SendsNothing()
    {
        var none = New();
        none.Stop(TimeSpan.FromSeconds(1));
        Assert.That(http.Requests, Is.Empty);

        var m = New();
        Tick(m);
        m.Stop(TimeSpan.Zero);
        Assert.That(http.Requests, Has.Count.EqualTo(1));
    }

    // ---- the text ----

    [Test]
    public void NobodyOnline_IsOneLine_AndTheTextIsCutOnAWholeLine()
    {
        var empty = Snapshot(0);
        Assert.That(StatusBoardText.Body(empty), Does.EndWith("\nNobody is online."));

        var long1 = new StatusBoardSnapshot(new string('n', 1950), now, now, "v", []);
        var text = StatusBoardText.Build(long1);
        Assert.That(text.Length, Is.LessThanOrEqualTo(StatusBoardText.MaxLength));
    }

    [Test]
    public void MoreThanTwentyPlayers_ListTwenty_ThenAndNMore()
    {
        var text = StatusBoardText.Body(Snapshot(23));
        Assert.That(text, Does.Contain("Online (23): ").And.Contain("p19 (").And.Not.Contain("p20 (")
            .And.EndWith(" and 3 more."));
    }

    [Test]
    public void NamesAreEscaped_SoTheyCannotMakeMarkup()
    {
        var s = new StatusBoardSnapshot("*bold*", now, now, "v", [new StatusBoardPlayer("a_b", "[x](y)")]);
        var text = StatusBoardText.Body(s);
        Assert.That(text, Does.Contain("\\*bold\\*").And.Contain("a\\_b").And.Contain("\\[x\\]\\(y\\)"));
    }

    // ---- the review round ----

    [Test]
    public void AStalledBody_EndsAtTheTimeout_NotNever()
    {
        var stalled = new StallingHandler();
        var read = SettingsFile.Read(Settings);
        var m = new DiscordStatusMessage(dir.Path, () => read.Tables.Ops, () => read.Tables.Social, () => snap,
            new OpsLog(() => now), () => now,
            new WebhookTimings(TimeSpan.FromMilliseconds(300), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
                TimeSpan.Zero, TimeSpan.Zero, (_, _) => true), stalled);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Tick(m);

        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)));
        Assert.That(m.HasMessage, Is.False);
        Assert.That(m.LastResult, Is.AnyOf("error", "timeout"));
    }

    private sealed class StallingHandler : HttpMessageHandler
    {
        private sealed class Stall : HttpContent
        {
            protected override bool TryComputeLength(out long length)
            {
                length = -1;
                return false;
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.CompletedTask;

            protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken token) =>
                Task.FromResult<Stream>(new StallStream());
        }

        private sealed class StallStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(Timeout.Infinite); return 0; }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
            {
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) =>
            new(HttpStatusCode.OK) { Content = new Stall() };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Send(request, ct));
    }

    [Test]
    public void ANameWithLineBreaksAndLinks_MakesNoNewLine_NoLink_NoMention()
    {
        var s = new StatusBoardSnapshot("srv", now, now, "v",
            [new StatusBoardPlayer("x\n# head\r- item", "[x](http://y)\nnext @everyone")]);

        var body = StatusBoardText.Body(s);

        Assert.That(body.Split('\n'), Has.Length.EqualTo(2), "the name made no new line");
        Assert.That(body, Does.Contain("\\[x\\]\\(http\\://y\\)"));
        Assert.That(body, Does.Contain("\\@everyone"));
        Assert.That(body, Does.Not.Contain("[x](http"));
        Assert.That(body, Does.Contain("x \\# head"));
    }

    [Test]
    public void SwitchingTheMessageOff_MakesOneLastEdit_ThatSaysItIsNotUpdated_ThenForgetsIt()
    {
        var m = New();
        Tick(m);
        var off = New(Settings.Replace("statusMessage = true", "statusMessage = false"));
        // The same instance sees the new settings in practice; here a new one reads the file and the same url.
        http.Requests.Clear();

        Tick(off);

        var patch = http.Requests.Single();
        Assert.That((patch.Method, patch.Url), Is.EqualTo(("PATCH", Url + "/messages/555")));
        Assert.That(ContentOf(patch.Body), Is.EqualTo("This message is no longer updated."), "a fresh instance does not know the name");
        Assert.That(off.HasMessage, Is.False);

        Tick(off);
        Assert.That(http.Requests, Has.Count.EqualTo(1), "one call, no loop");
        Assert.That(File.ReadAllText(dir.File(DiscordStatusMessage.FileName)), Does.Not.Contain("555"));
    }

    [Test]
    public void AUrlThatGoesToAnotherWebhook_RetiresTheOldMessage_OnTheOldUrl_ThenPostsANewOne()
    {
        string current = Settings;
        var read = () => SettingsFile.Read(current);
        var timings = new WebhookTimings(TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
            TimeSpan.Zero, TimeSpan.Zero, (_, _) => true);
        var m = new DiscordStatusMessage(dir.Path, () => read().Tables.Ops, () => read().Tables.Social,
            () => snap, new OpsLog(() => now), () => now, timings, http);
        m.Load();
        Tick(m);

        current = Settings.Replace("123456789", "987654321");
        now = now.AddSeconds(61);
        Tick(m);

        Assert.That(http.Requests.Select(r => (r.Method, r.Url)), Is.EqualTo(new[]
        {
            ("POST", Url + "?wait=true"),
            ("PATCH", Url + "/messages/555"),
            ("POST", current.Split('"')[1] + "?wait=true")
        }));
        Assert.That(ContentOf(http.Requests[1].Body), Does.Contain("no longer updated"));
    }

    [Test]
    public void ARetireThatFails_IsNotRetried_AndTheIdIsStillForgotten()
    {
        var m = New();
        Tick(m);
        var off = New(Settings.Replace("statusMessage = true", "statusMessage = false"));
        http.Requests.Clear();
        for (var i = 0; i < 4; i++) http.Script.Enqueue(_ => FakeHandler.Status(500));

        Tick(off);

        Assert.That(http.Requests, Has.Count.EqualTo(1), "one call, no retry loop");
        Assert.That(off.HasMessage, Is.False);
    }

    [Test]
    public void Stop_AfterAUrlChange_DoesNotEditTheOldMessageThroughTheNewWebhook()
    {
        var current = Settings;
        var timings = new WebhookTimings(TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
            TimeSpan.Zero, TimeSpan.Zero, (_, _) => true);
        var m = new DiscordStatusMessage(dir.Path, () => SettingsFile.Read(current).Tables.Ops,
            () => SettingsFile.Read(current).Tables.Social, () => snap, new OpsLog(() => now), () => now, timings, http);
        m.Load();
        Tick(m);
        http.Requests.Clear();

        current = Settings.Replace("123456789", "987654321");
        m.Stop(TimeSpan.FromSeconds(1));

        Assert.That(http.Requests, Is.Empty);
    }

    [Test]
    public void ARetireThatFailsAfterTheUrlWasRemoved_LogsTheOldHost_NotAnEmptyOne()
    {
        var current = Settings;
        var timings = new WebhookTimings(TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
            TimeSpan.Zero, TimeSpan.Zero, (_, _) => true);
        var m = new DiscordStatusMessage(dir.Path, () => SettingsFile.Read(current).Tables.Ops,
            () => SettingsFile.Read(current).Tables.Social, () => snap, new OpsLog(() => now), () => now, timings, http);
        m.Load();
        Tick(m);

        current = "[social]\nstatusMessage = true\n";
        http.Script.Enqueue(_ => FakeHandler.Status(500));
        Tick(m);

        var line = errors.Single(e => e.Contains("retired"));
        Assert.That(line, Does.Contain(" at discord.example"));
        Assert.That(line, Does.Not.Contain(" at ."));
        Assert.That(line, Does.Not.Contain(Token));
    }
}
