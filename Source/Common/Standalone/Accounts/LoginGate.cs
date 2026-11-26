using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public sealed record LoginDecision(Account? Account, MpDisconnectReason? Reason, string? Text)
{
    public bool Accepted => Account != null;

    /// <summary>
    /// The account whose own password matched while the setup refused it for not being an admin, so the join can send
    /// the planned mod list before the refusal. Null on every other decision.
    /// </summary>
    public Account? ProvedInSetup { get; init; }

    // The generated ToString would print the account, with its hash.
    public override string ToString() =>
        $"LoginDecision {{ Accepted = {Accepted}, Reason = {Reason}, Account = <redacted> }}";
}

/// <summary>
/// Decides each login of a standalone server with accounts: one password derivation per attempt, whatever the answer,
/// and limits on the name and on the device key.
/// </summary>
public sealed class LoginGate
{
    public const int MaxFieldLength = 300;
    public const int LinesPerMinute = 5;
    private const int SecondsPerMinute = 60;
    private const string UnlistedName = "an unlisted name";

    private readonly MultiplayerServer server;
    private readonly IAccountTable accounts;
    private readonly ICredentialHasher hasher;

    private int secondsInMinute;
    private int linesThisMinute;
    private bool overBudgetLogged;
    private bool unloggedAttempt;
    private int failedAttempts;
    private bool serverPasswordKnown;
    private string? lastServerPassword;
    private readonly HashSet<string> failedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> namesWithALine = new(StringComparer.Ordinal);

    public LoginGate(MultiplayerServer server, IAccountTable accounts, ICredentialHasher hasher)
    {
        this.server = server;
        this.accounts = accounts;
        this.hasher = hasher;
        Limiter = new LoginLimiter(key =>
        {
            var slash = key.IndexOf('/');
            return accounts.Find(slash < 0 ? key : key.Substring(0, slash)) != null;
        });
    }

    public LoginLimiter Limiter { get; }

    /// <summary>
    /// <paramref name="serverPassword"/> is the server's configured value at the time of the call, null when there is
    /// none. A change between two calls clears #server, so a caller passes nothing else. <paramref name="source"/> is
    /// the connection's source address, for the per-source share of the budget, or null.
    /// </summary>
    public LoginDecision Decide(string name, string? password, string? serverPassword, bool bootstrap,
        string? source = null)
    {
        // A new server password clears #server (review 7, I4). Only the owner changes it, so a guesser cannot cause
        // this. No proof clears #server (ruling A33a).
        if (serverPasswordKnown && !string.Equals(lastServerPassword, serverPassword, StringComparison.Ordinal))
            Limiter.RecordSuccess(LoginLimiter.ServerRecord);
        serverPasswordKnown = true;
        lastServerPassword = serverPassword;

        if (name.Length < MultiplayerServer.MinUsernameLength || name.Length > MultiplayerServer.MaxUsernameLength)
            return new LoginDecision(null, MpDisconnectReason.UsernameLength, null);
        if (!Account.NamePattern.IsMatch(name))
            return new LoginDecision(null, MpDisconnectReason.UsernameChars, null);

        var key = name.ToLowerInvariant();
        var field = password ?? "";
        var account = accounts.Find(key);

        // A field of 300 characters or fewer is parsed before the budget, so that a login with a device key that the
        // account holds can draw on the reserved pool (ruling A33b). The key's hash is computed for every key-bearing
        // field, so a listed and an unlisted name cost the same here. A longer field is not parsed.
        var oversize = field.Length > MaxFieldLength;
        var parsed = oversize ? new LoginField(LoginFieldKind.NotUnderstood, "", "", "", null) : LoginField.Parse(field);
        var deviceHash = parsed.DeviceKey != null ? DeviceKey.Hash(parsed.DeviceKey) : null;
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

        if (oversize) return Fail(name, key, key, account, false);

        var recordKey = knownDevice ? key + "/" + deviceHash : key;
        var understood = parsed.Kind != LoginFieldKind.NotUnderstood;
        var proof = understood ? parsed.Proof : "";
        var locked = Limiter.IsLocked(recordKey);
        var highest = accounts.HighestIterations;
        // The server password's answers are given only while neither the record that applies nor the server record
        // is locked (ruling A33a). A locked record turns them into the plain failure.
        var serverOpen = !locked && !Limiter.IsLocked(LoginLimiter.ServerRecord);
        var serverMatch = serverOpen && understood && parsed.Kind != LoginFieldKind.Change
            && !string.IsNullOrEmpty(serverPassword) && PasswordHash.FixedTimeEquals(parsed.ServerProof, serverPassword!);
        // A wrong Plain, Key or Set field is a guess at the server password as well as at the account's.
        var guess = parsed.Kind is LoginFieldKind.Plain or LoginFieldKind.Key or LoginFieldKind.Set;

        if (account?.Hash != null)
        {
            if (parsed.Kind == LoginFieldKind.Set)
            {
                hasher.Verify(proof, PasswordHash.DummyHash(highest));
                if (serverMatch) return Refuse(name, key, "the name has a password already", AccountTexts.HasPassword);
                return Fail(name, key, recordKey, account, guess);
            }

            var hash = locked ? PasswordHash.DummyHash(highest) : account.Hash;
            var verified = hasher.Verify(proof, hash);
            var count = PasswordHash.IterationsOf(hash);
            if (count < highest) hasher.Spend(highest - count);
            var match = understood && !locked && verified;

            if (match)
            {
                if (account.Banned)
                    return Refuse(name, key, "banned", AccountTexts.BannedWithReason(account.BanReason));
                // The player proved the account's own password: the join sends them the planned mod list before this
                // refusal (plan M deviation 2).
                if (bootstrap && !account.Admin)
                    return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly)
                        with { ProvedInSetup = account };

                if (parsed.Kind == LoginFieldKind.Change)
                {
                    if (PasswordRules.Check(parsed.NewPassword, name, serverPassword) != PasswordCheck.Ok)
                        return Refuse(name, key, "the new password breaks the rules", AccountTexts.PasswordNotAllowed);
                    var status = accounts.SetPassword(key, name, parsed.NewPassword, account.Hash, parsed.DeviceKey);
                    var stored = status == SetPasswordStatus.Stored ? accounts.Find(key) : null;
                    if (stored == null) return Text(AccountTexts.SaveFailed);
                    // The new password stays stored: the player proved the old one. A hand edit that landed during
                    // the write is checked again here.
                    return AcceptCurrent(name, key, recordKey, stored, bootstrap);
                }

                if (parsed.DeviceKey != null && recordKey == key)
                {
                    accounts.AddDevice(key, parsed.DeviceKey, account.Hash);
                    // The write re-read players.toml and may have applied a hand edit (review 6 M4). The account
                    // is read again. The registry logged the edit as L124, so a changed hash or a missing account adds no
                    // count and no line here.
                    var current = accounts.Find(key);
                    if (current?.Hash == null || !string.Equals(current.Hash, account.Hash, StringComparison.Ordinal))
                        return new LoginDecision(null, MpDisconnectReason.BadGamePassword, null);
                    return AcceptCurrent(name, key, recordKey, current, bootstrap);
                }

                return Accept(name, recordKey, account);
            }

            // A key form counts as a plain password here (spec 3.4): the fork's client sends every login to a marked
            // server as a key form.
            if ((parsed.Kind == LoginFieldKind.Plain || parsed.Kind == LoginFieldKind.Key) && serverMatch)
                return Refuse(name, key, "the name has a password already", AccountTexts.HasPassword);
            return Fail(name, key, recordKey, account, guess);
        }

