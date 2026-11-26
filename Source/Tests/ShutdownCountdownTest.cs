using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ShutdownCountdownTest
{
    private TempDataDir dir = null!;
    private List<string> infos = null!, errors = null!, announced = null!;
    private List<ServerEvent> raised = null!;
    private MultiplayerServer server = null!;
    private ShutdownCountdown countdown = null!;
    private DateTime now;
    private int lead;
    private ServerPlayer alice = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        infos = [];
        errors = [];
        announced = [];
        raised = [];
        ServerLog.info = infos.Add;
        ServerLog.error = errors.Add;
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        lead = 30;
        server = TestServers.Standalone(dir.Path);
        server.running = true;
        server.UtcNow = () => now;
        server.events.Raised += raised.Add;
        countdown = new ShutdownCountdown(server, () => lead, announced.Add);
    }

    private void AddAlice() => alice = TestServers.AddPlayingPlayer(server, "alice");

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Second()
    {
        now = now.AddSeconds(1);
        countdown.Tick();
    }

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) Second();
    }

    private IEnumerable<ServerEvent> Of(string kind) => raised.Where(e => e.Kind == kind);

    [Test]
    public void Start_AnnouncesAtOnce_AndEachMarkOnce()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        Seconds(300);
        Assert.That(announced, Is.EqualTo(new[]
        {
            "The server goes down in 5 minutes.", "The server goes down in 2 minutes.",
            "The server goes down in 1 minute.", "The server goes down in 30 seconds.",
            "The server goes down in 10 seconds.", "The server is going down now."
        }));
    }

    [Test]
    public void Start_WithReason_AddsItToEveryAnnouncement()
    {
        countdown.Start(60, ShutdownMode.Exit, "nightly backup", "console");
        Assert.That(announced[0], Is.EqualTo("The server goes down in 1 minute. Reason: nightly backup."));
        Assert.That(infos, Does.Contain("Shutdown scheduled by console: exit in 60 s. Reason: nightly backup."));
        Seconds(30);
        Assert.That(announced[1], Is.EqualTo("The server goes down in 30 seconds. Reason: nightly backup."));
    }

    [Test]
    public void Start_WithoutReason_LogsL314WithoutReason()
    {
        countdown.Start(60, ShutdownMode.Warn, "", "control");
        Assert.That(infos, Does.Contain("Shutdown scheduled by control: warn in 60 s."));
    }

    [Test]
    public void JoinPoint_IsForcedAtTheLeadTime_WhenAPlayerIsPlaying()
    {
        AddAlice();
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(29);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Second();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(infos, Does.Contain("Shutdown: forcing a join point 30 s before the stop."));
    }

    [Test]
    public void JoinPoint_IsSkipped_WhenNobodyIsPlaying()
    {
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(40);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(infos, Does.Contain("Shutdown: no player is playing, no join point."));
    }

    [Test]
    public void LeadZero_NeverForcesAJoinPoint()
    {
        lead = 0;
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(59);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(infos.Any(l => l.StartsWith("Shutdown: forcing") || l.StartsWith("Shutdown: no player")), Is.False);
    }

    [Test]
    public void NoIssuerAvailable_ExitsWithoutJoinPoint()
    {
        AddAlice();
        alice.simulating = true;
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(60);
        Assert.That(infos, Does.Contain("Shutdown: forcing a join point 30 s before the stop."));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.running, Is.True);
        Second();
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void IssuerLeavesDuringForcedJoinPoint_StillExits()
    {
        AddAlice();
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(30);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Seconds(30);
        Assert.That(infos.Any(l => l.Contains("waiting up to 60 s")), Is.False);
        Assert.That(announced.Last(), Is.EqualTo("The server is going down now."));
        Second();
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void Exit_ClearsRunningOneSecondAfterTheLastAnnouncement()
    {
        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(10);
        Assert.That(announced.Last(), Is.EqualTo("The server is going down now."));
        Assert.That(infos, Does.Contain("Shutdown: stopping now."));
        Assert.That(server.running, Is.True);
        Second();
        Assert.That(server.running, Is.False);
        Assert.That(countdown.StopData, Is.EqualTo(new Dictionary<string, string> { ["reason"] = "countdown" }));
    }

    [Test]
    public void ZeroDuringJoinPoint_WaitsThenStopsWhenItEnds()
    {
        AddAlice();
        countdown.Start(30, ShutdownMode.Exit, "", "console");
        Seconds(30);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(infos, Does.Contain("Shutdown: waiting up to 60 s for the join point."));
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Finishing));
        server.worldData.EndJoinPointCreation();
        Second();
        Assert.That(announced.Last(), Is.EqualTo("The server is going down now."));
        Assert.That(server.running, Is.True);
        Second();
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void JoinPointLongerThan60Seconds_LogsL319AndStops()
    {
        AddAlice();
        countdown.Start(30, ShutdownMode.Exit, "", "console");
        Seconds(30);
        Seconds(59);
        Assert.That(errors, Is.Empty);
        Second();
        Assert.That(errors, Does.Contain("Shutdown: the join point did not finish in time; stopping with the command log."));
        Assert.That(announced.Last(), Is.EqualTo("The server is going down now."));
        Second();
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void JoinPointWriteFailed_CancelsTheExit()
    {
        AddAlice();
        lead = 0;
        File.WriteAllText(Path.Combine(dir.Path, "Saved"), "x");
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);

        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(10);
        Assert.That(errors, Does.Contain("Shutdown: not stopping, the last join point could not be written."));
        Assert.That(announced.Last(), Is.EqualTo("The shutdown was cancelled: the last join point could not be saved."));
        var e = Of("shutdown.cancelled").Single();
        Assert.That(e.Data["cause"], Is.EqualTo("joinpoint-write-failed"));
        Assert.That(e.Data.ContainsKey("by"), Is.False);
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(server.running, Is.True);
    }

    // Ruling D8 after the merge with Plan 2: with the history wired (as HistoryModule does on a real server), the same
    // failure seam, Saved being a file, fails the join point write through the history path.
    [Test]
    public void JoinPointWriteFailed_WithHistoryWired_CancelsTheExit()
    {
        MultiplayerServer.instance = null;
        server = Worlds.WithHistory(dir.Path);
        server.running = true;
        server.UtcNow = () => now;
        server.events.Raised += raised.Add;
        countdown = new ShutdownCountdown(server, () => lead, announced.Add);
        AddAlice();
        lead = 0;
        var saved = Path.Combine(dir.Path, "Saved");
        if (Directory.Exists(saved)) Directory.Delete(saved, true);
        File.WriteAllText(saved, "x");
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);

        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(10);
        Assert.That(errors, Does.Contain("Shutdown: not stopping, the last join point could not be written."));
        Assert.That(Of("shutdown.cancelled").Single().Data["cause"], Is.EqualTo("joinpoint-write-failed"));
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void Warn_NeverClearsRunning_RaisesDue_AndExpires()
    {
        countdown.Start(60, ShutdownMode.Warn, "", "control");
        Seconds(60);
        Assert.That(announced.Last(), Is.EqualTo("The server is about to be stopped from outside."));
        Assert.That(infos, Does.Contain("Shutdown notice: the announced time has passed; waiting to be stopped from outside."));
        Assert.That(Of("shutdown.due").Single().Text, Is.EqualTo("The server is about to be stopped from outside."));
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Due));
        Seconds(899);
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Due));
        Second();
        Assert.That(announced.Last(), Is.EqualTo("The announced stop did not happen."));
        Assert.That(infos, Does.Contain("Shutdown notice expired: nothing stopped the server."));
        Assert.That(Of("shutdown.cancelled").Single().Data["cause"], Is.EqualTo("expired"));
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void Cancel_ReturnsToIdle_AndAnnounces()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        Assert.That(countdown.Cancel("console"), Is.True);
        Assert.That(announced.Last(), Is.EqualTo("The shutdown was cancelled."));
        Assert.That(infos, Does.Contain("Shutdown cancelled by console."));
        var e = Of("shutdown.cancelled").Single();
        Assert.That(e.Data["cause"], Is.EqualTo("command"));
        Assert.That(e.Data["by"], Is.EqualTo("console"));
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(countdown.Cancel("console"), Is.False);
        Seconds(400);
        Assert.That(server.running, Is.True);
    }

    // M5 of the hardening review (P3 T6 minor 1): Cancel in the states the countdown reaches after zero. Finishing and
    // Due go back to idle and stop nothing later; Exiting refuses, and the stop follows.
    [Test]
    public void Cancel_WhileFinishing_LetsTheJoinPointEnd_AndStopsNothing()
    {
        AddAlice();
        countdown.Start(30, ShutdownMode.Exit, "", "console");
        Seconds(30);
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Finishing));

        Assert.That(countdown.Cancel("console"), Is.True);

        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True, "the join point goes on");
        server.worldData.EndJoinPointCreation();
        Seconds(120);
        Assert.That(server.running, Is.True);
        Assert.That(announced, Has.None.EqualTo("The server is going down now."));
    }

    [Test]
    public void Cancel_WhileDue_EndsTheNotice_WithoutTheExpiry()
    {
        countdown.Start(10, ShutdownMode.Warn, "", "control");
        Seconds(10);
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Due));

        Assert.That(countdown.Cancel("control"), Is.True);

        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Idle));
        Assert.That(Of("shutdown.cancelled").Single().Data["cause"], Is.EqualTo("command"));
        Seconds(DueLifetimeAndOne);
        Assert.That(announced, Has.None.EqualTo("The announced stop did not happen."));
        Assert.That(server.running, Is.True);
    }

    private const int DueLifetimeAndOne = ShutdownCountdown.DueLifetimeSeconds + 1;

    [Test]
    public void Cancel_WhileExiting_IsRefused_AndTheStopFollows()
    {
        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(10);
        Assert.That(countdown.State, Is.EqualTo(ShutdownState.Exiting));

        Assert.That(countdown.Cancel("console"), Is.False);

        Assert.That(Of("shutdown.cancelled"), Is.Empty);
        Second();
        Assert.That(server.running, Is.False);
        // P3 T6 minor 4: a countdown started without a reason gives stop data without a detail key.
        Assert.That(countdown.StopData.ContainsKey("detail"), Is.False);
    }

    [Test]
    public void SecondStart_IsAlreadyScheduled()
    {
        Assert.That(countdown.Start(300, ShutdownMode.Exit, "", "console"), Is.EqualTo(ShutdownStart.Scheduled));
        Assert.That(countdown.Start(60, ShutdownMode.Exit, "", "console"), Is.EqualTo(ShutdownStart.AlreadyScheduled));
    }

    [Test]
    public void BadTime_IsRefused()
    {
        Assert.That(countdown.Start(-1, ShutdownMode.Exit, "", "console"), Is.EqualTo(ShutdownStart.BadTime));
        Assert.That(countdown.Start(86401, ShutdownMode.Exit, "", "console"), Is.EqualTo(ShutdownStart.BadTime));
        Assert.That(countdown.Active, Is.False);
    }

    [Test]
    public void ClockMovingBack_DoesNotLengthenTheCountdown()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        Seconds(10);
        now = now.AddHours(-1);
        countdown.Tick();
        Assert.That(countdown.SecondsLeft, Is.EqualTo(290));
        Seconds(290);
        Assert.That(announced.Last(), Is.EqualTo("The server is going down now."));
    }

    [Test]
    public void ClockJumpingForward_EndsTheCountdown()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        var before = announced.Count;
        now = now.AddHours(1);
        countdown.Tick();
        Assert.That(announced.Skip(before), Is.EqualTo(new[] { "The server is going down now." }));
    }

    [Test]
    public void Events_CarrySecondsModeAndBy()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        var e = Of("shutdown.scheduled").Single();
        Assert.That(e.Text, Is.EqualTo("The server goes down in 5 minutes."));
        Assert.That(e.Data["seconds"], Is.EqualTo("300"));
        Assert.That(e.Data["mode"], Is.EqualTo("exit"));
        Assert.That(e.Data["by"], Is.EqualTo("console"));
    }

    [Test]
    public void StopData_IsExternal_UntilACountdownExit()
    {
        Assert.That(countdown.StopData, Is.EqualTo(new Dictionary<string, string> { ["reason"] = "external" }));
        countdown.Start(10, ShutdownMode.Exit, "nightly backup", "console");
        Seconds(11);
        Assert.That(countdown.StopData, Is.EqualTo(new Dictionary<string, string>
            { ["reason"] = "countdown", ["detail"] = "nightly backup" }));
    }

    [Test]
    public void LoadingPlayer_GetsNoAnnouncement()
    {
        AddAlice();
        var plain = new ShutdownCountdown(server, () => lead);
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        // Loading players stay loading only while a join point runs.
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        bob.conn.ChangeState(ConnectionStateEnum.ServerLoading);
        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerLoading));
        var aliceConn = (RecordingConnection)alice.conn;
        var bobConn = (RecordingConnection)bob.conn;
        aliceConn.SentPackets.Clear();
        bobConn.SentPackets.Clear();

        plain.Start(60, ShutdownMode.Exit, "", "console");

        Assert.That(aliceConn.SentPackets, Does.Contain(Packets.Server_Chat));
        Assert.That(aliceConn.SentPackets, Does.Contain(Packets.Server_Notification));
        Assert.That(bobConn.SentPackets, Does.Not.Contain(Packets.Server_Chat));
        Assert.That(bobConn.SentPackets, Does.Not.Contain(Packets.Server_Notification));
    }

    [Test]
    public void BootstrapMode_ExitsWithoutForcingAJoinPoint()
    {
        server.BootstrapMode = true;
        countdown.Start(0, ShutdownMode.Exit, "", "console");
        Second();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(infos, Does.Contain("Shutdown: no player is playing, no join point."));
        Second();
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void FormatTime()
    {
        Assert.That(ShutdownCountdown.FormatTime(300), Is.EqualTo("5 minutes"));
        Assert.That(ShutdownCountdown.FormatTime(60), Is.EqualTo("1 minute"));
        Assert.That(ShutdownCountdown.FormatTime(90), Is.EqualTo("90 seconds"));
        Assert.That(ShutdownCountdown.FormatTime(1), Is.EqualTo("1 second"));
        Assert.That(ShutdownCountdown.FormatTime(0), Is.EqualTo("0 seconds"));
    }

    [Test]
    public void StalledTick_AnnouncesTheTimeLeft_Once()
    {
        countdown.Start(60, ShutdownMode.Exit, "", "console");
        Seconds(29);
        var before = announced.Count;
        now = now.AddSeconds(2);
        countdown.Tick();
        Assert.That(announced.Skip(before), Is.EqualTo(new[] { "The server goes down in 29 seconds." }));
        Assert.That(announced.Any(t => t.Contains("30 seconds")), Is.False);
    }

    [Test]
    public void TickPassingSeveralMarks_AnnouncesOnce()
    {
        countdown.Start(700, ShutdownMode.Exit, "", "console");
        var before = announced.Count;
        now = now.AddSeconds(101);
        countdown.Tick();
        Assert.That(announced.Skip(before), Is.EqualTo(new[] { "The server goes down in 599 seconds." }));
        before = announced.Count;
        now = now.AddSeconds(480);
        countdown.Tick();
        Assert.That(announced.Skip(before), Is.EqualTo(new[] { "The server goes down in 119 seconds." }));
    }

    [Test]
    public void TryStop_PassesTheStopData()
    {
        server.shutdown = countdown;
        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(11);
        server.TryStop();
        Assert.That(Of("server.stopping").Single().Data["reason"], Is.EqualTo("countdown"));
    }
}
