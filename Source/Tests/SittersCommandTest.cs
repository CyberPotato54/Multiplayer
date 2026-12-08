using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>The Sitters command (byte 11): its type, its payload codec, its gate and where the server sends it.</summary>
[TestFixture]
public class SittersCommandTest
{
    // A real service with one running grant per name; each sitter is a joined player already in the faction.
    private static List<(int PlayerId, int FactionId)> Sit(MultiplayerServer server, string saved,
        params (string Name, int Faction)[] sits)
    {
        var table = new SitterTable();
        var now = server.UtcNow();
        var pairs = new List<(int, int)>();
        foreach (var (name, faction) in sits)
        {
            var player = AccountTestPlayers.AddPlaying(server, name);
            player.FactionId = faction;
            table.Add(new SitterGrant
            {
                Faction = faction, Sitter = name, SitterName = name, By = "ann", ByName = "ann", GrantedUtc = now,
                UntilUtc = now.AddHours(12)
            });
            pairs.Add((player.id, faction));
        }

        server.sitters = new SitterService(server, table, server.UtcNow, saved);
        return pairs.OrderBy(p => p.Item1).ToList();
    }

    private List<string> logs = null!;
    private TempDataDir dir = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static List<ScheduledCommand> Global(MultiplayerServer server) =>
        server.worldData.mapCmds[ScheduledCommand.Global].Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .ToList();

    private static MultiplayerServer Standalone(string path)
    {
        var server = TestServers.Standalone(path);
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        return server;
    }

    // ---- The type ----

    [Test]
    public void Sitters_IsTheTwelfthValue_AppendedAfterUnsafeActions()
    {
        Assert.That((byte)CommandType.Sitters, Is.EqualTo(11));
        Assert.That((byte)CommandType.UnsafeActions, Is.EqualTo(10));
        Assert.That(Enum.GetValues<CommandType>().Last(), Is.EqualTo(CommandType.Sitters));
    }

    [Test]
    public void NoExistingValueMoved()
    {
        var expected = new[]
        {
            "GlobalTimeSpeed", "TimeSpeedVote", "PauseAll", "CreateJoinPoint", "InitPlayerData", "Sync", "DebugTools",
            "MapTimeSpeed", "Designator", "PlayerCount", "UnsafeActions"
        };

        for (var i = 0; i < expected.Length; i++)
            Assert.That(((CommandType)i).ToString(), Is.EqualTo(expected[i]));
    }

    // ---- The payload ----

    [Test]
    public void Write_EmptyTableIsACountOfZero() =>
        Assert.That(SittersPayload.Write([]), Is.EqualTo(new byte[] { 0, 0, 0, 0 }));

    [Test]
    public void Write_IsTheCountThenPairsSortedByPlayerId()
    {
        var bytes = SittersPayload.Write([(9, 4), (2, 17), (5, 17)]);

        Assert.That(bytes, Is.EqualTo(ByteWriter.GetBytes(3, 2, 17, 5, 17, 9, 4)));
        Assert.That(bytes.Length, Is.EqualTo(4 + 3 * 8));
    }

    [Test]
    public void Write_SameTableGivesSameBytes_WhateverTheOrder()
    {
        Assert.That(SittersPayload.Write([(1, 2), (3, 4)]), Is.EqualTo(SittersPayload.Write([(3, 4), (1, 2)])));
    }

    [Test]
    public void TryRead_RoundTrips()
    {
        var read = SittersPayload.TryRead(SittersPayload.Write([(9, 4), (2, 17)]));

        Assert.That(read, Is.EqualTo(new[] { (2, 17), (9, 4) }));
        Assert.That(SittersPayload.TryRead(SittersPayload.Write([])), Is.Empty);
    }

    [Test]
    public void TryRead_AcceptsExactlyTheCap()
    {
        var pairs = Enumerable.Range(0, SittersPayload.MaxPairs).Select(i => (i, i + 100)).ToList();

        Assert.That(SittersPayload.TryRead(SittersPayload.Write(pairs)), Has.Count.EqualTo(64));
    }

