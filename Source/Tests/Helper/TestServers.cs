using Multiplayer.Common;

namespace Tests;

public static class TestServers
{
    private static ServerSettings Settings() => new() { gameName = "Test", direct = false, lan = false };

    // Standalone server set as MultiplayerServer.instance; persistence in dataDir when given.
    public static MultiplayerServer Standalone(string? dataDir = null)
    {
        var server = MultiplayerServer.instance = new MultiplayerServer(Settings())
        {
            IsStandaloneServer = true
        };
        if (dataDir != null)
            server.persistence = new StandalonePersistence(dataDir);
        return server;
    }

    // Hosted server set as MultiplayerServer.instance, with hostUsername set.
    public static MultiplayerServer Hosted(string hostUsername)
    {
        var server = MultiplayerServer.instance = new MultiplayerServer(Settings());
        server.hostUsername = hostUsername;
        return server;
    }

    // Connected, joined, status Playing, connection in ServerPlaying, RecordingConnection with this username.
    public static ServerPlayer AddPlayingPlayer(MultiplayerServer server, string username)
    {
        var player = server.playerManager.OnConnected(new RecordingConnection(username));
        player.hasJoined = true;
        player.status = PlayerStatus.Playing;
        player.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        return player;
    }

    // As the two-argument helper, then sets the identity of the login.
    public static ServerPlayer AddPlayingPlayer(MultiplayerServer server, string username, bool verified, bool admin)
    {
        var player = AddPlayingPlayer(server, username);
        player.Identity = new PlayerIdentity(username, verified, admin);
        return player;
    }

    // Connected through PlayerManager.OnConnected with a RecordingConnection whose username is null.
    public static ServerPlayer AddUnauthenticated(MultiplayerServer server) =>
        server.playerManager.OnConnected(new RecordingConnection(null!));
}
