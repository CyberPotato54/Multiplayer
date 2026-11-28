using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The limits on guesses at the shared server password of a standalone server without accounts (final sweep L-12).
/// It is a <see cref="LoginLimiter"/>: a budget of checks for the whole server, a share of it per source address (see
/// SourceBurst), and a reserved pool. Every check draws on the budget, a burst of Burst that refills one check every RefillSeconds, so
/// guessing is bounded at about 17,000 checks a day. Nothing locks a name: through playit every friend arrives from one
/// address, so a stranger can guess under any friend's name, and a lock would keep that friend out. A correct password
/// passes as soon as the budget allows a check.
///
/// The reserve is for devices. A game client sends the device key it keeps for this server with the password (the key
/// form), and a device whose key logged in since the start draws on the reserved pool. A stranger does not have the
/// key, so a flood of guesses under any name, a friend's included, does not keep that device out.
/// </summary>
public sealed class SharedPasswordGate
{
    /// <summary>The devices that logged in and are kept as known, the oldest going first.</summary>
    public const int MaxKnown = 256;

    /// <summary>
    /// The checks the budget holds, enough for a full server of friends who reconnect together after a restart, when
    /// no device is known yet.
    /// </summary>
    public const int Burst = 24;

    /// <summary>The budget gains one check this often, in seconds.</summary>
    public const int RefillSeconds = 5;

    /// <summary>
    /// The share of one source address: SourceBurst checks, plus SourceExtraPerKnownDevice for each known device that
    /// last logged in from it, never more than Burst; one check comes back every SourceRefillSeconds, half the
    /// budget's refill. A stranger on an address of their own therefore leaves at least half the budget to the others.
    /// The playit tunnel is one address for every friend: it gets SourceBurst after a restart, enough for a group who
    /// reconnect together, and its share widens as their devices log in. Only a correct password with a device key
    /// makes a device known, so a stranger cannot widen a share.
    /// </summary>
    public const int SourceBurst = 12, SourceExtraPerKnownDevice = 2, SourceRefillSeconds = 10;

    private const string DevicePrefix = "dev:";

    private readonly LimitLog log;
    private readonly LoginLimiter limiter;
    // The hash of each known device's key, with the address it last logged in from.
    private readonly Dictionary<string, string?> known = new();
    private readonly Queue<string> knownOrder = new();
    private int seconds;
    private bool overBudgetLogged;
    private int failures;

    public SharedPasswordGate(LimitLog log)
    {
        this.log = log;
        limiter = new LoginLimiter(key => key.StartsWith(DevicePrefix) && known.ContainsKey(key.Substring(4)),
            RefillSeconds, Burst, SourceBurst, SourceRefillSeconds);
    }

    /// <summary>The record of a name from a source: the name as the login spells it, cut to a name's length.</summary>
    public static string RecordKey(string name, string? source)
    {
        var clipped = name.Length > MultiplayerServer.MaxUsernameLength
            ? name.Substring(0, MultiplayerServer.MaxUsernameLength)
            : name;
        var clean = new string(clipped.Select(c => char.IsLetterOrDigit(c) || c == '_' ? char.ToLowerInvariant(c) : '?')
            .ToArray());
        return $"{clean}@{source ?? "?"}";
    }

    /// <summary>
    /// The refusal text for a spent budget, else null, and the login goes on as the password says. The budget comes
    /// before the answer, so a refusal tells nothing about the password. deviceHash is the DeviceKey.Hash text the
    /// proof sealed, else null; the seal opens only with a correct proof.
    /// </summary>
    public string? Decide(string name, string? source, bool correct, string? deviceHash = null)
    {
        var key = RecordKey(name, source);
        var device = deviceHash != null ? DevicePrefix + deviceHash : null;

        // Only the device's own logins can fail under its key, so only they can take it off the reserve.
        var reserved = device != null && known.ContainsKey(device.Substring(4)) &&
                       limiter.FailuresOf(device) < LoginLimiter.FailuresToLock;
        var extra = source == null
            ? 0
            : Math.Min(Burst - SourceBurst, SourceExtraPerKnownDevice * known.Values.Count(s => s == source));
        if (!limiter.TryTakeDerivation(reserved, source, extra))
        {
            if (!overBudgetLogged)
            {
                overBudgetLogged = true;
                log.Line("Shared password checks are over budget. Logins from devices that have not logged in since " +
                         "the start are refused unchecked until it refills.");
            }

            return AccountTexts.OverBudget;
        }

        if (correct)
        {
            limiter.RecordSuccess(key);
            if (device != null)
            {
                limiter.RecordSuccess(device);
                Remember(device.Substring(4), source);
            }

            return null;
        }

        failures++;
        if (device != null) limiter.RecordFailure(device);
        // The record counts the failures in a row; its lock never refuses a check here.
        if (limiter.RecordFailure(key) > 0)
            log.Line($"{LoginLimiter.FailuresToLock} wrong server passwords in a row for {HistoryText.Clean(name)} " +
                     $"from {source ?? "an unknown address"}.");
        return null;
    }

    private void Remember(string hash, string? source)
    {
        var isNew = !known.ContainsKey(hash);
        known[hash] = source;
        if (!isNew) return;
        knownOrder.Enqueue(hash);
        if (knownOrder.Count > MaxKnown)
            known.Remove(knownOrder.Dequeue());
    }

    public void OnSecond()
    {
        limiter.OnSecond();
        if (++seconds < 60) return;
        if (failures > 0)
            log.Line($"Wrong server passwords in the last minute: {failures}.");
        seconds = 0;
        failures = 0;
        overBudgetLogged = false;
    }
}
