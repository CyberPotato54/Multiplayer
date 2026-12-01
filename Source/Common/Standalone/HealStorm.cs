using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>Why the heal-storm breaker tripped. The words are the values of the data key reason of desync.storm.</summary>
public enum StormReason { None, Reloads, Returned, Suspect }

/// <summary>The three settings that the breaker reads, in minutes and counts. Heals = 0 turns it off.</summary>
public readonly record struct StormLimits(int Heals, int WindowMinutes, int PauseMinutes)
{
    public static StormLimits Of(DesyncSettings s) => new(s.StormHeals, s.StormMinutes, s.StormPauseMinutes);
    public int WindowSeconds => WindowMinutes * 60;
    public int PauseSeconds => PauseMinutes * 60;
}

/// <summary>
/// The heal-storm breaker: a world-wide stop of desync healing with a reason and an automatic end. Pure and in seconds
/// of the healer's own clock. It trips on stormHeals reload requests inside the window, on a reloaded player that
/// drifts again within <see cref="ReturnSeconds"/> (twice inside the window), or when the census doubts the reference.
/// </summary>
public sealed class HealStorm
{
    /// <summary>A mark within this many seconds of the same account's reload counts as a return.</summary>
    public const int ReturnSeconds = 600;

    private readonly List<long> reloads = [];
    private readonly List<long> returns = [];
    private readonly Dictionary<string, long> lastReload = new();
    private long? until;
    private StormLimits atTrip;

    public StormReason Reason { get; private set; } = StormReason.None;

    /// <summary>The reload count at the moment of the trip, for the event.</summary>
    public int ReloadsAtTrip { get; private set; }

    public bool IsTripped(long now) => until is { } u && now < u;

    /// <summary>Whole minutes left of a trip, rounded up; 0 when none runs.</summary>
    public int MinutesLeft(long now) => until is { } u && now < u ? (int)((u - now + 59) / 60) : 0;

    /// <summary>Seconds left of a trip, 0 when none runs.</summary>
    public long SecondsLeft(long now) => until is { } u && now < u ? u - now : 0;

    public int PauseMinutes => atTrip.PauseMinutes;

    public int WindowMinutes => atTrip.WindowMinutes;

    /// <summary>Reload requests inside the window that ends now.</summary>
    public int ReloadsInWindow(long now, int windowSeconds)
    {
        reloads.RemoveAll(t => now - t >= windowSeconds);
        return reloads.Count;
    }

    /// <summary>True once when a trip has run out. The counts stay.</summary>
    public bool TryEnd(long now)
    {
        if (until is not { } u || now < u) return false;
        until = null;
        Reason = StormReason.None;
        return true;
    }

    /// <summary>Ends a trip now. False when none runs. The counts stay, so a new reload can trip it again.</summary>
    public bool Resume(long now)
    {
        if (!IsTripped(now)) return false;
        until = null;
        Reason = StormReason.None;
        returns.Clear();
        return true;
    }

    /// <summary>A reload request was sent. True when this one tripped the breaker.</summary>
    public bool NoteReload(long now, string key, StormLimits limits)
    {
        lastReload[key] = now;
        reloads.Add(now);
        if (limits.Heals <= 0) return false;
        return ReloadsInWindow(now, limits.WindowSeconds) >= limits.Heals && Trip(now, StormReason.Reloads, limits);
    }

    /// <summary>A mark of a player. True when it was the second return inside the window and tripped the breaker.</summary>
    public bool NoteDiverged(long now, string key, StormLimits limits)
    {
        if (!lastReload.TryGetValue(key, out var at) || now - at > ReturnSeconds) return false;
        returns.Add(now);
        returns.RemoveAll(t => now - t >= limits.WindowSeconds);
        if (limits.Heals <= 0) return false;
        return returns.Count >= 2 && Trip(now, StormReason.Returned, limits);
    }

    /// <summary>The census doubts the reference. True when this tripped the breaker.</summary>
    public bool NoteSuspect(long now, StormLimits limits) =>
        limits.Heals > 0 && Trip(now, StormReason.Suspect, limits);

    private bool Trip(long now, StormReason reason, StormLimits limits)
    {
        if (IsTripped(now)) return false;
        until = now + limits.PauseSeconds;
        returns.Clear();
        Reason = reason;
        atTrip = limits;
        ReloadsAtTrip = ReloadsInWindow(now, limits.WindowSeconds);
        return true;
    }
}
