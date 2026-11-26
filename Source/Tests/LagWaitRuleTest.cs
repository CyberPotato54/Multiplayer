using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class LagWaitRuleTest
{
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private LagPolicy policy = null!;
    private EventRecorder events = null!;
    private ServerPlayer alice = null!;
    private ServerPlayer bob = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        server = TestServers.Standalone();
        server.standaloneSettings = SettingsFile.Read("[lag]\nwaitSeconds = 20").Tables;
        policy = LagFixtures.Attach(server);
        events = new EventRecorder(server);
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        bob.frameTime = 30f;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Report(ServerPlayer p, int behind)
    {
        p.ticksBehind = behind;
        p.ticksBehindReceivedAt = server.gameTimer;
    }

    // One second: report, two clock steps, one EverySecond.
    private void Second(int aliceBehind, int bobBehind, bool keepAlive = false)
    {
        Report(alice, aliceBehind);
        Report(bob, bobBehind);
        if (keepAlive) alice.keepAliveAt++;
        for (var i = 0; i < 2; i++)
        {
            server.realTime = 100;
            server.ClockStep();
        }

        server.RaiseEverySecond();
    }

    private void Seconds(int n, int aliceBehind, int bobBehind, bool keepAlive = false)
    {
        for (var i = 0; i < n; i++) Second(aliceBehind, bobBehind, keepAlive);
    }

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private static void Rejoin(ServerPlayer p) =>
        p.HandleReceive(new ByteReader([(byte)Packets.Client_RequestRejoin]), true);

    private int Count(string start) => info.Count(l => l.StartsWith(start));

    private void SkipAlice() => Seconds(20, 200, 0);

    // One second with the given counts of clock steps that advanced and that held for alice alone.
    private void StepsSecond(int advanced, int held)
    {
        Report(alice, 200);
        for (var i = 0; i < advanced; i++) policy.NoteAdvanced();
        for (var i = 0; i < held; i++) policy.NoteHolding([alice], true);
        server.RaiseEverySecond();
    }

    [Test]
    public void MostlyHeldSecond_WithOneAdvance_IsCharged()
    {
        for (var i = 0; i < 20; i++) StepsSecond(1, 5);
        Assert.That(policy.IsWaitedFor(alice), Is.False);
    }

    [Test]
    public void MostlyAdvancingSecond_WithOneHold_IsFree()
    {
        for (var i = 0; i < 40; i++) StepsSecond(5, 1);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void FullStall_IsSkippedAtWaitSeconds()
    {
        Seconds(19, 200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
        Second(200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.False);

        Assert.That(info, Does.Contain(
            "Lag: no longer waiting for alice: held the clock for 20 s, 200 ticks behind (the wait rule)."));
        Assert.That(Chat(alice), Does.Contain(LagTexts.R1(3)));
        Assert.That(Chat(alice), Does.Not.Contain(LagTexts.R2("alice")));
        Assert.That(Chat(bob), Does.Contain(LagTexts.R2("alice")));
        Assert.That(Chat(bob), Does.Not.Contain(LagTexts.R1(3)));

        var ev = events.Events.Single(e => e.Kind == "lag.skipped");
        Assert.That(ev.Player, Is.EqualTo("alice"));
        Assert.That(ev.Data["heldSeconds"], Is.EqualTo("20"));
        Assert.That(ev.Data["by"], Is.EqualTo("the wait rule"));
        Assert.That(ev.Data["ticksBehind"], Is.EqualTo("200"));
    }

    [Test]
    public void SkippedPlayer_CountsForNoneOfTheThree()
    {
        SkipAlice();
        Report(alice, 5000);
        alice.frameTime = 200f;
        Report(bob, 0);
        server.serverTimePerTick = 20;
        server.realTime = 100;
        Assert.That(server.ClockStep(), Is.True);
        Assert.That(server.realTime, Is.EqualTo(80).Within(1e-6));

        server.TickNet();
        Assert.That(server.serverTimePerTick, Is.EqualTo(30f).Within(1e-4));
    }

    [Test]
    public void Held_FallsByOnePerThreeFreeSeconds()
    {
        Seconds(10, 200, 0);
        Seconds(6, 0, 0);
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(8));
    }

    [Test]
    public void WaitSecondsZero_SkipsNobody()
    {
        server.standaloneSettings = SettingsFile.Read("[lag]\nwaitSeconds = 0").Tables;
        Seconds(100, 200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void CaughtUp_AfterThreeSecondsWithKeepAlives()
    {
        SkipAlice();
        Seconds(3, 30, 0, keepAlive: true);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
        Assert.That(Count("Lag: waiting for alice again:"), Is.EqualTo(1));
        Assert.That(Chat(alice), Does.Contain(LagTexts.R3("alice")));
        Assert.That(Chat(bob), Does.Contain(LagTexts.R3("alice")));
        var ev = events.Events.Single(e => e.Kind == "lag.caught_up");
        Assert.That(ev.Data["skippedSeconds"], Is.EqualTo("3"));
    }

    [Test]
    public void NoKeepAlive_NoCatchUp()
    {
        SkipAlice();
        Seconds(10, 0, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.False);
    }

    [Test]
    public void AfterCatchUp_OneHeldSecondSkipsAgain()
    {
        SkipAlice();
        Seconds(3, 30, 0, keepAlive: true);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
        Second(200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.False);
    }

    [Test]
    public void FullWait_ComesBackAfterThreeTimesWaitSeconds()
    {
        SkipAlice();
        Seconds(3, 30, 0, keepAlive: true);
        Seconds(60, 30, 0);
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(0));
    }

    [Test]
    public void StallOfAllPlayers_ChargesNobody()
    {
        Seconds(100, 200, 200);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
        Assert.That(policy.IsWaitedFor(bob), Is.True);
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(0));
    }

    [Test]
    public void PlayerAlone_IsNeverSkipped()
    {
        bob.Disconnect("gone");
        Seconds(100, 200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void AdminSkip_StaysUntilWait()
    {
        Assert.That(policy.Skip(alice, "anna", true), Is.True);
        Assert.That(policy.Skip(alice, "anna", true), Is.False);
        Seconds(10, 0, 0, keepAlive: true);
        Assert.That(policy.StateOf(alice).Kind, Is.EqualTo(LagStateKind.SkippedByAdmin));
        Assert.That(policy.StateOf(alice).By, Is.EqualTo("anna"));
        Assert.That(policy.WaitFor(alice, "anna"), Is.True);
        Assert.That(policy.WaitFor(alice, "anna"), Is.False);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void Notices_AtMostOncePerPlayerPerKindPerMinute()
    {
        using var detail = new DetailCapture();
        SkipAlice();
        Seconds(3, 30, 0, keepAlive: true);
        Second(200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.False);

        Assert.That(Chat(bob).Count(m => m == LagTexts.R2("alice")), Is.EqualTo(1));
        Assert.That(events.Events.Count(e => e.Kind == "lag.skipped"), Is.EqualTo(1));
        Assert.That(Count("Lag: no longer waiting for alice"), Is.EqualTo(1));
        Assert.That(detail.Lines.Count(l => l.StartsWith("Lag: no longer waiting for alice")), Is.EqualTo(1));
    }

    [Test]
    public void Disconnect_ForgetsTheState()
    {
        Seconds(10, 200, 0);
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(10));
        alice.Disconnect("gone");
        var again = AccountTestPlayers.AddPlaying(server, "alice");
        Assert.That(policy.IsWaitedFor(again), Is.True);
        Assert.That(policy.StateOf(again).HeldSeconds, Is.EqualTo(0));
    }

    [Test]
    public void Rejoin_EndsAnAdminSkip_KeepsHeld()
    {
        Seconds(10, 200, 0);
        policy.Skip(alice, "anna", true);
        Rejoin(alice);
        Assert.That(policy.StateOf(alice).Kind, Is.EqualTo(LagStateKind.SkippedByRule));
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(10));

        alice.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        alice.UpdateStatus(PlayerStatus.Playing);
        Seconds(3, 30, 0, keepAlive: true);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void Rejoin_KeepsTheHeldCountAndARuleSkip()
    {
        SkipAlice();
        Rejoin(alice);
        alice.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        alice.UpdateStatus(PlayerStatus.Playing);
        Assert.That(policy.StateOf(alice).Kind, Is.EqualTo(LagStateKind.SkippedByRule));
        Assert.That(policy.StateOf(alice).HeldSeconds, Is.EqualTo(20));

        Seconds(3, 30, 0, keepAlive: true);
        Assert.That(policy.IsWaitedFor(alice), Is.True);
        Second(200, 0);
        Assert.That(policy.IsWaitedFor(alice), Is.False);
    }

    [Test]
    public void ServerWithoutPolicy_NeverSkips()
    {
        var plain = TestServers.Standalone();
        var p = TestServers.AddPlayingPlayer(plain, "alice");
        TestServers.AddPlayingPlayer(plain, "bob");
        p.ticksBehind = 200;
        p.ticksBehindReceivedAt = plain.gameTimer;
        var t = plain.gameTimer;
        for (var i = 0; i < 100; i++)
        {
            plain.realTime = 100;
            Assert.DoesNotThrow(() => plain.ClockStep());
            plain.RaiseEverySecond();
        }

        Assert.That(plain.gameTimer, Is.EqualTo(t));
    }

    [Test]
    public void Hosted_LeaveAndRejoin_AsToday()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");
        Assert.DoesNotThrow(() => Rejoin(guest));
        Assert.That(guest.status, Is.EqualTo(PlayerStatus.Playing));
        Assert.DoesNotThrow(() => guest.Disconnect("gone"));
        Assert.That(info.Where(l => l.StartsWith("Lag:")), Is.Empty);
    }
}
