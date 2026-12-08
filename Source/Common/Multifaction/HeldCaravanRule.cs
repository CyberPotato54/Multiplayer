using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// When a colony's caravans and pods in flight are held: the colony has a home map and every one is marked held by the server's
/// pause. Pure: the client reads the home maps and the hold record and asks here.
/// </summary>
public static class HeldCaravanRule
{
    /// <summary>
    /// Whether transport pods and shuttles in flight are held with their colony, as caravans are. True: they wait while
    /// the colony is away. False: only caravans are held and the pods keep flying and land while the colony is away. This
    /// decides whether pods in flight follow the colony. The leave list and the lock on the pods read it, so a change here
    /// needs no other edit.
    /// </summary>
    public static readonly bool HoldPodsInFlight = true;

    public static bool ColonyIsHeld(IReadOnlyList<int> homeMapIds, ISet<int> heldMapIds)
    {
        if (homeMapIds.Count == 0) return false;

        // An indexed loop: walking the interface with an enumerator would box the list's enumerator on every call.
        for (var i = 0; i < homeMapIds.Count; i++)
            if (!heldMapIds.Contains(homeMapIds[i]))
                return false;

        return true;
    }

    /// <summary>
    /// The hold is whole or not at all: while the pawn tick hook is not in place (pawnHoldActive false) no colony is held,
    /// so a caravan never stops while its people keep getting hungry and bleeding with nobody to feed or tend them.
    /// </summary>
    public static bool Holds(bool pawnHoldActive, IReadOnlyList<int> homeMapIds, ISet<int> heldMapIds) =>
        pawnHoldActive && ColonyIsHeld(homeMapIds, heldMapIds);

    /// <summary>
    /// True when pawns were held in a world tick that finished without a throw, yet the hook never ran for any world pawn:
    /// something other than this mod took over the world pawn tick. The hook runs for every living world pawn, held or
    /// not, so with a held caravan (its members are world pawns) a count of zero cannot happen in the unmodded game.
    /// </summary>
    public static bool PawnTickBypassed(int heldPawnCount, int helperCalls) => heldPawnCount > 0 && helperCalls == 0;
}
