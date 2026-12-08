using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// SEC1 N2, lane S review I-2: a hosted game has no command gate (CommandGate runs on a standalone server only), so a
/// guest's forged InitPlayerData reached every client and gave the guest dev mode, and with it the debug-only unsafe
/// actions ("DEV: Launch instantly", "Dev activate"). A hosted game now drops the types only the server sends, as G1
/// does on a standalone server.
/// </summary>
[TestFixture]
public class HostedServerOnlyCommandTest
{
    private MultiplayerServer server = null!;
    private ServerPlayer guest = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.SetInitData(new ServerInitData([], false, "1.6", new HashSet<int>(), new HashSet<int>(),
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), new Dictionary<string, DefInfo>()));
        guest = TestServers.AddPlayingPlayer(server, "guest");
        logs.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Send(CommandType type, params byte[] data) =>
        ((ServerPlayingState)guest.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(type, ScheduledCommand.Global, data));

    private int Stored() => server.worldData.mapCmds.Values.Sum(l => l.Count);

    [Test]
    public void AGuestsInitPlayerData_IsDropped_SoNoGuestGivesThemselfDevMode()
    {
        // player id 7, canUseDevMode true
        Send(CommandType.InitPlayerData, 7, 0, 0, 0, 1);

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Stored(), Is.Zero);
    }

    [TestCase(CommandType.PauseAll)]
    [TestCase(CommandType.CreateJoinPoint)]
    [TestCase(CommandType.UnsafeActions)]
    [TestCase(CommandType.Sitters)]
    public void AGuestsOtherServerOnlyTypes_AreDropped(CommandType type)
    {
        Send(type);

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Stored(), Is.Zero);
    }

    [Test]
    public void TheRefusal_IsLoggedOncePerPlayer()
    {
        Send(CommandType.InitPlayerData, 7, 0, 0, 0, 1);
        Send(CommandType.PauseAll);

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Command policy: dropped InitPlayerData from guest: only the server sends this command. " +
            "Later refusals for this player are not logged."
        }));
    }

    [Test]
    public void AGuestsSyncCommand_StillPasses()
    {
        Send(CommandType.Sync, 0, 0, 0, 0);

        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
        Assert.That(Stored(), Is.EqualTo(1));
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void TheServerOnlyList_IsTheGatesList()
    {
        var serverOnly = Enum.GetValues<CommandType>().Where(CommandGate.IsServerOnly).ToList();

        Assert.That(serverOnly, Is.EquivalentTo(new[]
            {
                CommandType.PauseAll, CommandType.CreateJoinPoint, CommandType.InitPlayerData,
                CommandType.UnsafeActions, CommandType.Sitters
            }));
    }
}
