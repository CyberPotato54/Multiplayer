using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

public sealed record LoginDecision(Account? Account, MpDisconnectReason? Reason, string? Text)
{
    public bool Accepted => Account != null;

    /// <summary>
    /// The account whose own password matched while the setup refused it for not being an admin, so the join can send
    /// the planned mod list before the refusal. Null on every other decision.
    /// </summary>
    public Account? ProvedInSetup { get; init; }

    /// <summary>
    /// The signature of the Server_LoginResult: the server's proof that it holds the verifier the login was proved
    /// with. Set on acceptance and on a ProvedInSetup refusal, null on every other decision.
    /// </summary>
    public byte[]? ServerSignature { get; init; }

    // The generated ToString would print the account, with its hash, and the signature.
    public override string ToString() =>
        $"LoginDecision {{ Accepted = {Accepted}, Reason = {Reason}, Account = <redacted> }}";
}

/// <summary>
/// Decides each login of a standalone server with accounts from a challenge and a proof: Start makes the challenge,
/// Decide checks the proof. Neither derives a password, so every attempt costs a few hashes whatever the answer. The
/// limits on the name, the device key and the server password stay as before.
/// </summary>
public sealed class LoginGate
{
    public const int LinesPerMinute = 5;
    private const int SecondsPerMinute = 60;
    private const string UnlistedName = "an unlisted name";

    private readonly MultiplayerServer server;
    private readonly IAccountTable accounts;
    private readonly LoginSecret secret;

    private int secondsInMinute;
    private int linesThisMinute;
    private bool overBudgetLogged;
    private bool unloggedAttempt;
    private int failedAttempts;
    private bool serverVerifierKnown;
    private string? lastServerVerifier;
    private readonly HashSet<string> failedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> namesWithALine = new(StringComparer.Ordinal);

    /// <param name="secret">The server's login secret: a name without a verifier gets a fake one made with it.</param>
    public LoginGate(MultiplayerServer server, IAccountTable accounts, LoginSecret secret)
    {
        this.server = server;
        this.accounts = accounts;
        this.secret = secret;
        Limiter = new LoginLimiter(key =>
        {
            var slash = key.IndexOf('/');
            return accounts.Find(slash < 0 ? key : key.Substring(0, slash)) != null;
        });
    }

    public LoginLimiter Limiter { get; }

    /// <summary>The invites of the registry (Q7), or null when there is no book. Set once, before the first login.</summary>
    public IInviteBook? Invites { get; set; }

    /// <summary>The iteration count of a new verifier. Tests lower it; the game uses PasswordHash.Iterations.</summary>
    internal int NewIterations { get; set; } = PasswordHash.Iterations;

    /// <summary>
    /// The challenge for a login, or null with the refusal when the name breaks the rules. name is the name as the
    /// client sent it; the account is looked up by its key. A name without a verifier, listed or not, gets a fake
    /// verifier from the secret, the same for every call, so the challenge does not tell the names apart.
    /// <paramref name="serverVerifier"/> is the server's verifier at the time of the call, null when there is none. A
    /// change between two calls clears #server, so a caller passes nothing else. The caller refuses a client nonce of
    /// another length than 24 bytes before this.
    /// </summary>
    public LoginRound? Start(string name, LoginIntent intent, byte[] clientNonce, ScramVerifier? serverVerifier,
        out LoginDecision? refusal)
    {
        // A new server password clears #server (review 7, I4). Only the owner changes it, so a guesser cannot cause
        // this. No proof clears #server (ruling A33a).
        var verifierText = serverVerifier?.Format();
        if (serverVerifierKnown && !string.Equals(lastServerVerifier, verifierText, StringComparison.Ordinal))
            Limiter.RecordSuccess(LoginLimiter.ServerRecord);
        serverVerifierKnown = true;
        lastServerVerifier = verifierText;

        refusal = null;
        if (name.Length < MultiplayerServer.MinUsernameLength || name.Length > MultiplayerServer.MaxUsernameLength)
            refusal = new LoginDecision(null, MpDisconnectReason.UsernameLength, null);
        else if (!Account.NamePattern.IsMatch(name))
            refusal = new LoginDecision(null, MpDisconnectReason.UsernameChars, null);
        if (refusal != null) return null;

        var key = name.ToLowerInvariant();
        var account = accounts.Find(key);
        var accountVerifier = StoredVerifier(account) ?? secret.FakeVerifier(key, accounts.IterationCounts);

        // Q7: a listed, un-banned name that has no password yet and a live invite is challenged with the invite's
        // verifier in place of the server password's, for a login and a set-up. The invite is one name's, one-time
        // server password: it is proved, and its new-password seal is made, exactly like the server password.
        var serverSet = serverVerifier;
        var viaInvite = false;
        if (intent != LoginIntent.ChangePassword && account is { Hash: null, Banned: false } &&
            Invites?.FindLive(key) is { } invite)
        {
            serverSet = invite;
            viaInvite = true;
        }

        return LoginRound.Begin(name, intent, clientNonce, accountVerifier, serverSet,
            newIterations: NewIterations, serverIsInvite: viaInvite);
    }

