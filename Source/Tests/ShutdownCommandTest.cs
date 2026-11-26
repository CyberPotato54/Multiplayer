using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class ShutdownCommandTest
{
    private List<string> infos = null!, errors = null!, announced = null!;
    private MultiplayerServer server = null!;
    private ShutdownCountdown countdown = null!;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        infos = [];
        errors = [];
        announced = [];
        ServerLog.info = infos.Add;
        ServerLog.error = errors.Add;
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        server = TestServers.Standalone();
        server.running = true;
        server.UtcNow = () => now;
        countdown = new ShutdownCountdown(server, () => 0, announced.Add);
        server.RegisterChatCommand(new[] { "shutdown" }, new ShutdownCommand(countdown), requiresHost: true);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private ControlSource Run(string line, IChatSource? other = null)
    {
        var control = new ControlSource();
        server.HandleChatCommand(other ?? control, line);
        return control;
    }

    private static string Usage => ShutdownCommand.UsageText;

    [TestCase("5", 300)]
    [TestCase("30s", 30)]
    [TestCase("5m", 300)]
    [TestCase("0", 0)]
    [TestCase("1440", 86400)]
    public void AcceptedTimes(string time, int seconds)
    {
        var source = Run("shutdown " + time);
        Assert.That(source.Lines, Is.EqualTo(new[] { $"Shutdown in {seconds} s." }));
        Assert.That(source.Failed, Is.False);
        Assert.That(countdown.Active, Is.True);
        Assert.That(countdown.SecondsLeft, Is.EqualTo(seconds));
    }

    [TestCase("1441")]
    [TestCase("-1")]
    [TestCase("5x")]
    [TestCase("abc")]
    [TestCase("")]
    public void RefusedTimes_FailWithTheUsage(string time)
    {
        var source = Run(("shutdown " + time).TrimEnd());
        Assert.That(source.Lines, Is.EqualTo(new[] { Usage }));
        Assert.That(source.Failed, Is.True);
        Assert.That(countdown.Active, Is.False);
    }

    [Test]
    public void Warn_KeepsTheReason()
    {
        var source = Run("shutdown warn 5 some reason");
        Assert.That(source.Lines, Is.EqualTo(new[]
            { "Shutdown notice for 300 s. The server keeps running; stop it from outside." }));
        Assert.That(countdown.Reason, Is.EqualTo("some reason"));
        Assert.That(countdown.Mode, Is.EqualTo(ShutdownMode.Warn));
    }

    [Test]
    public void ExitWithReason_RepliesWithIt()
    {
        var source = Run("shutdown 5m nightly backup");
        Assert.That(source.Lines, Is.EqualTo(new[] { "Shutdown in 300 s. Reason: nightly backup." }));
    }

    [Test]
    public void ReasonOver100Characters_Fails()
    {
        var source = Run("shutdown 5 " + new string('a', 101));
        Assert.That(source.Lines, Is.EqualTo(new[] { "The reason may hold at most 100 characters." }));
        Assert.That(source.Failed, Is.True);
        Assert.That(countdown.Active, Is.False);
    }

    [Test]
    public void ReasonIsCleanedBeforeTheLengthCheck()
    {
        var source = Run("shutdown 5 " + new string('a', 100) + "{}<>\u0007");
        Assert.That(source.Failed, Is.False);
        Assert.That(countdown.Reason, Is.EqualTo(new string('a', 100)));
    }

    [Test]
    public void Permissions()
    {
        Assert.That(server.chatCmdManager.TryGetCommandInfo("shutdown", out var info), Is.True);
        var bob = TestServers.AddPlayingPlayer(server, "bob", verified: true, admin: false);
        var alice = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);
        Assert.That(info.CanUse(bob), Is.False);
        Assert.That(info.CanUse(alice), Is.True);
        Assert.That(info.CanUse(new ControlSource()), Is.True);
        Assert.That(info.CanUse(new RecordingChatSource()), Is.True);
    }

    [Test]
    public void Cancel_InEachState()
    {
        var idle = Run("shutdown cancel");
        Assert.That(idle.Lines, Is.EqualTo(new[] { "No shutdown is scheduled." }));
        Assert.That(idle.Failed, Is.True);

        Run("shutdown 5");
        var counting = Run("shutdown cancel");
        Assert.That(counting.Lines, Is.EqualTo(new[] { "Shutdown cancelled." }));
        Assert.That(counting.Failed, Is.False);
        Assert.That(countdown.Active, Is.False);

        Run("shutdown warn 1s");
        now = now.AddSeconds(2);
        countdown.Tick();
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Due));
        var due = Run("shutdown cancel");
        Assert.That(due.Lines, Is.EqualTo(new[] { "Shutdown cancelled." }));
        Assert.That(countdown.Active, Is.False);
    }

    [Test]
    public void Status_InEachState()
    {
        Assert.That(Run("shutdown status").Lines, Is.EqualTo(new[] { "No shutdown is scheduled." }));

        var console = new RecordingChatSource();
        Run("shutdown 5m nightly backup", console);
        Assert.That(Run("shutdown status").Lines, Is.EqualTo(new[]
            { "Shutdown (exit) in 300 s. Reason: nightly backup. Scheduled by console." }));
        Run("shutdown cancel");

        Run("shutdown warn 2m");
        Assert.That(Run("shutdown status").Lines, Is.EqualTo(new[]
            { "Shutdown (warn) in 120 s. Scheduled by control." }));
        Run("shutdown cancel");

        Run("shutdown warn 1s");
        now = now.AddSeconds(2);
        countdown.Tick();
        Assert.That(Run("shutdown status").Lines, Is.EqualTo(new[]
            { "Shutdown notice is due. The server waits to be stopped from outside." }));
    }

    // M5 of the hardening review (P3 T12 minor 2): the Exiting state. "shutdown 0" and one tick without a join point
    // reach it; cancel is refused with its own reply and status reads the exit with 0 s left.
    [Test]
    public void Exiting_RefusesCancel_AndStatusReadsZero()
    {
        Run("shutdown 0");
        now = now.AddSeconds(1);
        countdown.Tick();
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Exiting));

        var cancel = Run("shutdown cancel");

        Assert.That(cancel.Lines, Is.EqualTo(new[] { "The server is already stopping." }));
        Assert.That(cancel.Failed, Is.True);
        Assert.That(Run("shutdown status").Lines, Is.EqualTo(new[] { "Shutdown (exit) in 0 s. Scheduled by control." }));
    }

    [Test]
    public void SecondShutdown_Fails()
    {
        Run("shutdown 5");
        var source = Run("shutdown 10");
        Assert.That(source.Lines,
            Is.EqualTo(new[] { "A shutdown is already scheduled (300 s left). Cancel it first." }));
        Assert.That(source.Failed, Is.True);
    }

    [Test]
    public void Who_ComesFromTheSourceName()
    {
        var console = new RecordingChatSource();
        Run("shutdown 5", console);
        Assert.That(infos, Does.Contain("Shutdown scheduled by console: exit in 300 s."));
        Run("shutdown cancel");
        Assert.That(infos, Does.Contain("Shutdown cancelled by control."));

        Run("shutdown 5");
        Assert.That(infos, Does.Contain("Shutdown scheduled by control: exit in 300 s."));
        var alice = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);
        Run("shutdown cancel", alice);
        Assert.That(infos, Does.Contain("Shutdown cancelled by alice."));
        Run("shutdown 5", alice);
        Assert.That(infos, Does.Contain("Shutdown scheduled by alice: exit in 300 s."));
        // P3 T12 minor 4: the console as the canceller.
        Run("shutdown cancel", console);
        Assert.That(infos, Does.Contain("Shutdown cancelled by console."));
    }
}
