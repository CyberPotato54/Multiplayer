using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// BIO-1 (B1): the mech boss summon wait and the wave tier are a colony's, and the wait counts on the world clock.
// GameComponent_Bossgroup is one object for the game: lastBossgroupCalled (the two day wait) and timesCalledBossgroups (the wave tier)
// were stamped in the caller's job tick on a map's clock and read by the float menu, the gizmo and the job on whatever clock was in force,
// so one colony's call blocked every other colony for the clock gap plus two days and moved every colony's wave tier.
//
// Now the stamp is the colony's "boss:called" row (world clock) and the tier is its "boss:times:<defName>" count, both in the colony stamp
// table. The writer (Notify_BossgroupCalled) acts for ColonyContext.Actor(); every reader asks ColonyContext.Current() (the owner of the
// map in a job tick or command, the viewing player's colony in the gizmo and the float menu).
//   readers rewritten by transpilers (each counts first, one error naming the patch on any other count, and changes nothing):
//     BossgroupWorker.CanResolve                        1 read of lastBossgroupCalled, 1 TicksGame read
//     Command_CallBossgroup.IsDisabled (gizmo)           1 and 1
//     CompUseEffect_CallBossgroup.get_ShouldSendSpawnLetter   1 read, no tick read: the first-call letter is once per colony
//     DebugToolsMisc.ResetBossgroupCooldown (dev action)  1 TicksGame read and 1 store: the colony's stamp is set, and it is not a reader
//   prefixes: Notify_BossgroupCalled, NumTimesCalledBossgroup (never writes: the game's getter adds a zero entry), ResetProgress.
//
// Fail cases. The writer, the tier and the readers move together: BossgroupColony.Active is true only while the last run of every reader
// transpiler applied and every prefix target exists. Otherwise the writer and the tier run the original (the game's fields), and the
// readers that did apply read the game's field and the game's clock, which is 0.1.2's behaviour, never a half-working pair. The dev action
// is not part of that set: it only sets a stamp. With no client, or no colony, the originals run.
internal static class BossgroupColony
{
    internal static bool CanResolveApplied;
    internal static bool IsDisabledApplied;
    internal static bool LetterApplied;

    private static bool reported;

    internal static MethodBase Method(Type type, string name) => AccessTools.Method(type, name);

    internal static MethodBase NotifyTarget() => Method(typeof(GameComponent_Bossgroup), "Notify_BossgroupCalled");
    internal static MethodBase TimesTarget() => Method(typeof(GameComponent_Bossgroup), "NumTimesCalledBossgroup");
    internal static MethodBase ResetTarget() => Method(typeof(GameComponent_Bossgroup), "ResetProgress");

    // The gizmo asks every frame, so the reflection runs once.
    private static bool? prefixTargets;

    internal static bool PrefixTargetsPresent =>
        prefixTargets ??= NotifyTarget() != null && TimesTarget() != null && ResetTarget() != null;

    /// <summary>The per colony rule is in force: every reader was rewritten and every prefix has its target.</summary>
    internal static bool Active => Multiplayer.Client != null && PatchesApplied;

    /// <summary>Every reader was rewritten and every prefix has its target (the part of Active that does not depend on a running game). The
    /// load repair asks it to decide whether the game's own fields may be reset: while this is false the readers use them.</summary>
    internal static bool PatchesApplied => CanResolveApplied && IsDisabledApplied && LetterApplied && PrefixTargetsPresent;

    // One error for a missing prefix target; each present target is kept out of inlining.
    internal static bool PreparePrefix(MethodBase target)
    {
        if (!PrefixTargetsPresent)
        {
            if (!reported)
                Log.Error("BossgroupColony: GameComponent_Bossgroup has no Notify_BossgroupCalled, NumTimesCalledBossgroup or ResetProgress. " +
                          "Was the game changed? The three prefixes are off and the readers read the game's own stamp.");
            reported = true;
            return false;
        }

        MpUtil.MarkNoInlining(target);
        return true;
    }

