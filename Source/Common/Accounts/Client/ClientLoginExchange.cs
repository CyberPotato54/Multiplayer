using System;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// The game's side of one login: the start packet, the proof that answers the server's challenge, and the check of
/// the server's signature. The primary set is the account set for Login on an accounts server and for ChangePassword,
/// and the server set for every other case. The device seal, the expected signature and the key to save for Login
/// belong to the primary set; for SetPassword and ChangePassword the key to save is the new verifier's, and the new
/// verifier travels sealed under the primary client key.
/// </summary>
public sealed class ClientLoginExchange
{
    private readonly string name;
    private readonly LoginIntent intent;
    private readonly LoginMode mode;
    private readonly LoginSecrets secrets;
    private readonly ICredentialHasher hasher;
    private readonly int protocol;
    private readonly int newIterations;

    private bool answered;
    private byte[]? authMessage;
    private LoginParams primarySet;
    private byte[]? primaryKey;
    private SavedKey? newKey;

    public ClientLoginStartPacket Start { get; }

    /// <summary>True only after a Server_LoginResult whose signature checks against the primary set.</summary>
    public bool Proved { get; private set; }

    /// <summary>The key a saved login keeps, set once the login is proved; null before.</summary>
    public SavedKey? KeyToSave { get; private set; }

    public ClientLoginExchange(string name, LoginIntent intent, LoginMode mode, LoginSecrets secrets,
        ICredentialHasher? hasher = null, int protocol = MpVersion.Protocol, int newIterations = PasswordHash.Iterations)
    {
        this.name = name ?? throw new ArgumentNullException(nameof(name));
        this.secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        if (intent is not (LoginIntent.Login or LoginIntent.SetPassword or LoginIntent.ChangePassword))
            throw new ArgumentOutOfRangeException(nameof(intent));
        if (intent != LoginIntent.Login && secrets.NewPassword == null)
            throw new ArgumentException("A set-up or a change needs a new password.", nameof(secrets));
        if (intent == LoginIntent.SetPassword && secrets.ServerPassword == null)
            throw new ArgumentException("A set-up needs the server password.", nameof(secrets));
        if (intent == LoginIntent.ChangePassword && secrets.Password == null)
            throw new ArgumentException("A change needs the current password.", nameof(secrets));
        if (newIterations < PasswordHash.MinIterations || newIterations > PasswordHash.MaxIterations)
            throw new ArgumentOutOfRangeException(nameof(newIterations));

        this.intent = intent;
        this.mode = mode;
        this.hasher = hasher ?? Pbkdf2Hasher.Instance;
        this.protocol = protocol;
        this.newIterations = newIterations;
        Start = new ClientLoginStartPacket(name, Scram.RandomBytes(Scram.NonceBytes), intent);
    }

    private bool PrimaryIsAccount =>
        intent == LoginIntent.ChangePassword || (intent == LoginIntent.Login && mode == LoginMode.Accounts);