        hasher.Verify(proof, PasswordHash.DummyHash(highest));
        if (!serverMatch) return Fail(name, key, recordKey, account, guess);

        if (bootstrap) return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly);
        if (account == null) return Refuse(name, key, "not on the player list", AccountTexts.NotListed);
        if (account.Banned) return Refuse(name, key, "banned", AccountTexts.BannedWithReason(account.BanReason));
        if (parsed.Kind != LoginFieldKind.Set) return Text(AccountTexts.SetupRequired);

        if (PasswordRules.Check(parsed.NewPassword, name, serverPassword) != PasswordCheck.Ok)
            return Refuse(name, key, "the new password breaks the rules", AccountTexts.PasswordNotAllowed);
        var first = accounts.SetPassword(key, name, parsed.NewPassword, null, parsed.DeviceKey);
        var claimed = first == SetPasswordStatus.Stored ? accounts.Find(key) : null;
        if (claimed == null) return Text(AccountTexts.SaveFailed);
        return Accept(name, key, claimed);
    }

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

    private LoginDecision Accept(string name, string recordKey, Account account)
    {
        Limiter.RecordSuccess(recordKey);
        ServerLog.Log($"Login: {name} (verified{(account.Admin ? ", admin" : "")}).");
        return new LoginDecision(account, null, null);
    }

    // The two checks that a login repeats on an account read after a write: banned, and an account without the admin
    // flag during the setup. The second proved the password, so it names the account as read.
    private LoginDecision AcceptCurrent(string name, string key, string recordKey, Account current, bool bootstrap)
    {
        if (current.Banned)
            return Refuse(name, key, "banned", AccountTexts.BannedWithReason(current.BanReason));
        if (bootstrap && !current.Admin)
            return Refuse(name, key, "setup allows admins only", AccountTexts.SetupAdminsOnly)
                with { ProvedInSetup = current };
        return Accept(name, recordKey, current);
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
    // A guess (a wrong Plain, Key or Set field) also counts on the server record, on any account and any record.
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
