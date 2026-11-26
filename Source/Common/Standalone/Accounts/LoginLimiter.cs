using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The limits on password checks: a budget of derivations for the whole server (plus a reserved pool for logins with
/// a known device) and a lock per record. A record is keyed on a name ("carol"), on a name and a known device
/// ("carol/&lt;device hash&gt;") or is the fixed record <see cref="ServerRecord"/> that counts every failed guess at
/// the server password.
/// </summary>
public sealed class LoginLimiter
{
    public const int BudgetTokens = 10, RefillPerSecond = 1, FailuresToLock = 5;
    public const int ReservedTokens = 5, ReservedRefillPerSecond = 1;
    /// <summary>The record of failed logins on any name. No name can collide with it ('#' is outside the name pattern).</summary>
    public const string ServerRecord = "#server";
    public const int FirstLockSeconds = 60, MaxLockSeconds = 900, RecordIdleSeconds = 3600, MaxRecords = 1024;

    /// <summary>
    /// The share of the shared pool one source address may take (final sweep L-13): a burst of SourceTokens, then one
    /// every SourceRefillSeconds, half the pool's refill, so one source cannot keep the pool empty for the others.
    /// Through playit all friends share one source; the reserved pool of known devices does not count against it.
    /// </summary>
    public const int SourceTokens = 6, SourceRefillSeconds = 2, MaxSources = 1024;

    private sealed class Record
    {
        public int Failures;
        public int LockLeft;
        public int Level;
        public int Idle;
        public long Seq;
    }

    private readonly Func<string, bool>? isProtected;
    private readonly Dictionary<string, Record> records = new(StringComparer.Ordinal);
    private readonly int budget;
    private int tokens;
    private int reserved = ReservedTokens;
    private long seq;
    // Tokens each source has taken from its share and not yet had back; a source back at zero has no entry.
    private readonly Dictionary<string, int> sources = new(StringComparer.Ordinal);
    private int sourceSeconds;
    private readonly int refillSeconds;
    private int refillClock;
    private readonly int sourceTokens, sourceRefillSeconds;

    /// <param name="isProtected">
    /// A protected record (a listed name, or a device record of one) is never evicted inside its idle hour.
    /// </param>
    /// <param name="refillSeconds">
    /// The shared pool gains RefillPerSecond tokens every this many seconds. Accounts use 1; the shared server password
    /// uses a slower refill, since its checks cost nothing and a guess is cheap.
    /// </param>
    /// <param name="budgetTokens">The size of the shared pool; accounts use BudgetTokens.</param>
    /// <param name="sourceTokens">A source's share; accounts use SourceTokens.</param>
    /// <param name="sourceRefillSeconds">A source gets one token back this often; accounts use SourceRefillSeconds.</param>
    public LoginLimiter(Func<string, bool>? isProtected = null, int refillSeconds = 1, int budgetTokens = BudgetTokens,
        int sourceTokens = SourceTokens, int sourceRefillSeconds = SourceRefillSeconds)
    {
        this.isProtected = isProtected;
        this.refillSeconds = Math.Max(1, refillSeconds);
        budget = tokens = Math.Max(1, budgetTokens);
        this.sourceTokens = Math.Max(1, sourceTokens);
        this.sourceRefillSeconds = Math.Max(1, sourceRefillSeconds);
    }

    public int RecordCount => records.Count;

    internal int FailuresOf(string recordKey) => records.TryGetValue(recordKey, out var r) ? r.Failures : 0;

    /// <summary>
    /// Takes one derivation from the budget. A login with a device key that its account holds draws on the reserved
    /// pool first, shared by all known devices, and falls back to the shared pool. A draw on the shared pool also takes
    /// one from the source's share when the source is known; sourceExtra widens that source's share.
    /// </summary>
    public bool TryTakeDerivation(bool knownDevice = false, string? source = null, int sourceExtra = 0)
    {
        if (knownDevice && reserved > 0)
        {
            reserved--;
            return true;
        }

        if (tokens <= 0) return false;
        if (source != null && !TryTakeSource(source, sourceTokens + Math.Max(0, sourceExtra))) return false;
        tokens--;
        return true;
    }

    private bool TryTakeSource(string source, int share)
    {
        if (!sources.TryGetValue(source, out var taken))
        {
            // With the table full a new source is not tracked; the shared pool still bounds it.
            if (sources.Count >= MaxSources) return true;
            taken = 0;
        }

        if (taken >= share) return false;
        sources[source] = taken + 1;
        return true;
    }

    public bool IsLocked(string recordKey) => records.TryGetValue(recordKey, out var r) && r.LockLeft > 0;

    /// <summary>The lock's length in seconds when this failure started a lock, else 0. No change while locked.</summary>
    public int RecordFailure(string recordKey)
    {
        if (!records.TryGetValue(recordKey, out var r))
        {
            Evict(recordKey);
            r = new Record();
            records[recordKey] = r;
        }

        if (r.LockLeft > 0) return 0;

        r.Idle = 0;
        r.Seq = ++seq;
        r.Failures++;
        if (r.Failures < FailuresToLock) return 0;

        r.Level = r.Level == 0 ? FirstLockSeconds : Math.Min(r.Level * 2, MaxLockSeconds);
        r.LockLeft = r.Level;
        return r.Level;
    }

    public void RecordSuccess(string recordKey) => records.Remove(recordKey);

    /// <summary>Ends the current lock and the failure count, keeps the doubling level for the idle hour.</summary>
    public bool Unlock(string recordKey)
    {
        if (!records.TryGetValue(recordKey, out var r)) return false;
        r.Failures = 0;
        r.LockLeft = 0;
        return true;
    }

    /// <summary>Unlock for the name's record and every record of its devices.</summary>
    public bool UnlockName(string nameKey)
    {
        var any = false;
        var prefix = nameKey + "/";
        foreach (var key in records.Keys.ToList())
            if (key == nameKey || key.StartsWith(prefix, StringComparison.Ordinal))
                any |= Unlock(key);
        return any;
    }

    public void OnSecond()
    {
        if (++refillClock >= refillSeconds)
        {
            refillClock = 0;
            tokens = Math.Min(budget, tokens + RefillPerSecond);
        }

        reserved = Math.Min(ReservedTokens, reserved + ReservedRefillPerSecond);
        if (++sourceSeconds >= sourceRefillSeconds)
        {
            sourceSeconds = 0;
            // A source back at its full share needs no entry.
            foreach (var source in sources.Keys.ToList())
            {
                var taken = sources[source] - 1;
                if (taken <= 0) sources.Remove(source);
                else sources[source] = taken;
            }
        }

        List<string>? drop = null;
        foreach (var pair in records)
        {
            var r = pair.Value;
            if (r.LockLeft > 0) r.LockLeft--;
            r.Idle++;
            if (r.Idle >= RecordIdleSeconds && r.LockLeft == 0) (drop ??= new List<string>()).Add(pair.Key);
        }

        if (drop != null)
            foreach (var key in drop)
                records.Remove(key);
    }

    private bool Protected(string key) => key == ServerRecord || key.IndexOf('/') >= 0 || (isProtected?.Invoke(key) ?? false);

    // Makes room for one new record: the least recently failed unprotected record goes when 1,024 are held.
    private void Evict(string incomingKey)
    {
        if (Protected(incomingKey)) return;

        var count = 0;
        string? oldest = null;
        long oldestSeq = long.MaxValue;
        foreach (var pair in records)
        {
            if (Protected(pair.Key)) continue;
            count++;
            if (pair.Value.Seq < oldestSeq)
            {
                oldestSeq = pair.Value.Seq;
                oldest = pair.Key;
            }
        }

        if (count >= MaxRecords && oldest != null) records.Remove(oldest);
    }
}
