using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Tests.Fuzz;

namespace Tests;

/// A server-side connection with a source address and a send queue that a test sets.
public class SourcedConnection(string? username, string? address) : FuzzConnection(username)
{
    public int Queued;
    public override string? RemoteAddress => address;
    public override int QueuedReliablePackets => Queued;
}

/// Servers and players for the tests of the connection and abuse limits. Every packet goes through
/// ServerPlayer.HandleReceive, the entry the network layer calls.
public static class LimitFixtures
{
    public const string Tunnel = "203.0.113.7";

    /// A standalone server that takes connections: it runs and holds a world.
    public static MultiplayerServer Started(int maxPlayers = 8, string? password = null)
    {
        var server = TestServers.Standalone();
        server.settings.maxPlayers = maxPlayers;
        if (password != null) TestServers.SetServerPassword(server, password);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4];
        server.worldData.mapData[0] = [5];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[0] = [];
        server.running = true;
        return server;
    }

    /// A new connection that has sent nothing yet, as OnPeerConnected leaves it.
    public static ServerPlayer Connect(MultiplayerServer server, string? address = Tunnel)
    {
        var conn = new SourcedConnection(null, address) { Capture = new List<byte[]>() };
        conn.ChangeState(ConnectionStateEnum.ServerJoining);
        return server.playerManager.OnConnected(conn);
    }

    /// Protocol and login: afterwards the player waits in Joining, or the server has closed the connection.
    public static ServerPlayer Login(MultiplayerServer server, string name, string? password = null,
        string? address = Tunnel, string? deviceKey = null, LoginIntent intent = LoginIntent.Login,
        string? newPassword = null)
    {
        var player = Connect(server, address);
        Send(player, ClientProtocolPacket.Current());
        LogIn(player, name, password, deviceKey, intent, newPassword);
        return player;
    }

    /// The login of a player whose protocol the server accepted: the name alone on a server without a password, else
    /// the start and the proof for the challenge the connection captured.
    public static void LogIn(ServerPlayer player, string name, string? password, string? deviceKey = null,
        LoginIntent intent = LoginIntent.Login, string? newPassword = null) =>
        TestLogin.LogIn(player, Conn(player).Capture!, name, password, deviceKey, intent, newPassword);

    /// A logged-in player in Playing, as AddPlayingPlayer leaves one, on a connection that counts what it is sent.
    public static ServerPlayer Playing(MultiplayerServer server, string name, string? address = Tunnel)
    {
        var conn = new SourcedConnection(name, address) { Capture = new List<byte[]>() };
        var player = server.playerManager.OnConnected(conn);
        player.hasJoined = true;
        player.status = PlayerStatus.Playing;
        player.Identity = new PlayerIdentity(name, verified: false, admin: false);
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        return player;
    }

    public static void Send<T>(ServerPlayer player, T packet, bool reliable = true) where T : struct, IPacket
    {
        var s = packet.Serialize();
        player.HandleReceive(new ByteReader([(byte)s.id, ..s.data]), reliable);
    }

    public static void Send(ServerPlayer player, Packets id, byte[] payload, bool reliable = true) =>
        player.HandleReceive(new ByteReader([(byte)id, ..payload]), reliable);

    /// Runs the server's net loop for whole seconds, as Run does.
    public static void Seconds(MultiplayerServer server, int seconds)
    {
        for (var i = 0; i < seconds * MultiplayerServer.NetTicksPerSecond; i++)
            server.TickNet();
    }

    public static SourcedConnection Conn(ServerPlayer player) => (SourcedConnection)player.conn;

    public static int Received(ServerPlayer player, Packets id) =>
        Conn(player).Capture!.Count(raw => (Packets)(raw[0] & 0x3F) == id);
}
