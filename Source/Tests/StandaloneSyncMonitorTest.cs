using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class StandaloneSyncMonitorTest
{
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        alice = TestServers.AddPlayingPlayer(server, "alice"); // id 0
        bob = TestServers.AddPlayingPlayer(server, "bob");     // id 1
        carol = TestServers.AddPlayingPlayer(server, "carol"); // id 2
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private List<string> Differs => logs.Where(l => l.Contains(" differs from reference ")).ToList();

    [Test]
    public void FirstSender_BecomesReference()
    {
        Send(bob, Opinion(30));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(logs, Does.Contain("Standalone desync check: reference is now bob."));
    }

    [Test]
    public void Reference_StaysWhileEligible()
    {
        Send(bob, Opinion(30));
        Send(alice, Opinion(30));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
    }

    [Test]
    public void PlayerThatNeverSends_IsNeverReference()
    {
        Send(carol, Opinion(30));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
    }

    [Test]
    public void SimulatingOrDesyncedPlayer_IsNotChosen()
    {
        alice.simulating = true;
        bob.status = PlayerStatus.Desynced;

        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(carol, Opinion(30));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
    }

    [Test]
    public void MatchingOpinions_LogFirstMatchOnly()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60));

        var bytes = Raw(Opinion(30)).Length;
        Assert.That(logs.Where(l => l.Contains(" matches reference ")), Is.EqualTo(new[]
            { $"Standalone desync check: bob matches reference alice at tick 30 ({bytes} bytes)." }));
        Assert.That(Differs, Is.Empty);
    }

    [Test]
    public void MismatchingOpinions_AreLoggedOncePerPlayer()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60, world: 2));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 30: Wrong random state for the world." }));
    }

    [Test]
    public void OpinionAheadOfReference_IsComparedWhenReferenceArrives()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(60, world: 2));
        Assert.That(Differs, Is.Empty);

        Send(alice, Opinion(60));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 60: Wrong random state for the world." }));
    }

    [Test]
    public void ReferenceLeavingMidCheck_ChoosesNewReferenceWithoutMismatch()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(60, world: 2));

        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Send(bob, Opinion(90));
        Send(carol, Opinion(90));

        Assert.That(logs, Does.Contain("Standalone desync check: reference is now none."));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(Differs, Is.Empty);
        Assert.That(server.worldData.syncInfos, Is.Empty);
    }

    [Test]
    public void ForgettingTheReference_EmptiesTheStoresAtOnce()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(60, world: 2));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(1));
        Assert.That(server.syncMonitor.ReferenceStoreCount, Is.EqualTo(1));

        server.syncMonitor.Forget(alice);

        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(server.syncMonitor.ReferenceStoreCount, Is.EqualTo(0));
    }

    [Test]
    public void NewReference_PrefersAPlayerThatHasNotDiverged()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30));
        Assert.That(Differs, Has.Count.EqualTo(1));

        ((ServerPlayingState)alice.conn.StateObj!).HandleRejoin(new ByteReader([]));
        Send(bob, Opinion(60, world: 2));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
        Assert.That(logs, Does.Not.Contain("Standalone desync check: reference is now bob."));
    }

    [Test]
    public void NewReference_WhenTheReferenceCatchesUp_PrefersAPlayerThatHasNotDiverged()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30));
        alice.simulating = true;

        Send(bob, Opinion(60, world: 2));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
    }

    [Test]
    public void NewReference_WhenEveryEligiblePlayerDiverged_IsTheLowest()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        alice.simulating = true;

        Send(carol, Opinion(60));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
    }

    [Test]
    public void ReferenceSendingUnreadableOpinions_IsReplaced()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));

        ((ServerPlayingState)alice.conn.StateObj!).HandleDesyncCheck(new ClientSyncInfoPacket { rawSyncOpinion = [1, 2] });

        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
        Assert.That(logs, Does.Contain("Standalone desync check: reference is now none."));

        Send(bob, Opinion(60));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Send(alice, Opinion(60)); // still compared, never the reference again until it rejoins
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(Matches.Count(l => l.StartsWith("Standalone desync check: alice matches reference bob")), Is.EqualTo(1));
    }

    [Test]
    public void AReferenceDroppedForAnUnreadableOpinion_CannotMakeTheReferenceFlap()
    {
        var state = (ServerPlayingState)alice.conn.StateObj!;
        Send(alice, Opinion(30));

        for (var i = 0; i < 20; i++)
        {
            state.HandleDesyncCheck(new ClientSyncInfoPacket { rawSyncOpinion = [1, 2] });
            Send(alice, Opinion(60 + i * 30));
        }

        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
        Assert.That(logs.Count(l => l.StartsWith("Standalone desync check: reference is now")), Is.EqualTo(2));

        server.syncMonitor.Forget(alice); // a rejoin starts it over
        Send(alice, Opinion(700));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(alice.id));
    }

    private List<string> Summaries => logs.Where(l => l.Contains(" windows ")).ToList();

    [Test]
    public void APlayerThatLagsBehindEveryReferenceWindow_IsCountedAsNeverCompared()
    {
        for (var tick = 30; tick <= 330; tick += 30)
            Send(alice, Opinion(tick));
        Send(bob, Opinion(30));
        Send(bob, Opinion(60));

        server.syncMonitor.Forget(bob);

        Assert.That(Summaries, Is.EqualTo(new[]
            { "Standalone desync check: bob, windows compared with the reference: 1, never compared: 1." }));
    }

    [Test]
    public void AReferenceChange_LogsTheWindowCountsOfEveryPlayer()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(carol, Opinion(60)); // still waiting for the reference's window when the reference changes
        alice.simulating = true;

        Send(bob, Opinion(90));

        Assert.That(Summaries, Is.EqualTo(new[]
        {
            "Standalone desync check: windows against reference alice (compared/never compared): bob 1/0, carol 0/1."
        }));
    }

    [Test]
    public void TheStop_LogsTheWindowCounts()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));

        server.TryStop();

        Assert.That(Summaries, Is.EqualTo(new[]
            { "Standalone desync check: windows against reference alice (compared/never compared): bob 1/0." }));
    }

    [Test]
    public void RejoiningReference_IsForgotten()
    {
        Send(bob, Opinion(30));

        ((ServerPlayingState)bob.conn.StateObj!).HandleRejoin(new ByteReader([]));

        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
    }

    [Test]
    public void LogMode_DoesNotRelay()
    {
        Send(alice, Opinion(30));

        Assert.That(((RecordingConnection)bob.conn).SentPackets, Does.Not.Contain(Packets.Server_SyncInfo));
        Assert.That(server.worldData.syncInfos, Is.Empty);
    }

    [Test]
    public void OffMode_IgnoresOpinions()
    {
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Off;

        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));

        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
        Assert.That(logs.Any(l => l.StartsWith("Standalone desync check")), Is.False);
    }

    [Test]
    public void MalformedOpinion_IsLoggedAndDoesNotMakeASender()
    {
        ((ServerPlayingState)alice.conn.StateObj!).HandleDesyncCheck(new ClientSyncInfoPacket { rawSyncOpinion = [1, 2] });

        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
        Assert.That(logs.Any(l => l.StartsWith("Standalone desync check: could not read an opinion from alice")), Is.True);
    }

    [Test]
    public void HostedServer_StillRelaysOnlyHostOpinions()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        Send(guest, Opinion(30));
        Assert.That(hosted.worldData.syncInfos, Is.Empty);

        Send(host, Opinion(30));
        Assert.That(((RecordingConnection)guest.conn).SentPackets, Does.Contain(Packets.Server_SyncInfo));
        Assert.That(hosted.worldData.syncInfos, Has.Count.EqualTo(1));
    }

    private List<string> Matches => logs.Where(l => l.Contains(" matches reference ")).ToList();

    [Test]
    public void NewReference_StartsMarksOver_SoOthersAreComparedAgain()
    {
        Send(alice, Opinion(30));
        Send(carol, Opinion(60, world: 2));
        Send(alice, Opinion(60));
        Assert.That(Differs, Has.Count.EqualTo(1));

        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Send(bob, Opinion(90));
        Send(carol, Opinion(90));

        Assert.That(Matches, Is.EqualTo(new[]
            { $"Standalone desync check: carol matches reference bob at tick 90 ({Raw(Opinion(90)).Length} bytes)." }));
        Assert.That(Differs, Has.Count.EqualTo(1));
    }

    [Test]
    public void StalePendingOpinion_IsNotComparedWithTheNewReference()
    {
        Send(alice, Opinion(30));
        Send(carol, Opinion(60, world: 2));

        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Send(bob, Opinion(60));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(Differs, Is.Empty);
    }

    [Test]
    public void ForgettingADivergedPlayer_ComparesItAgainAfterRejoin()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Assert.That(Differs, Has.Count.EqualTo(1));

        server.syncMonitor.Forget(bob);
        Send(alice, Opinion(60));
        Send(bob, Opinion(60, world: 2));

        Assert.That(Differs, Has.Count.EqualTo(2));
    }

    [Test]
    public void UnreadableOpinions_AreLoggedOncePerPlayer()
    {
        var bad = new ClientSyncInfoPacket { rawSyncOpinion = [1, 2] };
        for (var i = 0; i < 50; i++)
            ((ServerPlayingState)alice.conn.StateObj!).HandleDesyncCheck(bad);

        Assert.That(logs.Count(l => l.Contains("could not read an opinion from alice")), Is.EqualTo(1));

        ((ServerPlayingState)bob.conn.StateObj!).HandleDesyncCheck(bad);

        Assert.That(logs.Count(l => l.Contains("could not read an opinion from bob")), Is.EqualTo(1));
        Assert.That(logs.Count(l => l.Contains("could not read an opinion")), Is.EqualTo(2));
    }

    [Test]
    public void OpinionOlderThanEveryStoredReferenceWindow_IsDropped()
    {
        for (var tick = 30; tick <= 330; tick += 30) // 11 windows, the oldest (30) is evicted
            Send(alice, Opinion(tick));

        Send(bob, Opinion(30, world: 2));

        Assert.That(Differs, Is.Empty);
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));

        Send(bob, Opinion(60)); // still stored
        Assert.That(Matches, Has.Count.EqualTo(1));
    }

    [Test]
    public void ReferenceThatStartsSimulating_IsReplaced()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        alice.simulating = true;

        Send(bob, Opinion(60));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(logs, Does.Contain("Standalone desync check: reference is now bob."));
    }

    [Test]
    public void ReferenceSimulating_WithEveryoneElseDiverged_StillReElectsAndClearsMarks()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Assert.That(Differs, Has.Count.EqualTo(1));
        alice.simulating = true;

        Send(bob, Opinion(60));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
        Assert.That(logs, Does.Contain("Standalone desync check: reference is now bob."));

        Send(carol, Opinion(60));

        Assert.That(Matches, Is.EqualTo(new[]
            { $"Standalone desync check: carol matches reference bob at tick 60 ({Raw(Opinion(60)).Length} bytes)." }));
    }

    [Test]
    public void PendingOpinions_AreCappedPerPlayer()
    {
        Send(alice, Opinion(30)); // reference
        for (var i = 1; i <= StandaloneSyncMonitor.MaxPendingPerPlayer + 5; i++)
            Send(bob, Opinion(30 + i * 30)); // all ahead of the reference

        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(StandaloneSyncMonitor.MaxPendingPerPlayer));
    }

    [Test]
    public void OpinionDeclaringMillionsOfTraceHashesWithoutData_IsRefusedWithoutAllocating()
    {
        // startTick, three empty lists, then a trace hash count of 1 << 21 and nothing after it: 20 bytes.
        var raw = new[] { 30, 0, 0, 0, 1 << 21 }.SelectMany(BitConverter.GetBytes).ToArray();
        server.syncMonitor.HandleOpinion(carol, raw); // warm up the path

        var before = GC.GetAllocatedBytesForCurrentThread();
        server.syncMonitor.HandleOpinion(alice, raw);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(64 * 1024));
        Assert.That(server.syncMonitor.ReferenceId, Is.Null);
        Assert.That(logs.Count(l => l.StartsWith("Standalone desync check: could not read an opinion from alice")),
            Is.EqualTo(1));
    }

    [Test]
    public void Forget_ClearsTheUnreadableFlag()
    {
        var bad = new ClientSyncInfoPacket { rawSyncOpinion = [1, 2] };
        var state = (ServerPlayingState)alice.conn.StateObj!;
        state.HandleDesyncCheck(bad);

        server.syncMonitor.Forget(alice);
        state.HandleDesyncCheck(bad);

        Assert.That(logs.Count(l => l.Contains("could not read an opinion from alice")), Is.EqualTo(2));
    }

    [Test]
    public void StandingOf_ReferenceMatchedDivergedAndUnchecked()
    {
        Assert.That(server.syncMonitor.StandingOf(null), Is.EqualTo("unchecked"));
        Assert.That(server.syncMonitor.StandingOf(alice.id), Is.EqualTo("unchecked"));

        Send(bob, Opinion(30));
        Send(alice, Opinion(30));
        Send(carol, Opinion(30, world: 2));

        Assert.That(server.syncMonitor.StandingOf(bob.id), Is.EqualTo("ok"));       // the reference
        Assert.That(server.syncMonitor.StandingOf(alice.id), Is.EqualTo("ok"));     // matched
        Assert.That(server.syncMonitor.StandingOf(carol.id), Is.EqualTo("diverged"));
        Assert.That(server.syncMonitor.StandingOf(carol.id + 10), Is.EqualTo("unchecked"));

        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Off;
        Assert.That(server.syncMonitor.StandingOf(bob.id), Is.EqualTo("unchecked"));
    }

    // A join point on a multiple of 60 makes every client send two windows that both start at the join point's tick:
    // a short one (the after-load tick and the ticks of that timer) and a long one (the visit link census entry and the
    // next 30 timers). They are consecutive slices of one random stream, so their contents differ (A197).
    private static SyncOpinion ShortWindow(int tick, uint map = 0x66109) => new()
    {
        startTick = tick,
        commandRandomStates = [],
        worldRandomStates = [0x100, 0x101, 0x102, 0x103],
        mapRandomStates = [new MapRandomState { mapId = 0, randomStates = [map, map + 13, map + 29, map + 50] }],
        traceHashes = [21, 22],
        roundMode = RoundModeEnum.ToNearest
    };

    private static SyncOpinion LongWindow(int tick, uint map = 0x66146) => new()
    {
        startTick = tick,
        commandRandomStates = [0x51818374],
        worldRandomStates = Enumerable.Range(0x200, 90).Select(i => (uint)i).ToList(),
        mapRandomStates =
            [new MapRandomState { mapId = 0, randomStates = Enumerable.Range(0, 90).Select(i => map + (uint)(i * 13)).ToList() }],
        traceHashes = Enumerable.Range(100, 209).ToList(),
        roundMode = RoundModeEnum.ToNearest
    };

    // Every arrival order of the reference's two windows (R) and the player's two (P), each sender in its own order,
    // once with the server's join point at 4920 (the rig's case) and once without one (a command in a paused game).
    private static readonly string[] SameTickOrders = ["RRPP", "RPRP", "RPPR", "PRRP", "PRPR", "PPRR"];

    private static IEnumerable<TestCaseData> SameTickCases() =>
        SameTickOrders.SelectMany(order => new[] { new TestCaseData(order, true), new TestCaseData(order, false) });

    private void StartJoinPointAt(int tick)
    {
        server.gameTimer = tick;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
    }

    // alice and bob agree on 4860, so alice is the reference. Then the windows of 4920 arrive in the given order, the
    // characters taking alice's and bob's windows in turn, and both send 4950.
    private void SendSameTickWindows(string order, bool joinPoint, SyncOpinion[] aliceSends, SyncOpinion[] bobSends)
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        if (joinPoint) StartJoinPointAt(4920);

        var aliceWindows = new Queue<SyncOpinion>(aliceSends);
        var bobWindows = new Queue<SyncOpinion>(bobSends);
        foreach (var c in order)
            if (c == 'R') Send(alice, aliceWindows.Dequeue());
            else Send(bob, bobWindows.Dequeue());

        Send(alice, Opinion(4950));
        Send(bob, Opinion(4950));
    }

    private void SendSameTickWindows(string order, bool joinPoint, SyncOpinion bobShort, SyncOpinion bobLong) =>
        SendSameTickWindows(order, joinPoint, [ShortWindow(4920), LongWindow(4920)], [bobShort, bobLong]);

    [TestCaseSource(nameof(SameTickCases))]
    public void TwoWindowsWithTheSameStartTick_ArePairedInTheirOrder(string order, bool joinPoint)
    {
        SendSameTickWindows(order, joinPoint, ShortWindow(4920), LongWindow(4920));

        Assert.That(Differs, Is.Empty);
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(alice.id));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Expected, b.Compared, b.Dropped, b.Diverged), Is.EqualTo((3, 4, 0, false)));
        Assert.That(server.syncMonitor.StandingOf(bob.id), Is.EqualTo("ok"));
    }

    [TestCaseSource(nameof(SameTickCases))]
    public void ADivergenceInTheFirstOfTwoSameTickWindows_IsReported(string order, bool joinPoint)
    {
        SendSameTickWindows(order, joinPoint, ShortWindow(4920, map: 0x66110), LongWindow(4920));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 4920: Wrong random state on map 0." }));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Mismatch, b.DivergedTick), Is.EqualTo((2, "Wrong random state on map 0", 4920)));
    }

    [TestCaseSource(nameof(SameTickCases))]
    public void ADivergenceInTheSecondOfTwoSameTickWindows_IsReported(string order, bool joinPoint)
    {
        SendSameTickWindows(order, joinPoint, ShortWindow(4920), LongWindow(4920, map: 0x66147));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 4920: Wrong random state on map 0." }));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Diverged, b.DivergedTick), Is.EqualTo((3, true, 4920)));
    }

    // A client that is catching up does not send the windows it builds (SyncOpinionPolicy.ShouldSend). One that stops
    // catching up between the two windows of a join point's tick sends only the second, so its first window of that
    // tick is the reference's second. The windows of that tick are not compared; the next ones are.
    [TestCase("RPR")]
    [TestCase("PRR")]
    [TestCase("RRP")]
    public void APlayerThatSentOnlyTheSecondWindowOfAJoinPointTick_IsNotComparedWithTheFirst(string order)
    {
        SendSameTickWindows(order, true, [ShortWindow(4920), LongWindow(4920)], [LongWindow(4920)]);

        Assert.That(Differs, Is.Empty);
        Assert.That(logs, Does.Contain("Standalone desync check: bob sent 1 window starting at tick 4920 and " +
                                       "reference alice sent 2, so they are not compared."));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 1, 4950, false)));
    }

    [TestCase("RPP")]
    [TestCase("PRP")]
    [TestCase("PPR")]
    public void AReferenceThatSentOnlyTheSecondWindowOfAJoinPointTick_IsNotComparedWithThePlayersFirst(string order)
    {
        SendSameTickWindows(order, true, [LongWindow(4920)], [ShortWindow(4920), LongWindow(4920)]);

        Assert.That(Differs, Is.Empty);
        Assert.That(logs, Does.Contain("Standalone desync check: bob sent 2 windows starting at tick 4920 and " +
                                       "reference alice sent 1, so they are not compared."));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 2, 4950, false)));
    }

    [Test]
    public void AJoinPointWindow_IsComparedOnceBothSidesSentTheirNextWindow()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        StartJoinPointAt(4920);

        Send(alice, ShortWindow(4920));
        Send(bob, ShortWindow(4920, map: 0x66110));
        Assert.That(Differs, Is.Empty); // either side may still send a second window of 4920
        Send(bob, Opinion(4950));
        Assert.That(Differs, Is.Empty);

        Send(alice, Opinion(4950));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 4920: Wrong random state on map 0." }));
        Assert.That(StatsOf("bob").Compared, Is.EqualTo(2));
    }

    [Test]
    public void SameTickWindows_AreCountedForADivergedPlayer_SoTheyStillPairAfterAReferenceChange()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860, world: 2)); // bob differs from alice and is not read again while alice is the reference
        Send(carol, Opinion(4860));
        Send(bob, ShortWindow(4920));

        alice.Disconnect(MpDisconnectReason.ClientLeft); // the marks start over; carol is elected, bob is avoided
        Send(carol, ShortWindow(4920));
        Send(bob, LongWindow(4920));
        Send(carol, LongWindow(4920));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
        Assert.That(Differs, Has.Count.EqualTo(1)); // only the 4860 one against alice
        Assert.That(Matches.Last(), Does.StartWith("Standalone desync check: bob matches reference carol at tick 4920"));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
    }

    [Test]
    public void AnUnreadableWindow_StillCountsForTheIndexOfTheNextOne()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        Send(alice, ShortWindow(4920));
        Send(alice, LongWindow(4920));

        server.syncMonitor.HandleOpinion(bob, [..BitConverter.GetBytes(4920), 1, 2]); // the start tick, then garbage
        Send(bob, LongWindow(4920));

        Assert.That(logs.Count(l => l.StartsWith("Standalone desync check: could not read an opinion from bob")),
            Is.EqualTo(1));
        Assert.That(Differs, Is.Empty);
        Assert.That(StatsOf("bob").Compared, Is.EqualTo(2));
    }

    [Test]
    public void SameTickWindowCounts_StartOverWhenAPlayerIsForgotten()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        Send(bob, ShortWindow(4920));

        server.syncMonitor.Forget(bob); // a rejoin reloads the game, so the windows start over
        Send(alice, ShortWindow(4920));
        Send(bob, ShortWindow(4920));

        Assert.That(Differs, Is.Empty);
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(StatsOf("bob").Compared, Is.EqualTo(2));
    }

    [Test]
    public void ASecondSameTickWindowOlderThanEveryStoredReferenceWindow_IsDropped()
    {
        Send(alice, ShortWindow(4920));
        Send(alice, LongWindow(4920));
        for (var tick = 4950; tick < 4950 + 30 * (StandaloneSyncMonitor.MaxReferenceOpinions - 1); tick += 30)
            Send(alice, Opinion(tick)); // the short 4920 is evicted, the long one is the oldest kept

        Send(bob, ShortWindow(4920, map: 0x66110));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(1));

        Send(bob, LongWindow(4920));
        Assert.That(Differs, Is.Empty);
        Assert.That(StatsOf("bob").Compared, Is.EqualTo(1));
    }

    // A held window whose reference count can never be known again is not held until the next reference change. Here
    // bob sends the first window of a join point's tick and then catches up, so it sends nothing while the reference's
    // count for that tick leaves the reference's history.
    [Test]
    public void AHeldJoinPointWindow_IsDroppedOnceTheReferencesCountForItsTickLeftTheHistory()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        StartJoinPointAt(4920);
        Send(alice, ShortWindow(4920));
        Send(alice, LongWindow(4920));
        Send(bob, ShortWindow(4920));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(1));

        // The history holds that many start ticks: these push 4860 and 4920 out of alice's.
        var last = 0;
        for (var i = 0; i < StandaloneSyncMonitor.MaxWindowCountsPerPlayer; i++)
            Send(alice, Opinion(last = 4950 + 30 * i));

        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(1));

        Send(bob, Opinion(last));

        Assert.That(Differs, Is.Empty);
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 1, last, false)));
    }

    // The reference's history starts after the join point's tick (it joined or rejoined later), so how many windows it
    // would have sent there is not known and never will be.
    [Test]
    public void AJoinPointWindowFromBeforeTheReferencesFirstWindow_IsDroppedAndCounted()
    {
        StartJoinPointAt(4920);
        Send(alice, Opinion(4950));
        Send(bob, ShortWindow(4920));
        Send(bob, Opinion(4950));

        Assert.That(Differs, Is.Empty);
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick), Is.EqualTo((1, 1, 4950)));
    }

    // A client marks a window it added to while catching up, and it sends no window it finishes while catching up. A
    // window sent first with its start tick and carrying the mark may therefore follow an unsent window with the same
    // start tick, and then it is the reference's second.
    private static SyncOpinion CatchingUp(SyncOpinion opinion) => opinion with { simulating = true };

    private const string NotComparedCatchingUp = " was catching up while building it.";

    // Equal counts at a join point's tick do not prove the same windows: the reference sent only the first one and
    // the player only the second.
    [TestCase("RP")]
    [TestCase("PR")]
    public void OneWindowEachAtAJoinPointTick_IsNotComparedWhenOneWasBuiltWhileCatchingUp(string order)
    {
        SendSameTickWindows(order, true, [ShortWindow(4920)], [CatchingUp(LongWindow(4920))]);

        Assert.That(Differs, Is.Empty);
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 1, 4950, false)));
        Assert.That(logs, Does.Contain("Standalone desync check: bob's window starting at tick 4920 is not compared " +
                                       "with reference alice: bob" + NotComparedCatchingUp));
    }

    // The same without a join point (a command in a paused game on a census tick): nothing holds these windows, so
    // the player's only window of the tick meets the reference's first one when it arrives.
    [TestCase("RPR")]
    [TestCase("PRR")]
    [TestCase("RRP")]
    public void APlayerThatSentOnlyTheSecondWindowOfATick_IsNotComparedWithTheFirst(string order)
    {
        SendSameTickWindows(order, false, [ShortWindow(4920), LongWindow(4920)], [CatchingUp(LongWindow(4920))]);

        Assert.That(Differs, Is.Empty);
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 1, 4950, false)));
    }

    [TestCase("RPP")]
    [TestCase("PRP")]
    [TestCase("PPR")]
    public void AReferenceThatSentOnlyTheSecondWindowOfATick_IsNotComparedWithThePlayersFirst(string order)
    {
        SendSameTickWindows(order, false, [CatchingUp(LongWindow(4920))], [ShortWindow(4920), LongWindow(4920)]);

        Assert.That(Differs, Is.Empty);
        // bob's second window has no reference window. It is dropped once the reference's next window starts later.
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick, b.Diverged), Is.EqualTo((2, 2, 4950, false)));
        Assert.That(logs, Does.Contain("Standalone desync check: bob's window starting at tick 4920 is not compared " +
                                       "with reference alice: alice" + NotComparedCatchingUp));
    }

    // Away from a join point a window is compared when it or its reference window arrives. One that is still waiting
    // when the reference's newest window starts later has no reference window and never gets one.
    [Test]
    public void AWindowTheReferenceHasMovedPast_IsDroppedAndCounted()
    {
        Send(alice, Opinion(60));
        Send(bob, Opinion(30)); // alice sent no window that starts at 30 since they joined

        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(1));

        Send(bob, Opinion(60));
        Send(bob, Opinion(90)); // ahead of the reference: it waits
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(1));

        Send(alice, Opinion(120)); // the reference skipped 90
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));

        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.LastComparedTick), Is.EqualTo((1, 2, 60)));
        Assert.That(Differs, Is.Empty);
    }

    // The price of that rule: the window in which a player left its catch-up is not compared. A divergence in it is
    // still in the next window, so it is reported one window later.
    [Test]
    public void ADivergenceInAWindowBuiltWhileCatchingUp_IsReportedOneWindowLater()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(alice, Opinion(60));
        Send(bob, CatchingUp(Opinion(60, world: 2)));
        Assert.That(Differs, Is.Empty);

        Send(alice, Opinion(90));
        Send(bob, Opinion(90, world: 2));

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 90: Wrong random state for the world." }));
        var b = StatsOf("bob");
        Assert.That((b.Compared, b.Dropped, b.DivergedTick), Is.EqualTo((2, 1, 90)));
    }

    [Test]
    public void AWindowBuiltWhileCatchingUp_IsLoggedOncePerPlayerUntilItRejoins()
    {
        Send(alice, Opinion(30));
        for (var tick = 30; tick <= 90; tick += 30)
        {
            Send(alice, Opinion(tick + 30));
            Send(bob, CatchingUp(Opinion(tick + 30)));
        }

        Assert.That(logs.Count(l => l.EndsWith(NotComparedCatchingUp)), Is.EqualTo(1));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(3));

        server.syncMonitor.Forget(bob);
        Send(alice, Opinion(150));
        Send(bob, CatchingUp(Opinion(150)));

        Assert.That(logs.Count(l => l.EndsWith(NotComparedCatchingUp)), Is.EqualTo(2));
    }

    // The second window a player sent with a start tick follows one it sent, so the mark says nothing against it.
    [Test]
    public void ASecondSameTickWindowBuiltWhileCatchingUp_IsStillCompared()
    {
        SendSameTickWindows("RRPP", false, [ShortWindow(4920), LongWindow(4920)],
            [ShortWindow(4920), CatchingUp(LongWindow(4920, map: 0x66147))]);

        Assert.That(Differs, Is.EqualTo(new[] { "Standalone desync check: bob differs from reference alice in the " +
            "window starting at tick 4920: Wrong random state on map 0." }));
        Assert.That(StatsOf("bob").Compared, Is.EqualTo(3));
    }

    // A player that leaves is forgotten at once, and that counts the windows it still had waiting. No waiting window
    // outlives its player.
    [Test]
    public void AHeldJoinPointWindowOfAPlayerThatLeaves_IsCountedAsNeverCompared()
    {
        Send(alice, Opinion(4860));
        Send(bob, Opinion(4860));
        StartJoinPointAt(4920);
        Send(alice, ShortWindow(4920));
        Send(bob, ShortWindow(4920));
        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(1));

        bob.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.syncMonitor.PendingCount, Is.EqualTo(0));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(1));
        Assert.That(Summaries, Is.EqualTo(new[]
            { "Standalone desync check: bob, windows compared with the reference: 1, never compared: 1." }));

        Send(alice, Opinion(4950));
        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(1));
    }

    // standaloneDesyncCheck can be changed while the server runs. A join point noted while the check was off still
    // holds its windows when the check is on again.
    [Test]
    public void AJoinPointStartedWhileTheCheckWasOff_StillHoldsItsWindows()
    {
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Off;
        StartJoinPointAt(4920);
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;

        Send(alice, ShortWindow(4920));
        Send(alice, LongWindow(4920));
        Send(bob, LongWindow(4920));
        Send(alice, Opinion(4950));
        Send(bob, Opinion(4950));

        Assert.That(Differs, Is.Empty);
        Assert.That(logs, Does.Contain("Standalone desync check: bob sent 1 window starting at tick 4920 and " +
                                       "reference alice sent 2, so they are not compared."));
    }

    private SyncStats StatsOf(string name) => server.syncMonitor.Stats().Single(s => s.Player == name);

    [Test]
    public void Stats_CountExpectedAndComparedWindows()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60));

        Assert.That(server.syncMonitor.Stats().Select(s => s.Player), Is.EqualTo(new[] { "alice", "bob" }));
        var a = StatsOf("alice");
        Assert.That((a.IsReference, a.Expected, a.Compared, a.LastComparedTick, a.Segments.Count),
            Is.EqualTo((true, 0, 0, -1, 0)));
        var b = StatsOf("bob");
        Assert.That((b.IsReference, b.Expected, b.Compared, b.Dropped, b.LastComparedTick, b.Diverged, b.DivergedTick),
            Is.EqualTo((false, 1, 2, 0, 60, false, -1)));
        Assert.That(b.Mismatch, Is.Null);
        Assert.That(b.Segments, Is.EqualTo(new[] { new SyncSegment("alice", 30, 60, 1, 2, 0, "open") }));
        Assert.That(server.syncMonitor.ReferenceChanges, Is.EqualTo(1));
        Assert.That(server.syncMonitor.LastReferenceOpinionTick, Is.EqualTo(60));
    }

    [Test]
    public void Stats_DoNotExpectWindowsFromACatchingUpPlayer()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        bob.simulating = true;
        Send(alice, Opinion(60));

        Assert.That((StatsOf("bob").Expected, StatsOf("bob").Compared), Is.EqualTo((0, 1)));
    }

    [Test]
    public void Stats_DoNotExpectWindowsFromADivergedPlayer_AndKeepTheFirstMismatch()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60, world: 2));

        var b = StatsOf("bob");
        Assert.That((b.Expected, b.Compared, b.Diverged, b.DivergedTick), Is.EqualTo((0, 1, true, 30)));
        Assert.That(b.Mismatch, Is.EqualTo("Wrong random state for the world"));
    }

    [Test]
    public void Stats_CountOpinionsDroppedWithoutAComparison()
    {
        Send(alice, Opinion(30));
        for (var i = 1; i <= 13; i++)
            Send(bob, Opinion(30 + i * 30)); // ahead of the reference: 8 wait, 5 are pushed out

        Assert.That(StatsOf("bob").Dropped, Is.EqualTo(5));

        server.syncMonitor.Forget(bob);

        var b = StatsOf("bob");
        Assert.That((b.Dropped, b.Expected, b.Compared, b.Segments.Count), Is.EqualTo((13, 0, 0, 0)));
    }

    [Test]
    public void Stats_SurviveForget_AndStartANewSegment()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60));

        server.syncMonitor.Forget(bob);
        Send(alice, Opinion(90));
        Send(bob, Opinion(90));

        var b = StatsOf("bob");
        Assert.That((b.Expected, b.Compared), Is.EqualTo((1, 3)));
        Assert.That(b.Segments, Is.EqualTo(new[]
        {
            new SyncSegment("alice", 30, 60, 1, 2, 0, "forget"),
            new SyncSegment("alice", 90, 90, 0, 1, 0, "open")
        }));
    }

    [Test]
    public void Stats_SurviveAReferenceChange_AndCloseEverySegment()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));
        Send(carol, Opinion(30));
        alice.simulating = true;

        Send(bob, Opinion(60));   // bob becomes the reference
        Send(carol, Opinion(60));

        Assert.That(StatsOf("bob").IsReference, Is.True);
        Assert.That(StatsOf("bob").Segments, Is.EqualTo(new[] { new SyncSegment("alice", 30, 30, 0, 1, 0, "reference") }));
        Assert.That(StatsOf("carol").Segments, Is.EqualTo(new[]
        {
            new SyncSegment("alice", 30, 30, 0, 1, 0, "reference"),
            new SyncSegment("bob", 60, 60, 1, 1, 0, "open")
        }));
        Assert.That(server.syncMonitor.ReferenceChanges, Is.EqualTo(2));
        Assert.That(server.syncMonitor.LastReferenceOpinionTick, Is.EqualTo(60));
    }

    [Test]
    public void Stats_ReferenceLeaving_ClosesSegmentsAndKeepsTheLastReferenceTick()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.syncMonitor.Stats().Select(s => s.Player), Is.EqualTo(new[] { "bob" }));
        Assert.That(StatsOf("bob").Segments, Is.EqualTo(new[] { new SyncSegment("alice", 30, 30, 0, 1, 0, "reference") }));
        Assert.That(server.syncMonitor.ReferenceChanges, Is.EqualTo(2));
        Assert.That(server.syncMonitor.LastReferenceOpinionTick, Is.EqualTo(30));
    }

    [Test]
    public void Stats_KeepTheNewest32SegmentsPerName()
    {
        for (var i = 0; i < 33; i++)
        {
            Send(alice, Opinion(30 * (i + 1)));
            Send(bob, Opinion(30 * (i + 1)));
            server.syncMonitor.Forget(bob);
        }

        var b = StatsOf("bob");
        Assert.That(b.Compared, Is.EqualTo(33));
        Assert.That(b.Segments, Has.Count.EqualTo(32));
        Assert.That((b.Segments[0].FirstTick, b.Segments[31].FirstTick), Is.EqualTo((60, 990)));
    }

    [Test]
    public void IsDiverged_IsTrueAfterADifferingWindowAndFalseAfterForget()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));

        Assert.That(server.syncMonitor.IsDiverged(bob.id), Is.True);
        Assert.That(server.syncMonitor.IsDiverged(alice.id), Is.False);

        server.syncMonitor.Forget(bob);

        Assert.That(server.syncMonitor.IsDiverged(bob.id), Is.False);
    }

    [Test]
    public void Census_CountsOthersAndDiverged()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30));

        Assert.That(server.syncMonitor.Census(), Is.EqualTo((2, 1)));

        // A player that never sent an opinion is not counted.
        TestServers.AddPlayingPlayer(server, "dave");
        Assert.That(server.syncMonitor.Census(), Is.EqualTo((2, 1)));
    }

    [Test]
    public void Census_WithoutReference_IsZero()
    {
        Assert.That(server.syncMonitor.Census(), Is.EqualTo((0, 0)));
    }

    [Test]
    public void Forget_WhenTheHealerThrows_StillCleansUpAndLogsOncePerMinute()
    {
        var clock = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        server.UtcNow = () => clock;
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        server.driftHealer = null!; // every hook call throws

        Assert.DoesNotThrow(() => server.syncMonitor.Forget(bob));
        Assert.That(server.syncMonitor.IsDiverged(bob.id), Is.False);
        Assert.That(logs.Count(l => l.Contains("OnForgotten failed with NullReferenceException")), Is.EqualTo(1));

        server.syncMonitor.Forget(bob);
        Assert.That(logs.Count(l => l.Contains("OnForgotten failed")), Is.EqualTo(1));

        clock = clock.AddSeconds(61);
        server.syncMonitor.Forget(bob);
        Assert.That(logs.Count(l => l.Contains("OnForgotten failed")), Is.EqualTo(2));
    }

    [Test]
    public void Detection_WhenTheHealerThrows_StillMarksAndLogsTheDifference()
    {
        server.driftHealer = null!;
        Send(alice, Opinion(30));

        Assert.DoesNotThrow(() => Send(bob, Opinion(30, world: 2)));

        Assert.That(server.syncMonitor.IsDiverged(bob.id), Is.True);
        Assert.That(Differs, Has.Count.EqualTo(1));
        Assert.That(logs.Count(l => l.Contains("OnDiverged failed with NullReferenceException")), Is.EqualTo(1));
    }
}
