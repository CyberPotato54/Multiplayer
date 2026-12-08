using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-9 (A1): the monolith's level timers on the world clock. The monolith is one per world in this fork, so its level
// timers are single values that belong to the monolith's colony and to the world. Their judges run in the world tick
// (GameComponent_Anomaly.GameComponentTick: Find.TickManager.TicksGame > fireLevelIncidentTick, GenTicks.TicksGame >
// fireGrayPallTick, TicksGame > nextHarbingerTreeCheckTick), so in the world tick the clock they read is the world's. The
// stamps were made in a map's tick or a command (the activation job, a quest part, a dev command, a harbinger tree's
// tick), so with async time they were on that map's clock. A colony behind the world got its level incident and gray pall
// at the next world tick; a colony ahead waited for the world to catch up. The stamps now take ClockStamps.WorldClock, the
// value the judge reads, and the judges are not touched (this file does not patch GameComponentTick).
//
// What is replaced (decompile and IL of game 1.6.4871):
//   Notify_LevelChanged   three TicksGame reads: lastLevelChangeTick, fireLevelIncidentTick, and the VoidCuriosity entry
//                         (incidentQueue.Add). The third stays: IncidentQueueAddOnMapClock moves that entry from the clock in
//                         force onto the target map's clock, so moving it here would shift it twice.
//   TriggerGrayPall       one GenTicks.TicksGame read (fireGrayPallTick = TicksGame + 300)
//   Notify_HarbingerTreeSpawned and Notify_HarbingerTreeDied   one read each (nextHarbingerTreeCheckTick), made in the
//                         tree's map tick
//   get_TicksSinceLastLevelChange   one read, so the alert and the music transition read lastLevelChangeTick on the clock it
//                         is now written on (interface only, display)
// GameComponentTick's own writes of nextHarbingerTreeCheckTick are made in the world tick, where the clock in force already is
// the judge's, so they are left.
//
// Fail cases, per patch. Each transpiler counts first and, on any other count, logs one error naming the patch and returns the
// instructions as they were (the stamp is the game's, 0.1.2's behaviour). A missing target logs one error in Prepare and the
// patch is not applied. TriggerGrayPall and the two harbinger notices stand alone: their judge is untouched and already on the
// world clock, so a stamp left on the old clock is only 0.1.2's defect, never a half-working pair. lastLevelChangeTick is a pair
// (Notify_LevelChanged writes it, the getter reads it): both sides take the world clock only while the last run of BOTH
// transpilers replaced its reads (LastLevelPaired), and otherwise both read the game's clock, as 0.1.2 did. fireLevelIncidentTick
// does not depend on the getter, so it follows Notify_LevelChanged alone. Harmony runs a transpiler again whenever another patch
// lands on the method, so each flag follows the LAST run.
internal static class AnomalyLevelClock
{
    /// <summary>True when the last run of the Notify_LevelChanged transpiler replaced its two reads.</summary>
    internal static bool LevelChangedApplied;

    /// <summary>True when the last run of the get_TicksSinceLastLevelChange transpiler replaced its read.</summary>
    internal static bool SinceReadApplied;

    /// <summary>The write and the read of lastLevelChangeTick both moved, so both may use the world clock.</summary>
    internal static bool LastLevelPaired => LevelChangedApplied && SinceReadApplied;

    /// <summary>The clock lastLevelChangeTick is written and read on: the world's when the pair applied, else the game's.</summary>
    internal static int LastLevelClock(TickManager tm) => LastLevelPaired ? ClockStamps.WorldClock(tm) : tm.TicksGame;

    internal static FieldInfo Field(string name) => AccessTools.Field(typeof(GameComponent_Anomaly), name);

    /// <summary>A target that is not found: one error, and the patch is not applied. A target found is kept out of inlining.</summary>
    internal static bool Prepare(MethodBase target, string patchName)
    {
        if (target == null)
        {
            Log.Error($"{patchName}: the game method was not found. Was the game changed? The patch is not applied.");
            return false;
        }

        MpUtil.MarkNoInlining(target);
        return true;
    }
}

[HarmonyPatch]
static class AnomalyLevelChangedClock
{
    const string Name = "AnomalyLevelClock (GameComponent_Anomaly.Notify_LevelChanged)";

    static MethodBase TargetMethod() => AccessTools.Method(typeof(GameComponent_Anomaly), "Notify_LevelChanged");

    static bool Prepare() => AnomalyLevelClock.Prepare(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var lastLevel = AnomalyLevelClock.Field("lastLevelChangeTick");
        var fireLevel = AnomalyLevelClock.Field("fireLevelIncidentTick");
        var pairClock = AccessTools.Method(typeof(AnomalyLevelClock), nameof(AnomalyLevelClock.LastLevelClock));
        var worldClock = AccessTools.Method(typeof(ClockStamps), nameof(ClockStamps.WorldClock), new[] { typeof(TickManager) });

        var result = ClockStamps.ReplaceTicksGameFeedingWith(insts, Name, 3, 2,
            f => f == null ? null : f == lastLevel ? pairClock : f == fireLevel ? worldClock : null).ToList();

        AnomalyLevelClock.LevelChangedApplied = result.Count(i => i.Calls(pairClock) || i.Calls(worldClock)) == 2;
        return result;
    }
}

[HarmonyPatch]
static class AnomalyLastLevelReadClock
{
    const string Name = "AnomalyLevelClock (GameComponent_Anomaly.TicksSinceLastLevelChange)";

    static MethodBase TargetMethod() => AccessTools.PropertyGetter(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.TicksSinceLastLevelChange));

    // The getter is 18 bytes; Mono could inline it into its two callers and bypass the replacement.
    static bool Prepare() => AnomalyLevelClock.Prepare(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var pairClock = AccessTools.Method(typeof(AnomalyLevelClock), nameof(AnomalyLevelClock.LastLevelClock));

        var result = ClockStamps.ReplaceTicksGameWith(insts, Name, 1, pairClock).ToList();

        AnomalyLevelClock.SinceReadApplied = result.Any(i => i.Calls(pairClock));
        return result;
    }
}

[HarmonyPatch]
static class AnomalyGrayPallStampClock
{
    const string Name = "AnomalyLevelClock (GameComponent_Anomaly.TriggerGrayPall)";

    static MethodBase TargetMethod() => AccessTools.Method(typeof(GameComponent_Anomaly), "TriggerGrayPall");

    // The method is 18 bytes; Mono could inline it into Notify_LevelChanged and bypass the replacement.
    static bool Prepare() => AnomalyLevelClock.Prepare(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ClockStamps.ReplaceGenTicksGame(insts, Name, 1);
}

[HarmonyPatch]
static class AnomalyHarbingerSpawnedClock
{
    const string Name = "AnomalyLevelClock (GameComponent_Anomaly.Notify_HarbingerTreeSpawned)";

    static MethodBase TargetMethod() => AccessTools.Method(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.Notify_HarbingerTreeSpawned));

    static bool Prepare() => AnomalyLevelClock.Prepare(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ClockStamps.ReplaceTicksGame(insts, Name, 1);
}

[HarmonyPatch]
static class AnomalyHarbingerDiedClock
{
    const string Name = "AnomalyLevelClock (GameComponent_Anomaly.Notify_HarbingerTreeDied)";

    static MethodBase TargetMethod() => AccessTools.Method(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.Notify_HarbingerTreeDied));

    static bool Prepare() => AnomalyLevelClock.Prepare(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ClockStamps.ReplaceTicksGame(insts, Name, 1);
}
