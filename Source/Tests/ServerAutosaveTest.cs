using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Item 8a: the server starts the autosave join point every [history] autosaveMinutes of the shared clock, counted from
// the last completed join point of any cause, or from the loaded tick before the first one. The clock is fake: the
// tests set gameTimer and raise EverySecond by hand.
[TestFixture]
public class ServerAutosaveTest
{
    private const int Minute = 3600;

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        server.timings = new ServerTimings();

        var limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        server.EverySecond += limiter.OnSecond;
        server.events.Raised += limiter.OnEvent;

        alice = AccountTestPlayers.AddPlaying(server, "alice"); // id 0, the first eligible issuer
        bob = AccountTestPlayers.AddPlaying(server, "bob");     // id 1
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    // The scheduler as HistoryModule.AfterLoad makes it: after the load, so gameTimer is the loaded tick.
    private ServerAutosave Wire(int loadedTick = 0)
    {
        server.gameTimer = loadedTick;
        var autosave = new ServerAutosave(server);
        server.autosave = autosave;
        server.EverySecond += autosave.OnSecond;
        return autosave;
    }

    private void SetMinutes(int minutes) =>
        HistoryTestSettings.Change(server, s => s with { History = s.History with { AutosaveMinutes = minutes } });

    private void Pass(int seconds = 1)
    {
        for (var i = 0; i < seconds; i++) server.RaiseEverySecond();
    }

    // A join point of the given cause, issued to alice and completed at the tick.
    private void CompletedJoinPointAt(int tick, string cause = JoinPointCauses.Command)
    {
        server.gameTimer = tick;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: cause), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.lastJoinPointAtTick, Is.EqualTo(tick));
    }

    private static void Request(ServerPlayer p) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleAutosaving(new ClientAutosavingPacket(JoinPointRequestReason.Save));

    [Test]
    public void Off_ByDefault()
    {
        Wire();
        Assert.That(HistorySettings.Of(server).History.AutosaveMinutes, Is.EqualTo(0));
        server.gameTimer = 1000 * Minute;

        Pass(3);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void Fires_AtNTimes3600TicksAfterTheLastCompletedJoinPoint()
    {
        Wire();
        SetMinutes(2);
        CompletedJoinPointAt(1000);

        server.gameTimer = 1000 + 2 * Minute - 1;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.gameTimer = 1000 + 2 * Minute;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
    }

    [Test]
    public void AnyCompletedJoinPoint_RestartsTheCount()
    {
        Wire();
        SetMinutes(1);
        CompletedJoinPointAt(1000);

        // A player's save request makes a join point before the autosave is due (past the limiter's 30 seconds after
        // the written join point).
        server.gameTimer = 1000 + Minute / 2;
        Pass(31);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Request(bob);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.SaveRequest));
        TestServerHelpers.CompleteJoinPoint(server, alice);
        var last = server.worldData.lastJoinPointAtTick;
        Assert.That(last, Is.EqualTo(1000 + Minute / 2));

        server.gameTimer = last + Minute - 1;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.gameTimer = last + Minute;
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void BeforeTheFirstJoinPoint_CountsFromTheLoadedTick()
    {
        Wire(loadedTick: 50_000);
        SetMinutes(10);
        Assert.That(server.worldData.lastJoinPointAtTick, Is.EqualTo(-1));

        server.gameTimer = 50_000 + 10 * Minute - 1;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.gameTimer = 50_000 + 10 * Minute;
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void NoPlayerPlaying_NoJoinPoint()
    {
        Wire();
        SetMinutes(1);
        alice.status = PlayerStatus.Simulating;
        bob.status = PlayerStatus.Simulating;
        server.gameTimer = 5 * Minute;
        using var detail = new DetailCapture();

        Pass(3);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        // Nobody plays, so the scheduler does not ask for a join point at all.
        Assert.That(detail.Lines, Has.None.Contains("Join point skipped"));

        bob.status = PlayerStatus.Playing;
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void WhileAJoinPointIsBeingCreated_NoSecondStart()
    {
        Wire();
        SetMinutes(1);
        server.gameTimer = 5 * Minute;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob, cause: JoinPointCauses.Command),
            Is.True);
        using var detail = new DetailCapture();

        Pass(3);

        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Command));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
        Assert.That(detail.Lines, Has.None.Contains("Join point skipped"));

        // The command's join point ends without a write, so the count still runs from the loaded tick.
        server.worldData.AbortJoinPointCreation();
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void NoEligibleIssuer_TriesAgainTheNextSecond()
    {
        Wire();
        SetMinutes(1);
        server.gameTimer = 2 * Minute;
        // Both play, and both are catching up, so neither may issue the join point.
        alice.simulating = true;
        bob.simulating = true;

        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        bob.simulating = false;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void AnAbortedAutosave_IsTriedAgain()
    {
        Wire();
        SetMinutes(1);
        server.gameTimer = 2 * Minute;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);

        server.worldData.AbortJoinPointCreation();
        Pass();

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void TheAutosave_StartsNoRequestWindow()
    {
        Wire();
        SetMinutes(1);
        server.gameTimer = 2 * Minute;
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        // Past the 30 seconds after a written join point, a Save request is judged by the request window only, and the
        // autosave did not start one. The shared clock ran on meanwhile.
        server.gameTimer += 31 * 60;
        Pass(31);
        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.SaveRequest));
    }

    [Test]
    public void TheSetting_IsReadEverySecond()
    {
        Wire();
        server.gameTimer = 3 * Minute;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        // A reload replaces the settings as a whole; the next second uses the new value.
        SetMinutes(2);
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void TheTimingLine_NamesTheCauseAutosave()
    {
        Wire();
        SetMinutes(1);
        server.gameTimer = 2 * Minute;
        Pass();
        TestServerHelpers.CompleteJoinPoint(server, alice);

        const string pattern =
            @"^Timing: join point at tick 7200 \(autosave, issuer alice\): upload after \d+ ms, world bytes 1, write \d+ ms \(written\)\.$";
        Assert.That(logs.Count(l => Regex.IsMatch(l, pattern)), Is.EqualTo(1));
    }

    [Test]
    public void BootstrapMode_NoJoinPoint()
    {
        Wire();
        SetMinutes(1);
        server.BootstrapMode = true;
        server.gameTimer = 5 * Minute;

        Pass(3);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.BootstrapMode = false;
        Pass();
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [TestCase(1)]
    [TestCase(10)]
    [TestCase(120)]
    public void EveryMinuteCount_IsThatManyTimes3600Ticks(int minutes)
    {
        Wire();
        SetMinutes(minutes);

        server.gameTimer = minutes * Minute - 1;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.gameTimer = minutes * Minute;
        Pass();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }
}