    /// <summary>
    /// The decision on the proof that answers round's challenge. <paramref name="source"/> is the connection's source
    /// address, for the per-source share of the budget, or null.
    /// </summary>
    public LoginDecision Decide(LoginRound round, ClientLoginProofPacket proof, bool bootstrap, string? source = null)
    {
        var name = round.Name;
        var key = name.ToLowerInvariant();
        var intent = round.Intent;

        // A new verifier of another length is refused before any proof, so it counts no guess (P17).
        if (!round.HasNewVerifierLength(proof))
            return Refuse(name, key, "the new password breaks the rules", AccountTexts.PasswordNotAllowed);

        var account = accounts.Find(key);
        // The account's proof holds only against the verifier the challenge was made from. A hash changed since then
        // fails it.
        var stored = StoredVerifier(account);
        var accountCurrent = stored != null && round.Account != null
            && string.Equals(stored.Format(), round.Account.Format(), StringComparison.Ordinal);
        var accountKey = Array.Empty<byte>();
        var accountOk = accountCurrent && round.CheckAccountProof(proof, out accountKey);
        // An invite round holds only while the invite is still the live one for a name without a password. It may have
        // been used, replaced, cancelled or expired since the challenge, or the account may have got a password.
        var inviteGone = round.ServerIsInvite &&
                         !(account is { Hash: null, Banned: false } && Invites?.IsLive(key, round.Server!) == true);
        var serverKey = Array.Empty<byte>();
        var serverProofOk = !inviteGone && round.CheckServerProof(proof, out serverKey);

        // The device key opens only with the client key of the proof the game made first, and only when that proof
        // holds, so a wrong password never names a device (ruling 11).
        var primaryKey = intent == LoginIntent.SetPassword ? serverProofOk ? serverKey : null : accountOk ? accountKey : null;
        var deviceHash = primaryKey != null ? round.OpenDevice(proof, primaryKey) : null;
        var knownDevice = deviceHash != null && account != null && account.Devices.Contains(deviceHash);

        if (!Limiter.TryTakeDerivation(knownDevice, source))
        {
            if (!overBudgetLogged)
            {
                overBudgetLogged = true;
                ServerLog.Log("Login checks are over budget. Refusing logins unchecked until it refills.");
            }

            return Text(AccountTexts.OverBudget);
        }

        var recordKey = knownDevice ? key + "/" + deviceHash : key;
        var locked = Limiter.IsLocked(recordKey);
        // The server password's answers are given only while neither the record that applies nor the server record
        // is locked (ruling A33a). A locked record turns them into the plain failure.
        var serverOpen = !locked && (round.ServerIsInvite || !Limiter.IsLocked(LoginLimiter.ServerRecord));
        var serverMatch = serverOpen && intent != LoginIntent.ChangePassword && serverProofOk;
        // A wrong Login or SetPassword is a guess at the server password as well as at the account's.
        // An invite round is no guess at the server password: it does not count on #server (Q7).
        var guess = !round.ServerIsInvite && (intent is LoginIntent.Login or LoginIntent.SetPassword);

        if (account?.Hash != null)
        {
            if (intent == LoginIntent.SetPassword)
            {
                if (serverMatch) return Refuse(name, key, "the name has a password already", AccountTexts.HasPassword);
                return Fail(name, key, recordKey, account, guess);
            }

            if (accountOk && !locked)
            {
                var signature = round.Signature(round.Account!, proof);
                if (account.Banned)
                    return Refuse(name, key, "banned", AccountTexts.BannedWithReason(account.BanReason));
                // The player proved the account's own password: the join sends them the result and the planned mod
                // list before this refusal (plan M deviation 2).
                if (bootstrap && !account.Admin)
                    return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly)
                        with { ProvedInSetup = account, ServerSignature = signature };

                if (intent == LoginIntent.ChangePassword)
                {
                    // The new password may not be the server password; the game checks the other rules.
                    var verifier = round.OpenNewVerifier(proof, accountKey);
                    if (verifier == null || round.CheckNewServerProof(proof))
                        return Refuse(name, key, "the new password breaks the rules", AccountTexts.PasswordNotAllowed);
                    var status = accounts.SetPassword(key, name, verifier.Format(), account.Hash, deviceHash);
                    var changed = status == SetPasswordStatus.Stored ? accounts.Find(key) : null;
                    if (changed == null) return Text(AccountTexts.SaveFailed);
                    // The new password stays stored: the player proved the old one. A hand edit that landed during
                    // the write is checked again here.
                    return AcceptCurrent(name, key, recordKey, changed, bootstrap, signature);
                }

                if (deviceHash != null && recordKey == key)
                {
                    accounts.AddDevice(key, deviceHash, account.Hash);
                    // The write re-read players.toml and may have applied a hand edit (review 6 M4). The account
                    // is read again. The registry logged the edit as L124, so a changed hash or a missing account adds no
                    // count and no line here.
                    var current = accounts.Find(key);
                    if (current?.Hash == null || !string.Equals(current.Hash, account.Hash, StringComparison.Ordinal))
                        return new LoginDecision(null, MpDisconnectReason.BadGamePassword, null);
                    return AcceptCurrent(name, key, recordKey, current, bootstrap, signature);
                }

                return Accept(name, recordKey, account, signature);
            }

            if (serverMatch) return Refuse(name, key, "the name has a password already", AccountTexts.HasPassword);
            return Fail(name, key, recordKey, account, guess);
        }

