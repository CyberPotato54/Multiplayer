using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

// Drift healing: the command gate drops a held player's orders until the reload.
[TestFixture]
public class DriftHealGateTest
{
    private string tempDir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-driftgate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        server = TestServers.Standalone(tempDir);
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        server.gameTimer = 100;
        LagFixtures.Attach(server);

        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        carol = AccountTestPlayers.AddPlaying(server, "carol");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    private void Drift(ServerPlayer p, int tick = 30)
    {
        Send(alice, Opinion(tick));
        Send(p, Opinion(tick, world: 2));
    }

    private bool Admit(ServerPlayer p, CommandType type, out string reason, params byte[] data) =>
        server.lagPolicy!.Gate.Admit(p, type, 3, data, out reason);

    private static void SendCommand(ServerPlayer p, CommandType type, int mapId, params byte[] data) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(new ClientCommandPacket(type, mapId, data));

    private static int Notices(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).ChatMessages.Count(m => m == DriftHealTexts.HoldNotice);

    private int HoldLogs() => logs.Count(l => l.Contains(DriftHealTexts.ReasonHeld));

    [TestCase(CommandType.Sync, new byte[] { 0, 0, 0, 0 })]
    [TestCase(CommandType.Designator, new byte[] { 1 })]
    [TestCase(CommandType.DebugTools, new byte[] { 1 })]
    public void HeldPlayer_SyncDesignatorAndDebugToolsAreDropped(CommandType type, byte[] data)
    {
        Drift(bob);

        Assert.That(Admit(bob, type, out var reason, data), Is.False);
        Assert.That(reason, Is.EqualTo(DriftHealTexts.ReasonHeld));
    }

    [Test]
    public void HeldPlayer_SmallCommandsStillPass()
    {
        Drift(bob);

        Assert.That(Admit(bob, CommandType.MapTimeSpeed, out var r1, 1), Is.True, r1);
        Assert.That(Admit(bob, CommandType.GlobalTimeSpeed, out var r2, 1), Is.True, r2);
        Assert.That(Admit(bob, CommandType.TimeSpeedVote, out var r3, 1, 0, 0, 0, 0), Is.True, r3);
        Assert.That(Admit(bob, CommandType.PlayerCount, out var r4, 0, 0, 0, 0, 0, 0, 0, 0), Is.True, r4);
    }

    [Test]
    public void OtherPlayers_AreNotAffected()
    {
        Drift(bob);

        Assert.That(Admit(carol, CommandType.Sync, out var reason, 0, 0, 0, 0), Is.True, reason);
        Assert.That(Admit(alice, CommandType.Sync, out reason, 0, 0, 0, 0), Is.True, reason);
    }

    [Test]
    public void ReleasedPlayer_IsAdmittedAgain()
    {
        Drift(bob);
        Assert.That(Admit(bob, CommandType.Sync, out _, 0, 0, 0, 0), Is.False);

        server.syncMonitor.Forget(bob);

        Assert.That(Admit(bob, CommandType.Sync, out var reason, 0, 0, 0, 0), Is.True, reason);
    }

    [Test]
    public void TheReference_IsNeverDropped()
    {
        Drift(bob);

        Assert.That(server.driftHealer.IsHeld(alice), Is.False);
        Assert.That(Admit(alice, CommandType.Designator, out var reason, 1), Is.True, reason);
    }

    [Test]
    public void HeldPlayer_GetsOneNoticePerTenSeconds()
    {
        Drift(bob);

        Admit(bob, CommandType.Sync, out _, 0, 0, 0, 0);
        Admit(bob, CommandType.Designator, out _, 1);

        Assert.That(Notices(bob), Is.EqualTo(1));
        Assert.That(HoldLogs(), Is.EqualTo(1));
        Assert.That(logs, Has.Some.StartWith("Command policy: dropped Sync from bob: "));

        for (var i = 0; i < CommandGate.RefusalLogSeconds; i++)
            server.RaiseEverySecond();
        Admit(bob, CommandType.Sync, out _, 0, 0, 0, 0);

        Assert.That(Notices(bob), Is.EqualTo(2));
        Assert.That(HoldLogs(), Is.EqualTo(2));
    }

