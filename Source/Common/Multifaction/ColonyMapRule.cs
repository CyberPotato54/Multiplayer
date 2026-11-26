using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>What the colony map rule reads from one map: the parent site's faction and def, and how the map was spawned.</summary>
public readonly record struct ColonyMapFacts(int? ParentFactionId, bool ParentFactionIsPlayer,
    bool ParentCanBePlayerHome, bool SpawnedViaGravshipLanding);

/// <summary>
/// The colony map rule (multifaction spec 3.2, addendum 3.1). It answers what <c>Map.IsPlayerHome</c> answers under the
/// spectator patch, as a rule over plain facts, so it reads no local faction.
/// </summary>
public static class ColonyMapRule
{
    /// <summary>
    /// True for a map spawned by a gravship landing, and for a map whose parent is a player faction's site that can be
    /// a player home. Otherwise the answer is <paramref name="hasGravEngine"/>, which is called only then.
    /// </summary>
    public static bool IsColonyMap(ColonyMapFacts f, Func<bool> hasGravEngine)
    {
        if (f.SpawnedViaGravshipLanding) return true;
        if (f.ParentFactionId != null && f.ParentFactionIsPlayer && f.ParentCanBePlayerHome) return true;
        return hasGravEngine();
    }

    /// <summary>
    /// The census's test: the parent is exactly this faction and the map is a colony by the first two branches. It
    /// never asks about a grav engine and does not read <see cref="ColonyMapFacts.ParentFactionIsPlayer"/>, because the
    /// id test covers it.
    /// </summary>
    public static bool IsHomeOf(ColonyMapFacts f, int factionId) =>
        f.ParentFactionId == factionId && (f.SpawnedViaGravshipLanding || f.ParentCanBePlayerHome);
}
