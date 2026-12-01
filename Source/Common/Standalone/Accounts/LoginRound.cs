using System;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// The server's side of one login: the challenge it sent and the checks of the proof that answers it. Every check
/// rebuilds the AuthMessage with the proof's newVerifier, so a proof made for another round, intent, protocol or new
/// verifier fails. It derives nothing: each check costs a few hashes.
/// </summary>
public sealed class LoginRound
{
    private readonly byte[] clientNonce;
    private readonly int protocol;
    private readonly int newIterations;

    public string Name { get; }
    public LoginIntent Intent { get; }
    public ScramVerifier? Account { get; }
    public ScramVerifier? Server { get; }
    public ServerLoginChallengePacket Challenge { get; }

    /// <summary>True when Server is an invite's verifier, not the server password's (Q7).</summary>
    public bool ServerIsInvite { get; }

    private LoginRound(string name, LoginIntent intent, byte[] clientNonce, ScramVerifier? account,
        ScramVerifier? server, int protocol, int newIterations, bool serverIsInvite)
    {
        Name = name;
        Intent = intent;
        this.clientNonce = clientNonce;
        Account = account;
        Server = server;
        this.protocol = protocol;
        this.newIterations = newIterations;
        ServerIsInvite = serverIsInvite;
        Challenge = new ServerLoginChallengePacket
        {
            serverNonce = Scram.RandomBytes(Scram.NonceBytes),
            accountSet = SetOf(account),
            serverSet = SetOf(server)
        };
    }

    /// <summary>
    /// A round with a fresh server nonce and a set for each verifier given. The caller refuses a client nonce of
    /// another length than 24 bytes before this; here it throws. newIterations is the count of a new verifier, which
    /// is not sent: the game uses the same constant.
    /// </summary>
    public static LoginRound Begin(string name, LoginIntent intent, byte[] clientNonce, ScramVerifier? account,
        ScramVerifier? server, int protocol = MpVersion.Protocol, int newIterations = PasswordHash.Iterations,
        bool serverIsInvite = false)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        if (Encoding.UTF8.GetByteCount(name) > byte.MaxValue)
            throw new ArgumentException("The name is too long for a login.", nameof(name));
        if (clientNonce is not { Length: Scram.NonceBytes })
            throw new ArgumentException("The client nonce must hold " + Scram.NonceBytes + " bytes.", nameof(clientNonce));
        if (account != null && account.Salt is not { Length: PasswordHash.SaltBytes })
            throw new ArgumentException("The account verifier's salt must hold " + PasswordHash.SaltBytes + " bytes.", nameof(account));
        if (server != null && server.Salt is not { Length: PasswordHash.SaltBytes })
            throw new ArgumentException("The server verifier's salt must hold " + PasswordHash.SaltBytes + " bytes.", nameof(server));

        if (newIterations < PasswordHash.MinIterations || newIterations > PasswordHash.MaxIterations)
            throw new ArgumentOutOfRangeException(nameof(newIterations));

        return new LoginRound(name, intent, (byte[])clientNonce.Clone(), account, server, protocol, newIterations,
            serverIsInvite);
    }

    /// <summary>
    /// True when this round's new verifier travels sealed (Scram.NewVerifierIsSealed): a SetPassword with a server set
    /// opens with the server proof's client key, a ChangePassword with an account set with the account proof's.
    /// </summary>
    public bool NewVerifierSealed => Scram.NewVerifierIsSealed(Intent, Challenge);

    /// <summary>The length the proof's newVerifier must have: 0 for Login, 112 sealed, 80 plain.</summary>
    public int NewVerifierLength =>
        Intent == LoginIntent.Login ? 0 : NewVerifierSealed ? Scram.SealedVerifierBytes : Scram.VerifierBytes;

    /// <summary>
    /// True when the proof's newVerifier has the length this round expects. The server checks this before any proof,
    /// so a field of another length is refused without a counted guess.
    /// </summary>
    public bool HasNewVerifierLength(ClientLoginProofPacket proof) =>
        (proof.newVerifier?.Length ?? 0) == NewVerifierLength;

    /// <summary>
    /// The new verifier of a SetPassword or ChangePassword at this round's new count, or null when there is none or it
    /// does not open. A sealed one opens only with the client key of the proof that holds its key (the server proof
    /// for SetPassword, the account proof for ChangePassword), so the caller opens it after that proof checks. A plain
    /// one ignores clientKey.
    /// </summary>
    public ScramVerifier? OpenNewVerifier(ClientLoginProofPacket proof, byte[]? clientKey)
    {
        if (Intent == LoginIntent.Login || !HasNewVerifierLength(proof)) return null;
        if (!NewVerifierSealed) return ScramVerifier.FromBytes(proof.newVerifier, newIterations);

        if (clientKey is not { Length: Scram.KeyBytes }) return null;
        var bytes = Scram.OpenVerifier(clientKey, BaseAuthMessage(), proof.newVerifier);
        return bytes == null ? null : ScramVerifier.FromBytes(bytes, newIterations);
    }

    /// <summary>True when the account proof checks against the account verifier; clientKey is then its client key.</summary>
    public bool CheckAccountProof(ClientLoginProofPacket proof, out byte[] clientKey) =>
        Check(Account, proof.accountProof, proof, out clientKey);

    /// <summary>True when the server proof checks against the server verifier; clientKey is then its client key.</summary>
    public bool CheckServerProof(ClientLoginProofPacket proof, out byte[] clientKey) =>
        Check(Server, proof.serverProof, proof, out clientKey);

    /// <summary>True when the new password, proved against the server set, is the server password.</summary>
    public bool CheckNewServerProof(ClientLoginProofPacket proof) => Check(Server, proof.newServerProof, proof, out _);

    /// <summary>The DeviceKey.Hash text sealed in the proof under clientKey, or null when the seal does not open.</summary>
    public string? OpenDevice(ClientLoginProofPacket proof, byte[] clientKey)
    {
        if (clientKey is not { Length: Scram.KeyBytes }) return null;
        return Scram.OpenDevice(clientKey, AuthMessage(proof), proof.sealedDevice);
    }

    /// <summary>The signature of the Server_LoginResult: the proof of holding the verifier the login was proved with.</summary>
    public byte[] Signature(ScramVerifier proven, ClientLoginProofPacket proof) =>
        Scram.ServerSignature(proven.ServerKey, AuthMessage(proof));

    public override string ToString() => $"LoginRound {{ Name = {Name}, Intent = {Intent} }}";

    private bool Check(ScramVerifier? verifier, byte[]? value, ClientLoginProofPacket proof, out byte[] clientKey)
    {
        clientKey = Array.Empty<byte>();
        if (verifier == null || value is not { Length: Scram.KeyBytes }) return false;
        return Scram.CheckClientProof(verifier.StoredKey, AuthMessage(proof), value, out clientKey);
    }

    private byte[] AuthMessage(ClientLoginProofPacket proof) =>
        Scram.AuthMessage(protocol, Name, Intent, clientNonce, Challenge, proof.newVerifier ?? Array.Empty<byte>());

    // The AuthMessage with an empty verifier field keys the verifier seal, which the full AuthMessage then holds.
    private byte[] BaseAuthMessage() =>
        Scram.AuthMessage(protocol, Name, Intent, clientNonce, Challenge, Array.Empty<byte>());

    private static LoginParams? SetOf(ScramVerifier? verifier) =>
        verifier == null ? null : new LoginParams((byte[])verifier.Salt.Clone(), verifier.Iterations);
}