        if (!serverMatch) return Fail(name, key, recordKey, account, guess);

        if (bootstrap) return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly);
        if (account == null) return Refuse(name, key, "not on the player list", AccountTexts.NotListed);
        if (account.Banned) return Refuse(name, key, "banned", AccountTexts.BannedWithReason(account.BanReason));
        if (intent != LoginIntent.SetPassword) return Text(AccountTexts.SetupRequired);

        var first = round.OpenNewVerifier(proof, serverKey);
        if (first == null)
            return Refuse(name, key, "the new password breaks the rules", AccountTexts.PasswordNotAllowed);
        // This round proved the invite when it ran on the invite's verifier: the book logs the use as "used" then.
        var proved = round.ServerIsInvite ? Invites as IInviteProofMark : null;
        proved?.MarkProved(key);
        SetPasswordStatus claimStatus;
        // The mark is cleared even when the write throws, so it never outlives this round.
        try { claimStatus = accounts.SetPassword(key, name, first.Format(), null, deviceHash); }
        finally { proved?.MarkProved(null); }
        var claimed = claimStatus == SetPasswordStatus.Stored ? accounts.Find(key) : null;
        if (claimed == null) return Text(AccountTexts.SaveFailed);
        // The password is stored: the invite is used up (Q7). Consume never throws.
        if (round.ServerIsInvite) Invites?.Consume(key);
        return Accept(name, key, claimed, round.Signature(round.Server!, proof));
    }

    // The account's stored hash as a verifier, in either stored form (P4), or null when it has none or it does not
    // parse.
    private static ScramVerifier? StoredVerifier(Account? account) =>
        account?.Hash != null && ScramVerifier.TryFromStored(account.Hash, out var verifier) ? verifier : null;

    public void OnSecond()
    {
        Limiter.OnSecond();
        if (++secondsInMinute < SecondsPerMinute) return;

        if (unloggedAttempt)
            ServerLog.Log($"Failed logins in the last minute: {failedAttempts}, for {failedNames.Count} names.");
        secondsInMinute = 0;
        linesThisMinute = 0;
        overBudgetLogged = false;
        unloggedAttempt = false;
        failedAttempts = 0;
        failedNames.Clear();
        namesWithALine.Clear();
    }

    private static LoginDecision Text(string text) => new(null, null, text);

    private LoginDecision Accept(string name, string recordKey, Account account, byte[] signature)
    {
        Limiter.RecordSuccess(recordKey);
        ServerLog.Log($"Login: {name} (verified{(account.Admin ? ", admin" : "")}).");
        return new LoginDecision(account, null, null) { ServerSignature = signature };
    }

    // The two checks that a login repeats on an account read after a write: banned, and an account without the admin
    // flag during the setup. The second proved the password, so it names the account as read.
    private LoginDecision AcceptCurrent(string name, string key, string recordKey, Account current, bool bootstrap,
        byte[] signature)
    {
        if (current.Banned)
            return Refuse(name, key, "banned", AccountTexts.BannedWithReason(current.BanReason));
        if (bootstrap && !current.Admin)
            return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly)
                with { ProvedInSetup = current, ServerSignature = signature };
        return Accept(name, recordKey, current, signature);
    }

    private bool TakeLine()
    {
        if (linesThisMinute >= LinesPerMinute) return false;
        linesThisMinute++;
        return true;
    }

    private void Count(string key)
    {
        failedAttempts++;
        failedNames.Add(key);
    }

    private LoginDecision Refuse(string name, string key, string reason, string text)
    {
        Count(key);
        if (TakeLine()) ServerLog.Log($"Login refused for {name}: {reason}.");
        else unloggedAttempt = true;
        return Text(text);
    }

    // A wrong password, or a refused attempt while the record is locked. A lock changes nothing about the record.
    // A guess (a wrong Login or SetPassword) also counts on the server record, on any account and any record.
    private LoginDecision Fail(string name, string key, string recordKey, Account? account, bool guess)
    {
        Count(key);
        if (Limiter.IsLocked(recordKey))
        {
            unloggedAttempt = true;
            return Text(AccountTexts.Locked);
        }

        var shown = account == null ? UnlistedName : name;
        var lockSeconds = Limiter.RecordFailure(recordKey);
        if (lockSeconds > 0)
        {
            if (TakeLine())
            {
                ServerLog.Log($"Logins as {shown} are locked for {lockSeconds} seconds after {Limiter.FailuresOf(recordKey)} failures in a row.");
                server.events.Raise("login.locked", $"Logins as {shown} are locked for {lockSeconds} seconds.",
                    account?.Name);
            }
            else unloggedAttempt = true;
        }
        else if (!namesWithALine.Contains(key) && TakeLine())
        {
            namesWithALine.Add(key);
            ServerLog.Log($"Login failed for {shown}: wrong password.");
            server.events.Raise("login.failed", $"A login as {shown} failed.", account?.Name);
        }
        else unloggedAttempt = true;

        if (guess)
        {
            var serverLock = Limiter.RecordFailure(LoginLimiter.ServerRecord);
            if (serverLock > 0)
            {
                // Outside the five-line limit: a lock lasts at least 60 seconds and counts nothing while it lasts, so
                // this line comes at most once a minute, and the failures that cause it would use up the limit first.
                ServerLog.Log($"Setups with the server password are locked for {serverLock} seconds after {Limiter.FailuresOf(LoginLimiter.ServerRecord)} failed logins.");
                server.events.Raise("login.locked", $"Setups with the server password are locked for {serverLock} seconds.", null);
            }
        }

        return new LoginDecision(null, MpDisconnectReason.BadGamePassword, null);
    }
}
