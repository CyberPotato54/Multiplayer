#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Patches;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The epic quest gate of a colony (Stage 3 of quests for a colony, Ideology). <c>StorytellerComp_RandomEpicQuest.MakeIntervalIncidents</c>
/// (an iterator, run in each colony's turn of the world tick) stops while any quest of the one quest manager is an epic quest
/// (<c>root.IsEpic</c>, only the relic hunt) that is not yet accepted or ongoing, so one colony's open relic hunt kept every other
/// colony from being offered one. The transpiler on the iterator's MoveNext replaces its one QuestsListForReading read with
/// <see cref="OpenEpicQuests"/>, and the loop's own test (epic and not yet accepted or ongoing) then runs over the colony's epic quests
/// only. There is no stamp: the gate is a live test of quest state, so it ends when the quest ends, as in vanilla. A quest with no
/// colony (made outside any colony) blocks nobody. The sub-quests of a relic hunt are not epic and are not counted, as in vanilla.
/// The script pick (<c>GenerateParms</c>) is not touched.
///
/// Reads synced state only: the colony in force (<c>Faction.OfPlayer</c>, the colony whose turn it is), the saved owner record, the
/// quests. No random number, no viewer state, no write to the simulation.
/// </summary>
public static class EpicQuestGate
{
    /// <summary>
    /// What the last scan showed each colony (colony faction id to the number of its epic quests that were returned). Telemetry only:
    /// written by the scan, read by the harness (read key <c>epic-gate-last</c>), never by the simulation.
    /// </summary>
    internal static readonly Dictionary<int, int> Shown = new();

    /// <summary>
    /// The quests the epic gate looks at. The manager's own list when there is no client, the game is not multifaction or no real
    /// colony is in force; else a new list of the epic quests (a field test first) whose colony is the colony in force. The comp keeps
    /// its own state test, so an ended quest of the colony is returned and ignored there.
    /// </summary>
    public static List<Quest> OpenEpicQuests(QuestManager manager)
    {
        var all = manager.QuestsListForReading;
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true }) return all;

        var colony = Faction.OfPlayer;
        if (!PlayerFactions.IsReal(colony)) return all;

        var own = new List<Quest>();
        for (var i = 0; i < all.Count; i++)
        {
            var quest = all[i];
            if (quest?.root == null || !quest.root.IsEpic) continue;
            if (QuestOwners.ColonyOf(quest) == colony.loadID) own.Add(quest);
        }

        Shown[colony.loadID] = own.Count;
        return own;
    }
}

[HarmonyPatch]
static class EpicQuestGateScope
{
    const string Name = "EpicQuestGate (StorytellerComp_RandomEpicQuest.MakeIntervalIncidents)";

    static MethodBase? TargetMethod()
    {
        var iterator = AccessTools.Method(typeof(StorytellerComp_RandomEpicQuest), nameof(StorytellerComp_RandomEpicQuest.MakeIntervalIncidents));
        return iterator == null ? null : AccessTools.EnumeratorMoveNext(iterator);
    }

    static bool Prepare()
    {
        if (TargetMethod() != null) return true;

        Log.Error($"{Name}: the game method was not found. Was the game changed? The patch is not applied.");
        return false;
    }

    // The one list read becomes the colony's epic quests. ReplaceQuestsList is all or nothing: any other count logs one error
    // naming the patch and the numbers and returns the instructions as they were, so the gate stays the game's shared one.
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ColonyQuestView.ReplaceQuestsList(insts, Name, 1,
            AccessTools.Method(typeof(EpicQuestGate), nameof(EpicQuestGate.OpenEpicQuests)));
}
