using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The world clock for stamps that the world tick judges (v0.1.3). Code that runs in a map's tick or in a command reads
/// Find.TickManager.TicksGame as that map's clock; a stamp that another part of the game compares with the world clock
/// must take the world clock when it is made. WorldClock is that read, and ReplaceTicksGame is the transpiler loop that
/// swaps the reads of one method for it.
/// </summary>
internal static class ClockStamps
{
    /// <summary>
    /// The clock the world's judge reads, with async time; else what vanilla reads. The two are not the same number in the
    /// world's tick: TickManager.DoSingleTick counts the tick first and AsyncWorldTimeComp.Tick adds to worldTicks after it,
    /// so inside DoSingleTick the world's TicksGame is worldTicks + 1, and between ticks (a map's tick or a command) it is
    /// worldTicks. A stamp made on either side is the value the judge reads at that moment, so it lives its vanilla length:
    /// valid through the stamp plus its days, removed by the first world tick that reads one more.
    /// </summary>
    internal static int WorldClock(TickManager tm)
    {
        var world = WorldTimeOrNull();
        return world != null ? world.worldTicks + (AsyncWorldTimeComp.inWorldDoSingleTick ? 1 : 0) : tm.TicksGame;
    }

    /// <summary>
    /// WorldClock of the game's own tick manager, for the reads that have no TickManager on the stack (GenTicks.TicksGame).
    /// It does not throw while there is no game or no world time comp yet (Notify_LevelChanged runs silently from
    /// StartedNewGame): the clock is then the game's own, which is what the world's clock is before it exists.
    /// </summary>
    internal static int WorldClock() => WorldClock(Find.TickManager);

    // The world time comp when the game runs with async time, else null. Multiplayer.GameComp throws while game is null,
    // so the game is read once and every member is tested.
    private static AsyncWorldTimeComp WorldTimeOrNull()
    {
        if (Multiplayer.Client == null) return null;

        var game = Multiplayer.game;
        if (game == null || game.gameComp == null || !game.gameComp.asyncTime) return null;
        return game.asyncWorldTimeComp;
    }

    /// <summary>
    /// Replaces every read of TickManager.TicksGame in the body by WorldClock, labels kept (the TickManager already on the
    /// stack becomes its argument). All or nothing: when the body does not hold exactly the expected number of reads,
    /// one error names the patch and the instructions come back as they were, so the method keeps the game's stamp.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceTicksGame(IEnumerable<CodeInstruction> insts, string patchName, int expected)
    {
        var ticksGame = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
        var worldClock = AccessTools.Method(typeof(ClockStamps), nameof(WorldClock), new[] { typeof(TickManager) });
        var original = new List<CodeInstruction>(insts);

        int found = 0;
        foreach (var inst in original)
            if (inst.Calls(ticksGame))
                found++;

        if (found != expected)
        {
            Log.Error($"{patchName}: expected {expected} TicksGame reads, found {found}. Was the game changed? The patch changed nothing.");
            return original;
        }

        foreach (var inst in original)
        {
            if (!inst.Calls(ticksGame)) continue;
            inst.opcode = OpCodes.Call;
            inst.operand = worldClock;
        }

        return original;
    }

    /// <summary>
    /// As ReplaceTicksGame, with the replacement chosen by the caller: a static method that takes the TickManager and returns
    /// the int. For a stamp whose clock depends on a flag of its own patch (a write and a read that must change together).
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceTicksGameWith(IEnumerable<CodeInstruction> insts, string patchName,
        int expected, MethodInfo clock)
    {
        var ticksGame = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
        var original = new List<CodeInstruction>(insts);

        int found = 0;
        foreach (var inst in original)
            if (inst.Calls(ticksGame))
                found++;

        if (clock == null)
        {
            Log.Error($"{patchName}: no replacement clock was given. The patch changed nothing.");
            return original;
        }

        if (found != expected)
        {
            Log.Error($"{patchName}: expected {expected} TicksGame reads, found {found}. Was the game changed? The patch changed nothing.");
            return original;
        }

        foreach (var inst in original)
        {
            if (!inst.Calls(ticksGame)) continue;
            inst.opcode = OpCodes.Call;
            inst.operand = clock;
        }

        return original;
    }

