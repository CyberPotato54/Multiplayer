using Multiplayer.Common;

namespace Tests;

// A live client runs every command from one queue in the order the server sent them (MultiplayerSession.ScheduleCommand,
// consistentCommandOrder). A client that loads the world from the server (join, rejoin, resync, reconnect, every
// client after a server restart) gets the log as one list per tickable id and must still run each Timer value's
// commands in that send order, also across map ids (A194: VL14's false desync after a resync). These tests send
// commands through CommandHandler.Send, carry the log the way Server_WorldData and the stored command files carry it,
// and run it the way a loading client does (ClientCommandModel).
[TestFixture]
public class CommandOrderTest
{
    private string tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-command-order-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    private const int World = ScheduledCommand.Global;

    private static void Send(MultiplayerServer server, int mapId, byte label) =>
        server.commands.Send(mapId == World ? CommandType.Sync : CommandType.MapTimeSpeed, ScheduledCommand.NoFaction,
            mapId, [label]);

    private static MultiplayerServer Server(string? dataDir = null)
    {
        var server = TestServers.Standalone(dataDir);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.worldData.mapData[0] = [10];
        server.worldData.mapData[1] = [11];
        server.worldData.mapCmds[World] = [];
        server.worldData.mapCmds[0] = [];
        server.worldData.mapCmds[1] = [];
        server.gameTimer = 100;
        return server;
    }

    // VL14's d5 and more: map 0 then map 1 then the world on Timer 100, map 1 then map 0 on Timer 101.
    private static void SendSample(MultiplayerServer server)
    {
        server.gameTimer = 100;
        Send(server, 0, 1);
        Send(server, 1, 2);
        Send(server, World, 3);
        server.gameTimer = 101;
        Send(server, 1, 4);
        Send(server, 0, 5);
    }

    private static readonly string[] SampleSendOrder = ["m0.1", "m1.2", "w3", "m1.4", "m0.5"];

    private static List<string> LoadedRunOrder(IReadOnlyDictionary<int, List<byte[]>> log, int timer) =>
        ClientCommandModel.LoadedRunOrder(ClientCommandModel.Received(log), [0, 1], timer)
            .Select(ClientCommandModel.Label).ToList();

    // Join, rejoin, resync and reconnect: the client loads the log that Server_WorldData carries.
    [Test]
    public void WorldData_LoadedClientRunsEachTimersCommandsInSendOrder_AcrossMapIds()
    {
        var server = Server();
        SendSample(server);

        Assert.That(LoadedRunOrder(server.worldData.mapCmds, 100), Is.EqualTo(SampleSendOrder));
    }

    // Server restart: the log comes back from the stored command files (one per tickable id), and the commands sent
    // after the restart follow it.
    [Test]
    public void StoredFiles_RestartedServerHandsOutTheSendOrder_AndLaterCommandsFollowIt()
    {
        var server = Server(tempDir);
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        SendSample(server);
        server.persistence.WriteCommandLog(server.worldData, 101);

        var restarted = TestServers.Standalone(tempDir);
        restarted.persistence!.LoadInto(restarted);
        Assert.That(restarted.gameTimer, Is.EqualTo(101));
        Send(restarted, 1, 6);
        Send(restarted, World, 7);

        Assert.That(LoadedRunOrder(restarted.worldData.mapCmds, 100),
            Is.EqualTo(SampleSendOrder.Concat(["m1.6", "w7"])));
    }

    // A join point replaces the log with the commands sent since it started (tmpMapCmds). That log keeps the send
    // order too, also for the commands sent after the join point ended.
    [Test]
    public void JoinPoint_NewLogKeepsTheSendOrder()
    {
        var server = Server();
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        server.gameTimer = 98;
        Send(server, 1, 9);
        server.gameTimer = 99;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);
        SendSample(server);
        server.worldData.EndJoinPointCreation();
        server.gameTimer = 102;
        Send(server, 0, 6);
        Send(server, 1, 7);
        Send(server, World, 8);

