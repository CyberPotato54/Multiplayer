using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches
{
    // OD2-FISH-1. The getter Zone_Fishing.PausedDueToResourceCount rechecks and writes pausedDueToResourceCount and
    // lastPauseCheckTicks once 60 ticks have passed since the last check (decompile RimWorld/Zone_Fishing.cs:116-127,
    // the recheck :224-239). Interface code reaches both: ITab_Fishing.FillTab calls the recheck (decompile
    // ITab_Fishing.cs:77, :84, :94), and the zone's inspect string and float menu options read the getter. A PC that
    // shows the zone changed the flag that ShouldFishNow reads, so its pawns chose other jobs than on the other PCs.
    // While the interface runs, the getter answers the stored flag and the recheck does nothing. The flag then changes
    // only in the map tick (the getter's own recheck, Notify_Fished) and in the synced settings commands, which recheck
    // after they apply (SyncFields.InitFishingZone). Without a client and outside the interface both run as vanilla.
    // Vanilla does not save lastPauseCheckTicks (Zone_Fishing.ExposeData), so FishingZoneSavesPauseCheck saves it in
    // multiplayer: a PC that loads a join point answers the getter as the PCs that kept running do.
    [HarmonyPatch(typeof(Zone_Fishing), nameof(Zone_Fishing.PausedDueToResourceCount), MethodType.Getter)]
    static class FishingZonePausedGetter
    {
        static bool Prefix(Zone_Fishing __instance, ref bool __result)
        {
            if (!Multiplayer.InInterface) return true;

            __result = __instance.pausedDueToResourceCount;
            return false;
        }
    }

    [HarmonyPatch(typeof(Zone_Fishing), nameof(Zone_Fishing.RecheckPausedDueToResourceCount))]
    static class FishingZoneRecheck
    {
        static bool Prefix() => !Multiplayer.InInterface;
    }

    // A251 (L4 review I3). Zone_Fishing.ExposeData saves pausedDueToResourceCount but not lastPauseCheckTicks (decompile
    // RimWorld/Zone_Fishing.cs:31, :384-395), so a PC that loaded a join point, a joiner or a rejoiner, started at
    // int.MinValue and rechecked at its first read, while the PCs that kept running answered the cached flag for up to
    // 59 more ticks. In multiplayer the field is saved too. A save without the key (5707 or single player) loads
    // vanilla's initial value, int.MinValue, so the first read rechecks as before. The field changes only in the map
    // tick and in synced commands (the interface's reads are patched out above), so a PC that loads a join point gets
    // the value the PCs that kept running hold.
    [HarmonyPatch(typeof(Zone_Fishing), nameof(Zone_Fishing.ExposeData))]
    static class FishingZoneSavesPauseCheck
    {
        static void Postfix(Zone_Fishing __instance)
        {
            if (Multiplayer.Client == null) return;

            Scribe_Values.Look(ref __instance.lastPauseCheckTicks, "mpLastPauseCheckTicks", int.MinValue);
        }
    }
}
