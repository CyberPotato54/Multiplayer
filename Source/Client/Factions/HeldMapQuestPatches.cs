using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Util;
using RimWorld.QuestGen;
using Verse;

namespace Multiplayer.Client.Factions;

// HELD-b (design 6.2 rule 2): a genuine world quest never picks a held map. Quest scripts choose a colony map through
// QuestNode_GetMap (a slate map or a Find.Maps entry, both accepted only through IsAcceptableMap) and QuestGen_Get.GetMap
// (Find.Maps filtered by its local function Validator, with a fallback to the first player home when nothing is found
// and canBeSpace). The three postfixes below only turn an acceptance of a held map into a refusal. They apply in any
// context: a held map's own tick never runs, so the filter only removes another colony's held map, and inside a
// colony's map tick or a command IsPlayerHome already excludes other colonies' maps. HeldMaps.IsHeld is false outside
// a multifaction async game, so everywhere else these change nothing.
// When no unheld colony is left the script's own no-map path runs; most scripts then fail their test run and the
// storyteller picks something else.

[HarmonyPatch(typeof(QuestNode_GetMap), nameof(QuestNode_GetMap.IsAcceptableMap))]
static class QuestNodeGetMap_NotHeld
{
    static void Postfix(Map map, ref bool __result)
    {
        if (__result && HeldMaps.IsHeld(map)) __result = false;
    }
}

// The local function is passed as a delegate to Where, so it is never inlined into GetMap.
[HarmonyPatch]
static class QuestGenGetMap_Validator_NotHeld
{
    static MethodBase TargetMethod() =>
        MpMethodUtil.GetLocalFunc(typeof(QuestGen_Get), nameof(QuestGen_Get.GetMap), localFunc: "Validator");

    static void Postfix(Map m, ref bool __result)
    {
        if (__result && HeldMaps.IsHeld(m)) __result = false;
    }
}

// The validator drops held maps, so a held result can only come from the canBeSpace fallback (decompile
// QuestGen_Get.cs:17-20, the first player home). It is replaced by the first player home that is not held, or none.
[HarmonyPatch(typeof(QuestGen_Get), nameof(QuestGen_Get.GetMap))]
static class QuestGenGetMap_Fallback_NotHeld
{
    static void Postfix(ref Map __result)
    {
        if (HeldMaps.IsHeld(__result)) __result = Find.Maps.FirstOrDefault(x => x.IsPlayerHome && !HeldMaps.IsHeld(x));
    }
}
