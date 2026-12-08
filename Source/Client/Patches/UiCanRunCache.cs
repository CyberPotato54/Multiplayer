using System;
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Client.Factions;
using RimWorld;
using RimWorld.QuestGen;

namespace Multiplayer.Client
{
    // Law 1 (the interface never writes simulated state), for the two answer caches that the simulation reads.
    // Decompile 1.6.4871: IncidentWorker.CanFireNow (RimWorld/IncidentWorker.cs:140-153) keeps its answer in
    // lastCheckCanRunTick and lastCanRunResult, and QuestScriptDef.CanRun (RimWorld/QuestScriptDef.cs:170-198) in
    // lastCheckCanRunTick, lastCheckCanRunPoints and lastCanRunResult. A hit on the tick (and the points) returns the
    // stored answer and skips the incident's or the quest's TestRun and its Rand draws. Both keys are the viewing
    // client's Find.TickManager.TicksGame, so a call from the interface stamps the caches on that one PC. The callers that
    // reach them from the interface are the dev menus and tables (DebugActionsQuests, DebugActionsIncidents,
    // DebugActionsRoyalty, the StorytellerComp debug table) and the ritual windows built outside a command:
    // RitualAttachableOutcomeEffectWorker_DiscoverAncientComplex.CanApplyNow (:39) asks CanRun when such a window is
    // built from SocialCardUtility's role-change menu (:513, :530) or CompPsylinkable's float menu (:190), and from the
    // mod's own CancelTargetableAbilityWithConfirmation.Prefix (Abilities.cs:16-17), which calls
    // ability.ConfirmationDialog for the ritual-starting abilities (StartRitual, StartAnimaLinking, StartRitualOnPawn)
    // and so reaches CanApplyNow and CanRun while a player picks a target. The faction
    // comms dialog (FactionDialogMaker:174) is not one: the job driver builds it inside the map tick and its relinks run
    // in the synced dialog-option command; Precept_Ritual.ShowRitualBeginWindow is a sync method. If the simulation
    // asks for the same def at the same tick value (and points) after an interface call, that PC answers from the stamp
    // and skips the draws the other PCs make, and a joiner, whose caches are empty, makes them too.
    //
    // Outside a tick or a command, in a multiplayer game, the two patches save the cache fields before the call and put
    // them back after it (a finalizer, so an exception restores them too). The interface gets its answer and the
    // simulation's cache is as it was. Inside a tick or a command, and without a client, the call is vanilla. The Rand
    // draws of the interface's TestRun need no patch: every world tick, map tick and command pushes its own state
    // (AsyncWorldTimeComp.PreContext, AsyncTimeComp.PreContext) and pops it, so a draw outside them lands in the state
    // that no simulated code reads. The test is "a client and not in a tick or a command", which is wider than
    // Multiplayer.InInterface, so the patch also acts in a long event or a ConstantTicker outside a command. That is
    // safe: simulated code that runs there writes no stamp, on any PC, a joiner holds empty caches, and
    // a later call at the same tick value makes its draws on every PC.
    //
    // The quest patch also saves and restores LargeBuildingCellFinder's two statics (lastCalculatedCandidatesTick and
    // locationCandidates, decompile LargeBuildingCellFinder.cs:11-13, :37-43, :112-134). They are a cache keyed on the
    // tick alone (not the map), and QuestNode_Root_UnnaturalDarkness.TestRunInt (:26-41) reaches them through TryFindCell
    // from CanRun. An interface CanRun would leave one map's candidates under a tick that another map's simulated pick
    // reaches. The other users reach TryFindCell only from TryExecuteWorker or RunInt (IncidentWorker_FleshmassHeart,
    // PitGate and FleshbeastAttack; QuestNode_Root_VoidAwakening), which run in a command. The other tick-keyed statics
    // that those paths can reach need nothing: GravshipUtility.GetPlayerGravEngine_NewTemp (lastCachedEngineTick) holds
    // a pure lookup of the map's engine and draws nothing, and CellFinderUtility's distance grid is rebuilt on each call.
    internal static class UiCanRunCache
    {
        // The interface's call: a client, and neither a world tick, a map tick nor a command.
        public static bool IsInterfaceCall => Multiplayer.Client != null && !FactionAddContext.InTickOrCommand;

        public static void RequireFields(Type type, params string[] names)
        {
            foreach (var name in names)
                if (AccessTools.Field(type, name) == null)
                    throw new InvalidOperationException(
                        $"UiCanRunCache: {type.FullName}.{name} is gone; the interface call would write the simulation's cache.");
        }
    }

    internal struct IncidentStamp
    {
        public bool saved;
        public int tick;
        public bool result;
    }

    [HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.CanFireNow))]
    static class IncidentCanFireNowUi
    {
        static bool Prepare()
        {
            UiCanRunCache.RequireFields(typeof(IncidentWorker), "lastCheckCanRunTick", "lastCanRunResult");
            return true;
        }

        static void Prefix(IncidentWorker __instance, out IncidentStamp __state)
        {
            __state = default;
            if (!UiCanRunCache.IsInterfaceCall) return;

            __state.saved = true;
            __state.tick = __instance.lastCheckCanRunTick;
            __state.result = __instance.lastCanRunResult;
        }

        static void Finalizer(IncidentWorker __instance, IncidentStamp __state)
        {
            if (!__state.saved) return;

            __instance.lastCheckCanRunTick = __state.tick;
            __instance.lastCanRunResult = __state.result;
        }
    }

    internal struct QuestStamp
    {
        public bool saved;
        public int tick;
        public int points;
        public bool result;
        public int cellTick;
        public List<LocationCandidate> candidates;
    }

    // The float overload CanRun(points, target) builds a slate and calls this one.
    [HarmonyPatch(typeof(QuestScriptDef), nameof(QuestScriptDef.CanRun), new[] { typeof(Slate), typeof(IIncidentTarget) })]
    static class QuestCanRunUi
    {
        static bool Prepare()
        {
            UiCanRunCache.RequireFields(typeof(QuestScriptDef), "lastCheckCanRunTick", "lastCheckCanRunPoints", "lastCanRunResult");
            UiCanRunCache.RequireFields(typeof(LargeBuildingCellFinder), "lastCalculatedCandidatesTick", "locationCandidates");
            return true;
        }

        static void Prefix(QuestScriptDef __instance, out QuestStamp __state)
        {
            __state = default;
            if (!UiCanRunCache.IsInterfaceCall) return;

            __state.saved = true;
            __state.tick = __instance.lastCheckCanRunTick;
            __state.points = __instance.lastCheckCanRunPoints;
            __state.result = __instance.lastCanRunResult;
            __state.cellTick = LargeBuildingCellFinder.lastCalculatedCandidatesTick;
            __state.candidates = new List<LocationCandidate>(LargeBuildingCellFinder.locationCandidates);
        }

        static void Finalizer(QuestScriptDef __instance, QuestStamp __state)
        {
            if (!__state.saved) return;

            __instance.lastCheckCanRunTick = __state.tick;
            __instance.lastCheckCanRunPoints = __state.points;
            __instance.lastCanRunResult = __state.result;
            LargeBuildingCellFinder.lastCalculatedCandidatesTick = __state.cellTick;
            LargeBuildingCellFinder.locationCandidates.Clear();
            LargeBuildingCellFinder.locationCandidates.AddRange(__state.candidates);
        }
    }
}