    internal static bool PrepareReader(MethodBase target, string patchName)
    {
        if (target == null)
        {
            Log.Error($"{patchName}: the game method was not found. Was the game changed? The patch is not applied.");
            return false;
        }

        MpUtil.MarkNoInlining(target);
        return true;
    }

    // ---- what the transpiled readers call ----

    /// <summary>The colony's "boss:called" stamp (the game's field with no client, no table or no colony, or while not Active).</summary>
    internal static int LastCalled(GameComponent_Bossgroup manager)
    {
        if (!Active) return manager.lastBossgroupCalled;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Current();
        if (table == null || colony == null) return manager.lastBossgroupCalled;

        return table.GetOr(colony.loadID, ColonyStampKeys.BossCalled, BossgroupRule.Unset);
    }

    /// <summary>The world clock the stamp is judged on while Active, else the game's own clock.</summary>
    internal static int Clock(TickManager tickManager) => Active ? ClockStamps.WorldClock(tickManager) : tickManager.TicksGame;

    /// <summary>The dev action's store: the acting colony's stamp while Active, else the game's field.</summary>
    internal static void SetLastCalled(GameComponent_Bossgroup manager, int value)
    {
        var table = ColonyStamps.Table;
        var colony = Active ? ColonyContext.Actor() : null;
        if (table == null || colony == null)
        {
            manager.lastBossgroupCalled = value;
            return;
        }

        table.Set(colony.loadID, ColonyStampKeys.BossCalled, value);
    }

    // ---- the writer and the tier ----

    // True when the call went into the acting colony's rows (the original is then skipped).
    internal static bool Called(BossgroupDef def)
    {
        if (!Active) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Actor();
        if (table == null || colony == null) return false;

        table.Set(colony.loadID, ColonyStampKeys.BossCalled, ClockStamps.WorldClock());
        var key = ColonyStampKeys.BossTimes(def.defName);
        table.Set(colony.loadID, key, table.GetOr(colony.loadID, key, 0) + 1);
        return true;
    }

    // True when the colony's count answered (the original is then skipped, so the game's getter adds no zero entry).
    internal static bool Times(BossgroupDef def, out int times)
    {
        times = 0;
        if (!Active) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Current();
        if (table == null || colony == null) return false;

        times = table.GetOr(colony.loadID, ColonyStampKeys.BossTimes(def.defName), 0);
        return true;
    }

    // True when the acting colony's counts were cleared.
    internal static bool Reset()
    {
        if (!Active) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Actor();
        if (table == null || colony == null) return false;

        foreach (var entry in table.Entries().Where(e => e.Colony == colony.loadID && e.Key.StartsWith(ColonyStampKeys.BossTimesPrefix, StringComparison.Ordinal)).ToList())
            table.Remove(entry.Colony, entry.Key);
        return true;
    }

    // ---- the transpiler: the three kinds of rewrite of one body, all or nothing ----

    private static readonly FieldInfo LastCalledField = AccessTools.Field(typeof(GameComponent_Bossgroup), "lastBossgroupCalled");

    /// <summary>
    /// Replaces, in one body, the reads of lastBossgroupCalled by LastCalled, the stores into it by SetLastCalled and the TicksGame reads by
    /// Clock. The counts must all match, or one error names the patch and the instructions come back as they were.
    /// </summary>
    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> insts, string patchName, int reads, int stores, int ticks)
    {
        var original = new List<CodeInstruction>(insts);
        var ticksGame = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));

        var foundReads = original.Count(i => i.LoadsField(LastCalledField));
        var foundStores = original.Count(i => i.StoresField(LastCalledField));
        var foundTicks = original.Count(i => i.Calls(ticksGame));
        if (foundReads != reads || foundStores != stores || foundTicks != ticks)
        {
            Log.Error($"{patchName}: expected {reads} reads, {stores} stores of lastBossgroupCalled and {ticks} TicksGame reads, found " +
                      $"{foundReads}, {foundStores} and {foundTicks}. Was the game changed? The patch changed nothing.");
            return original;
        }

        var lastCalled = AccessTools.Method(typeof(BossgroupColony), nameof(LastCalled));
        var setLastCalled = AccessTools.Method(typeof(BossgroupColony), nameof(SetLastCalled));
        var clock = AccessTools.Method(typeof(BossgroupColony), nameof(Clock));
        foreach (var inst in original)
        {
            if (inst.LoadsField(LastCalledField)) { inst.opcode = OpCodes.Call; inst.operand = lastCalled; }
            else if (inst.StoresField(LastCalledField)) { inst.opcode = OpCodes.Call; inst.operand = setLastCalled; }
            else if (inst.Calls(ticksGame)) { inst.opcode = OpCodes.Call; inst.operand = clock; }
        }

        return original;
    }

    internal static bool Applied(IEnumerable<CodeInstruction> result) =>
        result.Any(i => i.Calls(AccessTools.Method(typeof(BossgroupColony), nameof(LastCalled))) ||
                        i.Calls(AccessTools.Method(typeof(BossgroupColony), nameof(SetLastCalled))));
}

