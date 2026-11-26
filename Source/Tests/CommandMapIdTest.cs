using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// A command's map id comes from the client. On a standalone server only the world, the maps the server holds, the map
// ids it already logs commands for and a few new ones since the last join point are accepted.
[TestFixture]
public class CommandMapIdTest
{
    private string tempDir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-mapid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);

        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    private static void Command(ServerPlayer p, int mapId) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(new ClientCommandPacket(CommandType.Designator, mapId, [1]));

    private static int CommandsSentTo(ServerPlayer p) =>
        ((RecordingConnection)p.conn).SentPackets.Count(x => x == Packets.Server_Command);

    private int CmdFiles() => Directory.GetFiles(Path.Combine(tempDir, "Saved", "maps"), "*_cmds.dat").Length;

    // Four accounts introduce new ids until the global budget is full.
    private void FillBudget()
    {
        for (var i = 0; i < 4; i++)
        {
            var account = TestServers.AddPlayingPlayer(server, $"filler{i}");
            for (var id = 100 + i * 100; id < 200 + i * 100; id++)
                Command(account, id);
        }

        Assert.That(server.worldData.mapCmds.Keys.Count(k => k >= 0 && !server.worldData.mapData.ContainsKey(k)),
            Is.EqualTo(CommandHandler.MaxUnsavedMapIds));
    }

    [Test]
    public void ManyMadeUpMapIds_AreRefusedBeyondTheBudget_AndNeitherStoredNorRelayed()
    {
        for (var id = 100; id < 1100; id++)
            Command(bob, id);
        for (var id = -2; id > -50; id--)
            Command(bob, id);

        Assert.That(server.worldData.mapCmds.Count,
            Is.LessThanOrEqualTo(server.worldData.mapData.Count + CommandHandler.MaxUnsavedMapIds + 1));
        Assert.That(server.worldData.mapCmds.Keys.Where(k => k < -1), Is.Empty);
        Assert.That(server.commands.SentCmds, Is.EqualTo(CommandHandler.MaxNewMapIdsPerAccount));
        Assert.That(CommandsSentTo(alice), Is.EqualTo(CommandHandler.MaxNewMapIdsPerAccount));
        Assert.That(logs.Count(l => l.StartsWith("Refused a command from bob")), Is.EqualTo(1));

        Assert.That(server.PersistCommandLog("stop"), Is.True);
        Assert.That(CmdFiles(), Is.LessThanOrEqualTo(server.worldData.mapData.Count + CommandHandler.MaxUnsavedMapIds));
    }

    [Test]
    public void KnownMapsAndTheWorld_AreAcceptedWhenTheBudgetIsFull()
    {
        server.worldData.mapCmds[50] = []; // a map created after the last join point, restored from its command file
        FillBudget();
        var sent = server.commands.SentCmds;

        Command(bob, 50);
        Command(bob, 3);
        Command(bob, ScheduledCommand.Global);

        Assert.That(server.commands.SentCmds, Is.EqualTo(sent + 3));
        Assert.That(server.worldData.mapCmds[50], Has.Count.EqualTo(1));
    }

    [Test]
    public void ACompletedJoinPoint_FreesTheBudget()
    {
        FillBudget();
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        var writer = new ByteWriter();
        writer.WriteInt32(1);
        writer.WriteInt32(3);
        writer.WritePrefixedBytes([3]);
        writer.WritePrefixedBytes([1]);
        writer.WritePrefixedBytes([]);
        ((ServerPlayingState)alice.conn.StateObj!).HandleWorldDataUpload(new ByteReader(writer.ToArray()));
        var sent = server.commands.SentCmds;

        Command(bob, 500);

        Assert.That(server.commands.SentCmds, Is.EqualTo(sent + 1));
    }

    [Test]
    public void HostedServer_StillAcceptsEveryMapId()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        for (var id = 100; id < 200; id++)
            Command(guest, id);
        Command(guest, -7);

        Assert.That(hosted.commands.SentCmds, Is.EqualTo(101));
    }
}
