using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Item 4 part 3: the last player's quit request with the leave hold. The limiter answers Started and Joined at once,
// starts the quit's join point and sends NotNeeded or Stored only once the leave pauses are out, or after the cap.
[TestFixture]
public class QuitLeaveTest
{
    private LeaveFixture f = null!;
    [SetUp] public void SetUp() => f = new LeaveFixture();
    [TearDown] public void TearDown() => f.Dispose();

    private int StartedTick() => int.Parse(Regex.Match(f.Info.Last(l => l.StartsWith("Join point started at tick ")),
        @"tick (\d+)").Groups[1].Value);

    [Test]
    public void Started_IsAnsweredAtOnce_AndTheJoinPointStartsAfterTheLeavePauses()
    {
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);

        f.Tick(); f.Tick();
        f.Pass(1);

        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(f.Server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.QuitSave));
        var lastPause = f.Pauses(6).Concat(f.Pauses(7)).Max(c => c.ticks);
        Assert.That(StartedTick(), Is.GreaterThan(lastPause));
    }

    [Test]
    public void TheCap_StartsTheJoinPointAfterFiveSeconds_WithALogLine()
    {
        f.Request(f.Ann);
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds - 1);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);
        f.Pass(1);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(f.Info, Does.Contain(JoinPointRequestLimiter.LeaveCapLine([14])));
        Assert.That(f.Info.Count(l => l == JoinPointRequestLimiter.LeaveCapLine([14])), Is.EqualTo(1));
    }

    [Test]
    public void Started_GetsStoredAtTheWrite_WhenThePausesWentFirst()
    {
        f.Request(f.Ann); f.Tick(); f.Tick(); f.Pass(1);
        f.CompleteJoinPoint(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Stored }));
    }

    // No tick passes, so the pauses stay pending: the cap starts the join point, and after its write the cap again
    // sends Stored.
    [Test]
    public void AWriteWhileThePausesArePending_SendsStoredAfterTheCap()
    {
        f.Request(f.Ann);
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);

        f.CompleteJoinPoint(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds - 1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        f.Pass(1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Stored }));
        Assert.That(f.Answers(f.Ann)[1].tick, Is.EqualTo(f.Server.worldData.lastJoinPointAtTick));
        Assert.That(f.Info.Count(l => l == JoinPointRequestLimiter.LeaveCapLine([14])), Is.EqualTo(2));
    }

    [Test]
    public void Joined_GetsStoredOnlyOnceItsWriteIsDone_AndNoLeavePauseIsPending()
    {
        Assert.That(f.Server.worldData.TryStartJoinPointCreation(true, sourcePlayer: f.Ann), Is.True);
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Joined }));

        f.CompleteJoinPoint(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Joined }));

        // The first tick carries the join point's own command, so the two pauses go in the next two.
        f.Tick(); f.Tick();
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Joined }));
        f.Tick(); f.Pass(1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Joined, QuitSaveAnswer.Stored }));
    }

    [Test]
    public void NotNeededAfterAWrite_WaitsForTheLeavePauses()
    {
        Assert.That(f.Server.worldData.TryStartJoinPointCreation(true, sourcePlayer: f.Ann), Is.True);
        f.CompleteJoinPoint(f.Ann);
        f.Server.gameTimer += 1000;
        f.Pass(10);

        f.Request(f.Ann);
        Assert.That(f.Answers(f.Ann), Is.Empty);

        // The first tick carries the join point's own command, so the two pauses go in the next two.
        f.Tick(); f.Tick(); f.Tick(); f.Pass(1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded }));
        Assert.That(f.Answers(f.Ann)[0].text, Does.Contain("10 seconds"));
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void NoMark_WhenAnotherPlayerPlays_OrTheLeaverIsDesynced()
    {
        var bob = AccountTestPlayers.AddPlaying(f.Server, "bob");
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded }));
        Assert.That(f.Policy.IsLeaving(14), Is.False);
        f.Server.playerManager.SetDisconnected(bob.conn, MpDisconnectReason.ClientLeft);

        f.Ann.status = PlayerStatus.Desynced;
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann).Last(), Is.EqualTo(QuitSaveAnswer.Refused));
        Assert.That(f.Policy.IsLeaving(14), Is.False);
    }

    [Test]
    public void WithoutTheHold_TheQuitIsPartOnes()
    {
        f.Dispose(); f = new LeaveFixture(holdMaps: false);
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);
    }

    // Review Focus 5.
    [Test]
    public void ASecondQuitWhileTheLeaveWaits_IsRefusedAlreadySaving()
    {
        f.Request(f.Ann);
        f.Request(f.Ann);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Refused }));
        Assert.That(f.Answers(f.Ann)[1].text, Is.EqualTo(JoinPointRequestLimiter.QuitAlreadySaving));
        f.Tick(); f.Tick(); f.Pass(1);
        Assert.That(f.Info.Count(l => l.StartsWith("Join point started at tick ")), Is.EqualTo(1));
    }

    // Item 8a: the server's own autosave must not store the colony unpaused in the middle of a leave.
    [Test]
    public void TheServersAutosave_WaitsWhileAColonyIsLeaving()
    {
        HistoryTestSettings.Change(f.Server, s => s with { History = s.History with { AutosaveMinutes = 1 } });
        var autosave = new ServerAutosave(f.Server);
        f.Server.autosave = autosave;
        f.Server.EverySecond += autosave.OnSecond;
        f.Server.gameTimer += 10 * ServerAutosave.TicksPerMinute;

        f.Policy.BeginLeave(f.Ann);
        f.Pass(3);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);

        f.Pass(OfflinePolicy.LeaveGuardSeconds);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(f.Server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    // Review of part 3, finding 1: a player who reaches Playing during the wait must not be frozen by the quit's join
    // point. The quit is then not needed, as at the request.
    [Test]
    public void APlayerWhoPlaysDuringTheWait_GetsNoJoinPoint_AndTheQuitIsNotNeeded()
    {
        f.Request(f.Ann);
        AccountTestPlayers.AddPlaying(f.Server, "bob");
        f.Tick(); f.Tick(); f.Pass(1);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.NotNeeded }));
        Assert.That(f.Answers(f.Ann)[1].text, Is.EqualTo(JoinPointRequestLimiter.QuitOtherPlayers));
    }

    // Review of part 3, finding 2: a claimed map that is not live never gets its pause, so it must not hold the quit
    // for the whole cap.
    [Test]
    public void AClaimedMapThatIsNotLive_DoesNotHoldTheQuit()
    {
        f.Policy.Owners.Claim(8, 14, "ann", 0);
        f.Request(f.Ann);
        f.Tick(); f.Tick(); f.Pass(1);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(f.Info, Has.None.StartsWith("Quit save: the leave pauses"));
    }

    // Review of part 3, finding 10: the paths the happy tests leave out.
    [Test]
    public void TheDeferredJoinPointCannotStart_IsRefused()
    {
        f.Request(f.Ann);
        f.Server.worldData.lastJoinPointAtTick = f.Server.gameTimer + 2;
        f.Tick(); f.Tick(); f.Pass(1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Refused }));
        Assert.That(f.Answers(f.Ann)[1].text, Is.EqualTo(JoinPointRequestLimiter.QuitNoJoinPoint));
    }

    [Test]
    public void AFailedJoinPoint_OfAMarkedQuit_IsFailed_AndALaterWriteSendsNothing()
    {
        f.Request(f.Ann); f.Tick(); f.Tick(); f.Pass(1);
        f.Server.events.Raise("joinpoint.failed", "Join point at tick 5 could not be written.");
        f.Server.events.Raise("joinpoint.written", "Wrote the last join point to Saved/ again (retry).");
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds + 1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Failed }));
    }

    [Test]
    public void TheLeaverDisconnectsDuringTheStoreWait_NothingMoreIsSent()
    {
        Assert.That(f.Server.worldData.TryStartJoinPointCreation(true, sourcePlayer: f.Ann), Is.True);
        f.Request(f.Ann);
        f.CompleteJoinPoint(f.Ann);
        f.Server.playerManager.SetDisconnected(f.Ann.conn, MpDisconnectReason.ClientLeft);
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds + 1);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Joined }));
        Assert.That(f.Info, Has.None.StartsWith("Quit save: the leave pauses"));
    }

    // Review Focus 4.
    [Test]
    public void TheLeaverDisconnectsDuringTheWait_NothingStarts()
    {
        f.Request(f.Ann);
        f.Server.playerManager.SetDisconnected(f.Ann.conn, MpDisconnectReason.ClientLeft);
        f.Pass(JoinPointRequestLimiter.LeaveCapSeconds + 1);
        Assert.That(f.Server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(f.Kinds(f.Ann), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
    }
}
