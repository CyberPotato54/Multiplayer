using System;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// BIO-1 (B3), step 3 of ColonyClockRepair: the shared mech boss summon data of a world saved by 0.1.2.
//
// In 0.1.2 one stamp (GameComponent_Bossgroup.lastBossgroupCalled) and one count per bossgroup (timesCalledBossgroups) served every
// colony. Each real colony inherits them, so nothing changes at the upgrade: the stamp (when it was ever set) clamped to now, so no colony
// waits longer than a fresh two days, and every count above zero as its own wave tier. A count of zero is the default and copies nothing
// (the game's getter adds such entries on every read). Defs go in ordinal def name order and colonies ascending, so every client that loads
// the same bytes writes the same rows. The game's fields are then reset directly (the unset stamp, an empty dictionary), not through
// ResetProgress, which the patch also sends to the table, because a client game never reads them again.
//
// While the rule is not in force (BossgroupColony.PatchesApplied is false) the rows are still written, but the game's fields keep their
// values, because the readers that did apply read them: a world that this build loads keeps its 0.1.2 wait and tiers until a build that
// applies the whole rule reads the saved rows.
//
// A new world holds the unset stamp and an empty dictionary, so nothing is copied.
static class BossgroupRepair
{
    public static void Run(RepairContext context)
    {
        var manager = Find.BossgroupManager;
        if (manager == null) return;

        Apply(context, manager);
    }

    internal static void Apply(RepairContext context, GameComponent_Bossgroup manager)
    {
        var inherited = BossgroupRule.InheritStamp(manager.lastBossgroupCalled, context.WorldNow);
        if (inherited != null)
            foreach (var colony in context.Colonies)
                context.Table.Set(colony, ColonyStampKeys.BossCalled, inherited.Value);

        foreach (var entry in manager.timesCalledBossgroups.OrderBy(e => e.Key.defName, StringComparer.Ordinal))
        {
            if (entry.Value <= 0) continue;

            foreach (var colony in context.Colonies)
                context.Table.Set(colony, ColonyStampKeys.BossTimes(entry.Key.defName), entry.Value);
        }

        // While the rule is off (a reader or a prefix target changed in a game update) the readers use the game's fields: leave them.
        if (!BossgroupColony.PatchesApplied) return;

        manager.lastBossgroupCalled = BossgroupRule.Unset;
        manager.timesCalledBossgroups.Clear();
    }
}
