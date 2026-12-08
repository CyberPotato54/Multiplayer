using RimWorld;
using Verse;

namespace Multiplayer.Client
{
    // Game caches that keep a result for one value of Find.TickManager.TicksGame on objects that outlive Current.Game:
    // Def objects and static fields. Any other key they use survives a load too (a map's uniqueID, a thingIDNumber, a
    // def). A client that loads in the same process can reach a TicksGame it has already simulated (a rejoin or a
    // reconnect replays from an older join point, and in async time another map's counter can hold the same value). It
    // then answers from the old game and skips the check's Rand draws. A storyteller pick at that tick draws fewer
    // values and chooses another incident than the other clients, so the client desyncs. The MultiplayerGame
    // constructor, which runs on every multiplayer load, sets the fields back to the values a fresh process starts
    // with, so every client holds the caches that a player who joins from the same save holds.
    //
    // Left alone: GravshipUtility.tmpMapToGravship is keyed by the Map object, and a load builds new maps, so no entry
    // from the old game can be read. RitualObligationTargetWorker_ChildBirth's list is filled from UI calls (gizmos,
    // float menus, the ritual window) on each client, so a reset would not make the clients agree. The tick caches
    // keyed by Pawn, Map, District or Caravan objects (Region, AnimalPenConnectedDistrictsCalculator,
    // MetalhorrorUtility, CaravanArrivalTimeEstimator, WorkGiver_TakeToPen, RitualBehaviorWorker_GravshipLaunch) match
    // no object of a new game. Game.LoadGame clears ChildcareUtility's and SlaveRebellionUtility's itself.
    public static class TickCaches
    {
        // IncidentWorker.CanFireNow and QuestScriptDef.CanRun answers, set back to a fresh process's. Also called before
        // and after each colony's storyteller turn (QuestVerdictTurn), so a colony never takes another colony's answer.
        public static void ResetCanRun()
        {
            // IncidentWorker.CanFireNow (lastCheckCanRunTick, lastCanRunResult). IncidentDef.Worker would create the
            // worker of a def that no one has asked yet; a fresh process has none.
            foreach (var def in DefDatabase<IncidentDef>.AllDefs)
            {
                if (def.workerInt is not { } worker) continue;

                worker.lastCheckCanRunTick = 0;
                worker.lastCanRunResult = false;
            }

            // QuestScriptDef.CanRun, keyed on the tick and the points
            foreach (var def in DefDatabase<QuestScriptDef>.AllDefs)
            {
                def.lastCheckCanRunTick = 0;
                def.lastCheckCanRunPoints = 0;
                def.lastCanRunResult = false;
            }
        }

        public static void Reset()
        {
            ResetCanRun();

            // Fire.TickInterval draws Rand.Value for its sparks only while fireCount is below 15
            Fire.fireCount = 0;
            Fire.lastFireCountUpdateTick = 0;

            // The candidates feed a weighted random pick of the cell; -99999 is the field's initializer in the game
            LargeBuildingCellFinder.lastCalculatedCandidatesTick = -99999;
            LargeBuildingCellFinder.locationCandidates.Clear();

            // Each map's last vent check, under Map.uniqueID. A vent that finds the current tick there takes the stored
            // result and skips Rand.MTBEventOccurs.
            CompAncientVent.sharedLastCheckMtbTickPerMap.Clear();
            CompAncientVent.sharedLastMtbCheckDidOccurPerMap.Clear();

            // CanGetResources results keyed on the map's uniqueID, the pawn's thingIDNumber and defs; they gate the
            // delivery jobs to frames and blueprints. -1 is the tick field's initializer in the game.
            GenConstruct.canGetResourcesCache.Clear();
            GenConstruct.canGetResourcesCacheTick = -1;

            // Failed resource searches keyed on the pawn's thingIDNumber and the def; a hit skips the search for a
            // delivery job. -1 is the tick field's initializer in the game.
            WorkGiver_ConstructDeliverResources.noReachableResourceCache.Clear();
            WorkGiver_ConstructDeliverResources.noReachableResourceCacheTick = -1;

            // Each ideoligion's food precepts under the Ideo object, never cleared by the game. A load builds new Ideo
            // objects, so no old entry can be read; this only drops them. A reform drops its ideoligion's entry
            // (Patches/IdeoReformCache.cs).
            FoodUtility.ideoIngestThoughtsCache.Clear();
        }
    }

    // The colonies' storyteller turns of one world tick share TicksGame, which keys the CanRun answers that incident
    // workers and quest defs keep. The storyteller fires only on an interval tick, so each colony's turn there starts
    // from fresh answers, and the last colony's answers are dropped again after its turn, so a reader later in the same
    // tick (a quest part, a queued incident) does not reuse them (FactionRepeater.StorytellerTickPatch). Not used without
    // multifaction.
    public static class QuestVerdictTurn
    {
        public static void ForTurn()
        {
            if (Multiplayer.Client == null) return;
            if (Multiplayer.game?.gameComp is not { multifaction: true }) return;
            if (Find.TickManager.TicksGame % 1000 != 0) return;

            TickCaches.ResetCanRun();
        }
    }
}
