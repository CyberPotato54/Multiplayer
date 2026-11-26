using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// GRAV-PILOT (findings OD-1 to OD-8): the "Pilot gravship" float option of the pilot console. Decompile 1.6.4871:
    /// CompPilotConsole.CompFloatMenuOptions(Pawn) (CompPilotConsole.cs:327-347) yields either one dead option with
    /// vanilla's reason or the one live option, whose action orders the PilotConsole job. The live one becomes dead.
    /// </summary>
    [HarmonyPatch(typeof(CompPilotConsole), nameof(CompPilotConsole.CompFloatMenuOptions))]
    static class GravshipPilotGuard
    {
        public const string Id = "GRAV-PILOT";

        static void Postfix(ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }
}
