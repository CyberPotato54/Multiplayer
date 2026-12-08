#nullable enable
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// "My pawns" (F3), the draw side of the gate: the reason a pawn of the local colony cannot be ordered because another
/// player of the colony claimed it, or null. It only reads (the saved claim table, the local player's name) and changes
/// nothing. The gate is interface only by decision: it is not refused in the command path, because a command carries no
/// name the simulation could judge and any colony mate may take a claim over with one click. A modified or altered client,
/// a mod that gives orders through its own synced method, designations, zones, bills, work priorities and the orders the
/// simulation gives itself are not gated.
/// </summary>
public static class PawnClaimGate
{
    public static string? Reason(Pawn? pawn)
    {
        if (pawn == null || Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true })
            return null;
        if (pawn.Faction == null || pawn.Faction != Multiplayer.RealPlayerFaction)
            return null;
        // A local sitter is not gated: the claims are etiquette between the owner's own friends, and the command refuses him itself
        if (SitterGuard.LocalIsSitterOf(pawn.Faction))
            return null;

        var claimant = Multiplayer.game.worldComp?.pawnClaims?.Table.ClaimantOf(pawn.thingIDNumber);
        return claimant != null && PawnClaimRule.GatesOrders(claimant, Multiplayer.username)
            ? PawnClaimTexts.Reason(claimant)
            : null;
    }
}

// The right-click float menu has one choke point. A rejected report is the game's own greyed answer, and the menu of a
// multiselect drops a rejected pawn silently.
[HarmonyPatch(typeof(FloatMenuMakerMap), nameof(FloatMenuMakerMap.ShouldGenerateFloatMenuForPawn))]
static class ClaimedPawnFloatMenuPatch
{
    static void Postfix(Pawn pawn, ref AcceptanceReport __result)
    {
        if (!__result.Accepted) return;

        var reason = PawnClaimGate.Reason(pawn);
        if (reason != null) __result = reason;
    }
}

// The draft button is disabled with the same reason, and so is its hotkey, which respects a disabled command.
[HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.GetGizmos))]
static class ClaimedPawnDraftGizmoPatch
{
    static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn_DraftController __instance)
    {
        var reason = PawnClaimGate.Reason(__instance.pawn);
        foreach (var gizmo in __result)
        {
            if (reason != null && gizmo is Command_Toggle toggle && toggle.hotKey == KeyBindingDefOf.Command_ColonistDraft)
                toggle.Disable(reason);
            yield return gizmo;
        }
    }
}