    /// <summary>
    /// As ReplaceTicksGame for the static read GenTicks.TicksGame: each call becomes WorldClock() (no argument, same stack
    /// shape). All or nothing, one error naming the patch when the count differs.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceGenTicksGame(IEnumerable<CodeInstruction> insts, string patchName, int expected)
    {
        var ticksGame = AccessTools.PropertyGetter(typeof(GenTicks), nameof(GenTicks.TicksGame));
        var worldClock = AccessTools.Method(typeof(ClockStamps), nameof(WorldClock), Type.EmptyTypes);
        var original = new List<CodeInstruction>(insts);

        int found = 0;
        foreach (var inst in original)
            if (inst.Calls(ticksGame))
                found++;

        if (found != expected)
        {
            Log.Error($"{patchName}: expected {expected} GenTicks.TicksGame reads, found {found}. Was the game changed? The patch changed nothing.");
            return original;
        }

        foreach (var inst in original)
        {
            if (!inst.Calls(ticksGame)) continue;
            inst.opcode = OpCodes.Call;
            inst.operand = worldClock;
        }

        return original;
    }

    /// <summary>
    /// Replaces ldfld of one field by a call of a static method that takes the instance and returns the int, so a reader
    /// of a shared field reads a per-colony value instead. All or nothing, one error naming the patch when the count differs.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceFieldRead(IEnumerable<CodeInstruction> insts, string patchName,
        FieldInfo field, MethodInfo replacement, int expected)
    {
        var original = new List<CodeInstruction>(insts);

        int found = 0;
        foreach (var inst in original)
            if (inst.LoadsField(field))
                found++;

        if (found != expected)
        {
            Log.Error($"{patchName}: expected {expected} reads of {field.Name}, found {found}. Was the game changed? The patch changed nothing.");
            return original;
        }

        foreach (var inst in original)
        {
            if (!inst.LoadsField(field)) continue;
            inst.opcode = OpCodes.Call;
            inst.operand = replacement;
        }

        return original;
    }

    /// <summary>
    /// Replaces a read of TickManager.TicksGame by WorldClock only where the read feeds one of the named fields: the first
    /// stfld after the read, in instruction order, stores into one of them. The search stops at a ret, a throw or an
    /// unconditional branch, so a store of another path is never taken for the read's. A read that feeds anything else
    /// (a call into a queue, say) stays on the clock in force. Counts both numbers: the reads in the body and the reads
    /// replaced; any other pair logs one error naming the patch and changes nothing.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceTicksGameFeeding(IEnumerable<CodeInstruction> insts, string patchName,
        int expectedReads, int expectedReplaced, ICollection<FieldInfo> fields)
    {
        var worldClock = AccessTools.Method(typeof(ClockStamps), nameof(WorldClock), new[] { typeof(TickManager) });
        return ReplaceTicksGameFeedingWith(insts, patchName, expectedReads, expectedReplaced,
            f => fields.Contains(f) ? worldClock : null);
    }

    /// <summary>
    /// As the form above, with a clock chosen for each field: clockOf returns the static method (it takes the TickManager and
    /// returns the int) that replaces a read feeding that field, or null when a read feeding it stays as it is.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceTicksGameFeedingWith(IEnumerable<CodeInstruction> insts, string patchName,
        int expectedReads, int expectedReplaced, Func<FieldInfo, MethodInfo> clockOf)
    {
        var ticksGame = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
        var original = new List<CodeInstruction>(insts);

        var replacements = new Dictionary<int, MethodInfo>();
        int reads = 0;
        for (int i = 0; i < original.Count; i++)
        {
            if (!original[i].Calls(ticksGame)) continue;
            reads++;

            var field = FieldStoredAfter(original, i);
            var clock = field == null ? null : clockOf(field);
            if (clock != null) replacements[i] = clock;
        }

        if (reads != expectedReads || replacements.Count != expectedReplaced)
        {
            Log.Error($"{patchName}: expected {expectedReads} TicksGame reads of which {expectedReplaced} feed the stamps, " +
                      $"found {reads} reads of which {replacements.Count}. Was the game changed? The patch changed nothing.");
            return original;
        }

        foreach (var pair in replacements)
        {
            original[pair.Key].opcode = OpCodes.Call;
            original[pair.Key].operand = pair.Value;
        }

        return original;
    }

    // The field of the first stfld after position index, or null when a ret, a throw or an unconditional branch comes first.
    private static FieldInfo FieldStoredAfter(List<CodeInstruction> body, int index)
    {
        for (int i = index + 1; i < body.Count; i++)
        {
            var code = body[i].opcode;
            if (code == OpCodes.Stfld) return body[i].operand as FieldInfo;
            if (code == OpCodes.Ret || code == OpCodes.Throw || code == OpCodes.Br || code == OpCodes.Br_S || code == OpCodes.Leave ||
                code == OpCodes.Leave_S)
                return null;
        }

        return null;
    }
}