    [Test]
    public void Write_NeverWritesMoreThanTheCap()
    {
        var pairs = Enumerable.Range(0, 100).Select(i => (i, i)).ToList();

        Assert.That(SittersPayload.TryRead(SittersPayload.Write(pairs)), Has.Count.EqualTo(64));
    }

    [Test]
    public void TryRead_RefusesAMalformedPayload()
    {
        Assert.That(SittersPayload.TryRead(null), Is.Null);
        Assert.That(SittersPayload.TryRead([]), Is.Null, "empty");
        Assert.That(SittersPayload.TryRead([0, 0, 0]), Is.Null, "short count");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(-1)), Is.Null, "negative count");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(65)), Is.Null, "count over the cap");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(int.MaxValue)), Is.Null, "huge count");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(2, 1, 2)), Is.Null, "pairs missing");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(1, 1, 2, 3)), Is.Null, "trailing bytes");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(1, -1, 2)), Is.Null, "negative player");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(1, 1, -2)), Is.Null, "negative faction");
        Assert.That(SittersPayload.TryRead(ByteWriter.GetBytes(2, 1, 2, 1, 3)), Is.Null, "a player twice");
    }

    // ---- The gate ----

    [Test]
    public void TheGate_ListsItAsServerOnly()
    {
        Assert.That(CommandGate.IsServerOnly(CommandType.Sitters), Is.True);
        Assert.That(Enum.GetValues<CommandType>().Where(CommandGate.IsServerOnly), Is.EquivalentTo(new[]
        {
            CommandType.PauseAll, CommandType.CreateJoinPoint, CommandType.InitPlayerData, CommandType.UnsafeActions,
            CommandType.Sitters
        }));
    }

    [Test]
    public void AClientsSittersCommand_IsRefusedByTheGate_AndNothingIsSent()
    {
        var server = Standalone(dir.Path);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        LagFixtures.Attach(server);
        var mallory = AccountTestPlayers.AddPlaying(server, "mallory");

        // a forged table: player 1 sits faction 2
        var forged = SittersPayload.Write([(1, 2)]);
        ((ServerPlayingState)mallory.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.Sitters, ScheduledCommand.Global, forged));

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Global(server), Is.Empty);
        Assert.That(logs, Does.Contain(
            "Command policy: dropped Sitters from mallory: only the server sends this command."));
    }

    // ---- The send ----

    [Test]
    public void SendSittersCommand_SendsTheTableOfTheServer_AsAGlobalServerCommand()
    {
        var server = Standalone(dir.Path);
        var pairs = Sit(server, dir.Path, ("zed", 4), ("amy", 17));

        server.playerManager.SendSittersCommand();

        var cmd = Global(server).Single();
        Assert.That(cmd.type, Is.EqualTo(CommandType.Sitters));
        Assert.That(cmd.factionId, Is.EqualTo(ScheduledCommand.NoFaction));
        Assert.That(cmd.mapId, Is.EqualTo(ScheduledCommand.Global));
        Assert.That(cmd.playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
        Assert.That(cmd.data, Is.EqualTo(SittersPayload.Write(pairs)));
        Assert.That(SittersPayload.TryRead(cmd.data), Is.EqualTo(pairs));
    }

    [Test]
    public void SendSittersCommand_WithNoTable_WritesAnEmptyOne()
    {
        var server = Standalone(dir.Path);

        server.playerManager.SendSittersCommand();

        Assert.That(Global(server).Single().data, Is.EqualTo(new byte[] { 0, 0, 0, 0 }));
    }

    [Test]
    public void AStandaloneJoin_SendsTheSnapshotAfterTheUnsafeActionsCommand()
    {
        var server = Standalone(dir.Path);
        var pairs = Sit(server, dir.Path, ("tom", 17));
        var player = AccountTestPlayers.AddPlaying(server, "sam");

        server.playerManager.SendInitDataCommand(player);

        Assert.That(Global(server).Select(c => c.type),
            Is.EqualTo(new[] { CommandType.InitPlayerData, CommandType.UnsafeActions, CommandType.Sitters }));
        Assert.That(Global(server)[2].data, Is.EqualTo(SittersPayload.Write(pairs)));
    }

    [Test]
    public void AJoiner_GetsTheTableAVeteranHas()
    {
        // The table is replaced whole, so two joins at different times read the same payload as long as the table is the same.
        var server = Standalone(dir.Path);
        var pairs = Sit(server, dir.Path, ("tom", 17), ("amy", 21));

        server.playerManager.SendInitDataCommand(AccountTestPlayers.AddPlaying(server, "first"));
        server.playerManager.SendInitDataCommand(AccountTestPlayers.AddPlaying(server, "second"));

        var snapshots = Global(server).Where(c => c.type == CommandType.Sitters).Select(c => c.data).ToList();
        Assert.That(snapshots, Has.Count.EqualTo(2));
        Assert.That(snapshots[0], Is.EqualTo(snapshots[1]));
        Assert.That(SittersPayload.TryRead(snapshots[1]), Is.EqualTo(pairs));
    }

    [Test]
    public void AHostedGame_SendsNoSnapshot_ItsJoinIsAsBefore()
    {
        var server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        Sit(server, dir.Path, ("tom", 17));
        var guest = TestServers.AddPlayingPlayer(server, "guest");

        server.playerManager.SendInitDataCommand(guest);

        Assert.That(Global(server).Select(c => c.type),
            Is.EqualTo(new[] { CommandType.InitPlayerData, CommandType.UnsafeActions }));
    }

    // ---- A hosted game that loaded a save with a table ----

    [Test]
    public void AHostWhoLoadedATable_SendsOneEmptyTable_RightAfterTheInitData()
    {
        var server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        var host = server.playerManager.OnConnected(new RecordingConnection("host"));

        server.playerManager.MakeHost(host, loadedSittersTable: true);

        var global = Global(server);
        Assert.That(global.Select(c => c.type),
            Is.EqualTo(new[] { CommandType.InitPlayerData, CommandType.UnsafeActions, CommandType.Sitters }));
        Assert.That(global[2].data, Is.EqualTo(new byte[] { 0, 0, 0, 0 }));
        Assert.That(global[2].playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
        Assert.That(global[2].factionId, Is.EqualTo(ScheduledCommand.NoFaction));
    }

    [Test]
    public void AHostWhoLoadedNoTable_SendsExactlyTheTwoCommandsOfBefore()
    {
        var server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        var host = server.playerManager.OnConnected(new RecordingConnection("host"));

        server.playerManager.MakeHost(host, loadedSittersTable: false);

        Assert.That(Global(server).Select(c => c.type),
            Is.EqualTo(new[] { CommandType.InitPlayerData, CommandType.UnsafeActions }));
    }

    [Test]
    public void MakeHost_WithNoSecondArgument_IsTheOldBehaviour()
    {
        var server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];

        server.playerManager.MakeHost(server.playerManager.OnConnected(new RecordingConnection("host")));

        Assert.That(Global(server).Select(c => c.type),
            Is.EqualTo(new[] { CommandType.InitPlayerData, CommandType.UnsafeActions }));
    }

    [Test]
    public void TheHostUtil_PassesWhetherTheLoadedGameHoldsATable_ToMakeHost()
    {
        var text = string.Concat(File.ReadAllText(ClientSource.File("Networking/HostUtil.cs")).Where(c => !char.IsWhiteSpace(c)));

        Assert.That(text, Does.Contain("MakeHost(player,Multiplayer.game?.gameComp?.sitters"));
        Assert.That(text, Does.Contain("{Count:>0}"));
    }
}