    /// <summary>
    /// The proof for the challenge, or null when the challenge is bad: a nonce of another length than 24 bytes, a set
    /// with a salt of another length than 16 bytes or a count outside the PasswordHash bounds, or no primary set. A bad
    /// challenge is refused before any derivation. Only the first challenge is answered. This runs PBKDF2 (up to three
    /// derivations), so the game calls it off the main thread.
    /// </summary>
    public ClientLoginProofPacket? Answer(ServerLoginChallengePacket challenge)
    {
        if (answered) return null;
        answered = true;

        if (challenge.serverNonce is not { Length: Scram.NonceBytes }) return null;
        if (challenge.accountSet is { InBounds: false } || challenge.serverSet is { InBounds: false }) return null;

        var primary = PrimaryIsAccount ? challenge.accountSet : challenge.serverSet;
        if (primary is not { } set) return null;

        byte[]? accountKey = null, serverKey = null, newAtServerSet = null;
        switch (intent)
        {
            case LoginIntent.Login:
                if (mode == LoginMode.Accounts)
                {
                    accountKey = KeyFor(challenge.accountSet, secrets.Password);
                    serverKey = KeyFor(challenge.serverSet, secrets.Password);
                }
                else
                {
                    serverKey = KeyFor(challenge.serverSet, secrets.Password);
                }

                break;
            case LoginIntent.SetPassword:
                serverKey = KeyFor(challenge.serverSet, secrets.ServerPassword, useSaved: false);
                break;
            case LoginIntent.ChangePassword:
                // The typed current password proves a change, as today; a saved key does not stand in for it.
                accountKey = KeyFor(challenge.accountSet, secrets.Password, useSaved: false);
                newAtServerSet = KeyFor(challenge.serverSet, secrets.NewPassword, useSaved: false);
                break;
        }

        var primarySp = PrimaryIsAccount ? accountKey : serverKey;

        // The new verifier travels sealed under the primary client key (the server password's for a set-up, the
        // current own password's for a change), keyed by the AuthMessage with an empty verifier field. The proofs then
        // sign the AuthMessage that holds the sealed bytes.
        var newVerifier = Array.Empty<byte>();
        if (intent != LoginIntent.Login)
        {
            var salt = ScramVerifier.NewSalt();
            var key = hasher.SaltedPassword(secrets.NewPassword!, salt, newIterations);
            newKey = new SavedKey(newIterations, salt, key);
            newVerifier = ScramVerifier.FromSaltedPassword(newIterations, salt, key).ToBytes();

            if (Scram.NewVerifierIsSealed(intent, challenge))
            {
                if (primarySp == null) return null;
                var baseMessage = Scram.AuthMessage(protocol, name, intent, Start.clientNonce, challenge,
                    Array.Empty<byte>());
                newVerifier = Scram.SealVerifier(Scram.ClientKey(primarySp), baseMessage, newVerifier);
            }
        }

        var message = Scram.AuthMessage(protocol, name, intent, Start.clientNonce, challenge, newVerifier);
        var seal = primarySp != null && secrets.DeviceKey != null && mode != LoginMode.Unspecified
            ? Scram.SealDevice(Scram.ClientKey(primarySp), message, secrets.DeviceKey)
            : Array.Empty<byte>();

        authMessage = message;
        primarySet = new LoginParams((byte[])set.salt.Clone(), set.iterations);
        primaryKey = primarySp;

        return new ClientLoginProofPacket
        {
            accountProof = accountKey != null ? Scram.ClientProof(accountKey, message) : Array.Empty<byte>(),
            serverProof = serverKey != null ? Scram.ClientProof(serverKey, message) : Array.Empty<byte>(),
            newVerifier = newVerifier,
            newServerProof = newAtServerSet != null ? Scram.ClientProof(newAtServerSet, message) : Array.Empty<byte>(),
            sealedDevice = seal
        };
    }

    /// <summary>
    /// True when the signature is the primary set's for this exchange. Only then are Proved and KeyToSave set; a
    /// failed check leaves both as they were.
    /// </summary>
    public bool CheckResult(ServerLoginResultPacket result)
    {
        if (authMessage == null || primaryKey == null) return false;
        if (result.serverSignature is not { Length: Scram.KeyBytes } signature) return false;

        var expected = Scram.ServerSignature(Scram.ServerKey(primaryKey), authMessage);
        if (!PasswordHash.FixedTimeEquals(expected, signature)) return false;

        KeyToSave = intent == LoginIntent.Login
            ? new SavedKey(primarySet.iterations, (byte[])primarySet.salt.Clone(), (byte[])primaryKey.Clone())
            : newKey;
        Proved = true;
        return true;
    }

    public override string ToString() =>
        $"ClientLoginExchange {{ Name = {name}, Intent = {intent}, Mode = {mode}, Proved = {Proved} }}";

    /// <summary>The salted password for a set: from the saved key when it fits, else derived from the text, else null.</summary>
    private byte[]? KeyFor(LoginParams? set, string? text, bool useSaved = true)
    {
        if (set is not { } value) return null;
        if (useSaved && secrets.Saved is { } saved && saved.Fits(value)) return saved.SaltedPassword;
        return text == null ? null : hasher.SaltedPassword(text, value.salt, value.iterations);
    }
}
