using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.LimitFixtures;

namespace Tests;

/// Final sweep M-4: a logged-in player cannot exhaust the server with rejoins (each one sends the whole world) or with
/// commands and relayed packets. Normal play never reaches these limits.
[TestFixture]
[NonParallelizable]
public class PlayerTrafficLimitsTest
{
    private List<string> lines = new();

    [SetUp]
    public void SetUp()
    {
        lines = new List<string>();
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static MultiplayerServer Server()
    {
        var server = Started(maxPlayers: 8);
        LagFixtures.Attach(server);
        return server;
    }

    private static int Stored(MultiplayerServer server) => server.worldData.mapCmds[ScheduledCommand.Global].Count;

    private static void Command(ServerPlayer player, int bytes = 3) =>
        Send(player, new ClientCommandPacket(CommandType.Designator, ScheduledCommand.Global, new byte[bytes]));

    [Test]
    public void SecondRejoinWithin15Seconds_IsRefused()
    {
        var server = Server();
        var mallory = Playing(server, "mallory");

        Send(mallory, Packets.Client_RequestRejoin, []);
        Assert.That(Conn(mallory).WorldSends, Is.EqualTo(1));
        Assert.That(mallory.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));

        Send(mallory, Packets.Client_RequestRejoin, []);
        Assert.That(Conn(mallory).WorldSends, Is.EqualTo(1));
        Assert.That(mallory.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(lines, Has.Some.Contains("rejoin"));
    }

    [Test]
    public void RejoinAfter15Seconds_IsAccepted()
    {
        var server = Server();
        var bob = Playing(server, "bob");

        Send(bob, Packets.Client_RequestRejoin, []);
        Seconds(server, 15);
        Send(bob, Packets.Client_RequestRejoin, []);

        Assert.That(Conn(bob).WorldSends, Is.EqualTo(2));
        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
    }

    [Test]
    public void RejoinWhileTheLastWorldIsStillQueued_IsRefused()
    {
        var server = Server();
        var mallory = Playing(server, "mallory");
        Conn(mallory).Queued = 5000;

        Send(mallory, Packets.Client_RequestRejoin, []);

        Assert.That(Conn(mallory).WorldSends, Is.Zero);
        Assert.That(mallory.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
    }

    [Test]
    public void CommandFlood_IsCutAtTheBudget()
    {
        var server = Server();
        Playing(server, "alice");
        var mallory = Playing(server, "mallory");

        for (var i = 0; i < 2000; i++)
            Command(mallory);

        Assert.That(Stored(server), Is.InRange(1, 600));
        Assert.That(lines.Count(l => l.Contains("over the command budget")), Is.EqualTo(1));
    }

    [Test]
    public void CommandBytes_AreCutAtTheBudget()
    {
        var server = Server();
        var mallory = Playing(server, "mallory");

        for (var i = 0; i < 200; i++)
            Command(mallory, 60_000);

        Assert.That(Stored(server) * 60_000L, Is.LessThanOrEqualTo(4L << 20));
    }

    [Test]
    public void CommandBudget_RefillsEachSecond()
    {
        var server = Server();
        var bob = Playing(server, "bob");
        for (var i = 0; i < 2000; i++)
            Command(bob);
        var before = Stored(server);

        Seconds(server, 1);
        for (var i = 0; i < 2000; i++)
            Command(bob);

        Assert.That(Stored(server) - before, Is.InRange(1, 100));
    }

    [Test]
    public void BusyPlay_IsNeverCut()
    {
        // 40 commands a second for two minutes, each of 2 KiB: far more than a player clicks.
        var server = Server();
        var bob = Playing(server, "bob");

        for (var s = 0; s < 120; s++)
        {
            for (var i = 0; i < 40; i++)
                Command(bob, 2048);
            Seconds(server, 1);
        }

        Assert.That(Stored(server), Is.EqualTo(120 * 40));
    }

    [Test]
    public void ChatFlood_IsCutAtTheBudget()
    {
        var server = Server();
        var alice = Playing(server, "alice");
        var mallory = Playing(server, "mallory");

        for (var i = 0; i < 200; i++)
            Send(mallory, ClientChatPacket.Create($"spam {i}"));

        Assert.That(Received(alice, Packets.Server_Chat), Is.InRange(1, 20));
    }

    [Test]
    public void SelectedFlood_IsCutAtTheBudget()
    {
        var server = Server();
        var alice = Playing(server, "alice");
        var mallory = Playing(server, "mallory");

        for (var i = 0; i < 500; i++)
            Send(mallory, new ClientSelectedPacket { reset = true, newlySelectedIds = [i], unselectedIds = [] });

        Assert.That(Received(alice, Packets.Server_Selected), Is.InRange(1, 60));
    }

    [Test]
    public void PingFlood_IsCutAtTheBudget()
    {
        var server = Server();
        var alice = Playing(server, "alice");
        var mallory = Playing(server, "mallory");

        for (var i = 0; i < 200; i++)
            Send(mallory, new ClientPingLocPacket(0, 0, 0, i, 0, i));

        Assert.That(Received(alice, Packets.Server_PingLocation), Is.InRange(1, 20));
    }
}
