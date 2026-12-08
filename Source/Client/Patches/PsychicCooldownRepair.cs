using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-10 (P2), step 2 of ColonyClockRepair: the shared psychic ritual cooldowns of a world saved by 0.1.2.
//
// In 0.1.2 one dictionary (GameComponent_PsychicRitualManager.ritualCooldowns) blocked every colony. Each colony inherits every entry that
// was still running, so nothing changes at the upgrade, clamped to the ritual's own length from now (an entry stamped on a map's clock far
// ahead of the world would otherwise block longer than a fresh cooldown). An entry that was due at the load is not copied: the old world
// tick would have removed it at once. Defs go in ordinal def name order and colonies ascending, so every client that loads the same bytes
// writes the same rows. The game's dictionary is then emptied directly (not through ClearAllCooldowns, which the patch also sends to the
// table), because a client game never reads it again.
//
// While the patches are off (PsychicCooldownColony.TargetsPresent is false) the rows are still written and the dictionary stays as it was.
//
// A new world holds an empty dictionary, so nothing is copied.
static class PsychicCooldownRepair
{
    public static void Run(RepairContext context)
    {
        var manager = Find.PsychicRitualManager;
        if (manager == null) return;

        Apply(context, manager);
    }

    internal static void Apply(RepairContext context, GameComponent_PsychicRitualManager manager)
    {
        foreach (var entry in manager.ritualCooldowns.OrderBy(e => e.Key.defName, System.StringComparer.Ordinal))
        {
            var inherited = PsychicCooldownRule.Inherit(entry.Value, context.WorldNow, entry.Key.cooldownHours);
            if (inherited == null) continue;

            foreach (var colony in context.Colonies)
                context.Table.Set(colony, ColonyStampKeys.Psychic(entry.Key.defName), inherited.Value);
        }

        // While the patches are off (a target changed in a game update) the game's readers use its dictionary: leave it.
        if (!PsychicCooldownColony.TargetsPresent) return;

        manager.ritualCooldowns.Clear();
    }
}
