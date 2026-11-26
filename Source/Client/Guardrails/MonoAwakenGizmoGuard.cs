using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// MONO-AWAKEN (void awakening, ANO-7): the monolith's Activate gizmo while the next level is VoidAwakened.
    /// Decompile 1.6.4871: Building_VoidMonolith.GetGizmos (Building_VoidMonolith.cs:634-695) yields, while the level
    /// advances by activation, one Command_Action with the UIIcon (:647-665) whose action begins targeting. The gizmo is
    /// found by UnsafeActions.IsActivateGizmo, the rule plan-L2 shares ("Interface for L6"). A gizmo vanilla already
    /// disabled keeps vanilla's reason. Runs last, after L2's confirmation wrap of the same gizmo.
    /// Owner answer 2 (A233): stays until rig row R-MONO-END passes; then this entry, both classes and the guide line go.
    /// </summary>
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetGizmos))]
    [HarmonyPriority(Priority.Last)]
    static class MonoAwakenGizmoGuard
    {
        public const string Id = "MONO-AWAKEN";

        static void Postfix(Building_VoidMonolith __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !UnsafeActions.NextIsVoidAwakening) return;
            __result = UnsafeActions.Disabled(__result, g => UnsafeActions.IsActivateGizmo(g, __instance),
                UnsafeActionTable.TooltipOf(Id));
        }
    }
}
