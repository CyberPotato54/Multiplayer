using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class WebhookCommandTest
{
    private LogCapture info = null!;
    private LogCapture errors = null!;
    private MultiplayerServer server = null!;
    private LoopbackHook hook = null!;
    private WebhookSender sender = null!;
    private EventRecorder recorder = null!;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        server = TestServers.Standalone();
        server.running = true;
        server.UtcNow = () => now;
        hook = new LoopbackHook();
        Install(new OpsSettings(new Secret(hook.Url()), WebhookFormatKind.Discord));
    }

    [TearDown]
    public void TearDown()
    {
        hook.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Install(OpsSettings settings)
    {
        sender = new WebhookSender(new WebhookQueue(), settings, new OpsLog(() => now), utcNow: () => now);
        server.events.Raised += e => sender.OnEvent(e, "Test", false);
        server.RegisterChatCommand(new[] { "webhook" }, new WebhookCommand(server, sender), requiresHost: true);
        recorder = new EventRecorder(server);
    }

    private ControlSource Run(string line, IChatSource? other = null)
    {
        var control = new ControlSource();
        server.HandleChatCommand(other ?? control, line);
        return control;
    }

    [Test]
    public void Status_Off()
    {
        var off = TestServers.Standalone();
        off.running = true;
        off.UtcNow = () => now;
        var offSender = new WebhookSender(new WebhookQueue(), new OpsSettings(), new OpsLog(() => now));
        off.RegisterChatCommand(new[] { "webhook" }, new WebhookCommand(off, offSender), requiresHost: true);
        var source = new ControlSource();
        off.HandleChatCommand(source, "webhook status");
        Assert.That(source.Lines, Is.EqualTo(new[] { "Webhook: off." }));
        Assert.That(source.Failed, Is.False);
    }

    [Test]
    public void Status_On_NamesTheHostAndNotTheUrl()
    {
        var source = Run("webhook status");
        Assert.That(source.Lines, Is.EqualTo(new[]
            { "Webhook: discord to 127.0.0.1, 17 kinds, queued 0, sent 0, failed 0, dropped 0, last none.",
              "Webhook events: server.*, player.joined, player.left, joinpoint.failed, desync.*, shutdown.*, rollback.requested, rollback.applied, rollback.refused, note.posted, commandlog.failed, commandlog.recovered, joinpoint.stuck, world.size, mods.planned, knock.sent, plan.*." }));
        Assert.That(string.Join("\n", source.Lines), Does.Not.Contain("SECRETPATH"));
    }

    [Test]
    public void Status_ListsTheEventsAfterAddAndRemove()
    {
        Install(new OpsSettings(new Secret(hook.Url()), WebhookFormatKind.Discord, new[] { "server.*", "map.*" }));

        var source = Run("webhook status");

        Assert.That(source.Lines[1], Is.EqualTo("Webhook events: server.*, map.*."));
    }

    [Test]
    public void Status_WithAnEmptyList_SaysNone()
    {
        Install(new OpsSettings(new Secret(hook.Url()), WebhookFormatKind.Discord, Array.Empty<string>()));

        var source = Run("webhook status");

        Assert.That(source.Lines[1], Is.EqualTo("Webhook events: none."));
    }

    // M5 of the hardening review (P3 T13 minor 3): the "last <result> <n> s ago" tail after a send.
    [Test]
    public void Status_AfterASend_NamesTheLastResultAndItsAge()
    {
        Run("webhook test");
        hook.Respond(204);
        sender.Step(CancellationToken.None);
        now = now.AddSeconds(5);

        var source = Run("webhook status");

        Assert.That(source.Lines, Is.EqualTo(new[]
            { "Webhook: discord to 127.0.0.1, 17 kinds, queued 0, sent 1, failed 0, dropped 0, last ok 5 s ago.",
              "Webhook events: server.*, player.joined, player.left, joinpoint.failed, desync.*, shutdown.*, rollback.requested, rollback.applied, rollback.refused, note.posted, commandlog.failed, commandlog.recovered, joinpoint.stuck, world.size, mods.planned, knock.sent, plan.*." }));
    }

    [Test]
    public void Test_QueuesOneMessage()
    {
        var source = Run("webhook test");
        Assert.That(source.Lines, Is.EqualTo(new[] { "Test notification queued for 127.0.0.1." }));
        Assert.That(source.Failed, Is.False);
        var raised = recorder.Events.Where(e => e.Kind == "webhook.test").ToList();
        Assert.That(raised, Has.Count.EqualTo(1));
        Assert.That(raised[0].Text, Is.EqualTo("Test notification from the server."));
        Assert.That(sender.Queue.Count, Is.EqualTo(1));
    }

    [Test]
    public void Test_FailsWhenOff()
    {
        var off = TestServers.Standalone();
        off.running = true;
        var offSender = new WebhookSender(new WebhookQueue(), new OpsSettings(), new OpsLog(() => now));
        off.RegisterChatCommand(new[] { "webhook" }, new WebhookCommand(off, offSender), requiresHost: true);
        var source = new ControlSource();
        off.HandleChatCommand(source, "webhook test");
        Assert.That(source.Lines, Is.EqualTo(new[] { "The webhook is off: set url in [webhook] and run reload." }));
        Assert.That(source.Failed, Is.True);
    }

    [Test]
    public void Test_IsRefusedWithin30Seconds()
    {
        Run("webhook test");
        now = now.AddSeconds(29);
        var refused = Run("webhook test");
        Assert.That(refused.Lines, Is.EqualTo(new[] { "A test notification was queued less than 30 seconds ago." }));
        Assert.That(refused.Failed, Is.True);
        // M5 of the hardening review (P3 T13 minor 3): the refused call queued nothing.
        Assert.That(sender.Queue.Count, Is.EqualTo(1));
        now = now.AddSeconds(1);
        var accepted = Run("webhook test");
        Assert.That(accepted.Failed, Is.False);
        Assert.That(accepted.Lines, Is.EqualTo(new[] { "Test notification queued for 127.0.0.1." }));
    }

    [Test]
    public void Test_AfterTheClockMovedBack_IsAccepted()
    {
        Run("webhook test");
        now = now.AddHours(-1);
        var source = Run("webhook test");
        Assert.That(source.Failed, Is.False);
        Assert.That(source.Lines, Is.EqualTo(new[] { "Test notification queued for 127.0.0.1." }));
    }

    [Test]
    public void PlayerSource_IsRefused()
    {
        var command = new WebhookCommand(server, sender);
        var admin = AccountTestPlayers.AddPlaying(server, "admin", admin: true);
        // P3 T13 minor 3: the player is an admin, so the refusal is the command's own rule.
        Assert.That(admin.IsAdmin, Is.True);
        Assert.That(command.CanUse(admin), Is.False);
        Assert.That(command.CanUse(new ControlSource()), Is.True);
    }

    [Test]
    public void BadArgument_FailsWithTheUsage()
    {
        var source = Run("webhook nope");
        Assert.That(source.Lines, Is.EqualTo(new[] { "Usage: webhook status | webhook test" }));
        Assert.That(source.Failed, Is.True);
    }

    [Test]
    public void StatusFile_NeverHoldsTheWebhookUrl()
    {
        var status = OpsRuntime.ToStatus(sender.Counters);
        var tracker = new ServerStatusTracker();
        var snapshot = ServerStatus.Capture(server, tracker,
            new StatusInputs("running", now, null, null, 5, status));
        var json = StatusFileWriter.Serialize(snapshot);
        Assert.That(json, Does.Not.Contain("SECRETPATH"));
        Assert.That(json, Does.Not.Contain("SECRETQUERY"));
        Assert.That(json, Does.Not.Contain("/hook"));
    }
}