        Assert.That(LoadedRunOrder(server.worldData.mapCmds, 99),
            Is.EqualTo(SampleSendOrder.Concat(["m0.6", "m1.7", "w8"])));
    }

    // C's M4 (A204): only a command without a send position can run on the wrong side of a same-Timer command of
    // another list (CommandQueuesTest.MapRemovalOnASharedTimer_RunsAfterTheMapsCommand_OnlyWithSendPositions). This
    // build's server makes none: Send stamps every command, a join point's new log holds only commands that Send
    // stamped, and the stored files give the positions back after a restart. A server that has run this build since
    // a client uploaded its world therefore never hands a client the legacy order. Files written by the released
    // build still carry it into a server: its Saved folder, a history set, or a save.zip used as a seed.
    [Test]
    public void EveryStoredCommand_CarriesASendPosition_AcrossAJoinPointAndARestart()
    {
        static void AssertAllStamped(MultiplayerServer server, int expectedCount)
        {
            var orders = server.worldData.mapCmds.Values.SelectMany(list => list)
                .Select(bytes => ScheduledCommand.Deserialize(new ByteReader(bytes)).order).ToList();
            Assert.That(orders, Has.Count.EqualTo(expectedCount));
            Assert.That(orders, Has.All.GreaterThanOrEqualTo(0));
            Assert.That(orders, Is.Unique);
        }

        var server = Server(tempDir);
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        SendSample(server);
        AssertAllStamped(server, 5);

        server.gameTimer = 102;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);
        Send(server, 1, 6);
        Send(server, World, 7);
        server.worldData.EndJoinPointCreation();
        AssertAllStamped(server, 2);

        server.persistence!.WriteJoinPoint(server.worldData, 102);
        server.gameTimer = 103;
        Send(server, 0, 8);
        server.persistence.WriteCommandLog(server.worldData, 103);

        var restarted = TestServers.Standalone(tempDir);
        restarted.persistence!.LoadInto(restarted);
        Send(restarted, 1, 9);
        AssertAllStamped(restarted, 4);

        Assert.That(LoadedRunOrder(restarted.worldData.mapCmds, 102), Is.EqualTo(new[] { "m1.6", "w7", "m0.8", "m1.9" }));
    }

    // The released build (5cc4ea1d, protocol 5702) wrote command frames without a send position. Such files still load;
    // their commands run merged by tick, and within a tick the world's list first and then the maps from the highest id
    // down, each list in its stored order. A client of that build ran the maps in reverse load order, so this is its
    // order when the maps loaded in ascending id order; every client of this build computes the same one. Commands
    // sent after the upgrade follow them in send order.
    [Test]
    public void LegacyStoredFiles_LoadMergedByTick_ThenLaterCommandsInSendOrder()
    {
        var server = Server(tempDir);
        server.worldData.mapCmds[World] = [Legacy(100, World, 3), Legacy(101, World, 6)];
        server.worldData.mapCmds[0] = [Legacy(100, 0, 1), Legacy(101, 0, 5)];
        server.worldData.mapCmds[1] = [Legacy(100, 1, 2), Legacy(100, 1, 4)];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.persistence.WriteCommandLog(server.worldData, 101);

        var restarted = TestServers.Standalone(tempDir);
        restarted.persistence!.LoadInto(restarted);
        Assert.That(restarted.worldData.mapCmds.Values.Sum(l => l.Count), Is.EqualTo(6), "every legacy command loads");
        Send(restarted, 0, 7);
        Send(restarted, 1, 8);
        Send(restarted, World, 9);

        Assert.That(LoadedRunOrder(restarted.worldData.mapCmds, 100),
            Is.EqualTo(new[] { "w3", "m1.2", "m1.4", "m0.1", "w6", "m0.5", "m0.7", "m1.8", "w9" }));
    }

    // A command frame as the released build wrote it: type, tick, faction, map, player, prefixed data, nothing after.
    private static byte[] Legacy(int tick, int mapId, byte label)
    {
        var writer = new ByteWriter();
        writer.WriteEnum(mapId == World ? CommandType.Sync : CommandType.MapTimeSpeed);
        writer.WriteInt32(tick);
        writer.WriteInt32(ScheduledCommand.NoFaction);
        writer.WriteInt32(mapId);
        writer.WriteInt32(ScheduledCommand.NoPlayer);
        writer.WritePrefixedBytes([label]);
        return writer.ToArray();
    }
}
