using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// BIO-2 (S1): the mechanitor complex quest gate looks at the colony's own quests. StorytellerComp_MechanitorComplexQuest.MakeIntervalIncidents
// (an iterator, run in each colony's map tick) stops when any quest of the comp's blocking roots (the complex and the ship) is not yet accepted
// or ongoing, and when the newest cleanupTick among the quests of its own root is less than 60 days old, reading the one quest manager for the
// whole game. One colony's offer, accepted or not, stopped every other colony's comp, and the spacing mixed the clock the stamp was made on
// (a map's, with async time, else the world's) with the clock of the map that asks.
//
// The patch is on the iterator's MoveNext (AccessTools.EnumeratorMoveNext) and makes two replacements:
//   the one QuestManager.QuestsListForReading call becomes MechanitorQuestScope.QuestsOfThisColony, which is ColonyContext.QuestsOfColony
//     (the colony's own quests in a multifaction game) and records how many quests it showed that colony (telemetry for the rig row, never
//     read by the simulation);
//   the two Quest.cleanupTick reads (the comparison and the assignment of the newest) become MechanitorQuestScope.CleanupOnThisClock, the
//     stamp moved from the clock it was made on to the clock in force, an unset stamp staying unset. The IL of game 1.6.4871 holds one
//     list read and two cleanupTick reads (the plan said one).
//
// Which clock a cleanupTick is on. Quest.CleanupQuestParts writes it inside the bracket of the quest's cached map (SetContextForQuest), so it
// is first on that map's clock. A quest that ENDED (Quest.End: ended is set, then CleanupQuestParts) leaves the cache at once
// (RemoveQuestFromCacheOnQuestEnd), after which nothing says which map it was on, so MechanitorQuestCleanupStamp moves the stamp of an
// ending quest onto the world clock when it is made: every ended quest's stamp is the world's. An offer that EXPIRED (QuestTick cleans it up
// with ended false) stays cached and is read, in QuestTick and the Quests tab, inside its map's bracket against that map's clock, so its stamp
// stays on that clock and CleanupOnThisClock finds it through the cache. The reader therefore takes the cached map's clock when the quest
// still has one, else the world's, and both are right.
//
// Fail case: counts are checked together first; any other count logs one error naming the patch and changes nothing, so the gate stays the
// game's shared one. A missing target logs one error in Prepare and the patch is not applied.
internal static class MechanitorQuestScope
{
    /// <summary>
    /// The quests the last scan showed each colony (colony faction id to count). Telemetry only: written by the scan, read by the harness.
    /// </summary>
    internal static readonly Dictionary<int, int> Shown = new();

    internal static List<Quest> QuestsOfThisColony(QuestManager manager)
    {
        var list = ColonyContext.QuestsOfColony(manager);
        var colony = ColonyContext.Current();
        if (colony != null) Shown[colony.loadID] = list.Count;
        return list;
    }

    /// <summary>
    /// A quest's cleanupTick on the clock in force. A quest still in the cache (an expired offer) was stamped on its cached map's clock
    /// (mapTicks with async time); every other quest with a stamp ended and had it moved onto the world clock (MechanitorQuestCleanupStamp).
    /// The gate judges it against Find.TickManager.TicksGame of the asking map.
    /// </summary>
    internal static int CleanupOnThisClock(Quest quest)
    {
        var stamp = quest.cleanupTick;
        if (Multiplayer.Client == null || stamp <= 0) return stamp;

        var questMap = MultiplayerAsyncQuest.TryGetCachedQuestMap(quest);
        var questClock = questMap != null ? questMap.mapTicks : ClockStamps.WorldClock();
        return ClockStamp.Rebase(stamp, questClock, Find.TickManager.TicksGame);
    }
}

