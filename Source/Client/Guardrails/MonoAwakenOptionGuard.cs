using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// MONO-AWAKEN (void awakening, ANO-7): the monolith's Activate float option while the next level is VoidAwakened.
    /// Decompile 1.6.4871: Building_VoidMonolith.GetFloatMenuOptions(Pawn) (Building_VoidMonolith.cs:697-739) yields,
    /// when the monolith can be activated, one live option labelled with the level's activateFloatMenuText whose action
    /// orders the activation (:729-732). The option is found by its label, UnsafeActions.ActivateOptionLabel, the rule
    /// plan-L2 shares ("Interface for L6"); a dead option stays as it is. Runs last, after L2's confirmation wrap.
    /// Owner answer 2 (A233): stays until rig row R-MONO-END passes; then this entry, both classes and the guide line go.
    /// </summary>
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions))]
    [HarmonyPriority(Priority.Last)]
    static class MonoAwakenOptionGuard
    {
        public const string Id = "MONO-AWAKEN";

        static void Postfix(Building_VoidMonolith __instance, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !UnsafeActions.NextIsVoidAwakening) return;
            var label = UnsafeActions.ActivateOptionLabel(__instance);
            __result = UnsafeActions.Dead(__result, o => o.Label == label, UnsafeActionTable.TooltipOf(Id));
        }
    }
}
