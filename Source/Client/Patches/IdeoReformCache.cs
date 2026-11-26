using HarmonyLib;
using RimWorld;

namespace Multiplayer.Client.Patches
{
    // IDEO-2. FoodUtility.ideoIngestThoughtsCache keeps each ideoligion's food precepts under the Ideo object (decompile
    // RimWorld/FoodUtility.cs:45, filled in AddThoughtsFromIdeo :1082-1085), and the game clears it nowhere. The synced
    // reform IdeoDevelopmentUtility.ApplyChangesToIdeo copies the new ideoligion into the same object (decompile :158),
    // so a PC that filled the cache before the reform, from a float menu for example, kept the old precepts' thoughts
    // while the others used the new ones. The postfix drops the reformed ideoligion's entry on every PC, and each refills
    // it from the new precepts. On the issuing PC it also runs after the interface call that the sync intercepts; that
    // only makes the PC refill once more. Without a client the cache is left as vanilla keeps it.
    [HarmonyPatch(typeof(IdeoDevelopmentUtility), nameof(IdeoDevelopmentUtility.ApplyChangesToIdeo))]
    static class IdeoReformClearsFoodThoughts
    {
        static void Postfix(Ideo ideo)
        {
            if (Multiplayer.Client == null) return;
            FoodUtility.ideoIngestThoughtsCache.Remove(ideo);
        }
    }
}
