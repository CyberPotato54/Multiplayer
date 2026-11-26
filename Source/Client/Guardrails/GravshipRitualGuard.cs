using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// GRAV-RITUAL (findings OD-1 to OD-8): the gravship launch ritual's gizmo on the pilot console. Decompile 1.6.4871:
    /// Precept_Ritual.GetGizmoFor(TargetInfo) (Precept_Ritual.cs:686) yields the Command_Ritual; Thing.GetGizmos asks
    /// every ritual of the player's ideos (Thing.cs:1414-1424); Precept_GravshipLaunch is a Precept_Ritual
    /// (Precept_GravshipLaunch.cs:8). Gravships are banned, so the gizmo is disabled whatever vanilla says.
    /// </summary>
    [HarmonyPatch(typeof(Precept_Ritual), nameof(Precept_Ritual.GetGizmoFor))]
    static class GravshipRitualGuard
    {
        public const string Id = "GRAV-RITUAL";

        static void Postfix(Precept_Ritual __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || __instance is not Precept_GravshipLaunch) return;
            __result = UnsafeActions.Disabled(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }
}
