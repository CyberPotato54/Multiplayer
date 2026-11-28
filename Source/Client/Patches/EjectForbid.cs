using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// The outfit stand's eject button forbids the apparel in single player (ITab_ContentsOutfitStand). In multiplayer the
// tab's TryDrop is a synced method, so the command runs this postfix on every PC and each one forbids the apparel.
[HarmonyPatch(typeof(Building_OutfitStand), nameof(Building_OutfitStand.TryDrop),
    new[] { typeof(Thing), typeof(IntVec3), typeof(ThingPlaceMode), typeof(int), typeof(Thing) },
    new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
public static class OutfitStandEjectForbids
{
    public static void Postfix(bool __result, Thing dropped)
    {
        if (Multiplayer.Client == null || !Multiplayer.ExecutingCmds || !__result || dropped == null) return;

        if (dropped.TryGetComp(out CompForbiddable comp))
            comp.Forbidden = true;
    }
}
