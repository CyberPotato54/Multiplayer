using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Plan 4, Task 5: the command gate (rules G1, G3, G4), the map id share per account (rule G2) and live maps.
[TestFixture]
public class CommandGateTest
{
    private string tempDir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, anna = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-gate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        server.gameTimer = 100;
        LagFixtures.Attach(server);

        alice = AccountTestPlayers.AddPlaying(server, "alice");
        anna = AccountTestPlayers.AddPlaying(server, "anna", admin: true);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    private static void Send(ServerPlayer p, CommandType type, int mapId, params byte[] data) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(new ClientCommandPacket(type, mapId, data));

    private static void Designator(ServerPlayer p, int mapId) => Send(p, CommandType.Designator, mapId, 1);

    private int Stored() => server.worldData.mapCmds.Values.Sum(l => l.Count);

    private int NewIds() =>
        server.worldData.mapCmds.Keys.Count(k => k >= 0 && !server.worldData.mapData.ContainsKey(k));

    private void Complete(ServerPlayer issuer)
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: issuer), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, issuer);
    }

    private static int R38Count(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).ChatMessages.Count(m => m.StartsWith("The server takes no more new maps"));

    private static int CommandsSentTo(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).Sent.Count(x => x.Id == Packets.Server_Command);

    [TestCase(CommandType.PauseAll)]
    [TestCase(CommandType.CreateJoinPoint)]
    [TestCase(CommandType.InitPlayerData)]
    [TestCase(CommandType.UnsafeActions)]
    [TestCase(CommandType.Sitters)]
    public void G1_ServerOnlyTypes_AreDropped(CommandType type)
    {
        Send(alice, type, ScheduledCommand.Global);

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Stored(), Is.Zero);
        Assert.That(logs, Does.Contain($"Command policy: dropped {type} from alice: only the server sends this command."));
    }

    [TestCase((CommandType)12, 12)]
    [TestCase((CommandType)200, 200)]
    public void G1_UndefinedType_IsDropped(CommandType type, int number)
    {
        Send(alice, type, 12345, 1, 2, 3);

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Stored(), Is.Zero);
        Assert.That(CommandsSentTo(anna), Is.Zero);
        Assert.That(logs, Does.Contain(
            $"Command policy: dropped {number} from alice: the command type {number} is unknown."));
    }

    [Test]
    public void G1_ClientTypes_PassTheGate()
    {
        var gate = server.lagPolicy!.Gate;
        foreach (var (type, data) in new (CommandType, byte[])[]
                 {
                     (CommandType.Sync, [0, 0, 0, 0]), (CommandType.DebugTools, [1]), (CommandType.Designator, [1]),
                     (CommandType.MapTimeSpeed, [1]), (CommandType.GlobalTimeSpeed, [1]),
                     (CommandType.TimeSpeedVote, [1, 0, 0, 0, 0]), (CommandType.PlayerCount, [0, 0, 0, 0, 0, 0, 0, 0])
                 })
            Assert.That(gate.Admit(alice, type, ScheduledCommand.Global, data, out var reason), Is.True,
                $"{type}: {reason}");
        Assert.That(logs.Where(l => l.StartsWith("Command policy")), Is.Empty);
    }

    [Test]
    public void G2_OneAccount_GetsFourNewIds()
    {
        for (var id = 100; id < 111; id++)
            Designator(alice, id);

        Assert.That(server.commands.SentCmds, Is.EqualTo(CommandHandler.MaxNewMapIdsPerAccount));
        Assert.That(NewIds(), Is.EqualTo(CommandHandler.MaxNewMapIdsPerAccount));
        Assert.That(CommandsSentTo(anna), Is.EqualTo(CommandHandler.MaxNewMapIdsPerAccount));
    }

    [Test]
    public void G2_FourAccounts_FillTheBudget_AFifthGetsNone()
    {
        var players = Enumerable.Range(0, 5)
            .Select(i => AccountTestPlayers.AddPlaying(server, $"p{i}")).ToList();
        for (var i = 0; i < 5; i++)
            for (var id = 100 + i * 10; id < 110 + i * 10; id++)
                Designator(players[i], id);

        Assert.That(NewIds(), Is.EqualTo(CommandHandler.MaxUnsavedMapIds));
        Assert.That(server.commands.SentCmds, Is.EqualTo(CommandHandler.MaxUnsavedMapIds));
        Assert.That(server.worldData.mapCmds.Keys.Where(k => k >= 140), Is.Empty);
    }

    [Test]
    public void G2_AJoinPoint_ResetsTheShare()
    {
        for (var id = 100; id < 110; id++)
            Designator(alice, id);
        Complete(anna);
        var sent = server.commands.SentCmds;

        for (var id = 200; id < 210; id++)
            Designator(alice, id);

        Assert.That(server.commands.SentCmds, Is.EqualTo(sent + CommandHandler.MaxNewMapIdsPerAccount));
    }

    [Test]
    public void G2_TwoJoinPointsAtOneTick_ResetTheShareTwice()
    {
        for (var id = 100; id < 110; id++)
            Designator(alice, id);
        Complete(anna);
        for (var id = 200; id < 210; id++)
            Designator(alice, id);
        Complete(anna); // gameTimer has not moved
        var sent = server.commands.SentCmds;

        for (var id = 300; id < 310; id++)
            Designator(alice, id);

        Assert.That(server.commands.SentCmds, Is.EqualTo(sent + CommandHandler.MaxNewMapIdsPerAccount));
    }

    [Test]
    public void G2_Refusal_SendsR38OncePerJoinPointInterval()
    {
        for (var id = 100; id < 107; id++)
            Designator(alice, id);

        Assert.That(R38Count(alice), Is.EqualTo(1));
        Assert.That(AccountTestPlayers.Conn(alice).ChatMessages, Does.Contain(
            "The server takes no more new maps until the next join point, so your commands for map 104 are dropped. " +
            "An admin can make a join point now with /joinpoint."));

        Complete(anna);
        for (var id = 200; id < 205; id++)
            Designator(alice, id);

        Assert.That(R38Count(alice), Is.EqualTo(2));
    }

    [Test]
    public void G2_FirstCommandForANewId_LogsL424Once()
    {
        using var detail = new DetailCapture();

        Designator(alice, 100);
        Designator(alice, 100);

        Assert.That(detail.Lines.Count(l => l ==
            "Command policy: alice sent the first command for map 100, which the last join point does not hold."),
            Is.EqualTo(1));
    }

    [Test]
    public void G3_ResetVote_FromAPlayer_IsDropped_FromAnAdmin_Passes()
    {
        foreach (var vote in new[] { TimeVote.ResetTickable, TimeVote.ResetGlobal })
        {
            Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)vote, 0, 0, 0, 0);
            Assert.That(server.commands.SentCmds, Is.Zero);
        }

        Assert.That(logs, Does.Contain(
            "Command policy: dropped TimeSpeedVote from alice: only an admin resets time votes."));

        Send(anna, CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)TimeVote.ResetGlobal, 0, 0, 0, 0);

        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
    }

    [TestCase(CommandType.MapTimeSpeed, 3)]
    [TestCase(CommandType.GlobalTimeSpeed, ScheduledCommand.Global)]
    public void G4_TimeSpeed_ValuesAndLengths(CommandType type, int mapId)
    {
        Send(alice, type, mapId, 0);
        Send(alice, type, mapId, 4);
        Assert.That(server.commands.SentCmds, Is.EqualTo(2));

        Send(alice, type, mapId, 5);
        Send(alice, type, mapId, 255);
        Send(alice, type, mapId);
        Send(alice, type, mapId, 1, 1);

        Assert.That(server.commands.SentCmds, Is.EqualTo(2));
        Assert.That(logs, Does.Contain($"Command policy: dropped {type} from alice: the speed value 5 is out of range."));
    }

    [Test]
    public void G4_Vote_ValuesAndLengths()
    {
        Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, 0, 0, 0, 0, 0);
        Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, 6, 0, 0, 0, 0);
        Assert.That(server.commands.SentCmds, Is.EqualTo(2));

        Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, 9, 0, 0, 0, 0);
        Send(anna, CommandType.TimeSpeedVote, ScheduledCommand.Global, 9, 0, 0, 0, 0);
        Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, 1, 0, 0, 0);
        Send(alice, CommandType.TimeSpeedVote, ScheduledCommand.Global, 1, 0, 0, 0, 0, 0);

        Assert.That(server.commands.SentCmds, Is.EqualTo(2));
        Assert.That(logs, Does.Contain(
            "Command policy: dropped TimeSpeedVote from anna: the vote value 9 is out of range."));
    }

    [Test]
    public void DroppedCommand_IsNotInMapCmds()
    {
        Send(alice, CommandType.PauseAll, ScheduledCommand.Global);
        Send(alice, CommandType.MapTimeSpeed, 3, 9);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
    }

    [Test]
    public void RefusalLog_AtMostOncePerTenSeconds()
    {
        for (var i = 0; i < 5; i++)
            Send(alice, CommandType.PauseAll, ScheduledCommand.Global);
        Assert.That(logs.Count(l => l.StartsWith("Command policy: dropped")), Is.EqualTo(1));

        for (var i = 0; i < 10; i++)
            server.RaiseEverySecond();
        Send(alice, CommandType.PauseAll, ScheduledCommand.Global);

        Assert.That(logs.Count(l => l.StartsWith("Command policy: dropped")), Is.EqualTo(2));
    }

    [Test]
    public void Hosted_ForwardsTheClientTypesAsToday()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        Send(guest, CommandType.MapTimeSpeed, 3, 1, 1);
        Send(guest, CommandType.TimeSpeedVote, ScheduledCommand.Global, 9, 0, 0, 0, 0);

        Assert.That(hosted.commands.SentCmds, Is.EqualTo(2));

        // A type only the server sends is dropped in a hosted game too (SEC1 N2, HostedServerOnlyCommandTest).
        Send(guest, CommandType.PauseAll, ScheduledCommand.Global);
        Assert.That(hosted.commands.SentCmds, Is.EqualTo(2));
    }

    [Test]
    public void IsLiveMap_MapDataIsLive() =>
        Assert.That(server.lagPolicy!.Gate.IsLiveMap(3), Is.True);

    [Test]
    public void IsLiveMap_ServerCommandAlone_IsNotLive()
    {
        server.commands.Send(CommandType.MapTimeSpeed, ScheduledCommand.NoFaction, 50, [0]);

        var gate = server.lagPolicy!.Gate;
        Assert.That(gate.IsKnownMap(50), Is.True);
        Assert.That(gate.IsLiveMap(50), Is.False);
    }

    [Test]
    public void IsLiveMap_PlayerCommand_IsLive_AlsoAfterALoad()
    {
        Designator(alice, 60);
        Assert.That(server.lagPolicy!.Gate.IsLiveMap(60), Is.True);
        Assert.That(server.PersistCommandLog("stop"), Is.True);

        var other = TestServers.Standalone(tempDir);
        LagFixtures.Attach(other);
        other.persistence!.LoadInto(other);

        Assert.That(other.lagPolicy!.Gate.IsLiveMap(60), Is.True);
    }

    [Test]
    public void IsLiveMap_AfterAJoinPoint_OldIdIsNotLive()
    {
        Designator(alice, 60);
        var gate = server.lagPolicy!.Gate;
        Assert.That(gate.IsLiveMap(60), Is.True);

        Complete(anna);

        Assert.That(gate.IsLiveMap(60), Is.False);
    }
}
