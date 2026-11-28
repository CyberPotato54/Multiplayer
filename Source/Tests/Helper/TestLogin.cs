using System.Collections.Concurrent;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// The game's side of a login for the tests that drive a server with packets: the exchange of Common with 50,000
/// iterations and a hasher that derives each password, salt and count once per test run.
public static class TestLogin
{
    public const int Iterations = 50000;

    public static readonly ICredentialHasher Hasher = new CachedHasher();

    private sealed class CachedHasher : ICredentialHasher
    {
        private readonly ConcurrentDictionary<string, byte[]> cache = new();

        public byte[] SaltedPassword(string password, byte[] salt, int iterations) =>
            (byte[])cache.GetOrAdd(password + "\n" + Convert.ToBase64String(salt) + "\n" + iterations,
                _ => Scram.SaltedPassword(password, salt, iterations)).Clone();
    }

    /// A verifier for a made-up password at 50,000 iterations.
    public static ScramVerifier Verifier(string password, byte[]? salt = null) =>
        ScramVerifier.FromSaltedPassword(Iterations, salt ??= ScramVerifier.NewSalt(),
            Hasher.SaltedPassword(password, salt, Iterations));

    /// The exchange of one login. Password is the server password of a SetPassword, the current own password of a
    /// ChangePassword, and the password typed at the login otherwise.
    public static ClientLoginExchange Exchange(string name, LoginIntent intent, LoginMode mode, string? password,
        string? newPassword = null, string? deviceKey = null, SavedKey? saved = null, int protocol = 0)
    {
        var secrets = intent switch
        {
            LoginIntent.SetPassword => new LoginSecrets(ServerPassword: password ?? "", NewPassword: newPassword,
                DeviceKey: deviceKey),
            LoginIntent.ChangePassword => new LoginSecrets(Password: password ?? "", NewPassword: newPassword,
                DeviceKey: deviceKey),
            _ => new LoginSecrets(Password: password, Saved: saved, DeviceKey: deviceKey)
        };
        return new ClientLoginExchange(name, intent, mode, secrets, Hasher,
            protocol == 0 ? MpVersion.Protocol : protocol, Iterations);
    }

    /// One Login straight through a gate: the start, the challenge, the proof and the decision. serverPassword is the
    /// server's password, null or empty for none; its verifier uses a fixed salt, so it stays the same between calls.
    public static LoginDecision Decide(LoginGate gate, string name, string? password, string? serverPassword,
        bool bootstrap, string? source = null)
    {
        var server = string.IsNullOrEmpty(serverPassword)
            ? null
            : Verifier(serverPassword!, Enumerable.Repeat((byte)9, PasswordHash.SaltBytes).ToArray());
        var exchange = Exchange(name, LoginIntent.Login, LoginMode.Accounts, password);
        var round = gate.Start(name, LoginIntent.Login, exchange.Start.clientNonce, server, out var refusal);
        if (round == null) return refusal!;
        return gate.Decide(round, exchange.Answer(round.Challenge) ?? new ClientLoginProofPacket(), bootstrap, source);
    }

    /// The login mode a server's Server_ProtocolOk names.
    public static LoginMode ModeOf(MultiplayerServer server) =>
        !server.IsStandaloneServer ? LoginMode.Unspecified
        : server.accounts != null ? LoginMode.Accounts
        : server.settings.hasPassword ? LoginMode.SharedPassword
        : LoginMode.None;

    /// The last Server_LoginChallenge among the raw datagrams a connection sent, or null.
    public static ServerLoginChallengePacket? LastChallenge(IEnumerable<byte[]> sent)
    {
        var raw = sent.LastOrDefault(r => r.Length > 0 && (Packets)(r[0] & 0x3F) == Packets.Server_LoginChallenge);
        if (raw == null) return null;
        var challenge = new ServerLoginChallengePacket();
        challenge.Bind(new PacketReader(new ByteReader(raw[1..])));
        return challenge;
    }

    /// The rest of a login after Client_Protocol, through ServerPlayer.HandleReceive: the bare name on a server without
    /// a password, else the start, then the proof for the challenge the connection captured in sent. The proof is left
    /// out when the server refused the start.
    public static void LogIn(ServerPlayer player, IReadOnlyCollection<byte[]> sent, string name, string? password,
        string? deviceKey = null, LoginIntent intent = LoginIntent.Login, string? newPassword = null)
    {
        var server = player.Server;
        if (!server.settings.hasPassword && server.accounts == null)
        {
            Receive(player, new ClientUsernamePacket(name));
            return;
        }

        var exchange = Exchange(name, intent, ModeOf(server), password, newPassword, deviceKey);
        var before = sent.Count;
        Receive(player, exchange.Start);
        if (LastChallenge(sent.Skip(before)) is not { } challenge) return;
        if (exchange.Answer(challenge) is { } proof) Receive(player, proof);
    }

    public static void Receive<T>(ServerPlayer player, T packet) where T : struct, IPacket
    {
        var s = packet.Serialize();
        player.HandleReceive(new ByteReader([(byte)s.id, ..s.data]), true);
    }
}
