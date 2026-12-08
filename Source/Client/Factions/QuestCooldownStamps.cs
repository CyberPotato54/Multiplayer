#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Patches;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The rare quest cooldowns of a colony (Stage 3 of quests for a colony): the stamps and, from T3, the readers. Vanilla keeps
/// one shared answer to "was a quest of this root made in the last N days": the one quest manager for the quest scripts that
/// carry QuestScriptDef.minRefireDays, and the one World.StoryState for the world quest incidents. A colony's own answer is a
/// row of the colony stamp table (<c>quest:&lt;script&gt;</c> and <c>incident:&lt;incident&gt;</c>), the world clock tick at
/// which a quest of the root was made for that colony.
///
/// Where a stamp is written, so every client writes the same row. A quest: the postfix of QuestManager.Add, which is how a
/// quest becomes one the vanilla gate counts (a quest only generated, as the debug "Generate quest" log and statistics do, is
/// never added and never counted), inside a tick or a synced command (<see cref="FactionAddContext.InTickOrCommand"/>, the
/// condition under which the owner record is written too). A world quest incident: the postfix of
/// StoryState.Notify_IncidentFired, only while the world ticks (<see cref="AsyncWorldTimeComp.tickingWorld"/>): the dev
/// "future incidents" simulation, a synced global command, calls that method for simulated incidents and must stamp nobody.
/// Both read the colony's own facts (the saved owner record, <c>Faction.OfPlayer</c> of the colony's turn), the world clock
/// and the defs; no random number, no viewer state.
/// </summary>
public static class QuestCooldownStamps
{
    /// <summary>
    /// The postfix of <c>QuestManager.Add</c>. A quest of a script with a cooldown stamps the colony that owns it, on the world
    /// clock. A quest owned by nobody stamps no one, as the quest gate counts an unattributed quest for nobody.
    /// </summary>
    public static void StampQuest(Quest? quest)
    {
        if (Multiplayer.Client == null) return;
        if (Multiplayer.game?.gameComp is not { multifaction: true }) return;
        if (!FactionAddContext.InTickOrCommand) return;

        var root = quest?.root;
        if (root == null || root.minRefireDays <= 0f) return;

        if (QuestOwners.OwnerOf(quest) is not { } colony) return;
        if (!PlayerFactions.IsReal(Find.FactionManager.GetById(colony))) return;

        var table = ColonyStamps.Table;
        if (table == null) return;

        table.Set(colony, QuestCooldownKeys.Quest(root.defName), ClockStamps.WorldClock());
    }

    /// <summary>
    /// The postfix of <c>StoryState.Notify_IncidentFired</c>. A world quest incident with a cooldown that the colony's turn really
    /// fired stamps the colony in force. The vanilla <c>lastFireTicks</c> write still happens; the reader ignores it for these.
    /// </summary>
    public static void StampIncident(StoryState storyState, FiringIncident fi)
    {
        if (Multiplayer.Client == null) return;
        if (Multiplayer.game?.gameComp is not { multifaction: true }) return;
        // Only a firing inside the world tick is a colony's turn. The dev "future incidents" run calls this method for simulated
        // incidents (a synced global command), which must stamp no colony.
        if (!AsyncWorldTimeComp.tickingWorld) return;
        if (fi?.def == null || fi.parms == null || fi.parms.forced) return;
        if (fi.parms.target != storyState.Target || storyState.Target is not World) return;
        if (fi.def.minRefireDays <= 0f) return;
        if (fi.def.Worker is not IncidentWorker_GiveQuest) return;
        if (!PlayerFactions.IsReal(Faction.OfPlayer)) return;

        var table = ColonyStamps.Table;
        if (table == null) return;

        table.Set(Faction.OfPlayer.loadID, QuestCooldownKeys.Incident(fi.def.defName), ClockStamps.WorldClock());
    }

    // ---- the readers (T3) ----

    /// <summary>
    /// True when the transpiler of the weight function found its one list read and replaced it. The prefix of the weight function and
    /// <see cref="RefireView"/> both start from <see cref="PathActive"/>, which includes this flag, so a half patch changes nothing.
    /// </summary>
    internal static bool RefireTranspiled;

    private static readonly List<Quest> NoQuests = new();

    /// <summary>
    /// Whether the per colony path answers: the transpiler is in, a client plays a multifaction game, a real colony is in force
    /// (<c>Faction.OfPlayer</c> is the colony whose turn or command it is) and the stamp table exists. The one condition both parts of
    /// the weight patch use, so they cannot disagree. A context with no real colony (the spectator) runs the vanilla code unchanged.
    /// </summary>
    internal static bool PathActive() =>
        RefireTranspiled && Multiplayer.Client != null && Multiplayer.game?.gameComp is { multifaction: true } &&
        PlayerFactions.IsReal(Faction.OfPlayer) && ColonyStamps.Table != null;

    /// <summary>
    /// What replaces <c>Find.QuestManager.QuestsListForReading</c> in the refire loop of the weight function: the manager's own list
    /// when the per colony path is not active, else an empty list, so the vanilla loop (the shared gate) finds nothing and every other
    /// term of the weight is computed as before.
    /// </summary>
    public static List<Quest> RefireView(QuestManager manager) => PathActive() ? NoQuests : manager.QuestsListForReading;

