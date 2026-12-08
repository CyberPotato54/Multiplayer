using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Server side of Task 12 row 14: the command sequence that HarnessB sent in the pair-run on the two-colony seed. The
// server keeps the connection and relays the three moves from its own record of B's map, whatever B wrote as the
// previous map (rig round 4, vtr-rejoin: a previous map that is interface state moved A's count). Before that change it
// relayed B's own numbers and logged the first transition as an error; the client fix had already removed the first
// two transitions (1 -> 0 and 0 -> -2) from what a client sends; the third becomes -1 -> 1.
[TestFixture]
public class Row14PlayerCountTest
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
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private (ServerPlayer, RecordingConnection) Add(int id, string name, int map, bool reported)
    {
        var conn = new RecordingConnection(name);
        var p = new ServerPlayer(id, conn) { currentMapId = map, hasReportedCurrentMap = reported };
        conn.serverPlayer = p;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        server.playerManager.Players.Add(p);
        return (p, conn);
    }

    private static ClientCommandPacket Pc(int from, int to) =>
        new(CommandType.PlayerCount, ScheduledCommand.Global, ByteWriter.GetBytes(from, to));

    private List<(int, int, int)> StoredPlayerCounts() =>
        (server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var l) ? l : [])
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.type == CommandType.PlayerCount)
            .Select(c => { var r = new ByteReader(c.data); return (c.playerId, r.ReadInt32(), r.ReadInt32()); })
            .ToList();

    [Test]
    public void Row14Sequence_LogsOnceRelaysAllAndKeepsTheConnection()
    {
        var (_, connA) = Add(0, "HarnessA", -1, false);
        var (b, connB) = Add(1, "HarnessB", -1, false);
        var state = b.conn.GetState<ServerPlayingState>()!;

        state.HandleClientCommand(Pc(1, 0));
        Assert.That(errors, Is.Empty, "the previous map B wrote is not trusted, so it is not an error");
        Assert.That(b.currentMapId, Is.EqualTo(0));
        Assert.That(b.hasReportedCurrentMap, Is.True);

        state.HandleClientCommand(Pc(0, -2));
        state.HandleClientCommand(Pc(-2, 1));

        Assert.That(errors, Is.Empty);
        Assert.That(b.currentMapId, Is.EqualTo(1));
        Assert.That(StoredPlayerCounts(), Is.EqualTo(new[] { (1, -1, 0), (1, 0, -2), (1, -2, 1) }),
            "each move starts where the server has B");
        Assert.That(connA.SentPackets.Count(p => p == Packets.Server_Command), Is.EqualTo(3), "relayed to A");
        Assert.That(connB.SentPackets.Count(p => p == Packets.Server_Command), Is.EqualTo(3), "relayed to B");
        Assert.That(connB.SentPackets, Does.Not.Contain(Packets.Server_MapResponse));
        Assert.That(connB.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying), "connection kept");
    }

    [Test]
    public void MitigatedClientSequence_LogsNothing()
    {
        // What B sends after the fix: only the join-faction switch.
        var (b, _) = Add(1, "HarnessB", -1, false);
        b.conn.GetState<ServerPlayingState>()!.HandleClientCommand(Pc(-1, 1));
        Assert.That(errors, Is.Empty);
        Assert.That(b.currentMapId, Is.EqualTo(1));
    }

    [Test]
    public void RejoinShape_ReadsDifferentlyFromRow14()
    {
        // Audit 1.2 step 3 / audit-reload-desyncs R4: the server keeps the old map across a Try resync.
        var (b, _) = Add(1, "HarnessB", 1, true);
        b.conn.GetState<ServerPlayingState>()!.HandleClientCommand(Pc(-1, 0));
        Assert.That(errors, Is.Empty);
        Assert.That(StoredPlayerCounts(), Is.EqualTo(new[] { (1, 1, 0) }), "relayed from the server's map 1, not -1");
    }
}
