using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Util;
using RimWorld;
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
}
