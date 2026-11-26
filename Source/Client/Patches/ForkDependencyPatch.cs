using HarmonyLib;
using Multiplayer.Common;
using Verse;

namespace Multiplayer.Client.Patches
{
    // Mods such as Multiplayer Compatibility depend on the upstream id. The fork runs under its own package id and
    // stands in for upstream, so that dependency counts as met. Only the mod list page reads this getter. The postfix
    // turns a failed check into a pass for the upstream id and leaves every other result as the game computed it.
    [EarlyPatch]
    [HarmonyPatch(typeof(ModDependency), nameof(ModDependency.IsSatisfied), MethodType.Getter)]
    static class ForkDependencyPatch
    {
        static void Postfix(ModDependency __instance, ref bool __result)
        {
            if (!__result && ForkIds.SatisfiesDependency(__instance.packageId))
                __result = true;
        }
    }
}
