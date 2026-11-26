using System.Net;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.LimitFixtures;

namespace Tests;

/// Final sweep H-2: connections that have not logged in must not lock the friends out. Through playit every player
/// arrives from one source address (docs/hosting-unraid.md), so no limit here may single out an address.
[TestFixture]
[NonParallelizable]
public class ConnectionLimitsTest
{
    private const int T = MultiplayerServer.NetTicksPerSecond;
    private static readonly IPAddress TunnelAddress = IPAddress.Parse(Tunnel);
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

    [Test]
    public void IdleConnections_DoNotTakePlayerSlots()
    {
        var server = Started(maxPlayers: 2);
        Connect(server);
        Connect(server);

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
    }

    [Test]
    public void LoggedInPlayers_FillTheSlots()
    {
        var server = Started(maxPlayers: 2);
        Playing(server, "alice");
        Playing(server, "bob");

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.ServerFull));
    }

    [Test]
    public void LoginPastMaxPlayers_IsRefusedAsServerFull()
    {
        var server = Started(maxPlayers: 1);
        Playing(server, "alice");
        var bob = Login(server, "bob");

        Assert.That(Conn(bob).CloseReason, Is.EqualTo(MpDisconnectReason.ServerFull));
        Assert.That(server.playerManager.Players, Does.Not.Contain(bob));
    }

    [Test]
    public void FriendsBehindOneAddress_ConnectTogether()
    {
        var server = Started(maxPlayers: 16);

        for (var i = 0; i < 8; i++)
            Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null, $"connection {i + 1}");
    }

    [Test]
    public void ConnectionsFromOneAddress_RefillEachSecond()
    {
        var server = Started(maxPlayers: 100);
        for (var i = 0; i < PlayerManager.ConnectBurst; i++)
            Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.Throttled));

        Seconds(server, 1);
        for (var i = 0; i < PlayerManager.ConnectsPerSecond; i++)
            Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.Throttled));
    }

    [Test]
    public void FullWaitingRoom_ClosesTheConnectionThatWaitedLongest()
    {
        var server = Started(maxPlayers: 8);
        var waiting = Enumerable.Range(0, PlayerManager.MaxPendingConnections).Select(_ => Connect(server)).ToList();
        for (var i = 0; i < waiting.Count; i++)
            waiting[i].connectedAtNetTimer = -(100 - i) * T;

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.Players, Does.Not.Contain(waiting[0]));
        Assert.That(server.playerManager.Players, Is.SupersetOf(waiting.Skip(1)));
        Assert.That(lines, Has.Some.Contains($"its address held {PlayerManager.MaxPendingConnections} of them"));
    }

    [Test]
    public void FullWaitingRoomOfNewConnections_RefusesWithThrottled()
    {
        var server = Started(maxPlayers: 100);
        for (var i = 0; i < PlayerManager.MaxPendingConnections; i++)
            Connect(server);

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.Throttled));
        Assert.That(server.playerManager.Players, Has.Count.EqualTo(PlayerManager.MaxPendingConnections));
    }

    private static ServerPlayer AtTheLoginWindow(MultiplayerServer server, int waitedSeconds)
    {
        var player = Connect(server);
        Send(player, ClientProtocolPacket.Current());
        player.connectedAtNetTimer = -waitedSeconds * T;
        return player;
    }

    [Test]
    public void FriendAtTheLoginWindow_IsNotClosedForANewConnection()
    {
        // A friend may take tens of seconds to type a password. A stranger who floods new connections must not close
        // their connection.
        var server = Started(maxPlayers: 100);
        var typing = Enumerable.Range(0, PlayerManager.MaxPendingConnections)
            .Select(i => AtTheLoginWindow(server, i % PlayerManager.LoginWindowGraceSeconds)).ToList();

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.Throttled));
        Assert.That(server.playerManager.Players, Is.EquivalentTo(typing));
    }

    [Test]
    public void SilentConnection_IsClosedBeforeOneAtTheLoginWindow()
    {
        var server = Started(maxPlayers: 100);
        var typing = Enumerable.Range(0, PlayerManager.MaxPendingConnections - 1)
            .Select(i => AtTheLoginWindow(server, PlayerManager.LoginWindowGraceSeconds + i)).ToList();
        var silent = Connect(server);
        silent.connectedAtNetTimer = -5 * T;

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.Players, Is.EquivalentTo(typing));
    }

    [Test]
    public void FriendBehindTheTunnel_GetsInWhileAStrangerChurnsConnections()
    {
        // The stranger opens silent connections as fast as the address limit allows, from the friends' own address.
        var server = Started(maxPlayers: 8, password: "pw");
        ServerPlayer? friend = null;
        for (var s = 0; s < 40; s++)
        {
            for (var i = 0; i < PlayerManager.ConnectsPerSecond - 1; i++)
                if (server.playerManager.OnPreConnect(TunnelAddress) == null)
                    Connect(server);

            if (s == 10)
            {
                Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null, "the friend's connection");
                friend = Connect(server);
                Send(friend, ClientProtocolPacket.Current());
            }

            Seconds(server, 1);
        }

        Assert.That(server.playerManager.Players, Does.Contain(friend), "the friend is still at the login window");
        Send(friend!, new ClientUsernamePacket("alice", "pw"));
        Assert.That(friend!.conn.username, Is.EqualTo("alice"));
    }

    // A stranger opens connections that all send the protocol packet, for four minutes. A friend connects after three
    // minutes and types the password for 40 seconds.
    private static ServerPlayer? FriendTypesWhileAStrangerFloods(MultiplayerServer server, string strangerAddress,
        int strangerTriesPerSecond)
    {
        ServerPlayer? friend = null;
        for (var s = 0; s < 240; s++)
        {
            for (var i = 0; i < strangerTriesPerSecond; i++)
                if (server.playerManager.OnPreConnect(IPAddress.Parse(strangerAddress)) == null)
                    Send(Connect(server, strangerAddress), ClientProtocolPacket.Current());

            if (s == 200)
            {
                Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null, "the friend's connection");
                friend = Connect(server);
                Send(friend, ClientProtocolPacket.Current());
            }

            Seconds(server, 1);
        }

        Assert.That(server.playerManager.Players, Does.Contain(friend), "the friend is still at the login window");
        Send(friend!, new ClientUsernamePacket("alice", "pw"));
        return friend;
    }

    [Test]
    public void FriendGetsIn_WhileAStrangerOnTheTunnelOpensConnectionsThatSpeakTheProtocol()
    {
        var server = Started(maxPlayers: 8, password: "pw");

        var friend = FriendTypesWhileAStrangerFloods(server, Tunnel, PlayerManager.ConnectsPerSecond - 1);

        Assert.That(friend!.conn.username, Is.EqualTo("alice"));
    }

    [Test]
    public void FriendGetsIn_WhileAStrangerOnAnotherAddressOpensConnectionsThatSpeakTheProtocol()
    {
        var server = Started(maxPlayers: 8, password: "pw");

        var friend = FriendTypesWhileAStrangerFloods(server, "198.51.100.9", 100);

        Assert.That(friend!.conn.username, Is.EqualTo("alice"));
    }

    [Test]
    public void ManyAddressesAtOnce_DoNotKeepTheTunnelOut()
    {
        // No limit counts all addresses together, so strangers on other addresses cannot use one up.
        var server = Started(maxPlayers: 100);
        for (var i = 0; i < 1000; i++)
            server.playerManager.OnPreConnect(IPAddress.Parse($"198.51.{i / 256}.{i % 256}"));

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
    }

    [Test]
    public void FullAddressTable_StillAdmitsANewAddress()
    {
        var server = Started(maxPlayers: 100);
        for (var i = 0; i < PlayerManager.MaxConnectSources; i++)
            server.playerManager.OnPreConnect(IPAddress.Parse($"10.{i / 256 % 256}.{i % 256}.1"));

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
    }

    [Test]
    public void FullAddressTable_DropsTheEntryAddedFirst()
    {
        // The table drops entries in the order they came, which costs the same however full it is.
        var server = Started(maxPlayers: 100);
        var first = IPAddress.Parse("192.0.2.1");
        for (var i = 0; i < PlayerManager.ConnectBurst; i++)
            server.playerManager.OnPreConnect(first);
        Assert.That(server.playerManager.OnPreConnect(first), Is.EqualTo(MpDisconnectReason.Throttled));

        for (var i = 1; i < PlayerManager.MaxConnectSources; i++)
            server.playerManager.OnPreConnect(IPAddress.Parse($"10.{i / 256 % 256}.{i % 256}.1"));
        server.playerManager.OnPreConnect(TunnelAddress);

        Assert.That(server.playerManager.OnPreConnect(first), Is.Null, "its entry was the first to go");
    }

    [Test]
    public void UnderPressure_AnAddressWithALoggedInPlayerLosesALast()
    {
        // A group on direct connections: bob plays, and three friends from bob's address wait at the login window.
        // Strangers flood from many addresses, one connection each.
        var server = Started(maxPlayers: 100);
        const string group = "192.0.2.50";
        Playing(server, "bob", group);
        var waiting = Enumerable.Range(0, 3).Select(_ =>
        {
            var p = Connect(server, group);
            Send(p, ClientProtocolPacket.Current());
            p.connectedAtNetTimer = -(PlayerManager.LoginWindowGraceSeconds + 100) * T;
            return p;
        }).ToList();
        for (var i = 3; i < PlayerManager.MaxPendingConnections; i++)
        {
            var p = Connect(server, $"198.51.{i / 256}.{i % 256}");
            Send(p, ClientProtocolPacket.Current());
            p.connectedAtNetTimer = -(PlayerManager.LoginWindowGraceSeconds + 1) * T;
        }

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.Players, Is.SupersetOf(waiting));
    }

    [Test]
    public void RefusedConnection_SpendsNoneOfTheAddressesConnections()
    {
        // The room is full of friends at the login window, none old enough to close.
        var server = Started(maxPlayers: 100);
        var typing = Enumerable.Range(0, PlayerManager.MaxPendingConnections)
            .Select(i => AtTheLoginWindow(server, i % PlayerManager.LoginWindowGraceSeconds)).ToList();
        for (var i = 0; i < PlayerManager.ConnectBurst; i++)
            Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.Throttled));

        // One of them has now waited long enough, so the next connection may take its place.
        typing[0].connectedAtNetTimer = -(PlayerManager.LoginWindowGraceSeconds + 1) * T;

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
    }

    [Test]
    public void FriendKeepsTheirPlaceForTheGrace_WhileManyAddressesFlood()
    {
        // Strangers open connections that speak the protocol, each from a new address, and alice joins through the
        // tunnel and types for the whole grace.
        var server = Started(maxPlayers: 8, password: "pw");
        ServerPlayer? alice = null;
        for (var s = 0; s < 240; s++)
        {
            for (var i = 0; i < 15; i++)
            {
                var address = $"198.{51 + s / 200}.{s % 200}.{i}";
                if (server.playerManager.OnPreConnect(IPAddress.Parse(address)) == null)
                    Send(Connect(server, address), ClientProtocolPacket.Current());
            }

            if (s == 200)
            {
                Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null, "alice's connection");
                alice = Connect(server);
                Send(alice, ClientProtocolPacket.Current());
            }

            if (s == 200 + PlayerManager.LoginWindowGraceSeconds) break;
            Seconds(server, 1);
        }

        Assert.That(server.playerManager.Players, Does.Contain(alice), "alice is still at the login window");
        Send(alice!, new ClientUsernamePacket("alice", "pw"));
        Assert.That(alice!.conn.username, Is.EqualTo("alice"));
    }

    [Test]
    public void UnderPressure_TheAddressHoldingMostWaitingConnectionsLosesOne()
    {
        var server = Started(maxPlayers: 100);
        var friend = AtTheLoginWindow(server, PlayerManager.LoginWindowGraceSeconds + 100);
        for (var i = 1; i < PlayerManager.MaxPendingConnections; i++)
        {
            var p = Connect(server, "198.51.100.9");
            Send(p, ClientProtocolPacket.Current());
            p.connectedAtNetTimer = -(PlayerManager.LoginWindowGraceSeconds + i % 50) * T;
        }

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.Players, Does.Contain(friend), "the friend waited longest, alone on their address");
    }

    [Test]
    public void LoginWindowConnectionPastTheGrace_CanBeClosed()
    {
        var server = Started(maxPlayers: 100);
        var stale = Enumerable.Range(0, PlayerManager.MaxPendingConnections)
            .Select(i => AtTheLoginWindow(server, PlayerManager.LoginWindowGraceSeconds + i)).ToList();

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.Null);
        Assert.That(server.playerManager.Players, Does.Not.Contain(stale[^1]), "the one that waited longest");
        Assert.That(server.playerManager.Players, Has.Count.EqualTo(PlayerManager.MaxPendingConnections - 1));
    }

    [Test]
    public void ConnectionThatNeverSpeaks_IsDroppedAfter20Seconds()
    {
        var server = Started();
        var silent = Connect(server);

        server.playerManager.DropUnauthenticated(silent.connectedAtNetTimer + 20 * T - 1);
        Assert.That(server.playerManager.Players, Does.Contain(silent));

        server.playerManager.DropUnauthenticated(silent.connectedAtNetTimer + 20 * T);
        Assert.That(server.playerManager.Players, Does.Not.Contain(silent));
    }

    [Test]
    public void ConnectionAtTheLoginWindow_IsKeptForThreeMinutes()
    {
        var server = Started(password: "pw");
        var typing = Connect(server);
        Send(typing, ClientProtocolPacket.Current());

        server.playerManager.DropUnauthenticated(typing.connectedAtNetTimer + 20 * T);
        server.playerManager.DropUnauthenticated(typing.connectedAtNetTimer + 180 * T - 1);
        Assert.That(server.playerManager.Players, Does.Contain(typing));

        server.playerManager.DropUnauthenticated(typing.connectedAtNetTimer + 180 * T);
        Assert.That(server.playerManager.Players, Does.Not.Contain(typing));
    }

    [Test]
    public void JoinerStuckAfterTheLogin_IsDroppedAfterFiveMinutes()
    {
        var server = Started();
        var joiner = Login(server, "bob");
        Assert.That(joiner.conn.State, Is.EqualTo(ConnectionStateEnum.ServerJoining));
        // The connection opened well before the login; the deadline counts from the login.
        joiner.connectedAtNetTimer = -100 * T;

        server.playerManager.DropUnauthenticated(joiner.loggedInAtNetTimer + 300 * T - 1);
        Assert.That(server.playerManager.Players, Does.Contain(joiner));

        server.playerManager.DropUnauthenticated(joiner.loggedInAtNetTimer + 300 * T);
        Assert.That(server.playerManager.Players, Does.Not.Contain(joiner));
        Assert.That(lines, Has.Some.Contains("still joining"));
    }

    [Test]
    public void HostedGame_CountsEveryConnection()
    {
        var server = TestServers.Hosted("host");
        server.settings.maxPlayers = 1;
        server.worldData.savedGame = [1];
        server.running = true;
        TestServers.AddUnauthenticated(server);

        Assert.That(server.playerManager.OnPreConnect(TunnelAddress), Is.EqualTo(MpDisconnectReason.ServerFull));
    }

    [Test]
    public void DroppedConnections_AreLoggedAFewTimesAMinute()
    {
        var server = Started(maxPlayers: 100);
        for (var i = 0; i < 40; i++)
            Connect(server).connectedAtNetTimer = -30 * T;

        server.playerManager.DropUnauthenticated(0);

        Assert.That(server.playerManager.Players, Is.Empty);
        Assert.That(lines.Count(l => l.Contains("no login within")), Is.LessThanOrEqualTo(10));
    }
}
