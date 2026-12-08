using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace Multiplayer.Client.Guardrails
{
    // The cancel points of design S section 4. A guard in this folder greys an action out in the interface; a cancel
    // skips the same action inside the simulation, so a forged command does nothing while the server forbids it. Every
    // cancel reads only the flag, the command's own data and world state, which every client holds equally. It draws no
    // random number and does the same on every client. C1 may run after the sync layer's prefix
    // (SyncMethods.TryTakeOrderedJob_Prefix) has taken a job id. Apart from that id, a cancel changes no state but the
    // skipped method, and the launch picker cancel also closes the session at the engine's tile. C1, C2 and C5 act only
    // inside a command, and the launch picker cancel inside a command or the map tick; the interface's own call, which
    // the sync intercepts and sends, runs as before.

    /// <summary>
    /// C1 (GRAV-PILOT) and C2(b) (MONO-AWAKEN): a forged ordered job. Decompile 1.6.4871:
    /// Pawn_JobTracker.TryTakeOrderedJob(Job, JobTag?, bool) (Pawn_JobTracker.cs:889) and
    /// TryTakeOrderedJobPrioritizedWork(Job, WorkGiver, IntVec3) (:875), both synced (SyncMethods.cs:41-42). The pilot
    /// console's option orders JobDefOf.PilotConsole (CompPilotConsole.cs:344-347); OrderActivation orders
    /// JobDefOf.ActivateMonolith (Building_VoidMonolith.cs:571-579).
    /// </summary>
    [HarmonyPatch]
    static class OrderedJobCancel
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob));
            yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker),
                nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork));
        }

        static bool Prefix(Job job, ref bool __result)
        {
            if (!Multiplayer.ExecutingCmds) return true;
            if (UnsafeActions.Allowed) return true;

            var def = job?.def;
            string id = null;
            if (def != null && def == JobDefOf.PilotConsole) id = "GRAV-PILOT";
            else if (def != null && def == JobDefOf.ActivateMonolith && UnsafeActions.NextIsVoidAwakening) id = "MONO-AWAKEN";
            if (id == null) return true;

            __result = false;
            return UnsafeActions.Cancel(id);
        }
    }

    /// <summary>
    /// C2(a) (MONO-AWAKEN): Building_VoidMonolith.OrderActivation(Pawn, bool) (Building_VoidMonolith.cs:571-579) orders
    /// the ActivateMonolith job and then may add the historical "pawn sent to activate" message. It is reached from the
    /// synced Activate option (SyncDelegates.cs:277) and from OrderForceTarget (:552-569). The whole method is skipped, so
    /// neither the job nor the message happens.
    /// </summary>
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.OrderActivation))]
    static class MonolithOrderActivationCancel
    {
        static bool Prefix()
        {
            if (!Multiplayer.ExecutingCmds) return true;
            if (UnsafeActions.Allowed || !UnsafeActions.NextIsVoidAwakening) return true;
            return UnsafeActions.Cancel("MONO-AWAKEN");
        }
    }

    /// <summary>
    /// GRAV-PILOT, the launch picker: CompPilotConsole.StartChoosingDestination_NewTemp(bool launching)
    /// (CompPilotConsole.cs:61-204) opens the landing-tile picker, or begins the takeoff at once under the debug setting
    /// skipGravshipTileSelection (:67-71). Inside the simulation it is called by the pre-launch confirmation's confirm
    /// (lambda 0 of RitualOutcomeEffectWorker_GravshipLaunch.Apply, synced at SyncDelegates.cs:108) and the debug "Launch
    /// instantly" gizmo (SyncDelegates.cs:104), both in a command, and by the launch ritual's outcome on a map with a grav
    /// anchor (RitualOutcomeEffectWorker_GravshipLaunch.cs:37-41), in the map tick. A launch ritual under way when the flag
    /// turns off reaches it that way. While the flag is off the picker does not open, and the GravshipTravelSession that
    /// the pre-launch confirmation opened at the engine's tile closes, so no map stays paused. Only a session there that
    /// waits before takeoff closes. The session postfix
    /// (PatchPilotConsoleStartChoosingDestination) opens no session for the skipped call. The view-range gizmo passes
    /// launching false and runs. The interface's own call, outside a command and the tick, runs as before. C5 stays as the
    /// backstop for a picker that opened while the flag was on.
    /// </summary>
    [HarmonyPatch(typeof(CompPilotConsole), nameof(CompPilotConsole.StartChoosingDestination_NewTemp))]
    static class ChooseDestinationCancel
    {
        static bool Prefix(CompPilotConsole __instance, bool launching)
        {
            if (Multiplayer.Client == null || !launching) return true;
            if (!Multiplayer.ExecutingCmds && !Multiplayer.Ticking) return true;
            if (UnsafeActions.Allowed) return true;

            // Only a session that waits before takeoff: a forged confirm for a console on a map whose takeoff is under way,
            // or on a destination map with its landing placement, leaves that session to its own end.
            var map = __instance.engine?.Map;
            if (map != null) GravshipTravelUtils.CloseSessionAt(map.Tile, onlyBeforeTakeoff: true);
            return UnsafeActions.Cancel("GRAV-PILOT");
        }
    }

    /// <summary>
    /// C5 (GRAV-PILOT): the landing-tile confirm, synced as lambda 5 of CompPilotConsole.StartChoosingDestination_NewTemp
    /// (SyncDelegates.cs:107). In 1.6.4871 that lambda is &lt;&gt;c__DisplayClass14_1.&lt;StartChoosingDestination_NewTemp&gt;b__5,
    /// the launch action that CheckConfirmSettle runs: DestroyTreesAroundSubstructure, ConsumeFuel and InitiateTakeoff
    /// (CompPilotConsole.cs:120-126). Its closure holds tile and CS$&lt;&gt;8__locals1, the method's closure with
    /// launching. The game makes this lambda only when launching is true (:118), and the sync sends that outer launching
    /// with the command, so the prefix does not read it: a forged false would otherwise let the launch through.
    /// TargetMethod checks the closure's shape by field name and throws at patch time if a game update moved the lambda.
    /// </summary>
    [HarmonyPatch]
    static class LandingConfirmCancel
    {
        static MethodBase TargetMethod()
        {
            var lambda = MpMethodUtil.GetLambda(typeof(CompPilotConsole),
                nameof(CompPilotConsole.StartChoosingDestination_NewTemp), lambdaOrdinal: 5);
            var closure = lambda.DeclaringType;
            var hasTile = AccessTools.DeclaredField(closure, "tile") != null;
            var hasLaunching = closure.GetFields(AccessTools.all)
                .Any(f => AccessTools.DeclaredField(f.FieldType, "launching")?.FieldType == typeof(bool));
            if (!hasTile || !hasLaunching)
                throw new Exception(
                    $"Lambda 5 of CompPilotConsole.StartChoosingDestination_NewTemp is in {closure.FullName}, which is " +
                    "not the launch closure (a tile field and an outer closure with launching). The landing confirm " +
                    "cancel cannot be patched.");
            return lambda;
        }

        static bool Prefix()
        {
            if (!Multiplayer.ExecutingCmds) return true;
            if (UnsafeActions.Allowed) return true;
            return UnsafeActions.Cancel("GRAV-PILOT");
        }
    }

    /// <summary>
    /// C6 (MONO-AWAKEN): Building_VoidMonolith.Activate(Pawn) (Building_VoidMonolith.cs:299-311) raises the level. Its
    /// callers are JobDriver_ActivateMonolith's last toil (JobDriver_ActivateMonolith.cs:78-86) and the scenario's
    /// auto-activation in Tick (Building_VoidMonolith.cs:212-225), both in the map tick, and the debug "Dev activate"
    /// gizmo (:674-681, synced at SyncDelegates.cs:272), the only caller inside a command. In the map tick only a pawn on
    /// the ActivateMonolith job is stopped: this is the backstop for a job ordered while the flag was on. The
    /// auto-activation is left alone, and a skip there would repeat every tick because only Activate resets its timer
    /// (:310). Inside a command every call is stopped, since the gizmo hands Activate a random colonist with any job.
    /// </summary>
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.Activate))]
    static class MonolithActivateCancel
    {
        static bool Prefix(Pawn pawn)
        {
            if (Multiplayer.Client == null) return true;
            if (UnsafeActions.Allowed || !UnsafeActions.NextIsVoidAwakening) return true;
            var job = pawn?.CurJobDef;
            var onTheActivateJob = job != null && job == JobDefOf.ActivateMonolith;
            if (!onTheActivateJob && !Multiplayer.ExecutingCmds) return true;
            return UnsafeActions.Cancel("MONO-AWAKEN");
        }
    }

    /// <summary>
    /// ARCHON-MOVE (IDEO-2): Quest.Accept(Pawn) (Quest.cs:344-357), synced (SyncMethods.cs:159), for a quest that holds a
    /// QuestPart_NewColony. The part listens to the accept signal and opens Dialog_ChooseThingsForNewColony on every PC,
    /// whose callbacks run on the PC whose player clicks. While the server does not allow unsafe actions the accept is
    /// refused inside the command, before it touches the quest: acceptanceTick, accepterPawn and the signal stay as they
    /// were, and the quest stays NotYetAccepted. The priority is above StampQuestOwnerOnAccept's (Priority.First), so the
    /// owner stamp is never written for a refused accept. It reads the flag and the quest's parts, which every PC holds
    /// equally; the interface's own call, which the sync intercepts and sends, runs as before. With
    /// ArchonexusAcceptGuard it is one pair (ArchonexusPair): both are applied or neither is.
    /// </summary>
    [HarmonyPatch(typeof(Quest), nameof(Quest.Accept))]
    [HarmonyPriority(Priority.First + 1)]
    static class ArchonexusAcceptCancel
    {
        static bool Prepare() => ArchonexusPair.Whole;

        static bool Prefix(Quest __instance)
        {
            if (!Multiplayer.ExecutingCmds) return true;
            if (UnsafeActions.Allowed) return true;
            if (!__instance.PartsListForReading.Any(part => part is QuestPart_NewColony)) return true;
            return UnsafeActions.Cancel("ARCHON-MOVE");
        }
    }

    /// <summary>
    /// ORBIT-TRAVEL (ODY-12): the synced launches that carry an arrival action of any type: CompLaunchable.TryLaunch (pods
    /// and loaded shuttles), CaravanShuttleUtility.LaunchShuttle, ShipJob_Wait.Launch and the Royalty permit's local
    /// function Launch (the four that GiftLaunchOnOtherPaths and GiftLaunchInCommand patch, PodGiftPatches.cs). A launch
    /// whose destination tile is on a space layer (the layer def's isSpace) is refused inside the command, while the server
    /// does not allow unsafe actions and OrbitTravelRule.Applies, before it consumes fuel, pods or passengers, when it would
    /// make or enter a map there: any arrival action whose GeneratesMap is true (VisitSpace, VisitSite, AttackSettlement,
    /// TransportShip), TransportersArrivalAction_LandInSpecificCell (an orbit map that already exists), and a launch with no
    /// action at all to a tile that holds a map (TravellingTransporters.Arrived then lands in that map). A gift, a visit or
    /// a trade makes no map and is not refused. A tile that holds a colony's home map is never refused: landing in it makes
    /// no new map (OrbitTravelRule.IsColonyHome), the same verdict as the guards.
    /// The tile is the argument of the method (destinationTile, or tile in the permit's local function), found by its
    /// type. The priority is above the gift prefixes' (Priority.First), so a refused launch is never rewritten first. It
    /// reads the flag, the arrival action and the world's maps, which every PC holds equally; the interface's own call,
    /// which the sync intercepts and sends, runs as before. The class and the option guards are one pair (OrbitPair): if
    /// the game lost any method or parameter they patch, none of them is applied and one error says so.
    /// </summary>
    [HarmonyPatch]
    [HarmonyPriority(Priority.First + 1)]
    static class OrbitTravelCancel
    {
        static bool Prepare() => OrbitPair.Whole;

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch));
            yield return AccessTools.Method(typeof(CaravanShuttleUtility), nameof(CaravanShuttleUtility.LaunchShuttle));
            yield return AccessTools.Method(typeof(ShipJob_Wait), "Launch");
            yield return MpMethodUtil.GetLocalFunc(typeof(RoyalTitlePermitWorker_CallShuttle),
                nameof(RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan), localFunc: "Launch");
        }

        static bool Prefix(TransportersArrivalAction arrivalAction, object[] __args)
        {
            if (!Multiplayer.ExecutingCmds) return true;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies) return true;
            if (!GoesToOrbit(arrivalAction, __args)) return true;
            return UnsafeActions.Cancel("ORBIT-TRAVEL");
        }

        private static bool GoesToOrbit(TransportersArrivalAction arrivalAction, object[] args)
        {
            var found = false;
            var tile = default(PlanetTile);
            foreach (var arg in args)
            {
                if (arg is not PlanetTile t) continue;
                tile = t;
                found = true;
                break;
            }

            if (!found || !OrbitTravelRule.IsSpace(tile)) return false;
            if (Find.Maps.Any(map => map.Tile == tile && OrbitTravelRule.IsColonyHome(map))) return false;
            if (arrivalAction == null) return Find.Maps.Any(map => map.Tile == tile);
            return arrivalAction.GeneratesMap || arrivalAction is TransportersArrivalAction_LandInSpecificCell;
        }
    }
}
