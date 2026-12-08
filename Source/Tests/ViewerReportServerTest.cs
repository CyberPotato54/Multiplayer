using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Which view reports the server takes. A report is the world's own command, sent as Global, naming the world map, no
// map or any map id (the server learns a map only from its first command, and a viewer reports a new map before that), and it
// comes from a player: the arbiter is no player. Anything else is dropped BEFORE the player's record moves, as a record that
// moved while the command was refused (or stored where no client counts it) would put the next join point's baseline away
// from the counts live clients hold.
[TestFixture]
public class ViewerReportServerTest
{
    private MultiplayerServer server = null!;
    private readonly List<string> errors = [];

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

    private (ServerPlayer Player, RecordingConnection Conn) Add(int id, string name, PlayerType type = PlayerType.Normal)
    {
        var conn = new RecordingConnection(name);
        var p = new ServerPlayer(id, conn) { hasJoined = true, type = type };
        conn.serverPlayer = p;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        server.playerManager.Players.Add(p);
        p.status = PlayerStatus.Playing;
        return (p, conn);
    }

    private static void Report(ServerPlayer player, int mapId, int map, int previous = -1) =>
        player.conn.GetState<ServerPlayingState>()!.HandleClientCommand(
            new ClientCommandPacket(CommandType.PlayerCount, mapId, ByteWriter.GetBytes(previous, map)));

    private List<(int Previous, int Next)> StoredCounts() =>
        (server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var l) ? l : [])
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.type == CommandType.PlayerCount)
            .Select(c => { var r = new ByteReader(c.data); return (r.ReadInt32(), r.ReadInt32()); })
            .ToList();

    private int StoredAnywhere() =>
        server.worldData.mapCmds.Values.SelectMany(l => l)
            .Count(b => ScheduledCommand.Deserialize(new ByteReader(b)).type == CommandType.PlayerCount);

    [Test]
    public void AReportAddressedToAMap_IsDroppedBeforeTheRecordMoves()
    {
        var (b, conn) = Add(1, "B");

        Report(b, mapId: 1, map: 1);

        Assert.That(b.currentMapId, Is.EqualTo(-1), "the record did not move");
        Assert.That(b.hasReportedCurrentMap, Is.False);
        Assert.That(StoredAnywhere(), Is.Zero, "nothing stored under any map");
        Assert.That(conn.SentPackets, Does.Not.Contain(Packets.Server_Command));
    }

    [Test]
    public void AReportOfAMapCreatedAfterTheLastJoinPoint_NoCommandHasTouched_IsCounted()
    {
        var (b, conn) = Add(1, "B");
        Assert.That(server.commands.IsKnownMapId(9), Is.False, "the server has never heard of map 9");

        Report(b, ScheduledCommand.Global, 9); // a caravan reached a new site and its player follows it

        Assert.That(b.currentMapId, Is.EqualTo(9));
        Assert.That(StoredCounts(), Is.EqualTo(new[] { (-1, 9) }));
        Assert.That(conn.SentPackets.Count(p => p == Packets.Server_Command), Is.EqualTo(1));
        Assert.That(errors, Is.Empty);
        Assert.That(server.worldData.mapCmds.ContainsKey(9), Is.False, "the report creates no map entry");
    }

    [Test]
    public void ThatViewer_IsInTheNextBaseline_AndLeavesThroughTheServersRecord()
    {
        var (a, _) = Add(0, "A");
        var (b, _) = Add(1, "B");
        Report(a, ScheduledCommand.Global, 0);
        Report(b, ScheduledCommand.Global, 9);

        Assert.That(server.worldData.TryStartJoinPointCreation(true, a), Is.True);
        var baseline = server.worldData.tmpMapCmds![ScheduledCommand.Global]
            .Select(x => ScheduledCommand.Deserialize(new ByteReader(x)))
            .Where(c => c.type == CommandType.PlayerCount)
            .Select(c => { var r = new ByteReader(c.data); return (r.ReadInt32(), r.ReadInt32()); }).ToList();
        Assert.That(baseline, Is.EqualTo(new[] { (-1, 0), (-1, 9) }));

        Report(b, ScheduledCommand.Global, 1);
        Assert.That(StoredCounts().Last(), Is.EqualTo((9, 1)));
    }

    [Test]
    public void AGlobalReport_OfAMapTheWorldOrNoMap_MovesTheRecordAndIsSentAsGlobal()
    {
        var (b, conn) = Add(1, "B");

        Report(b, ScheduledCommand.Global, 1);
        Report(b, ScheduledCommand.Global, ViewerBaseline.WorldMapId);
        Report(b, ScheduledCommand.Global, ViewerBaseline.NoMapId);

        Assert.That(b.currentMapId, Is.EqualTo(-1));
        Assert.That(StoredCounts(), Is.EqualTo(new[] { (-1, 1), (1, -2), (-2, -1) }));
        Assert.That(conn.SentPackets.Count(p => p == Packets.Server_Command), Is.EqualTo(3));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void ThePlayerCountOfTheArbiter_IsIgnored()
    {
        var (arbiter, conn) = Add(5, "Arbiter", PlayerType.Arbiter);

        Report(arbiter, ScheduledCommand.Global, 0);

        Assert.That(arbiter.currentMapId, Is.EqualTo(-1));
        Assert.That(StoredAnywhere(), Is.Zero);
        Assert.That(conn.SentPackets, Does.Not.Contain(Packets.Server_Command));
    }

    [Test]
    public void TheJoinPointBaseline_HasNoEntryForTheArbiter()
    {
        var (a, _) = Add(0, "A");
        var (arbiter, _) = Add(5, "Arbiter", PlayerType.Arbiter);
        Report(a, ScheduledCommand.Global, 0);
        arbiter.currentMapId = 0; // however it got there (an older record, a hosted game's arbiter)

        Assert.That(server.worldData.TryStartJoinPointCreation(true, a), Is.True);

        var baseline = server.worldData.tmpMapCmds![ScheduledCommand.Global]
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.type == CommandType.PlayerCount).ToList();
        Assert.That(baseline, Has.Count.EqualTo(1), "A only");
    }
}
