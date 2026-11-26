using Multiplayer.Common;

namespace Tests;

public static class AccountTestPlayers
{
    /// Connected through PlayerManager.OnConnected, joined, status Playing, state ServerPlaying, identity set.
    public static ServerPlayer AddPlaying(MultiplayerServer server, string name, bool verified = true,
        bool admin = false)
    {
        var player = server.playerManager.OnConnected(new CapturingConnection(name));
        player.hasJoined = true;
        player.status = PlayerStatus.Playing;
        player.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        player.Identity = new PlayerIdentity(name, verified, admin);
        return player;
    }

    /// Connected, identity set, state left in ServerJoining (not joined, not playing).
    public static ServerPlayer AddJoining(MultiplayerServer server, string name, bool verified = true)
    {
        var player = server.playerManager.OnConnected(new CapturingConnection(name));
        player.conn.ChangeState(ConnectionStateEnum.ServerJoining);
        player.Identity = new PlayerIdentity(name, verified, false);
        return player;
    }

    public static CapturingConnection Conn(ServerPlayer player) => (CapturingConnection)player.conn;
}
