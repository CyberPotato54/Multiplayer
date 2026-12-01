#nullable enable
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Multiplayer.Client.Factions;

/// <summary>
/// "My pawns" (F3), the send side of the gate. The three synced order methods are called from the interface by the float
/// menu, by the draft button and by mods that have a button of their own. When the local player calls one of them for a
/// pawn that another player of the colony claimed, the call is stopped before it sends anything and a message gives the
/// reason. It runs only for a call that would send (Multiplayer.ShouldSync), so it changes no state on any client and
/// refuses no command: a command that arrives is executed as always. The prefixes are of the first priority so they run
/// before the send that the sync transpiler puts at the start of each body.
/// </summary>
public static class PawnClaimSendGuard
{
    /// <summary>
    /// A harness hook: set by the rig's forge-order verb for the length of one call, to show that the gate is interface only.
    /// It is public because the harness driver is another assembly and no InternalsVisibleTo exists; it changes only whether
    /// the local interface call is stopped, never a command.
    /// </summary>
    public static bool bypass;

    public static bool Allow(Pawn? pawn)
    {
        if (!Multiplayer.ShouldSync) return true;
        if (bypass) return true;

        var reason = PawnClaimGate.Reason(pawn);
        if (reason == null) return true;

        Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
        return false;
    }
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob))]
[HarmonyPriority(Priority.First)]
static class ClaimedOrderGuard
{
    static bool Prefix(Pawn_JobTracker __instance) => PawnClaimSendGuard.Allow(__instance.pawn);
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork))]
[HarmonyPriority(Priority.First)]
static class ClaimedOrderPrioritizedGuard
{
    static bool Prefix(Pawn_JobTracker __instance) => PawnClaimSendGuard.Allow(__instance.pawn);
}

[HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.Drafted), MethodType.Setter)]
[HarmonyPriority(Priority.First)]
static class ClaimedDraftGuard
{
    static bool Prefix(Pawn_DraftController __instance) => PawnClaimSendGuard.Allow(__instance.pawn);
}
