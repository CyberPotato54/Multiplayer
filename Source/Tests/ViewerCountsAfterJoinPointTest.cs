using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The viewer count of a map (who looks at it) sets VTR, the tick interval of everything on the map. It is moved by
// PlayerCount commands only and is in no save. Rig round 4 (vtr-rejoin, vtr-rejoin-long): after B rejoined from a join
// point, the map A looks at read 0 on both clients where the truth was 1. These tests run the server's real code (the
// PlayerCount handler, the join point's log) and apply the commands the way a client does, for the three kinds of
// client the rig has: one that executed the join point live (it carries its counts across its own reload), a joiner
// that replays the join point's log from nothing, and the truth, which is the server's record of who looks where.
[TestFixture]
public class ViewerCountsAfterJoinPointTest
{
    private MultiplayerServer server = null!;
    private readonly List<string> errors = [];
    private readonly Dictionary<int, (ServerPlayer Player, RecordingConnection Conn)> players = new();

    [SetUp]
    public void SetUp()
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Harness", direct = false, lan = false, multifaction = true, asyncTime = true
        }) { IsStandaloneServer = true };
        server.worldData.mapData[0] = [1];
        server.worldData.mapData[1] = [1];
        errors.Clear();
        players.Clear();
        ServerLog.error = errors.Add;
        ServerLog.info = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.error = null;
        ServerLog.info = null;
        MultiplayerServer.instance = null;
    }

    private ServerPlayer Add(int id, string name)
    {
        var conn = new RecordingConnection(name);
        var p = new ServerPlayer(id, conn) { hasJoined = true };
        conn.serverPlayer = p;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        server.playerManager.Players.Add(p);
        p.status = PlayerStatus.Playing;
        players[id] = (p, conn);
        return p;
    }

    // What the client's view code sends: the map it believes it left and the map it looks at.
    private void View(int playerId, int clientPrevious, int map) =>
        players[playerId].Conn.GetState<ServerPlayingState>()!.HandleClientCommand(
            new ClientCommandPacket(CommandType.PlayerCount, ScheduledCommand.Global,
                ByteWriter.GetBytes(clientPrevious, map)));

    private void Leave(int playerId) =>
        server.playerManager.SetDisconnected(players[playerId].Conn, MpDisconnectReason.ClientLeft);

    private void StartJoinPoint(int issuer) =>
        Assert.That(server.worldData.TryStartJoinPointCreation(true, players[issuer].Player), Is.True);

    // AsyncWorldTimeComp's PlayerCount handler: the previous map loses one (not below 0), the new map gains one.
    private static Dictionary<int, int> Replay(IEnumerable<byte[]> log, Dictionary<int, int>? start = null)
    {
        var counts = start == null ? new Dictionary<int, int>() : new Dictionary<int, int>(start);
        foreach (var raw in log)
        {
            var cmd = ScheduledCommand.Deserialize(new ByteReader(raw));
            if (cmd.type != CommandType.PlayerCount) continue;
            var r = new ByteReader(cmd.data);
            int prev = r.ReadInt32(), next = r.ReadInt32();
            if (prev >= 0 || prev == -2) counts[prev] = Math.Max(0, counts.GetValueOrDefault(prev) - 1);
            if (next >= 0 || next == -2) counts[next] = counts.GetValueOrDefault(next) + 1;
        }

        return counts;
    }

    private static Dictionary<int, int> NonZero(Dictionary<int, int> c) =>
        c.Where(kv => kv.Value != 0).ToDictionary(kv => kv.Key, kv => kv.Value);

    private Dictionary<int, int> Truth() =>
        NonZero(server.playerManager.Players.Where(p => p.hasJoined && (p.currentMapId >= 0 || p.currentMapId == -2))
            .GroupBy(p => p.currentMapId).ToDictionary(g => g.Key, g => g.Count()));

    private List<byte[]> WorldLog(Dictionary<int, List<byte[]>>? log) =>
        log != null && log.TryGetValue(ScheduledCommand.Global, out var l) ? l : [];

    // The client that executed the join point: every command since the start, its own reload keeps the counts.
    private Dictionary<int, int> Live() => NonZero(Replay(WorldLog(server.worldData.mapCmds)));

    // The client that loads the join point: counts from nothing, then the log of the join point.
    private Dictionary<int, int> Joiner() => NonZero(Replay(WorldLog(server.worldData.tmpMapCmds)));

    private void AssertAllAgree(string when)
    {
        var truth = Truth();
        Assert.That(Live(), Is.EqualTo(truth), $"{when}: a client that stayed");
        Assert.That(Joiner(), Is.EqualTo(truth), $"{when}: a client that joins from the join point");
    }

    private void TwoColonies()
    {
        Add(0, "HarnessA");
        Add(1, "HarnessB");
        View(0, -1, 0); // A looks at its map
        View(1, -1, 1); // B looks at its own
        Assert.That(Truth(), Is.EqualTo(new Dictionary<int, int> { [0] = 1, [1] = 1 }));
        Assert.That(Live(), Is.EqualTo(Truth()));
    }

    [Test]
    public void RigSequence_BRejoinsFromAJoinPoint_AndViewsItsMap_BothMapsKeepTheirViewer()
    {
        TwoColonies();
        StartJoinPoint(0);

        // B rejoins on the same connection: the server keeps its record. B's loaded game points at the map the join
        // point's issuer looked at (map 0), so its first view of its own map says it comes from map 0.
        View(1, 0, 1);

        AssertAllAgree("after B's first view");
        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 1, [1] = 1 }));
    }

    [Test]
    public void BLandsOnItsOwnMap_AndNeverMoves_IsStillCounted()
    {
        TwoColonies();
        StartJoinPoint(0);

        View(1, -1, 1); // the report after the load: B's game points at map 1 and no move will ever say so

        AssertAllAgree("after B's report");
        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 1, [1] = 1 }));
    }

    [Test]
    public void BLandsOnAsMap_IsCountedThereUntilItMoves()
    {
        TwoColonies();
        StartJoinPoint(0);

        View(1, -1, 0); // the report after the load: B's game points at map 0
        AssertAllAgree("B on A's map");
        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 2 }));

        View(1, 0, 1); // B moves to its own map
        AssertAllAgree("B back on its own map");
        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 1, [1] = 1 }));
    }

    [Test]
    public void ThreeClients_OneOnTheWorld_JoinPointInTheMiddleOfMoves()
    {
        TwoColonies();
        Add(2, "HarnessC");
        View(2, -1, -2);
        StartJoinPoint(2);
        AssertAllAgree("at the join point");

        View(1, 0, 1); // B rejoined and views its map
        View(0, 0, 1); // A moves to map 1 after the join point
        View(2, -2, 0); // C leaves the world map for map 0
        AssertAllAgree("after the moves");

        Leave(0); // A leaves
        AssertAllAgree("after A left");
        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 1, [1] = 1 }));
    }

    [Test]
    public void AClientsIdeaOfThePreviousMap_NeverMovesACount()
    {
        TwoColonies();

        View(1, 0, 1); // B says it comes from map 0, where A is; the server has B on map 1
        View(1, 5, 0); // B says it comes from map 5, which nobody holds; the server has B on map 1

        Assert.That(Live(), Is.EqualTo(Truth()));
        Assert.That(Live(), Is.EqualTo(new Dictionary<int, int> { [0] = 2 }));
    }

    [Test]
    public void ABaselineIsNeverSent_AndRunsFirstInTheJoinPointLog()
    {
        TwoColonies();
        var sentBefore = players[0].Conn.SentPackets.Count(p => p == Packets.Server_Command);

        StartJoinPoint(0);

        var sent = players[0].Conn.SentPackets.Count(p => p == Packets.Server_Command) - sentBefore;
        Assert.That(sent, Is.EqualTo(1), "only the CreateJoinPoint command goes out");
        var log = WorldLog(server.worldData.tmpMapCmds).Select(b => ScheduledCommand.Deserialize(new ByteReader(b))).ToList();
        Assert.That(log.Select(c => c.type), Is.EqualTo(new[] { CommandType.PlayerCount, CommandType.PlayerCount }));
        Assert.That(log.Select(c => c.order), Is.Ordered.Ascending);
    }

    [Test]
    public void APlayerWithoutAView_IsNotInTheBaseline()
    {
        Add(0, "HarnessA");
        Add(1, "HarnessB");
        View(0, -1, 0);

        StartJoinPoint(0);

        Assert.That(Joiner(), Is.EqualTo(new Dictionary<int, int> { [0] = 1 }));
    }

    // C1 of the review: a joiner replays the baseline through AsyncWorldTimeComp.ExecuteCmd, whose finally records a command
    // random state for a world command, so its first window after the join point held one entry per viewer that a client
    // which carried its counts did not have. The window entry is modelled as the client records it (one per command that
    // the client's gate lets through, ViewerBaseline.RecordsCommandRandomState) and the two windows are compared with the
    // real SyncOpinionComparer, which is what the clients and the standalone monitor use.
    private static SyncOpinion Window(IEnumerable<byte[]> log) =>
        SyncOpinions.Opinion(30) with
        {
            commandRandomStates = log.Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
                .Where(c => ViewerBaseline.RecordsCommandRandomState(c.type)).Select(_ => 0xABu).ToList()
        };

    [Test]
    public void TheFirstWindowAfterAJoinPoint_HoldsTheSameEntriesOnALiveClientAndAJoiner_WithViewers()
    {
        TwoColonies();
        var viewers = server.playerManager.Players.Count(p => ViewerBaseline.IsViewable(p.currentMapId));
        StartJoinPoint(0);
        View(1, 0, 1); // B's report after its load, a move in the window of both
        View(0, 0, 1); // A moves after the join point

        var joinerLog = WorldLog(server.worldData.tmpMapCmds);
        var liveLog = joinerLog.Skip(viewers).ToList(); // the live clients never replay the baseline
        Assert.That(joinerLog.Count, Is.EqualTo(liveLog.Count + viewers), "the joiner replays one baseline per viewer");

        Assert.That(SyncOpinionComparer.FindMismatch(Window(liveLog), Window(joinerLog)), Is.Null);
    }

    [Test]
    public void APlayerCountCommand_NeverRecordsACommandRandomState_OtherCommandsDo()
    {
        Assert.That(ViewerBaseline.RecordsCommandRandomState(CommandType.PlayerCount), Is.False);
        foreach (var type in Enum.GetValues<CommandType>().Where(t => t != CommandType.PlayerCount))
            Assert.That(ViewerBaseline.RecordsCommandRandomState(type), Is.True, type.ToString());
    }
}