    /// <summary>
    /// The prefix of <c>NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight</c>. Vanilla (true) unless the colony in force holds a
    /// stamp for the script inside its days on the world clock; then the weight is 0, which is what vanilla's own loop answers for the
    /// same script (and every other early term of the method also answers 0).
    /// </summary>
    public static bool WeightPrefix(QuestScriptDef quest, ref float __result)
    {
        if (Multiplayer.Client == null) return true;
        if (quest.minRefireDays <= 0f) return true;
        if (!PathActive()) return true;

        var stamp = ColonyStamps.Table!.Get(Faction.OfPlayer.loadID, QuestCooldownKeys.Quest(quest.defName));
        if (!QuestCooldownRule.Blocked(stamp, ClockStamps.WorldClock(), quest.minRefireDays)) return true;

        __result = 0f;
        return false;
    }

    /// <summary>
    /// The prefix of <c>IncidentWorker.FiredTooRecently</c>. Vanilla (true) unless this is a GiveQuest incident with a cooldown aimed at
    /// the world in a multifaction game with a real colony in force; then the colony's own stamp answers, for the def and for each def of
    /// its RefireCheckIncidents (none of the game's quest incidents has any). <c>CanFireNow</c> calls this before the per tick
    /// <c>lastCanRunResult</c> cache, so a colony's answer is never another colony's.
    /// </summary>
    public static bool FiredTooRecentlyPrefix(IncidentWorker worker, IIncidentTarget target, ref bool __result)
    {
        if (Multiplayer.Client == null) return true;

        var def = worker.def;
        if (def.minRefireDays <= 0f || target is not World) return true;
        if (Multiplayer.game?.gameComp is not { multifaction: true }) return true;
        if (worker is not IncidentWorker_GiveQuest) return true;
        if (!PlayerFactions.IsReal(Faction.OfPlayer)) return true;

        var table = ColonyStamps.Table;
        if (table == null) return true;

        var colony = Faction.OfPlayer.loadID;
        var now = ClockStamps.WorldClock();
        var blocked = QuestCooldownRule.Blocked(table.Get(colony, QuestCooldownKeys.Incident(def.defName)), now, def.minRefireDays);

        var checks = def.RefireCheckIncidents;
        if (!blocked && checks != null)
            for (var i = 0; i < checks.Count && !blocked; i++)
                blocked = QuestCooldownRule.Blocked(table.Get(colony, QuestCooldownKeys.Incident(checks[i].defName)), now, def.minRefireDays);

        __result = blocked;
        return false;
    }
}

[HarmonyPatch(typeof(QuestManager), nameof(QuestManager.Add))]
static class QuestCooldownStampOnAdd
{
    static void Postfix(Quest quest) => QuestCooldownStamps.StampQuest(quest);
}

[HarmonyPatch(typeof(StoryState), nameof(StoryState.Notify_IncidentFired))]
static class QuestCooldownStampOnIncident
{
    static void Postfix(StoryState __instance, FiringIncident fi) => QuestCooldownStamps.StampIncident(__instance, fi);
}

// The weight of a random quest. Two parts that stand or fall together (PathActive, RefireTranspiled): the transpiler turns the one list
// read of the refire loop into RefireView, and the prefix answers 0 for a colony inside its own window. A transpiler that finds another
// count of reads logs one error naming the patch and the numbers and changes nothing, and the flag stays off, so the prefix does nothing.
[HarmonyPatch]
static class QuestRefireWeightPerColony
{
    const string Name = "QuestRefireWeightPerColony (NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight)";

    static MethodBase? TargetMethod() => AccessTools.Method(typeof(NaturalRandomQuestChooser),
        nameof(NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight));

    static bool Prepare()
    {
        if (TargetMethod() != null) return true;

        Log.Error($"{Name} is not applied: the method was not found. Was the game changed? The rare quest cooldowns stay shared.");
        return false;
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var original = insts.ToList();
        var getter = AccessTools.PropertyGetter(typeof(QuestManager), nameof(QuestManager.QuestsListForReading));
        QuestCooldownStamps.RefireTranspiled = original.Count(i => i.Calls(getter)) == 1;

        // All or nothing: another count logs one error and the instructions come back as they were.
        return ColonyQuestView.ReplaceQuestsList(original, Name, 1,
            AccessTools.Method(typeof(QuestCooldownStamps), nameof(QuestCooldownStamps.RefireView)));
    }

    static bool Prefix(QuestScriptDef quest, ref float __result) => QuestCooldownStamps.WeightPrefix(quest, ref __result);
}

// The incident gate of the world quest incidents (the Anomaly distress signal). FiredTooRecently is short, so it is kept out of inlining.
[HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.FiredTooRecently))]
static class QuestIncidentRefirePerColony
{
    static bool Prepare(MethodBase original)
    {
        if (original != null) MpUtil.MarkNoInlining(original);
        return true;
    }

    static bool Prefix(IncidentWorker __instance, IIncidentTarget target, ref bool __result) =>
        QuestCooldownStamps.FiredTooRecentlyPrefix(__instance, target, ref __result);
}
