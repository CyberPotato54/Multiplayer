#nullable enable
using System;
using System.Collections.Concurrent;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The per colony form of a quest cooldown (Stage 3 of quests for a colony). A stamp is the world clock tick at which a
/// quest of the root was generated for the colony. Blocked mirrors vanilla's NaturalRandomQuestChooser test
/// ((float)(TicksGame - appearanceTick) is below 60000 * minRefireDays) on the world clock.
/// </summary>
public static class QuestCooldownRule
{
    public const float TicksPerDay = 60000f;

    public static bool Blocked(long? stamp, long worldNow, float days)
    {
        if (stamp is not { } s || days <= 0f) return false;
        var elapsed = worldNow - s;
        return elapsed >= 0 && (float)elapsed < TicksPerDay * days;
    }

    /// <summary>The stamp a colony inherits from the old shared value, or null when the old gate no longer blocked.</summary>
    public static long? Inherit(long? raw, long worldNow, float days)
    {
        if (raw is not { } r || days <= 0f) return null;
        if ((float)(worldNow - r) >= TicksPerDay * days) return null;
        return Math.Min(r, worldNow);
    }
}

/// <summary>The rows of the colony stamp table that a rare quest's cooldown keeps, one cached key string per def name.</summary>
public static class QuestCooldownKeys
{
    public const string QuestPrefix = "quest:";
    public const string IncidentPrefix = "incident:";

    private static readonly ConcurrentDictionary<string, string> Quests = new();
    private static readonly ConcurrentDictionary<string, string> Incidents = new();

    public static string Quest(string defName) => Quests.GetOrAdd(defName, n => QuestPrefix + n);
    public static string Incident(string defName) => Incidents.GetOrAdd(defName, n => IncidentPrefix + n);
}
