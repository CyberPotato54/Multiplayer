using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class DriftHealerTest
{
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!;

    // The healer's own clock is the count of EverySecond calls, so a test moves time by calling them.
    private int now;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        now = 0;
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        server.worldData.savedGame = [1];
        LagFixtures.Attach(server);
        events = new EventRecorder(server);
        alice = AccountTestPlayers.AddPlaying(server, "alice"); // id 0
        bob = AccountTestPlayers.AddPlaying(server, "bob");     // id 1
        carol = AccountTestPlayers.AddPlaying(server, "carol"); // id 2
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private DriftHealer Healer => server.driftHealer;

    private void Drift(ServerPlayer p, int tick = 30, uint world = 2)
    {
        Send(alice, Opinion(tick));
        Send(p, Opinion(tick, world: world));
    }

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++)
        {
            now++;
            server.RaiseEverySecond();
        }
    }

    private void EndRun()
    {
        server.worldData.EndJoinPointCreation();
        Seconds(1);
    }

    private static int Rejoins(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).Sent.Count(s => s.Id == Packets.Server_RequestRejoin);

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private void SetDesync(DesyncSettings settings) =>
        server.standaloneSettings = new StandaloneSettings { Desync = settings };

    private void HealBob(int tick = 30)
    {
        Drift(bob, tick);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();
    }

    [Test]
    public void FirstDifference_HoldsThePlayerAndLogsTheCheck()
    {
        Drift(bob);

        Assert.That(Healer.IsHeld(bob), Is.True);
        Assert.That(Healer.IsHeld(alice), Is.False);
        Assert.That(logs, Does.Contain("Desync heal: bob drifted from alice at tick 30. Checking in 10 seconds."));
        Assert.That(DriftHealer.SettleSeconds, Is.EqualTo(10));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void AfterTheSettleTime_TheReferenceMakesAJoinPoint()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Seconds(1);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Desync));
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void WhenTheJoinPointEnds_ThePlayerGetsTheMessageThenOneRejoin()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);

        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Chat(bob), Does.Contain(DriftHealTexts.Reload(30)));

        var sent = AccountTestPlayers.Conn(bob).Sent;
        var chatIndex = sent.FindLastIndex(s => s.Id == Packets.Server_Chat);
        var rejoinIndex = sent.FindIndex(s => s.Id == Packets.Server_RequestRejoin);
        Assert.That(chatIndex, Is.LessThan(rejoinIndex));

        foreach (var other in new[] { alice, carol })
        {
            Assert.That(Rejoins(other), Is.EqualTo(0));
            Assert.That(Chat(other).Where(m => m.Contains("drifted")), Is.Empty);
        }

        Assert.That(Healer.Healed, Is.EqualTo(1));
        var raised = events.Events.Where(e => e.Kind == "desync.heal").ToList();
        Assert.That(raised, Has.Count.EqualTo(1));
        Assert.That(raised[0].Player, Is.EqualTo("bob"));
        Assert.That(raised[0].Data["reference"], Is.EqualTo("alice"));
    }

    [Test]
    public void TheRejoin_EndsTheHold()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();
        Assert.That(Healer.IsHeld(bob), Is.True);

        server.syncMonitor.Forget(bob); // what HandleRejoin calls

        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    [Test]
    public void APlayerThatLeaves_ReleasesTheHold()
    {
        Drift(bob);

        Assert.DoesNotThrow(() => server.playerManager.SetDisconnected(bob.conn, MpDisconnectReason.Generic));

        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    [Test]
    public void Majority_SkipsAndReloadsNobody()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30, world: 4));

        Seconds(DriftHealer.SettleSeconds);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        foreach (var p in new[] { bob, carol, dave })
        {
            Assert.That(Rejoins(p), Is.EqualTo(0));
            Assert.That(Healer.IsHeld(p), Is.False);
        }

        Assert.That(logs, Does.Contain(DriftHealTexts.Suspect(3, 3, "alice")));
        var skipped = events.Events.Where(e => e.Kind == "desync.heal.skipped").ToList();
        Assert.That(skipped, Has.Count.EqualTo(3));
        Assert.That(skipped.Select(e => e.Data["reason"]), Is.All.EqualTo("reference_suspect"));
        Assert.That(Healer.Healed, Is.EqualTo(0));
    }

    [Test]
    public void OneOfThreeDiffering_IsReloaded()
    {
        Drift(bob);
        Send(carol, Opinion(30));

        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Rejoins(carol), Is.EqualTo(0));
        Assert.That(Rejoins(alice), Is.EqualTo(0));
    }

    [Test]
    public void TwoPlayers_TheNonReferenceIsReloaded()
    {
        // The accepted failure case: with two players the majority guard cannot fire, so if the reference is the one
        // that drifted, the other player is reloaded onto the drifted world.
        server.playerManager.SetDisconnected(carol.conn, MpDisconnectReason.Generic);

        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Rejoins(alice), Is.EqualTo(0));
    }

    [Test]
    public void LimitPerHour_TellsThePlayerOnceAndLeavesItAlone()
    {
        SetDesync(new DesyncSettings { HealsPerHour = 1 });
        HealBob();
        Assert.That(Rejoins(bob), Is.EqualTo(1));
        server.syncMonitor.Forget(bob);

        Drift(bob, 60);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Chat(bob).Count(m => m == DriftHealTexts.Limit(60, 1)), Is.EqualTo(1));
        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(events.Kinds, Does.Contain("desync.heal.skipped"));

        // An hour after the first reload the account has its reloads back.
        server.syncMonitor.Forget(bob);
        Seconds(3600);
        Drift(bob, 90);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(2));
    }

    [Test]
    public void LimitPerHour_IsKeptPerAccount_SoAReconnectDoesNotResetIt()
    {
        SetDesync(new DesyncSettings { HealsPerHour = 1 });
        HealBob();
        server.playerManager.SetDisconnected(bob.conn, MpDisconnectReason.Generic);

        var again = AccountTestPlayers.AddPlaying(server, "bob");
        Drift(again, 60);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Rejoins(again), Is.EqualTo(0));
        Assert.That(Chat(again), Does.Contain(DriftHealTexts.Limit(60, 1)));
    }

    [Test]
    public void RunSpacing_DelaysASecondJoinPoint()
    {
        HealBob();
        var firstRunAt = now - 1; // the run started in the second before EndRun
        server.syncMonitor.Forget(bob);

        Drift(carol, 60);
        Seconds(DriftHealer.SettleSeconds);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Seconds(firstRunAt + DriftHealer.RunSpacingSeconds - now - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Seconds(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void OffSwitch_NothingIsHeld()
    {
        SetDesync(new DesyncSettings { Heal = false });

        Drift(bob);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(logs.Where(l => l.StartsWith("Desync heal:")), Is.Empty);
        Seconds(30);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void TurnedOffWhilePending_DropsTheHeal()
    {
        Drift(bob);
        Assert.That(Healer.IsHeld(bob), Is.True);

        SetDesync(new DesyncSettings { Heal = false }); // a settings reload
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [TestCase(StandaloneDesyncCheck.Report)]
    [TestCase(StandaloneDesyncCheck.Off)]
    public void ReportAndOffMode_DoNothing(StandaloneDesyncCheck mode)
    {
        server.settings.standaloneDesyncCheck = mode;

        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void ReferenceChange_DropsThePendingHeal()
    {
        Drift(bob);

        server.playerManager.SetDisconnected(alice.conn, MpDisconnectReason.Generic);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void DriftedIssuerRunning_IsAbortedFirst()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));

        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(logs, Does.Contain(DriftHealTexts.AbortedOwn("bob")));
    }

    [Test]
    public void AnotherPlayersJoinPoint_IsWaitedFor()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: carol);
        Drift(bob);
        Send(carol, Opinion(30));

        Seconds(DriftHealer.SettleSeconds);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(carol.id));
        Assert.That(logs, Does.Not.Contain(DriftHealTexts.AbortedOwn("carol")));
        Assert.That(Healer.IsHeld(bob), Is.True);
    }

    [Test]
    public void AbortedJoinPoint_IsRetriedThenGivenUp()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);

        for (var attempt = 1; attempt < DriftHealer.MaxStartAttempts; attempt++)
        {
            server.worldData.AbortJoinPointCreation();
            Seconds(DriftHealer.RunSpacingSeconds);
            Assert.That(server.worldData.CreatingJoinPoint, Is.True, $"attempt {attempt + 1} starts");
            Assert.That(Healer.IsHeld(bob), Is.True);
        }

        server.worldData.AbortJoinPointCreation();
        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(Chat(bob), Does.Contain(DriftHealTexts.GaveUp));
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void ARejoinInsideTheMinimumSpacing_Waits()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        bob.traffic.LastRejoinAt = server.playerManager.Seconds;

        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(0));
        Assert.That(Healer.IsHeld(bob), Is.True);

        bob.traffic.LastRejoinAt = server.playerManager.Seconds - PlayerTraffic.RejoinMinSeconds;
        Seconds(1);

        Assert.That(Rejoins(bob), Is.EqualTo(1));
    }

    [Test]
    public void PlayerThatNeverRejoins_IsReleasedAfterTheWait()
    {
        HealBob();
        Assert.That(Healer.IsHeld(bob), Is.True);

        Seconds(DriftHealer.RejoinWaitSeconds - 1);
        Assert.That(Healer.IsHeld(bob), Is.True);
        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(logs, Does.Contain(DriftHealTexts.Left("bob",
            $"it did not rejoin within {DriftHealer.RejoinWaitSeconds} seconds")));
        Assert.That(Chat(bob).Count(m => m == DriftHealTexts.GaveUp), Is.EqualTo(1));
    }

    [Test]
    public void GiveUp_AfterThreeHundredSeconds()
    {
        Drift(bob);
        alice.simulating = true; // the reference cannot issue a join point

        Seconds(DriftHealer.GiveUpSeconds - 1);
        Assert.That(Healer.IsHeld(bob), Is.True);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(Chat(bob), Does.Contain(DriftHealTexts.GaveUp));
    }

    [Test]
    public void TheReference_IsNeverHeld()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Healer.IsHeld(alice), Is.False);
        Assert.That(Rejoins(alice), Is.EqualTo(0));
    }

    [Test]
    public void AnotherJoinPointThatEndsAfterTheHealsAborted_IsNotTakenAsTheHeals()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Desync));

        // The heal's join point aborts and an unrelated one (another cause) takes its place and ends.
        server.worldData.AbortJoinPointCreation();
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        Seconds(1);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(0));
        Assert.That(Healer.IsHeld(bob), Is.True);

        // The heal tries again with a join point of its own.
        Seconds(DriftHealer.RunSpacingSeconds);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Desync));
        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(1));
    }

    [Test]
    public void TheLimitLog_SaysOneTimeForOne()
    {
        SetDesync(new DesyncSettings { HealsPerHour = 1 });
        HealBob();
        server.syncMonitor.Forget(bob);

        Drift(bob, 60);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(logs, Does.Contain("Desync heal: bob is left as it is: it was reloaded 1 time in the last hour."));
    }

    [Test]
    public void Majority_LogsOneLinePerDecision()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30, world: 4));

        Seconds(DriftHealer.SettleSeconds);

        Assert.That(logs.Count(l => l == DriftHealTexts.Suspect(3, 3, "alice")), Is.EqualTo(1));
        Assert.That(events.Events.Count(e => e.Kind == "desync.heal.skipped"), Is.EqualTo(3));
    }

    [Test]
    public void ARejoinWithTheWorldStillQueued_Waits()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        AccountTestPlayers.Conn(bob).Queued = PlayerTraffic.WorldQueuedPackets + 1;

        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(0));
        Assert.That(Healer.IsHeld(bob), Is.True);

        AccountTestPlayers.Conn(bob).Queued = PlayerTraffic.WorldQueuedPackets; // the product refuses only above it
        Seconds(1);

        Assert.That(Rejoins(bob), Is.EqualTo(1));
    }

    [Test]
    public void GiveUp_FromTheStartingState()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds); // the join point runs and is never ended

        Seconds(DriftHealer.GiveUpSeconds - DriftHealer.SettleSeconds - 1);
        Assert.That(Healer.IsHeld(bob), Is.True);
        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(Chat(bob), Does.Contain(DriftHealTexts.GaveUp));
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void GiveUp_FromTheStoredState()
    {
        Drift(bob);
        Seconds(DriftHealer.SettleSeconds);
        AccountTestPlayers.Conn(bob).Queued = PlayerTraffic.WorldQueuedPackets + 1; // the rejoin cannot be sent
        EndRun();

        Seconds(DriftHealer.GiveUpSeconds - now - 1);
        Assert.That(Healer.IsHeld(bob), Is.True);
        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(Chat(bob), Does.Contain(DriftHealTexts.GaveUp));
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void APlayerThatIsNoLongerPlaying_IsDropped()
    {
        Drift(bob);
        bob.status = PlayerStatus.Desynced;

        Seconds(1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(logs, Does.Contain(DriftHealTexts.Left("bob", "the player is not playing")));
    }

    [Test]
    public void AReloadingEntry_SurvivesAReferenceChangeUntilTheRejoinWaitEnds()
    {
        HealBob();
        Assert.That(Rejoins(bob), Is.EqualTo(1));

        server.playerManager.SetDisconnected(alice.conn, MpDisconnectReason.Generic);
        Seconds(1);
        Assert.That(Healer.IsHeld(bob), Is.True);

        Seconds(DriftHealer.RejoinWaitSeconds);
        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    [Test]
    public void Majority_TwoOfFourDiffer_IsHealed()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        var erin = AccountTestPlayers.AddPlaying(server, "erin");
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30));
        Send(erin, Opinion(30));

        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(server.syncMonitor.Census(), Is.EqualTo((4, 2)));
        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Rejoins(carol), Is.EqualTo(1));
        Assert.That(Rejoins(dave) + Rejoins(erin) + Rejoins(alice), Is.EqualTo(0));
    }

    [Test]
    public void Majority_TwoOfThreeDiffer_IsSkipped()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30));

        Seconds(DriftHealer.SettleSeconds);

        Assert.That(server.syncMonitor.Census(), Is.EqualTo((3, 2)));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob) + Rejoins(carol), Is.EqualTo(0));
        Assert.That(logs, Does.Contain(DriftHealTexts.Suspect(2, 3, "alice")));
    }

    private static void SetClock(DriftHealer healer, long seconds) =>
        typeof(DriftHealer).GetField("seconds", System.Reflection.BindingFlags.NonPublic |
                                                System.Reflection.BindingFlags.Instance)!.SetValue(healer, seconds);

    [Test]
    public void AnEntryPastItsLimit_IsNotHeldEvenWhenStepNeverRuns()
    {
        Drift(bob);
        SetClock(Healer, DriftHealer.GiveUpSeconds - 1);
        Assert.That(Healer.IsHeld(bob), Is.True);
        SetClock(Healer, DriftHealer.GiveUpSeconds);
        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    [Test]
    public void AReloadingEntryPastTheRejoinWait_IsNotHeldEvenWhenStepNeverRuns()
    {
        HealBob();
        Assert.That(Healer.IsHeld(bob), Is.True);
        SetClock(Healer, now + DriftHealer.RejoinWaitSeconds);
        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    [Test]
    public void AStepThatThrows_DropsThatEntryAndTheOthersGoOn()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        var erin = AccountTestPlayers.AddPlaying(server, "erin");
        Send(alice, Opinion(30));
        Send(dave, Opinion(30));
        Send(erin, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 2));
        Assert.That(Healer.IsHeld(bob) && Healer.IsHeld(carol), Is.True);
        AccountTestPlayers.Conn(bob).ThrowOnSend = true;

        Seconds(DriftHealer.GiveUpSeconds + 1);

        Assert.That(Healer.IsHeld(bob), Is.False);
        Assert.That(Healer.IsHeld(carol), Is.False);
        Assert.That(logs.Count(l => l == DriftHealTexts.Left("bob", "the heal failed with InvalidOperationException")),
            Is.EqualTo(1));
        Assert.That(Chat(carol).Count(m => m == DriftHealTexts.GaveUp), Is.EqualTo(1));
    }

    // ---- the heal-storm breaker ----

    private int HoldsAfterSuspect()
    {
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30, world: 4));
        Seconds(DriftHealer.SettleSeconds);
        return dave.id;
    }

    [Test]
    public void Storm_ASuspectReference_StopsLaterDrifts_WithoutHoldingTheOrders()
    {
        HoldsAfterSuspect();
        Assert.That(Healer.StormTripped, Is.True);

        server.syncMonitor.Forget(bob);
        Drift(bob, 60);

        Assert.That(Healer.IsHeld(bob), Is.False);
        var skipped = events.Events.Where(e => e.Kind == "desync.heal.skipped" && e.Data["reason"] == "storm").ToList();
        Assert.That(skipped, Has.Count.EqualTo(1));
        Assert.That(skipped[0].Player, Is.EqualTo("bob"));
        Assert.That(logs, Does.Contain("Desync heal: bob is left as it is: healing is stopped for the next 60 minutes."));
        Seconds(DriftHealer.SettleSeconds);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void Storm_AReloadedGameThatReturnsTwice_TripsWithReasonReturned_AndNoThirdReloadIsSent()
    {
        server.playerManager.SetDisconnected(carol.conn, MpDisconnectReason.Generic);
        HealBob();
        Assert.That(Rejoins(bob), Is.EqualTo(1));
        server.syncMonitor.Forget(bob);

        Drift(bob, 60);
        Assert.That(Healer.StormTripped, Is.False, "one return is not a storm");
        Seconds(DriftHealer.RunSpacingSeconds + DriftHealer.SettleSeconds);
        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(2));
        server.syncMonitor.Forget(bob);

        Drift(bob, 90);

        Assert.That(Healer.StormTripped, Is.True);
        var storm = events.Events.Single(e => e.Kind == "desync.storm");
        Assert.That(storm.Data["reason"], Is.EqualTo("returned"));
        Assert.That(storm.Text, Does.StartWith("Desync heal: stopped for 60 minutes. A reloaded game differed again within 10 minutes"));
        Seconds(DriftHealer.RunSpacingSeconds + DriftHealer.SettleSeconds);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False, "no heal join point is made for a skipped player");
        Assert.That(Rejoins(bob), Is.EqualTo(2));
        Assert.That(Healer.IsHeld(bob), Is.False);
    }

    private ServerPlayer[] FiveWithBobAndCarolDrifting(DesyncSettings settings)
    {
        SetDesync(settings);
        var dave = AccountTestPlayers.AddPlaying(server, "dave");
        var erin = AccountTestPlayers.AddPlaying(server, "erin");
        Send(alice, Opinion(30));
        Send(dave, Opinion(30));
        Send(erin, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 2));
        return [dave, erin];
    }

    [Test]
    public void Storm_AReloadThatTrips_SkipsTheOnesStillStored_RaisesOnce_AndTellsTheHeldPlayersOnce()
    {
        FiveWithBobAndCarolDrifting(new DesyncSettings { StormHeals = 1, StormMinutes = 30, StormPauseMinutes = 60 });
        Seconds(DriftHealer.SettleSeconds);
        AccountTestPlayers.Conn(carol).Queued = PlayerTraffic.WorldQueuedPackets + 1;

        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Rejoins(carol), Is.EqualTo(0));
        Assert.That(Healer.IsHeld(carol), Is.False);
        Assert.That(events.Events.Count(e => e.Kind == "desync.storm"), Is.EqualTo(1));
        var storm = events.Events.Single(e => e.Kind == "desync.storm");
        Assert.That(storm.Data["reason"], Is.EqualTo("reloads"));
        Assert.That(storm.Data["reloads"], Is.EqualTo("1"));
        Assert.That(storm.Data["windowMinutes"], Is.EqualTo("30"));
        Assert.That(storm.Data["pauseMinutes"], Is.EqualTo("60"));
        Assert.That(storm.Data["reference"], Is.EqualTo("alice"));
        Assert.That(logs, Does.Contain("Desync heal: stopped for 60 minutes. 1 reloads in the last 30 minutes."));
        Assert.That(events.Events.Single(e => e.Kind == "desync.heal.skipped").Data["reason"], Is.EqualTo("storm"));

        Assert.That(OwnerSafetyTexts.StormHeld, Does.StartWith("[Server] "));
        Assert.That(Chat(carol).Count(m => m == OwnerSafetyTexts.StormHeld), Is.EqualTo(1));
        Assert.That(Chat(bob), Does.Not.Contain(OwnerSafetyTexts.StormHeld));
    }

    [Test]
    public void Storm_PauseEndsByItself_AndLogsIt()
    {
        FiveWithBobAndCarolDrifting(new DesyncSettings { StormHeals = 1, StormPauseMinutes = 5 });
        Seconds(DriftHealer.SettleSeconds);
        EndRun();
        Assert.That(Healer.StormTripped, Is.True);

        Seconds(4 * 60);
        Assert.That(Healer.StormTripped, Is.True);
        Assert.That(logs, Does.Not.Contain("Desync heal: healing is on again."));

        Seconds(70);

        Assert.That(Healer.StormTripped, Is.False);
        Assert.That(logs.Count(l => l == "Desync heal: healing is on again."), Is.EqualTo(1));
    }

    [Test]
    public void Storm_WithHealOff_NothingTrips()
    {
        FiveWithBobAndCarolDrifting(new DesyncSettings { Heal = false, StormHeals = 1 });
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(Healer.StormTripped, Is.False);
        Assert.That(events.Kinds, Does.Not.Contain("desync.storm"));
        Assert.That(Rejoins(bob), Is.EqualTo(0));
    }

    [Test]
    public void Storm_StormHealsZero_NeverStopsAReload()
    {
        FiveWithBobAndCarolDrifting(new DesyncSettings { StormHeals = 0 });
        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(Rejoins(carol), Is.EqualTo(1));
        Assert.That(events.Kinds, Does.Not.Contain("desync.storm"));
    }

    // ---- the keep before a heal ----

    private static readonly DateTime KeepNow = new(2026, 11, 14, 22, 0, 0, DateTimeKind.Utc);

    private TempDataDir WithGenerations()
    {
        var dir = new TempDataDir();
        server.UtcNow = () => KeepNow;
        Generations.Write(dir.Path, 1, KeepNow.AddMinutes(-9), tick: 10);
        Generations.Write(dir.Path, 2, KeepNow.AddMinutes(-8), tick: 20);
        Generations.Write(dir.Path, 3, KeepNow.AddMinutes(-7), tick: 40);
        server.history = Generations.History(server, dir.Path);
        return dir;
    }

    [Test]
    public void Keep_AutoHealSitsOnTheNewestGenerationOlderThanTheDrift_AndRaisesOnce()
    {
        using var dir = WithGenerations();

        Drift(bob, 30);
        Seconds(DriftHealer.SettleSeconds);

        Assert.That(server.history!.ResolveLabel("auto-heal")!.Seq, Is.EqualTo(2));
        Assert.That(events.Events.Count(e => e.Kind == "rollback.kept"), Is.EqualTo(1));
        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(1));
    }

    [Test]
    public void Keep_ASecondHealInsideTheStormWindow_KeepsTheLabelWhereItIs()
    {
        using var dir = WithGenerations();
        Drift(bob, 30);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();
        server.syncMonitor.Forget(bob);

        Drift(bob, 60);
        Seconds(DriftHealer.RunSpacingSeconds + DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(2));
        Assert.That(server.history!.ResolveLabel("auto-heal")!.Seq, Is.EqualTo(2));
        Assert.That(events.Events.Count(e => e.Kind == "rollback.kept"), Is.EqualTo(1));
    }

    [Test]
    public void Keep_AFailingHistory_DoesNotStopTheHeal()
    {
        using var dir = WithGenerations();
        server.history!.Files.FailName = "keeps.toml";

        Drift(bob, 30);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();

        Assert.That(Rejoins(bob), Is.EqualTo(1));
        Assert.That(server.history.ResolveLabel("auto-heal"), Is.Null);
    }

    [Test]
    public void Keep_WithNoHistory_TheHealWorksAsBefore()
    {
        Drift(bob, 30);
        Seconds(DriftHealer.SettleSeconds);
        EndRun();
        Assert.That(Rejoins(bob), Is.EqualTo(1));
    }

    [Test]
    public void Storm_APlayerThatDriftsDuringATrip_GetsTheServerLineOnce_AndStatusShowsTheEnd()
    {
        server.UtcNow = () => new DateTime(2026, 11, 14, 22, 0, 0, DateTimeKind.Utc);
        HoldsAfterSuspect();
        Assert.That(Healer.StormTripped, Is.True);
        Assert.That(Healer.StormUntilText, Is.EqualTo("2026-11-14T23:00:00Z"));
        var before = Chat(bob).Count(m => m == OwnerSafetyTexts.StormHeld);

        server.syncMonitor.Forget(bob);
        Drift(bob, 60);
        server.syncMonitor.Forget(bob);
        Drift(bob, 90);

        Assert.That(Chat(bob).Count(m => m == OwnerSafetyTexts.StormHeld), Is.EqualTo(Math.Max(1, before)));
        Assert.That(new StatusDesync("Log", "alice", true, 0, Healer.StormUntilText).StormUntil, Does.EndWith("Z"));
    }

    [Test]
    public void Storm_StormUntilText_IsEmptyWithoutATrip()
    {
        Assert.That(Healer.StormUntilText, Is.Empty);
    }
}
