using System.Collections.Generic;
using HarmonyLib;
using Verse;

namespace Multiplayer.Client
{
    public class MultiplayerPawnComp : ThingComp
    {
        public int lastMap = -1;
        public int worldPawnRemoveTick = -1;

        // Saved so that a join point (every client saves and reloads) keeps a pending rebase instead of dropping it.
        // The nodes are new in 0.1.3: an older save loads as -1, and an older game never reads them.
        public override void PostExposeData()
        {
            Scribe_Values.Look(ref lastMap, "mpLastMap", -1);
            Scribe_Values.Look(ref worldPawnRemoveTick, "mpWorldPawnRemoveTick", -1);
        }
    }

    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.InitializeComps))]
    static class InitializeCompsPatch
    {
        private static CompProperties props = new(typeof(MultiplayerPawnComp));

        static void Postfix(ThingWithComps __instance)
        {
            if (__instance is Pawn)
            {
                // Initialize comps if null, otherwise AllComps will return ThingWithComps.EmptyCompsList
                __instance.comps ??= new List<ThingComp>();
                MultiplayerPawnComp comp = new MultiplayerPawnComp { parent = __instance, props = props };
                __instance.AllComps.Add(comp);
            }
        }
    }
}
