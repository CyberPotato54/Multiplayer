using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class OpsHostedUnchangedTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void HostedServer_HasNoCountdown()
    {
        Assert.That(TestServers.Hosted("host").shutdown, Is.Null);
    }

    [Test]
    public void HostedServer_HasNoShutdownOrWebhookCommand()
    {
        var server = TestServers.Hosted("host");
        Assert.That(server.chatCmdManager.TryGetCommandInfo("shutdown", out _), Is.False);
        Assert.That(server.chatCmdManager.TryGetCommandInfo("webhook", out _), Is.False);
    }

    [Test]
    public void HostedTryStop_GivesNoStopReason()
    {
        var server = TestServers.Hosted("host");
        var recorder = new EventRecorder(server);
        server.TryStop();
        Assert.That(recorder.Events.Where(e => e.Kind == "server.stopping")
            .Any(e => e.Data != null && e.Data.ContainsKey("reason")), Is.False);
        // M5 of the hardening review (P3 T12 minor 3): the check above passes on an empty set, so the hosted behaviour
        // is stated too: a hosted stop raises no server.stopping at all.
        Assert.That(recorder.Events.Where(e => e.Kind == "server.stopping"), Is.Empty);
    }

    [Test]
    public void OpsRuntime_RefusesAHostedServer()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Assert.Throws<ArgumentException>(() =>
            new OpsRuntime(TestServers.Hosted("host"), dir, Path.Combine(dir, "ctl.sock")));
    }

    [Test]
    public void HostedServer_EventsReachNoP3Subscriber()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        var s = TestServers.Standalone();
        OpsToml.Apply(s, "[webhook]" + Environment.NewLine + "url = " + (char)34 + "http://127.0.0.1:9/hook/X" + (char)34 + Environment.NewLine);
        var runtime = new OpsRuntime(s, dir, Path.Combine(dir, "ctl.sock"));
        runtime.AfterLoad();

        // Control: the standalone server's own event reaches both subscribers, so the check below can fail.
        s.events.Raise("player.joined", "y joined.");
        Assert.That(runtime.Tracker!.Kinds().Any(k => k.Kind == "player.joined"), Is.True);
        Assert.That(runtime.Webhook!.Queue.Count, Is.EqualTo(1));

        var h = TestServers.Hosted("host");
        h.events.Raise("player.joined", "x joined.");
        h.events.Raise("player.left", "x left.");
        Assert.That(runtime.Tracker.Kinds().Any(k => k.Kind == "player.left"), Is.False);
        Assert.That(runtime.Tracker.Kinds().Single(k => k.Kind == "player.joined").Count, Is.EqualTo(1));
        Assert.That(runtime.Webhook.Queue.Count, Is.EqualTo(1));
    }
}
