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

    /// A fixed secret for the tests. A server that has none gets it from SetServerPassword.
    public static readonly LoginSecret TestSecret = new(Enumerable.Range(1, LoginSecret.Length).Select(i => (byte)i).ToArray());

    private static readonly Dictionary<string, ScramVerifier> Verifiers = new();

    // Sets hasPassword and password, the fixed test secret when the server has none, and the server verifier at 50,000
    // iterations, as IdentityModule resolves a plain password. Each password and salt is derived once per test run.
    public static void SetServerPassword(MultiplayerServer server, string password)
    {
        server.settings.hasPassword = true;
        server.settings.password = password;
        server.loginSecret ??= TestSecret;
        var salt = server.loginSecret.PlainPasswordSalt();
        var key = password + "\n" + Convert.ToBase64String(salt);
        lock (Verifiers)
        {
            if (!Verifiers.TryGetValue(key, out var verifier))
                Verifiers[key] = verifier = ServerPasswordSetting.Resolve(server.settings, server.loginSecret,
                    Pbkdf2Hasher.Instance, TestLogin.Iterations)!;
            server.serverVerifier = verifier;
        }
    }
}
