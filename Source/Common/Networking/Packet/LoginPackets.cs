using System;
using System.Globalization;

namespace Multiplayer.Common.Networking.Packet;

/// <summary>
/// What a login proves. Login uses the player's own password (or the server password on a server without accounts),
/// SetPassword proves the server password and sets a first own password, ChangePassword proves the current own
/// password and replaces it.
/// </summary>
public enum LoginIntent : byte { Login, SetPassword, ChangePassword }

/// <summary>The salt and iteration count of one verifier, as the challenge carries them.</summary>
public record struct LoginParams(byte[] salt, int iterations) : IPacketBufferable
{
    public byte[] salt = salt;
    public int iterations = iterations;

    /// <summary>A 16-byte salt and a count within the PasswordHash bounds. The game derives only from such a set.</summary>
    public readonly bool InBounds =>
        salt is { Length: PasswordHash.SaltBytes }
        && iterations >= PasswordHash.MinIterations && iterations <= PasswordHash.MaxIterations;

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting) salt ??= Array.Empty<byte>();
        buf.BindBytes(ref salt, maxLength: PasswordHash.SaltBytes);
        buf.Bind(ref iterations);
    }

    public override readonly string ToString() =>
        $"LoginParams {{ iterations = {iterations.ToString(CultureInfo.InvariantCulture)} }}";
}

/// <summary>The first login step: the name, a fresh client nonce and what the login is for.</summary>
[PacketDefinition(Packets.Client_LoginStart)]
public record struct ClientLoginStartPacket(string username, byte[] clientNonce, LoginIntent intent) : IPacket
{
    public const int MaxUsernameBytes = 64;

    public string username = username;
    public byte[] clientNonce = clientNonce;
    public LoginIntent intent = intent;

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting)
        {
            username ??= "";
            clientNonce ??= Array.Empty<byte>();
        }

        buf.Bind(ref username, maxLength: MaxUsernameBytes);
        buf.BindBytes(ref clientNonce, maxLength: Scram.NonceBytes);

        // ReadEnum does not check the range, so the byte is checked by hand.
        var raw = (byte)intent;
        buf.Bind(ref raw);
        if (!buf.isWriting && raw > (byte)LoginIntent.ChangePassword)
            throw new ReaderException("Unknown login intent " + raw.ToString(CultureInfo.InvariantCulture));
        intent = (LoginIntent)raw;
    }

    public override readonly string ToString() =>
        $"ClientLoginStartPacket {{ username = {username}, clientNonce = <hidden>, intent = {intent} }}";
}

/// <summary>The server's challenge: a fresh server nonce and the parameter sets of the verifiers the login checks.</summary>
[PacketDefinition(Packets.Server_LoginChallenge)]
public record struct ServerLoginChallengePacket : IPacket
{
    public byte[] serverNonce;
    public LoginParams? accountSet;
    public LoginParams? serverSet;

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting) serverNonce ??= Array.Empty<byte>();
        buf.BindBytes(ref serverNonce, maxLength: Scram.NonceBytes);
        BindSet(buf, ref accountSet);
        BindSet(buf, ref serverSet);
    }

    private static void BindSet(PacketBuffer buf, ref LoginParams? set)
    {
        var present = set.HasValue;
        buf.Bind(ref present);
        if (!present)
        {
            set = null;
            return;
        }

        var value = set ?? default;
        buf.Bind(ref value);
        set = value;
    }

    public override readonly string ToString() =>
        $"ServerLoginChallengePacket {{ serverNonce = <hidden>, accountSet = {Describe(accountSet)}, serverSet = {Describe(serverSet)} }}";

    private static string Describe(LoginParams? set) => set?.ToString() ?? "none";
}

/// <summary>
/// The proofs of a login. A value the game cannot make is an empty array. newVerifier is the new password's verifier
/// for SetPassword and ChangePassword: 112 bytes sealed under the proving client key (Scram.SealVerifier), or the 80
/// plain bytes when Scram.NewVerifierIsSealed is false; empty for Login. newServerProof proves the new password against
/// the server set, so the server can refuse a change to the server password; sealedDevice carries the device key's hash
/// under the primary proof's client key.
/// </summary>
[PacketDefinition(Packets.Client_LoginProof)]
public record struct ClientLoginProofPacket : IPacket
{
    public const int MaxSealBytes = 2 * Scram.KeyBytes;

    public byte[] accountProof;
    public byte[] serverProof;
    public byte[] newVerifier;
    public byte[] newServerProof;
    public byte[] sealedDevice;

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting)
        {
            accountProof ??= Array.Empty<byte>();
            serverProof ??= Array.Empty<byte>();
            newVerifier ??= Array.Empty<byte>();
            newServerProof ??= Array.Empty<byte>();
            sealedDevice ??= Array.Empty<byte>();
        }

        buf.BindBytes(ref accountProof, maxLength: Scram.KeyBytes);
        buf.BindBytes(ref serverProof, maxLength: Scram.KeyBytes);
        buf.BindBytes(ref newVerifier, maxLength: Scram.SealedVerifierBytes);
        buf.BindBytes(ref newServerProof, maxLength: Scram.KeyBytes);
        buf.BindBytes(ref sealedDevice, maxLength: MaxSealBytes);
    }

    public override readonly string ToString() =>
        "ClientLoginProofPacket { accountProof = <hidden>, serverProof = <hidden>, newVerifier = <hidden>, " +
        "newServerProof = <hidden>, sealedDevice = <hidden> }";
}

/// <summary>
/// The server's proof that it holds the verifier: sent on acceptance and on a refusal after a proved setup only. Every
/// other refusal is a Server_Disconnect.
/// </summary>
[PacketDefinition(Packets.Server_LoginResult)]
public record struct ServerLoginResultPacket(byte[] serverSignature) : IPacket
{
    public byte[] serverSignature = serverSignature;

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting) serverSignature ??= Array.Empty<byte>();
        buf.BindBytes(ref serverSignature, maxLength: Scram.KeyBytes);
    }

    public override readonly string ToString() => "ServerLoginResultPacket { serverSignature = <hidden> }";
}
