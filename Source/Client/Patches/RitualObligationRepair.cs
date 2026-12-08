using System;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// IDEO-4, colonies that already exist: a colony made before FactionCreator called Ideo.Notify_GameStarted has no
// Scarification or Blinding obligations until a member event. Once a game day of its own map clock (RitualRepairRule) a
// colony's home map, in that map's tick, calls Notify_GameStarted for the colony's ideos, as vanilla does at every load.
//
// Why every PC runs it alike: the postfix runs inside AsyncTimeComp.Tick, which every PC runs at the same map tick on the
// same state; the colony is Faction.OfPlayer there (AsyncTimeComp.PreContext pushes the map's parent faction); the clock
// is the map's own mapTicks, which the save keeps, so a PC that joins by a join point has the same value. It keeps no flag
// and no state of its own, so a join point taken before, at or after the repair tick makes no difference. The call is
// idempotent: Recache skips a pawn that already holds an obligation, and removes only those of pawns that left the ideo.
// The ritual defs have notifyPlayerOnOpportunity false, so no letter is sent. The call goes through IdeoDialogBlind: vanilla's
// believer count returns 0 while this PC has a Dialog_ConfigureIdeo window open (the Archonexus colony move's dialog;
// Dialog_ReformIdeo is another window), which would let one PC skip a repair the others make. In a multiplayer game that
// read answers closed.
//
// Only a multifaction game: a colony made by FactionCreator exists nowhere else, so a game without multifaction runs as
// 0.1.2 did. The patch has no transpiler and nothing to fail at patch time.
[HarmonyPatch(typeof(Map), nameof(Map.MapPostTick))]
static class RitualObligationRepair
{
    static void Postfix(Map __instance)
    {
        if (Multiplayer.Client == null) return;
        if (!Multiplayer.GameComp.multifaction) return;
        if (AsyncTimeComp.tickingMap != __instance) return;
        if (!ModsConfig.IdeologyActive || Find.IdeoManager.classicMode) return;

        var faction = Faction.OfPlayer;
        if (!PlayerFactions.IsReal(faction) || !MapRouting.IsHomeOf(__instance, faction)) return;
        if (!RitualRepairRule.IsRepairTick(__instance.AsyncTime().mapTicks)) return;
        if (faction.ideos == null) return;

        try
        {
            foreach (var ideo in faction.ideos.AllIdeos)
                IdeoDialogBlind.NotifyGameStarted(ideo);
        }
        catch (Exception e)
        {
            Log.Error($"Ritual obligation repair failed on map {__instance.uniqueID} at map tick {__instance.AsyncTime().mapTicks}: {e}");
        }
    }
}