[HarmonyPatch]
static class BossgroupCanResolveColony
{
    const string Name = "BossgroupColony (BossgroupWorker.CanResolve)";

    static MethodBase TargetMethod() => BossgroupColony.Method(typeof(BossgroupWorker), "CanResolve");

    static bool Prepare() => BossgroupColony.PrepareReader(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var result = BossgroupColony.Rewrite(insts, Name, 1, 0, 1).ToList();
        BossgroupColony.CanResolveApplied = BossgroupColony.Applied(result);
        return result;
    }
}

[HarmonyPatch]
static class BossgroupIsDisabledColony
{
    const string Name = "BossgroupColony (Command_CallBossgroup.IsDisabled)";

    static MethodBase TargetMethod() => BossgroupColony.Method(typeof(Command_CallBossgroup), "IsDisabled");

    static bool Prepare() => BossgroupColony.PrepareReader(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var result = BossgroupColony.Rewrite(insts, Name, 1, 0, 1).ToList();
        BossgroupColony.IsDisabledApplied = BossgroupColony.Applied(result);
        return result;
    }
}

[HarmonyPatch]
static class BossgroupLetterColony
{
    const string Name = "BossgroupColony (CompUseEffect_CallBossgroup.ShouldSendSpawnLetter)";

    static MethodBase TargetMethod() => AccessTools.PropertyGetter(typeof(CompUseEffect_CallBossgroup), "ShouldSendSpawnLetter");

    static bool Prepare() => BossgroupColony.PrepareReader(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var result = BossgroupColony.Rewrite(insts, Name, 1, 0, 0).ToList();
        BossgroupColony.LetterApplied = BossgroupColony.Applied(result);
        return result;
    }
}

[HarmonyPatch]
static class BossgroupDebugResetColony
{
    const string Name = "BossgroupColony (DebugToolsMisc.ResetBossgroupCooldown)";

    static MethodBase TargetMethod() => BossgroupColony.Method(typeof(DebugToolsMisc), "ResetBossgroupCooldown");

    static bool Prepare() => BossgroupColony.PrepareReader(TargetMethod(), Name);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        BossgroupColony.Rewrite(insts, Name, 0, 1, 1);
}

[HarmonyPatch]
static class BossgroupNotifyCalledColony
{
    static MethodBase TargetMethod() => BossgroupColony.NotifyTarget();

    static bool Prepare() => BossgroupColony.PreparePrefix(TargetMethod());

    static bool Prefix(BossgroupDef bossgroupDef) => !BossgroupColony.Called(bossgroupDef);
}

[HarmonyPatch]
static class BossgroupTimesColony
{
    static MethodBase TargetMethod() => BossgroupColony.TimesTarget();

    static bool Prepare() => BossgroupColony.PreparePrefix(TargetMethod());

    static bool Prefix(BossgroupDef bossgroupDef, ref int __result)
    {
        if (!BossgroupColony.Times(bossgroupDef, out var times)) return true;

        __result = times;
        return false;
    }
}

[HarmonyPatch]
static class BossgroupResetProgressColony
{
    static MethodBase TargetMethod() => BossgroupColony.ResetTarget();

    static bool Prepare() => BossgroupColony.PreparePrefix(TargetMethod());

    static bool Prefix() => !BossgroupColony.Reset();
}