/// <summary>
/// The stamp of an ending quest on the world clock. Quest.End sets ended and calls CleanupQuestParts, whose stamp is made on the clock in force,
/// the bracket of the quest's cached map; the quest then leaves the cache, so no reader could tell which clock that was. The postfix replaces the
/// stamp by the world clock, once (a quest already cleaned up writes nothing, and the prefix lets it pass). An expired offer is not ended and
/// is not touched: it stays in the cache and is read inside its map's bracket on the map's clock. Nothing is read from the clock in force, so the
/// order of the other postfix of this method (SetContextForQuest's PostContext) does not matter.
/// </summary>
[HarmonyPatch(typeof(Quest), nameof(Quest.CleanupQuestParts))]
static class MechanitorQuestCleanupStamp
{
    private static AccessTools.FieldRef<Quest, bool> CleanedUp;
    private static AccessTools.FieldRef<Quest, bool> Ended;

    // The two private fields and the method must exist before anything is patched or any FieldRef is made: a FieldRef made in a static
    // initializer would throw a TypeInitializationException instead. One error names the patch and nothing is patched, so the stamp stays
    // the game's own (the map's clock), which is 0.1.2's behaviour.
    static bool Prepare()
    {
        if (AccessTools.Method(typeof(Quest), nameof(Quest.CleanupQuestParts)) == null ||
            AccessTools.Field(typeof(Quest), "ended") == null || AccessTools.Field(typeof(Quest), "cleanedUp") == null)
        {
            Log.Error("MechanitorQuestCleanupStamp (Quest.CleanupQuestParts): the method or the field ended or cleanedUp was not found. " +
                      "Was the game changed? The patch is not applied.");
            return false;
        }

        CleanedUp = AccessTools.FieldRefAccess<Quest, bool>("cleanedUp");
        Ended = AccessTools.FieldRefAccess<Quest, bool>("ended");
        return true;
    }

    static void Prefix(Quest __instance, ref bool __state)
    {
        __state = Multiplayer.Client != null && Ended(__instance) && !CleanedUp(__instance);
    }

    static void Postfix(Quest __instance, bool __state)
    {
        if (!__state) return;

        __instance.cleanupTick = ClockStamps.WorldClock();
    }
}

[HarmonyPatch]
static class MechanitorComplexGateScope
{
    const string Name = "MechanitorQuestScope (StorytellerComp_MechanitorComplexQuest.MakeIntervalIncidents)";

    static MethodBase TargetMethod()
    {
        var iterator = AccessTools.Method(typeof(StorytellerComp_MechanitorComplexQuest), "MakeIntervalIncidents");
        return iterator == null ? null : AccessTools.EnumeratorMoveNext(iterator);
    }

    static bool Prepare()
    {
        var target = TargetMethod();
        if (target == null)
        {
            Log.Error($"{Name}: the game method was not found. Was the game changed? The patch is not applied.");
            return false;
        }

        return true;
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var original = insts.ToList();
        var getter = AccessTools.PropertyGetter(typeof(QuestManager), nameof(QuestManager.QuestsListForReading));
        var cleanup = AccessTools.Field(typeof(Quest), nameof(Quest.cleanupTick));

        var lists = original.Count(i => i.Calls(getter));
        var stamps = original.Count(i => i.LoadsField(cleanup));
        if (lists != 1 || stamps != 2)
        {
            Log.Error($"{Name}: expected 1 QuestsListForReading read and 2 cleanupTick reads, found {lists} and {stamps}. " +
                      "Was the game changed? The patch changed nothing.");
            return original;
        }

        var scope = AccessTools.Method(typeof(MechanitorQuestScope), nameof(MechanitorQuestScope.QuestsOfThisColony));
        var onClock = AccessTools.Method(typeof(MechanitorQuestScope), nameof(MechanitorQuestScope.CleanupOnThisClock));

        var result = ColonyQuestView.ReplaceQuestsList(original, Name, 1, scope).ToList();
        foreach (var inst in result.Where(i => i.LoadsField(cleanup)))
        {
            inst.opcode = OpCodes.Call;
            inst.operand = onClock;
        }

        return result;
    }
}