    [Test]
    public void DroppedOrder_IsNeverStamped()
    {
        Drift(bob);
        var before = server.commands.SentCmds;

        SendCommand(bob, CommandType.Designator, 3, 1);
        SendCommand(bob, CommandType.Sync, 3, 0, 0, 0, 0);
        Assert.That(server.commands.SentCmds, Is.EqualTo(before));
        Assert.That(server.worldData.mapCmds[3], Is.Empty);

        SendCommand(carol, CommandType.Designator, 3, 1);
        Assert.That(server.commands.SentCmds, Is.EqualTo(before + 1));
    }

    [Test]
    public void HealOff_NoOrderIsDropped()
    {
        server.standaloneSettings = new StandaloneSettings { Desync = new DesyncSettings { Heal = false } };

        Drift(bob);

        Assert.That(Admit(bob, CommandType.Sync, out var reason, 0, 0, 0, 0), Is.True, reason);
    }

    // A hosted game has no standalone monitor and no gate: DriftHealer.Enabled needs IsStandaloneServer, and the
    // opinion handler of a hosted server never calls the monitor.
    [Test]
    public void Hosted_NeverHolds()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");
        hosted.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;

        Send(host, Opinion(30));
        Send(guest, Opinion(30, world: 2));
        hosted.driftHealer.OnDiverged(guest, host, 30, "Wrong random state for the world");
        hosted.RaiseEverySecond();

        Assert.That(hosted.driftHealer.Enabled, Is.False);
        Assert.That(hosted.driftHealer.IsHeld(guest), Is.False);
        var before = hosted.commands.SentCmds;
        SendCommand(guest, CommandType.Designator, 0, 1);
        Assert.That(hosted.commands.SentCmds, Is.EqualTo(before + 1));
    }

    // The hold is a deny list. Every value of the enum has a decided outcome, so a new type fails here until
    // someone decides it (and writes it in CommandGate.Admit and its G1 allow list).
    [Test]
    public void EveryCommandType_HasADecidedOutcome()
    {
        var held = new[] { CommandType.Sync, CommandType.Designator, CommandType.DebugTools };
        var passes = new[]
        {
            CommandType.PlayerCount, CommandType.MapTimeSpeed, CommandType.GlobalTimeSpeed, CommandType.TimeSpeedVote
        };
        var refusedEarlier = new[]
        {
            CommandType.PauseAll, CommandType.CreateJoinPoint, CommandType.InitPlayerData, CommandType.UnsafeActions,
            CommandType.Sitters
        };
        var data = new Dictionary<CommandType, byte[]>
        {
            [CommandType.PlayerCount] = [0, 0, 0, 0, 0, 0, 0, 0], [CommandType.MapTimeSpeed] = [1],
            [CommandType.GlobalTimeSpeed] = [1], [CommandType.TimeSpeedVote] = [1, 0, 0, 0, 0]
        };
        Drift(bob);

        foreach (var type in Enum.GetValues<CommandType>())
        {
            Assert.That(held.Concat(passes).Concat(refusedEarlier), Does.Contain(type),
                $"{type} has no decided outcome in the drift hold");
            var admitted = Admit(bob, type, out var reason, data.GetValueOrDefault(type, [1]));
            if (held.Contains(type))
                Assert.That(reason, Is.EqualTo(DriftHealTexts.ReasonHeld), type.ToString());
            else if (passes.Contains(type))
                Assert.That(admitted, Is.True, $"{type}: {reason}");
            else
                Assert.That(admitted || reason == DriftHealTexts.ReasonHeld, Is.False, type.ToString());
        }
    }
}
