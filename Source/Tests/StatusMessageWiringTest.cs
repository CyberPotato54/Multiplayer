using System.Net;
using System.Text;
using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class StatusMessageWiringTest
{
    private const string Hook = "[webhook]\nurl = \"https://discord.example/api/webhooks/42/tok-secret-9\"\nformat = \"discord\"\n";
    private const string On = Hook + "[social]\nstatusMessage = true\n";

    private sealed class Recorder : HttpMessageHandler
    {
        private readonly object sync = new();
        private readonly List<(string Method, string Url, string Body)> requests = [];

        public List<(string Method, string Url, string Body)> Requests
        {
            get { lock (sync) return [.. requests]; }
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            lock (sync) requests.Add((request.Method.Method, request.RequestUri!.ToString(), body));
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Content = new StringContent(request.Method == HttpMethod.Post ? "{\"id\":\"1311768467294899695\"}" : "{}",
                Encoding.UTF8, "application/json");
            return response;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Send(request, ct));
    }

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private string dir = null!;
    private Recorder http = null!;
    private MultiplayerServer server = null!;
    private OpsRuntime? runtime;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        http = new Recorder();
        runtime = null;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        runtime?.Stopped();
        http.Dispose();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        AtomicFile.RestrictToOwner = oldRestrict;
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private OpsRuntime Start(string? toml)
    {
        server = TestServers.Standalone();
        server.running = true;
        if (toml != null) OpsToml.Apply(server, toml);
        runtime = new OpsRuntime(server, dir, Path.Combine(dir, "run", "ctl.sock")) { StatusMessageHandler = http };
        runtime.AfterLoad();
        runtime.Started();
        return runtime;
    }

    private static bool WaitFor(Func<bool> condition, int ms = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            Thread.Sleep(20);
        }

        return condition();
    }

    [Test]
    public void WithTheSwitchOff_NothingIsPosted_NoFileIsWritten_AndNoResultShows()
    {
        Start(Hook);
        server.RaiseEverySecond();
        Thread.Sleep(1500);

        Assert.That(http.Requests, Is.Empty);
        Assert.That(File.Exists(Path.Combine(dir, DiscordStatusMessage.FileName)), Is.False);
        Assert.That(runtime!.StatusMessage!.LastResult, Is.EqualTo("off"));

        var control = new ControlSource();
        server.HandleChatCommand(control, "webhook status");
        Assert.That(control.Lines.Any(l => l.StartsWith("Status message")), Is.False);
    }

    [Test]
    public void WithItOnAndADiscordUrl_OneMessageIsPostedAtStart()
    {
        Start(On);
        server.RaiseEverySecond();

        Assert.That(WaitFor(() => http.Requests.Count >= 1), Is.True);
        Thread.Sleep(1200);
        server.RaiseEverySecond();
        Thread.Sleep(1200);

        var all = http.Requests;
        Assert.That(all, Has.Count.EqualTo(1), "one post, and no edit while nothing changed");
        Assert.That((all[0].Method, all[0].Url), Is.EqualTo(("POST", "https://discord.example/api/webhooks/42/tok-secret-9?wait=true")));
        Assert.That(JsonDocument.Parse(all[0].Body).RootElement.GetProperty("content").GetString(),
            Does.StartWith("**Test**: up since ").And.Contain("Nobody is online."));
    }

    [Test]
    public void TheSnapshot_NamesTheOnlinePlayersAndTheirColonies_NotAnArbiter()
    {
        Start(On);
        AccountTestPlayers.AddPlaying(server, "ben").FactionId = 11;
        AccountTestPlayers.AddPlaying(server, "dee").FactionId = server.worldData.spectatorFactionId;
        AccountTestPlayers.AddPlaying(server, "arb").type = PlayerType.Arbiter;
        server.RaiseEverySecond();

        Assert.That(WaitFor(() => http.Requests.Count >= 1), Is.True);
        var content = JsonDocument.Parse(http.Requests[0].Body).RootElement.GetProperty("content").GetString()!;
        Assert.That(content, Does.Contain("Online (2): ben (colony 11 \\(no members\\)), dee (no colony yet)."));
        Assert.That(content, Does.Not.Contain("arb"));
    }

    [Test]
    public void AReloadThatTurnsItOff_StopsTheEdits()
    {
        Start(On);
        server.RaiseEverySecond();
        Assert.That(WaitFor(() => http.Requests.Count >= 1), Is.True);

        OpsToml.Apply(server, Hook);
        server.events.Raise("settings.reloaded", "Settings reloaded.");
        server.RaiseEverySecond();
        AccountTestPlayers.AddPlaying(server, "late");
        server.RaiseEverySecond();
        Thread.Sleep(1500);

        // The post, and the one last edit that says the message is not updated any more. Nothing else.
        var all = http.Requests;
        Assert.That(all.Select(r => r.Method), Is.EqualTo(new[] { "POST", "PATCH" }));
        Assert.That(JsonDocument.Parse(all[1].Body).RootElement.GetProperty("content").GetString(),
            Does.Contain("no longer updated"));
        Assert.That(runtime!.StatusMessage!.LastResult, Is.EqualTo("off"));
    }

    [Test]
    public void Stopped_SendsTheStoppedTextOnce_WithinTheBudget()
    {
        Start(On);
        server.RaiseEverySecond();
        Assert.That(WaitFor(() => http.Requests.Count >= 1), Is.True);

        var started = DateTime.UtcNow;
        runtime!.Stopped();
        runtime = null;

        Assert.That(DateTime.UtcNow - started, Is.LessThan(TimeSpan.FromSeconds(3)));
        var all = http.Requests;
        Assert.That(all, Has.Count.EqualTo(2));
        Assert.That(all[1].Method, Is.EqualTo("PATCH"));
        Assert.That(all[1].Url, Is.EqualTo("https://discord.example/api/webhooks/42/tok-secret-9/messages/1311768467294899695"));
        Assert.That(JsonDocument.Parse(all[1].Body).RootElement.GetProperty("content").GetString(),
            Does.StartWith("**Test**: stopped at "));
    }

    [Test]
    public void TheStatusFile_AndTheWebhookStatusCommand_ShowTheLastResult_NoUrl()
    {
        Start(On);
        server.RaiseEverySecond();
        Assert.That(WaitFor(() => runtime!.StatusMessage!.LastResult == "ok"), Is.True);

        var control = new ControlSource();
        server.HandleChatCommand(control, "webhook status");
        Assert.That(control.Lines, Does.Contain("Status message: ok."));

        runtime!.StatusWriter!.Post(ServerStatus.Capture(server, runtime.Tracker!,
            new StatusInputs("running", DateTime.UtcNow, null, null, 5, new StatusWebhook(true, 0, 0, 0, 0, "none", null, "ok"))));
        runtime.StatusWriter.TryWritePending();
        var text = File.ReadAllText(Path.Combine(dir, "status.json"));
        Assert.That(JsonDocument.Parse(text).RootElement.GetProperty("webhook").GetProperty("statusMessage").GetString(),
            Is.EqualTo("ok"));

        var everything = text + string.Join("\n", control.Lines) + string.Join("\n", info.Snapshot()) +
                         string.Join("\n", errors.Snapshot());
        Assert.That(everything, Does.Not.Contain("tok-secret-9"));
        Assert.That(everything, Does.Not.Contain("1311768467294899695"));
    }

    [Test]
    public void TheStatusFile_HasNoStatusMessageKey_WhileItIsOff()
    {
        Start(Hook);
        runtime!.StatusWriter!.Post(ServerStatus.Capture(server, runtime.Tracker!,
            new StatusInputs("running", DateTime.UtcNow, null, null, 5, StatusWebhook.Off)));
        runtime.StatusWriter.TryWritePending();
        var text = File.ReadAllText(Path.Combine(dir, "status.json"));
        Assert.That(JsonDocument.Parse(text).RootElement.GetProperty("webhook").TryGetProperty("statusMessage", out _), Is.False);
    }
}
