using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ServerStatusTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private ServerStatusTracker tracker = null!;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        server = TestServers.Standalone(dir.Path);
        server.running = true;
        server.UtcNow = () => now;
        tracker = new ServerStatusTracker();
        server.events.Raised += tracker.OnEvent;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private StatusSnapshot Capture(int? previousTick = null, StatusWebhook? webhook = null, DateTime? baseSave = null) =>
        ServerStatus.Capture(server, tracker,
            new StatusInputs("running", now, baseSave, previousTick, 5, webhook));

    [Test]
    public void ListsLoggedInPlayersOnly_AndCountsEveryConnection()
    {
        TestServers.AddPlayingPlayer(server, "alice");
        TestServers.AddUnauthenticated(server);
        var s = Capture();
        Assert.That(s.Players.Connections, Is.EqualTo(2));
        Assert.That(s.Players.List.Select(p => p.Name), Is.EqualTo(new[] { "alice" }));
    }

    [Test]
    public void Desync_ReportsTheHealState()
    {
        var on = Capture().Desync;
        Assert.That(on.Heal, Is.True);
        Assert.That(on.Healed, Is.Zero);

        server.standaloneSettings = new StandaloneSettings { Desync = new DesyncSettings { Heal = false } };
        Assert.That(Capture().Desync.Heal, Is.False);

        server.standaloneSettings = new StandaloneSettings();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Off;
        Assert.That(Capture().Desync.Heal, Is.False);

        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        var hosted = TestServers.Hosted("host");
        var snapshot = ServerStatus.Capture(hosted, tracker,
            new StatusInputs("running", now, null, null, 5, null));
        Assert.That(snapshot.Desync.Heal, Is.False);
    }

    [Test]
    public void PlayerStates_Map()
    {
        server.playerManager.OnConnected(new RecordingConnection("joiner"));
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        TestServers.AddPlayingPlayer(server, "play");
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        var loader = server.playerManager.OnConnected(new RecordingConnection("loader"));
        loader.hasJoined = true;
        loader.conn.ChangeState(ConnectionStateEnum.ServerLoading);
        TestServers.AddPlayingPlayer(server, "sim").status = PlayerStatus.Simulating;
        TestServers.AddPlayingPlayer(server, "desync").status = PlayerStatus.Desynced;

        var states = Capture().Players.List.ToDictionary(p => p.Name, p => p.State);
        Assert.That(states["joiner"], Is.EqualTo("Joining"));
        Assert.That(states["loader"], Is.EqualTo("Loading"));
        Assert.That(states["sim"], Is.EqualTo("Simulating"));
        Assert.That(states["play"], Is.EqualTo("Playing"));
        Assert.That(states["desync"], Is.EqualTo("Desynced"));
    }

    [Test]
    public void Advancing_FollowsGameTimer()
    {
        server.gameTimer = 100;
        Assert.That(Capture(null).Clock.Advancing, Is.False);
        Assert.That(Capture(100).Clock.Advancing, Is.False);
        Assert.That(Capture(99).Clock.Advancing, Is.True);
    }

    [Test]
    public void EventCountsAndLastTexts()
    {
        server.gameTimer = 7;
        server.events.Raise("player.joined", "alice joined.");
        now = now.AddSeconds(3);
        server.gameTimer = 9;
        server.events.Raise("player.joined", "bob joined.");

        var e = Capture().Events.Single(k => k.Kind == "player.joined");
        Assert.That(e.Count, Is.EqualTo(2));
        Assert.That(e.LastText, Is.EqualTo("bob joined."));
        Assert.That(e.LastUtc, Is.EqualTo(now));
        Assert.That(e.LastTick, Is.EqualTo(9));
    }

    [Test]
    public void LastText_IsCutAt200_AndCleaned()
    {
        server.events.Raise("a.long", new string('x', 300));
        server.events.Raise("a.clean", "a\nb");
        var kinds = tracker.Kinds();
        Assert.That(kinds.Single(k => k.Kind == "a.long").LastText!.Length, Is.EqualTo(200));
        Assert.That(kinds.Single(k => k.Kind == "a.clean").LastText, Is.EqualTo("ab"));
    }

    [Test]
    public void The65thKind_IsIgnored()
    {
        for (var i = 0; i < 62; i++) server.events.Raise($"k.n{i}", "x");
        Assert.That(tracker.Kinds().Count, Is.EqualTo(64));
        server.events.Raise("k.extra", "x");
        Assert.That(tracker.Kinds().Count, Is.EqualTo(64));
        Assert.That(tracker.Kinds().Any(k => k.Kind == "k.extra"), Is.False);
    }

    [Test]
    public void SeededKinds_HaveCountZero()
    {
        var kinds = tracker.Kinds();
        foreach (var kind in new[] { "desync.detected", "joinpoint.failed" })
        {
            var k = kinds.Single(x => x.Kind == kind);
            Assert.That(k.Count, Is.Zero);
            Assert.That(k.LastUtc, Is.Null);
            Assert.That(k.LastTick, Is.Null);
            Assert.That(k.LastText, Is.Null);
        }
    }

    [Test]
    public void The65thPlayer_IsLeftOut()
    {
        for (var i = 0; i < 65; i++) TestServers.AddPlayingPlayer(server, $"p{i}");
        var s = Capture();
        Assert.That(s.Players.List.Count, Is.EqualTo(64));
        Assert.That(s.Players.Connections, Is.EqualTo(65));
    }

    [Test]
    public void Cadence_FiveSecondsWhenBusy_SixtyWhenIdle()
    {
        var busy = new StatusCadence();
        Assert.That(busy.NextUpdateSeconds, Is.EqualTo(60));
        for (var i = 1; i <= 4; i++) Assert.That(busy.OnSecond(true, now, null), Is.False);
        Assert.That(busy.OnSecond(true, now, null), Is.True);
        Assert.That(busy.NextUpdateSeconds, Is.EqualTo(5));

        var idle = new StatusCadence();
        for (var i = 1; i <= 59; i++) Assert.That(idle.OnSecond(false, now, null), Is.False);
        Assert.That(idle.OnSecond(false, now, null), Is.True);
        Assert.That(idle.NextUpdateSeconds, Is.EqualTo(60));

        var recent = new StatusCadence();
        for (var i = 1; i <= 4; i++) recent.OnSecond(false, now, now.AddSeconds(-4));
        Assert.That(recent.OnSecond(false, now, now.AddSeconds(-4)), Is.True);

        var old = new StatusCadence();
        for (var i = 1; i <= 5; i++) Assert.That(old.OnSecond(false, now, now.AddSeconds(-5)), Is.False);

        var late = new StatusCadence();
        for (var i = 0; i < 30; i++) late.OnSecond(false, now, null);
        Assert.That(late.OnSecond(true, now, null), Is.True);
    }

    [Test]
    public void BaseSaveTime_SeedsLastUtc_UntilTheFirstJoinPointWritten()
    {
        var baseSave = now.AddHours(-3);
        Assert.That(Capture(baseSave: baseSave).World.JoinPointLastUtc, Is.EqualTo(baseSave));
        now = now.AddMinutes(1);
        server.events.Raise("joinpoint.written", "Join point written.");
        Assert.That(Capture(baseSave: baseSave).World.JoinPointLastUtc, Is.EqualTo(now));
        Assert.That(tracker.LastJoinPointUtc, Is.EqualTo(now));
    }

    [Test]
    public void ShutdownView()
    {
        var idle = Capture().Shutdown;
        Assert.That(idle, Is.EqualTo(new StatusShutdown("idle", null, null, null)));

        server.shutdown = new ShutdownCountdown(server, () => 0, _ => { });
        server.shutdown.Start(120, ShutdownMode.Exit, "r", "console");
        var counting = Capture().Shutdown;
        Assert.That(counting, Is.EqualTo(new StatusShutdown("counting", "exit", 120, "r")));
    }

    // M5 of the hardening review (P3 T7 minor 3): the states after zero give 0 s left, not null.
    [Test]
    public void ShutdownView_AfterZero_GivesZeroSecondsLeft()
    {
        var due = new ShutdownCountdown(server, () => 0, _ => { });
        server.shutdown = due;
        due.Start(1, ShutdownMode.Warn, "", "control");
        now = now.AddSeconds(2);
        due.Tick();
        Assert.That(Capture().Shutdown, Is.EqualTo(new StatusShutdown("due", "warn", 0, null)));

        var exiting = new ShutdownCountdown(server, () => 0, _ => { });
        server.shutdown = exiting;
        exiting.Start(0, ShutdownMode.Exit, "", "console");
        now = now.AddSeconds(1);
        exiting.Tick();
        Assert.That(Capture().Shutdown, Is.EqualTo(new StatusShutdown("exiting", "exit", 0, null)));

        var finishing = new ShutdownCountdown(server, () => 30, _ => { });
        server.shutdown = finishing;
        TestServers.AddPlayingPlayer(server, "alice");
        finishing.Start(30, ShutdownMode.Exit, "", "console");
        for (var i = 0; i < 30; i++)
        {
            now = now.AddSeconds(1);
            finishing.Tick();
        }
        Assert.That(finishing.State, Is.EqualTo(ShutdownState.Finishing));
        Assert.That(Capture().Shutdown, Is.EqualTo(new StatusShutdown("finishing", "exit", 0, null)));
    }

    // P3 T7 minor 4: an event stamped after now (the clock moved back) counts as expired, so it does not make the
    // cadence busy.
    [Test]
    public void Cadence_EventFromTheFuture_CountsAsExpired()
    {
        var back = new StatusCadence();
        for (var i = 1; i <= 5; i++) Assert.That(back.OnSecond(false, now, now.AddSeconds(3)), Is.False);
        Assert.That(back.NextUpdateSeconds, Is.EqualTo(StatusCadence.IdleSeconds));
    }

    [Test]
    public void WebhookView_DefaultsToOff()
    {
        Assert.That(Capture().Webhook, Is.EqualTo(StatusWebhook.Off));
        var on = new StatusWebhook(true, 1, 2, 3, 4, "ok", now);
        Assert.That(Capture(webhook: on).Webhook, Is.EqualTo(on));
    }
}
