using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

// A player's Client_Autosaving request on a standalone server: the server picks the issuer, never the requester,
// and the limiter decides which requests start a join point (Task 10).
[TestFixture]
public class JoinPointRequestLimitTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;
    private JoinPointRequestLimiter limiter = null!;

    private const string Refusal120At80 =
        "Save request ignored: the server makes at most one join point every 120 seconds on request. Wait 80 seconds.";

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

        limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        server.EverySecond += limiter.OnSecond;
        server.events.Raised += limiter.OnEvent;

        alice = AccountTestPlayers.AddPlaying(server, "alice"); // id 0
        bob = AccountTestPlayers.AddPlaying(server, "bob");     // id 1
        Send(alice, Opinion(30)); // alice is the reference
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
    private string Saved(string name) => Path.Combine(dir.Path, "Saved", name);
    // The chat a player received, without the server's broadcast that a join point starts.
    private static IReadOnlyList<string> Chat(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).ChatMessages.Where(m => m != "Creating a join point...").ToList();

    private static void Request(ServerPlayer p, JoinPointRequestReason reason = JoinPointRequestReason.Save) =>
        State(p).HandleAutosaving(new ClientAutosavingPacket(reason));

    private void Pass(int seconds)
    {
        for (var i = 0; i < seconds; i++) server.RaiseEverySecond();
    }

    // The issuer's upload ends the join point; the game timer then moves past the 30 tick cooldown.
    private void Finish()
    {
        TestServerHelpers.CompleteJoinPoint(server, alice);
        server.gameTimer += 1000;
    }

    private void SetWindows(int saveRequestMinSeconds, int travelSaveMinSeconds) =>
        server.standaloneSettings = new StandaloneSettings
        {
            History = new HistorySettings
            {
                History = new HistoryOptions
                {
                    SaveRequestMinSeconds = saveRequestMinSeconds,
                    TravelSaveMinSeconds = travelSaveMinSeconds
                }
            }
        };

    private static ByteReader ZeroMapUpload(byte[] world)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(0);
        writer.WritePrefixedBytes(world);
        writer.WritePrefixedBytes([]);
        return new ByteReader(writer.ToArray());
    }

    [Test]
    public void FirstSaveRequest_StartsAJoinPoint_IssuedToTheReference()
    {
        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
    }

    [Test]
    public void SecondRequestInsideTheWindow_IsDropped_WithOneReply()
    {
        Request(bob);
        Finish();
        Pass(40);

        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { Refusal120At80 }));

        Request(bob);
        Assert.That(Chat(bob), Has.Count.EqualTo(1));

        Request(alice);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(alice), Is.EqualTo(new[] { Refusal120At80 }));
    }

    [Test]
    public void DefaultWindow_Is120Seconds()
    {
        Request(bob);
        Finish();

        Pass(119);
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Pass(1);
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void SaveWithin30SecondsOfAWrite_IsDropped_WithOneReply()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish();

        Pass(10);
        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Has.Count.EqualTo(1));
        Assert.That(Chat(bob)[0], Does.EndWith("Wait 20 seconds."));

        Pass(1);
        Request(bob);
        Assert.That(Chat(bob), Has.Count.EqualTo(1));

        // No window was started, so a request after the 30 seconds works.
        Pass(30);
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void SaveRefusalReply_StartsWithQuitSaveFlowRefusalPrefix()
    {
        // The 30 second rule.
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish();
        Pass(5);
        Request(bob);
        Assert.That(Chat(bob), Has.Count.EqualTo(1));
        Assert.That(Chat(bob)[0], Does.StartWith(QuitSaveFlow.RefusalPrefix));

        // The window.
        Pass(30);
        Request(bob); // accepted
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Finish();
        Pass(40);
        Request(alice);
        Assert.That(Chat(alice), Has.Count.EqualTo(1));
        Assert.That(Chat(alice)[0], Does.StartWith(QuitSaveFlow.RefusalPrefix));
    }

    [Test]
    public void WorldTravelWithin30SecondsOfAWrite_IsDroppedSilently()
    {
        limiter.MapStreamingOn = _ => true;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish();
        Pass(10);

        Request(bob, JoinPointRequestReason.WorldTravel);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void WorldTravel_WithMapStreamingOff_IsDropped_WithNoReply_WhateverTheSettings()
    {
        Assert.That(server.CanUseStandaloneMapStreaming(0), Is.False);

        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        SetWindows(saveRequestMinSeconds: 0, travelSaveMinSeconds: 0);
        Pass(1000);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Request(alice, JoinPointRequestReason.WorldTravel);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.Empty);
        Assert.That(Chat(alice), Is.Empty);
    }

    [Test]
    public void WorldTravel_WithMapStreamingOff_LogsAtMostOnceAMinute()
    {
        for (var i = 0; i < 5; i++) Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(logs.Count(l => l.Contains("map streaming is off")), Is.EqualTo(1));

        Pass(59);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(logs.Count(l => l.Contains("map streaming is off")), Is.EqualTo(1));

        Pass(1);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Request(alice, JoinPointRequestReason.WorldTravel);
        Assert.That(logs.Count(l => l.Contains("map streaming is off")), Is.EqualTo(2));
    }

    [Test]
    public void WorldTravel_WithMapStreamingOn_StartsAJoinPoint_ThenKeepsTheTravelWindow()
    {
        limiter.MapStreamingOn = _ => true;

        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(logs.Any(l => l.Contains("map streaming is off")), Is.False);
        Finish();

        Pass(299);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(logs.Any(l => l.Contains("map streaming is off")), Is.False);
    }

    [Test]
    public void SaveRequests_WithMapStreamingOff_AreUntouched()
    {
        Request(bob, JoinPointRequestReason.WorldTravel); // dropped, and it must not start a window
        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Finish();

        Pass(40);
        Request(bob);
        Assert.That(Chat(bob), Is.EqualTo(new[] { Refusal120At80 }));
    }

    [Test]
    public void RequestsThatStartNothing_DoNotStartTheWindow()
    {
        // A join point is running.
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Request(bob);
        server.worldData.AbortJoinPointCreation();

        // The 30 tick cooldown.
        server.worldData.lastJoinPointAtTick = server.gameTimer;
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        server.worldData.lastJoinPointAtTick = -1;

        // No player can issue.
        alice.simulating = true;
        bob.simulating = true;
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        alice.simulating = false;
        bob.simulating = false;

        // None of them started the window: a request a few seconds later is accepted.
        Pass(5);
        Request(bob);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void WorldTravel_InsideAndOutsideItsWindow()
    {
        limiter.MapStreamingOn = _ => true;
        SetWindows(saveRequestMinSeconds: 0, travelSaveMinSeconds: 300);
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish();

        Pass(299);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Pass(1);
        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void DesyncedPlayer_IsDroppedAsBefore()
    {
        bob.status = PlayerStatus.Desynced;

        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void SettingsOfZero_TurnTheRulesOff()
    {
        limiter.MapStreamingOn = _ => true;
        SetWindows(saveRequestMinSeconds: 0, travelSaveMinSeconds: 0);

        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Finish();

        Request(bob, JoinPointRequestReason.WorldTravel);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void JoinPointCommand_IsNotLimited()
    {
        Request(bob);
        Finish();
        Pass(10);

        server.chatCmdManager.Handle(new RecordingChatSource(), "joinpoint");

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void SaveRequestFromANonReference_IsIssuedToTheReference_AndItsUploadIsIgnored()
    {
        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));

        State(bob).HandleWorldDataUpload(ZeroMapUpload([66]));

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData.Keys, Is.EquivalentTo(new[] { 3 }));
        Assert.That(File.ReadAllBytes(Saved("world.dat")), Is.EqualTo(new byte[] { 1 }));
        Assert.That(File.Exists(Saved("maps/3.dat")), Is.True);

        // The positive half: the reference's upload still completes the autosave join point.
        var writer = new ByteWriter();
        writer.WriteInt32(1);
        writer.WriteInt32(3);
        writer.WritePrefixedBytes([33]);
        writer.WritePrefixedBytes([11]);
        writer.WritePrefixedBytes([22]);
        State(alice).HandleWorldDataUpload(new ByteReader(writer.ToArray()));

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(File.ReadAllBytes(Saved("world.dat")), Is.EqualTo(new byte[] { 11 }));
        Assert.That(File.ReadAllBytes(Saved("maps/3.dat")), Is.EqualTo(new byte[] { 33 }));
    }

    [Test]
    public void DesyncedPlayer_SendingWorldReadyThenASaveRequest_DoesNotIssueAndStaysDesynced()
    {
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        server.worldData.AbortJoinPointCreation(); // the desync join point issued to alice

        State(bob).HandleWorldReady(new ByteReader([]));
        Request(bob);

        Assert.That(bob.status, Is.EqualTo(PlayerStatus.Desynced));
        Assert.That(server.worldData.JoinPointIssuerId, Is.Not.EqualTo(bob.id));
    }

    [Test]
    public void HostedServer_HostSaveRequestWithTheAutosaveFlag_StillStartsAForcedJoinPoint()
    {
        var hosted = TestServers.Hosted("host");
        hosted.settings.autoJoinPoint |= AutoJoinPointFlags.Autosave;
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.lastJoinPointAtTick = 0;
        hosted.workTicks = 5; // inside the 30 tick cooldown, which only a forced join point skips

        Request(host);
        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);

        hosted.worldData.AbortJoinPointCreation();
        Request(host); // no interval on a hosted server
        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);
    }

    // ---- Created (A234, OD2-SAVE-1): a new colony asks for its own join point ----

    // The faction id a new colony gets in these tests; no player starts in it.
    private const int NewColony = 77;

    private static void SetFaction(ServerPlayer p, int f) =>
        State(p).HandleSetFaction(new ClientSetFactionPacket(p.id, f));

    [Test]
    public void Created_AfterASetFaction_StartsAJoinPointWithItsCause()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Created));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void Created_RightAfterAWrite_StartsAForcedJoinPoint()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Finish();
        Pass(5);
        server.worldData.lastJoinPointAtTick = server.gameTimer; // inside the 30 tick cooldown

        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Created));
    }

    [Test]
    public void Created_InsideTheSaveWindow_IsAccepted()
    {
        Request(alice);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Finish();
        Pass(40);

        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void Created_IsAcceptedOncePerPlayerAndFaction()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Finish();
        Pass(40);

        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.Empty);
        Assert.That(logs.Any(l => l.Contains("already asked")), Is.True);
    }

    [Test]
    public void Created_WithoutARecentSetFaction_IsRefusedWithTheText()
    {
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));
    }

    [Test]
    public void Created_AfterTheWindow_IsRefusedWithTheText()
    {
        SetFaction(bob, NewColony);
        Pass(121);

        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));
    }

    [Test]
    public void Created_WhileAJoinPointRuns_StartsOnTheNextSecondAfterIt()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.JoinPointCause, Is.Not.EqualTo(JoinPointCauses.Created));

        // The written event of the running join point starts nothing.
        Finish();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Pass(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Created));
        Assert.That(Chat(bob), Is.Empty);
    }

    [Test]
    public void Created_ThatNeverStarts_TellsThePlayerAtTheWindowEnd()
    {
        alice.simulating = true;
        bob.simulating = true;
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Pass(119);
        Assert.That(Chat(bob), Is.Empty);

        Pass(2);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));

        // Used up: it never starts later.
        alice.simulating = false;
        bob.simulating = false;
        Pass(5);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Has.Count.EqualTo(1));
    }

    [Test]
    public void ASaveAfterACreated_IsStillInTheWindow()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Finish();
        Pass(40);

        Request(bob);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { Refusal120At80 }));
    }

    [Test]
    public void AnotherPlayersSetFaction_OpensNoWindowForThisOne()
    {
        SetFaction(alice, NewColony);

        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));
    }

    [Test]
    public void APendingCreated_IsForgottenWithItsPlayer()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);

        limiter.Forget(bob);
        Finish();
        Pass(1);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    // Security review of f8fd9b29: a client that sends a set-faction with a fresh faction id before each Created
    // must not get a forced join point each time, and the limiter's Created state must stay bounded.

    [Test]
    public void Created_ForAFactionAnotherPlayerIsIn_IsRefusedWithTheText()
    {
        SetFaction(alice, NewColony);
        SetFaction(bob, NewColony); // joins alice's colony: no new colony

        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));
    }

    [Test]
    public void Created_ForANegativeFactionId_IsRefusedWithTheText()
    {
        SetFaction(bob, -5);

        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob), Is.EqualTo(new[] { JoinPointRequestLimiter.CreatedNotStored }));
    }

    [Test]
    public void Created_WithFreshFactionIds_StartsAtMostOneJoinPointPerAccountAndCooldown()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Finish();

        for (var i = 1; i <= 10; i++)
        {
            Pass(5);
            SetFaction(bob, NewColony + i);
            Request(bob, JoinPointRequestReason.Created);
            Assert.That(server.worldData.CreatingJoinPoint, Is.False, $"fresh faction {NewColony + i}");
        }

        // Each refused new colony is told to save by hand.
        Assert.That(Chat(bob), Has.Count.EqualTo(10).And.All.EqualTo(JoinPointRequestLimiter.CreatedNotStored));
        Assert.That(logs.Any(l => l.Contains("already asked")), Is.True);

        // The window of 120 seconds has passed, the cooldown has not.
        Pass(71); // 121 seconds after the accepted Created
        SetFaction(bob, NewColony + 20);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        // After the cooldown the account may store its next new colony.
        Pass(JoinPointRequestLimiter.CreatedCooldownSeconds - 121 + 1);
        SetFaction(bob, NewColony + 21);
        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void Created_RefusedInsideTheCooldown_LogsTheCooldownText()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Finish();
        Pass(40);
        SetFaction(bob, NewColony + 1);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(logs.Any(l => l.Contains("at most one colony join point every 300 seconds")), Is.True);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void TheCooldown_SurvivesTheWindow_AndALeavingPlayer()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Finish();

        Pass(200);
        Assert.That(limiter.CreatedStateCount, Is.Not.Zero);

        Pass(JoinPointRequestLimiter.CreatedCooldownSeconds - 200 + 1);
        Assert.That(limiter.CreatedStateCount, Is.Zero);
    }

    // The 30 second spacing lets at most ten accounts in 300 seconds, so the table cannot reach its cap by honest
    // timing. The test fills it through the field, as a bound on the state and not a rate.
    [Test]
    public void TheCooldownTable_IsBounded()
    {
        var table = (Dictionary<string, long>)typeof(JoinPointRequestLimiter)
            .GetField("createdAcceptedAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(limiter)!;
        for (var i = 0; i < 512; i++)
            table["k" + i] = 100_000 + i;
        Assert.That(limiter.CreatedStateCount, Is.EqualTo(512));

        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(table, Has.Count.EqualTo(512));
        Assert.That(table.ContainsKey("k0"), Is.False, "the oldest entry goes");
        Assert.That(table.ContainsKey("k1"), Is.True);
        Assert.That(limiter.CreatedStateCount, Is.LessThanOrEqualTo(512 + 1 + 1));
    }

    // Review I-1: the server cannot tell a forged set-faction from a real creation, so Created join points from all
    // accounts together come at most once every CreatedSpacingSeconds. A later one waits inside its own window.
    [Test]
    public void CreatedJoinPoints_OfSeveralAccounts_AreSpacedServerWide()
    {
        var carol = AccountTestPlayers.AddPlaying(server, "carol");
        SetFaction(bob, NewColony);
        SetFaction(carol, NewColony + 1);

        Request(bob, JoinPointRequestReason.Created);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Created));
        Finish();

        Request(carol, JoinPointRequestReason.Created);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False, "carol's waits for the spacing");

        Pass(JoinPointRequestLimiter.CreatedSpacingSeconds - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Pass(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Created));
        Assert.That(Chat(carol), Is.Empty);
    }

    [Test]
    public void CreatedState_KeepsOneSetFactionPerAccount()
    {
        for (var i = 0; i < 500; i++)
            SetFaction(bob, 100 + i);

        Assert.That(limiter.CreatedStateCount, Is.EqualTo(1));
    }

    [Test]
    public void CreatedState_IsPrunedAfterTheCooldown()
    {
        SetFaction(bob, NewColony);
        Request(bob, JoinPointRequestReason.Created);
        Finish();
        SetFaction(alice, NewColony + 1);
        Assert.That(limiter.CreatedStateCount, Is.GreaterThan(0));

        Pass(JoinPointRequestLimiter.CreatedCooldownSeconds + 1);

        Assert.That(limiter.CreatedStateCount, Is.Zero);
    }

    // B2: the creation flow end to end. The next faction id of the world's counter is a few above the ones the server
    // knows, so the move is accepted as a new colony and the Created request that follows starts its join point.
    [Test]
    public void Created_AfterAMoveToTheNextFactionId_StillStartsAJoinPoint()
    {
        SetFaction(bob, 1);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(bob.FactionId, Is.EqualTo(1));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void Created_AfterARefusedMove_IsRefusedWithTheText()
    {
        SetFaction(bob, FactionIdRules.MaxNewIdGap + 1);
        Request(bob, JoinPointRequestReason.Created);

        Assert.That(bob.FactionId, Is.Zero);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(Chat(bob).Last(), Is.EqualTo(JoinPointRequestLimiter.CreatedNotStored));
    }

    [Test]
    public void HostedServer_HostCreatedWithTheAutosaveFlag_StartsAForcedJoinPoint()
    {
        var hosted = TestServers.Hosted("host");
        hosted.settings.autoJoinPoint |= AutoJoinPointFlags.Autosave;
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.lastJoinPointAtTick = 0;
        hosted.workTicks = 5; // inside the 30 tick cooldown, which only a forced join point skips

        Request(host, JoinPointRequestReason.Created);

        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);
    }

}
