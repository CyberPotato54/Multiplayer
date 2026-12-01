using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent
{
    /// <summary>
    /// v0.1.2: the Load gizmo of a transport pod that belongs to another colony is disabled with a reason, in a
    /// multifaction game. Vanilla offers it for every selectable pod (CompTransporter.CompGetGizmosExtra has no faction
    /// test), and the command opens a session the sender owns, so DialogLoadTransportersCtorPatch refuses the same
    /// pods (TransporterLoadingOpenRule). Interface only: it reads the local player's faction and writes no state.
    /// </summary>
    [HarmonyPatch(typeof(CompTransporter), nameof(CompTransporter.CompGetGizmosExtra))]
    static class DisableLoadGizmoForOtherColonies
    {
        static void Postfix(CompTransporter __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InInterface) return;
            var reason = TransporterLoadingOpenRule.DisabledReason(__instance, Multiplayer.RealPlayerFaction);
            if (reason == null) return;

            __result = Guardrails.UnsafeActions.Disabled(__result, g => g is Command_LoadToTransporter, reason);
        }
    }

    // A group selection folds the other pods' Load gizmos into the first one (Command_LoadToTransporter.InheritInteractionsFrom),
    // so a disabled pod in the group disables the shown gizmo too, with that pod's reason (the first reason stays).
    [HarmonyPatch(typeof(Command_LoadToTransporter), nameof(Command_LoadToTransporter.InheritInteractionsFrom))]
    static class DisableLoadGroupWithOtherColonies
    {
        static void Postfix(Command_LoadToTransporter __instance, Gizmo other)
        {
            if (!Multiplayer.InInterface) return;
            if (other is not Command_LoadToTransporter otherLoad) return;
            var reason = TransporterLoadingOpenRule.DisabledReason(otherLoad.transComp, Multiplayer.RealPlayerFaction);
            if (reason == null || __instance.Disabled) return;

            __instance.Disable(reason);
        }
    }
}
