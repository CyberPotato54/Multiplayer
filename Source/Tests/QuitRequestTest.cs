using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

// Item 4 part 1: a Client_Autosaving request with the Quit reason on a standalone server. The server answers it with
// exactly one packet at once, never because of the save window, and later says Stored or Failed.
[TestFixture]
public class QuitRequestTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!;
    private JoinPointRequestLimiter limiter = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };

        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);

        limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        server.EverySecond += limiter.OnSecond;
        server.events.Raised += limiter.OnEvent;

        alice = AccountTestPlayers.AddPlaying(server, "alice"); // id 0
        Send(alice, Opinion(30));
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;

    private static void Request(ServerPlayer p, JoinPointRequestReason reason = JoinPointRequestReason.Quit) =>
        State(p).HandleAutosaving(new ClientAutosavingPacket(reason));

    private static IReadOnlyList<ServerQuitSavePacket> Answers(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).QuitSavePackets;

    private static QuitSaveAnswer[] Kinds(ServerPlayer p) => Answers(p).Select(a => a.answer).ToArray();

    private void Pass(int seconds)
    {
        for (var i = 0; i < seconds; i++) server.RaiseEverySecond();
    }

    // The issuer's upload ends the join point; the game timer then moves past the 30 tick cooldown.
    private void Finish(ServerPlayer issuer)
    {
        TestServerHelpers.CompleteJoinPoint(server, issuer);
        server.gameTimer += 1000;
    }

    [Test]
    public void OnlyPlayer_NothingRunning_IsStarted_AndTheServerStartsAJoinPointForIt()
    {
        Request(alice);

        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.QuitSave));
    }

    [Test]
    public void Started_ThenTheWrite_SendsStoredWithItsTick_Once()
    {
        Request(alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Stored }));
        Assert.That(answers[1].tick, Is.EqualTo(server.worldData.lastJoinPointAtTick));

        // A later write (a retry, the next join point) is not this player's wait.
        server.events.Raise("joinpoint.written", "Join point written at tick 99.");
        Assert.That(Answers(alice), Has.Count.EqualTo(2));
    }

    [Test]
    public void Started_ThenAFailedWrite_SendsFailed_AndALaterRetryNothingMore()
    {
        Request(alice);
        server.events.Raise("joinpoint.failed", "Join point at tick 5 could not be written.");
        server.events.Raise("joinpoint.written", "Wrote the last join point to Saved/ again (retry).");

        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Failed }));
        Assert.That(Answers(alice)[1].text, Is.Not.Empty);
    }

    [Test]
    public void Started_ThenTheJoinPointAborts_SendsFailed()
    {
        Request(alice);
        server.worldData.AbortJoinPointCreation();
        server.events.Raise("joinpoint.aborted", "Join point aborted: the issuer alice did not upload the world.");

        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Failed }));
    }

    [Test]
    public void AJoinPointBeingMade_IsJoined_ThenStored()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);

        Request(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Joined }));
        Assert.That(server.worldData.JoinPointCause, Is.Not.EqualTo(JoinPointCauses.QuitSave));

        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Joined, QuitSaveAnswer.Stored }));
    }

    [Test]
    public void AJoinPointWrittenInTheLast30Seconds_IsNotNeeded_WithTheSeconds_AndStartsNothing()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish(alice);
        Pass(10);

        Request(alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded }));
        Assert.That(answers[0].text, Does.Contain("10 seconds"));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        // Nothing waits for a Stored: the next write sends nothing.
        server.events.Raise("joinpoint.written", "Join point written at tick 99.");
        Assert.That(Answers(alice), Has.Count.EqualTo(1));
    }

    [Test]
    public void At30SecondsAfterAWrite_TheQuitStartsAJoinPoint()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish(alice);
        Pass(29);
        Request(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded }));

        Pass(1);
        Request(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded, QuitSaveAnswer.Started }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void AnotherPlayingPlayer_MakesItNotNeeded_AndStartsNothing()
    {
        var bob = AccountTestPlayers.AddPlaying(server, "bob");

        Request(alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.NotNeeded }));
        Assert.That(answers[0].text, Is.EqualTo("The server keeps every order."));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Answers(bob), Is.Empty);
    }

    [Test]
    public void AnArbiterAndADesyncedOrJoiningPlayer_AreNotOtherPlayers()
    {
        var arbiter = AccountTestPlayers.AddPlaying(server, "arbiter");
        arbiter.type = PlayerType.Arbiter;
        var desynced = AccountTestPlayers.AddPlaying(server, "carol");
        desynced.status = PlayerStatus.Desynced;
        AccountTestPlayers.AddJoining(server, "dave");

        Request(alice);

        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
    }

    [Test]
    public void ADesyncedPlayer_IsRefused_WithAReason_AndStartsNothing()
    {
        alice.status = PlayerStatus.Desynced;

        Request(alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Refused }));
        Assert.That(answers[0].text, Is.Not.Empty);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void ASecondQuitWhileOneWaits_IsRefusedAsAlreadySaving_AndStartsNothingMore()
    {
        Request(alice);
        var issuer = server.worldData.JoinPointIssuerId;

        Request(alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started, QuitSaveAnswer.Refused }));
        Assert.That(answers[1].text, Is.EqualTo("already saving"));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(issuer));
    }

    [Test]
    public void TheSaveWindow_DoesNotApplyToAQuit_OfTheOnlyPlayer()
    {
        Request(alice, JoinPointRequestReason.Save);
        Finish(alice);
        Pass(40); // inside the 120 second window, past the 30 second rule

        Request(alice);

        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void AnAcceptedQuit_CountsAsAnAcceptedRequest_ForALaterSave()
    {
        Request(alice);
        Finish(alice);
        Pass(40);

        Request(alice, JoinPointRequestReason.Save);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(AccountTestPlayers.Conn(alice).ChatMessages.Last(), Does.StartWith("Save request ignored:"));
    }

    [Test]
    public void AQuit_NeverGetsAChatRefusal_OnlyOneAnswerPacket()
    {
        Request(alice, JoinPointRequestReason.Save);
        Finish(alice);
        Pass(5);

        Request(alice);

        Assert.That(Answers(alice), Has.Count.EqualTo(1));
        Assert.That(AccountTestPlayers.Conn(alice).ChatMessages.Where(m => m.StartsWith("Save request ignored:")), Is.Empty);
    }

    [Test]
    public void TheCooldownOfTheGameClock_IsARefusal_WithAReason()
    {
        server.worldData.lastJoinPointAtTick = server.gameTimer;

        Request(alice);

        var answers = Answers(alice);
        Assert.That(Kinds(alice), Is.EqualTo(new[] { QuitSaveAnswer.Refused }));
        Assert.That(answers[0].text, Is.Not.Empty);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void AWaitingQuit_IsForgotten_WhenThePlayerLeaves_AndANewConnectionMayQuitAgain()
    {
        Request(alice);
        server.playerManager.SetDisconnected(alice.conn, MpDisconnectReason.ClientLeft);
        server.worldData.AbortJoinPointCreation();
        server.events.Raise("joinpoint.written", "Join point written at tick 99.");
        Assert.That(Answers(alice), Has.Count.EqualTo(1));

        Pass(31); // the event above counts as a write
        var again = AccountTestPlayers.AddPlaying(server, "alice");
        Request(again);
        Assert.That(Kinds(again), Is.EqualTo(new[] { QuitSaveAnswer.Started }));
    }

    [Test]
    public void ASaveRequest_StillGetsNoAnswerPacket()
    {
        Request(alice, JoinPointRequestReason.Save);
        Finish(alice);

        Assert.That(Answers(alice), Is.Empty);
    }
}
