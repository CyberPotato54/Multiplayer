using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The psychic ritual cooldown of one colony on the world clock (v0.1.3 DLC clocks). A cooldown is a row of the colony stamp table
/// keyed <c>psychic:&lt;defName&gt;</c> that holds the tick the ritual can be cast again. Pure.
/// </summary>
public static class PsychicCooldownRule
{
    /// <summary>The game's tick count of an hour (its cooldownHours * 2500).</summary>
    public const int TicksPerHour = 2500;

    /// <summary>The tick a ritual cast at <paramref name="now"/> can be cast again: now plus the cooldown hours, in long, clamped to int.</summary>
    public static int Available(int now, int cooldownHours)
    {
        var sum = (long)now + (long)cooldownHours * TicksPerHour;
        return sum > int.MaxValue ? int.MaxValue : sum < int.MinValue ? int.MinValue : (int)sum;
    }

    /// <summary>The ticks that remain before <paramref name="available"/>, never below zero.</summary>
    public static int Remaining(int now, int available) => available <= now ? 0 : (int)Math.Min(int.MaxValue, (long)available - now);

    /// <summary>
    /// The tick a colony inherits from one entry of the game's old shared dictionary (old world repair): null when the entry was due at
    /// <paramref name="now"/> (the old world tick would have removed it, so a missing row says the same), else the entry clamped to the
    /// ritual's own length from now, so no colony waits longer than a fresh cooldown.
    /// </summary>
    public static int? Inherit(int value, int now, int cooldownHours)
    {
        if (value <= now) return null;
        return ClockRepairRule.Clamp(value, now, Available(0, cooldownHours));
    }

    /// <summary>Whether a key of the colony stamp table is a psychic ritual cooldown.</summary>
    public static bool IsCooldownKey(string key) => key.StartsWith(ColonyStampKeys.PsychicPrefix, StringComparison.Ordinal);

    /// <summary>The def name of a cooldown key.</summary>
    public static string DefName(string key) => key.Substring(ColonyStampKeys.PsychicPrefix.Length);

    /// <summary>
    /// Removes every cooldown whose tick is at or below <paramref name="now"/> (the game's own <c>Value &lt;= TicksGame</c>) and
    /// returns the (colony, def name) pairs it removed, in ascending colony then ordinal key order, so every client announces them in
    /// the same order. A cooldown that is not due, and every row of another kind, stays.
    /// </summary>
    public static List<(int Colony, string DefName)> Sweep(ColonyStampTable table, int now)
    {
        var due = table.Entries().Where(e => IsCooldownKey(e.Key) && e.Value <= now).ToList();
        foreach (var entry in due)
            table.Remove(entry.Colony, entry.Key);
        return due.Select(e => (e.Colony, DefName(e.Key))).ToList();
    }
}
