using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The important quest gate per colony (design 4.13, OD2-QUEST-1). Vanilla's <c>BeenGivenQuest</c> asks whether any
/// quest in the one quest manager has the root, so the first colony's grav engine quest blocks every other colony. In a
/// multifaction game a quest counts only for its own colony. A colony is a real player faction: a candidate counts only
/// when it is in the real set, and the spectator is never in it.
/// </summary>
public static class QuestGatingRule
{
    /// <summary>
    /// A quest's colony: its owner record (W3) when real; else the first real owner among the map parents its parts
    /// name, in part order; else the first real faction among its spawn parts' pawn factions (a quest from before 5707,
    /// such as MechanoidSignal, which aims its spawn parts through a colonist); else null, which counts for nobody.
    /// </summary>
    public static int? ColonyOf(int? ownerRecord, IReadOnlyList<int?> mapParentOwnerIds,
        IReadOnlyList<int?> spawnPawnFactionIds, IReadOnlyCollection<int> real)
    {
        if (ownerRecord is { } record && real.Contains(record)) return record;

        foreach (var owner in mapParentOwnerIds)
            if (owner is { } id && real.Contains(id))
                return id;

        foreach (var faction in spawnPawnFactionIds)
            if (faction is { } id && real.Contains(id))
                return id;

        return null;
    }

    /// <summary>
    /// Whether the colony was given a quest of the root: any quest of the root belongs to it. A quest whose colony is
    /// null counts for nobody, so an unattributed quest blocks no colony.
    /// </summary>
    public static bool BeenGivenTo(int colony, IEnumerable<int?> coloniesOfQuestsWithTheRoot)
    {
        foreach (var questColony in coloniesOfQuestsWithTheRoot)
            if (questColony == colony)
                return true;

        return false;
    }
}
