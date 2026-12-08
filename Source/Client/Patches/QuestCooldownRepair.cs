#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// Step 4 of ColonyClockRepair (Stage 3 of quests for a colony): the shared rare quest cooldowns of a world saved by 0.1.2, or by a
// build with Stages 1 and 2 only.
//
// What each colony inherits. The old shared gate showed, at the load, the newest appearanceTick of a quest of the root in the one quest
// manager (the quest scripts with minRefireDays that the chooser can pick) and the last fire tick of a world quest incident in the world's
// one story state (the GiveQuest incidents that target the world). Every real colony gets the same row for the same key,
// QuestCooldownRule.Inherit of that value: nothing when the old gate no longer blocked, else the value capped at the world clock, so a map
// clock that ran ahead never makes a colony wait longer than the def's own days. A row a colony already holds is never overwritten, so a
// repeated run cannot move a live stamp.
//
// Why every client writes the same rows. The step reads only the saved Quest.root and Quest.appearanceTick, World.StoryState.lastFireTicks,
// the defs (in ordinal def name order), the real colonies (ascending) and the world clock of the load. No parts, no map parents, no cross
// reference. It runs once, by the marker of ColonyClockRepair, and a joiner that loads the same bytes runs it on the same input.
//
// The epic gate has no stored value: a colony is blocked only by its own open epic quest from the load on.
static class QuestCooldownRepair
{
    /// <summary>One value the old shared gate showed: the row's key, the def's days and the old stamp (null when there was none).</summary>
    internal sealed class OldGate(string key, float days, long? raw)
    {
        public string Key { get; } = key;
        public float Days { get; } = days;
        public long? Raw { get; } = raw;
    }

    public static void Run(RepairContext context)
    {
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true }) return;

        Apply(context, OldQuestGates().Concat(OldIncidentGates()));
    }

    // The newest appearanceTick of each quest script with a cooldown that the chooser can pick, from the quests in the manager (any
    // owner, historical ones included): the largest tick is the one the old loop would have stopped at.
    private static List<OldGate> OldQuestGates()
    {
        var newest = new Dictionary<QuestScriptDef, int>();
        foreach (var quest in Find.QuestManager.QuestsListForReading)
        {
            var root = quest?.root;
            if (root == null || root.minRefireDays <= 0f || !root.IsRootRandomSelected) continue;

            if (!newest.TryGetValue(root, out var tick) || quest!.appearanceTick > tick)
                newest[root] = quest!.appearanceTick;
        }

        return newest.Select(e => new OldGate(QuestCooldownKeys.Quest(e.Key.defName), e.Key.minRefireDays, e.Value)).ToList();
    }

    // The world quest incidents with a cooldown: GiveQuest workers that target the world, from the world's one story state.
    private static List<OldGate> OldIncidentGates()
    {
        var gates = new List<OldGate>();
        var fired = Find.World?.StoryState?.lastFireTicks;
        if (fired == null) return gates;

        var reported = false;
        foreach (var def in DefDatabase<IncidentDef>.AllDefsListForReading)
        {
            // A modded incident whose tags or worker throw is skipped, so it cannot abort the rows of the others or of the quests. Every
            // client throws in the same place, because the input is the same defs.
            try
            {
                if (def.minRefireDays <= 0f || def.targetTags == null || !def.targetTags.Contains(IncidentTargetTagDefOf.World)) continue;
                if (def.Worker is not IncidentWorker_GiveQuest) continue;

                gates.Add(new OldGate(QuestCooldownKeys.Incident(def.defName), def.minRefireDays,
                    fired.TryGetValue(def, out var tick) ? tick : null));
            }
            catch (Exception e)
            {
                if (!reported)
                    Log.Error($"Multiplayer: the quest cooldown repair skipped the incident {def?.defName}: {e}");
                reported = true;
            }
        }

        return gates;
    }

    /// <summary>
    /// Gives every real colony the stamp of each old gate that still blocked, in ordinal key order and ascending colony order. Pure
    /// apart from the table, so a test can run it twice or on stand-ins.
    /// </summary>
    internal static void Apply(RepairContext context, IEnumerable<OldGate> gates)
    {
        foreach (var gate in gates.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var inherited = QuestCooldownRule.Inherit(gate.Raw, context.WorldNow, gate.Days);
            if (inherited == null) continue;

            foreach (var colony in context.Colonies)
                if (context.Table.Get(colony, gate.Key) == null)
                    context.Table.Set(colony, gate.Key, (int)inherited.Value);
        }
    }
}
