#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The colony a piece of simulation code acts for (v0.1.3 DLC clocks), the same on every client. It reads the map of the
/// context the code runs in (Multiplayer.MapContext: the map that ticks, or the map of the command that executes, null in the
/// world tick and in the interface) and that map's routing owner, then the context faction.
///
/// What it returns, by situation:
/// a map tick of a colony's map: that colony (the map's routing owner);
/// a map nobody owns, in its tick: null (the map ticks in the spectator's context, which is no colony);
/// a pocket map: the colony of its source map (the routing owner follows the chain of sources);
/// a command: the owner of the command's map, else the command's faction;
/// a caravan or the world tick: null in the tick (no map, the spectator's context), the command's faction in a command;
/// a colony that is gone (no longer a real player faction): null, whatever still names it;
/// the interface: the viewing player's colony (Faction.OfPlayer is that there), which only code that DISPLAYS a value may
/// use. Code that WRITES a value reads <see cref="Actor"/>, which is the colony only in a tick, in a synced command or with no
/// client, and null in every other state (the interface, a reload, a load, a long event). Outside those states and the
/// interface Current() has no context faction either, so the viewer never reaches a simulated value.
///
/// Cost: MapRouting.OwnerOf scans a map's spawned pawns, and a gizmo draw asks a few times per frame. Memoise per tick only
/// if the rig profile shows it.
/// </summary>
public static class ColonyContext
{
    /// <summary>The colony the executing context acts for, or null when there is none.</summary>
    public static Faction? Current()
    {
        var real = PlayerFactions.AllReal().Select(f => f.loadID).ToList();
        // Faction.OfPlayer is the executing context's faction in a tick or a command and the viewer in the interface; while the game
        // reloads, loads or runs a long event it is the local viewer's colony, which no simulated value may take.
        var contextFaction = ColonyContextRule.MayReadContextFaction(Simulating(), Multiplayer.InInterface) ? Faction.OfPlayer?.loadID : null;
        var id = ColonyContextRule.Pick(MapRouting.OwnerOf(Multiplayer.MapContext)?.loadID, contextFaction, real);
        return id == null ? null : Find.FactionManager.GetById(id.Value);
    }

    /// <summary>The colony of a map: its routing owner (a pocket map follows its source), null for no map or no owner.</summary>
    public static Faction? OfMap(Map? map) => MapRouting.OwnerOf(map);

    /// <summary>The faction id of <see cref="Current"/>, or -1 for none.</summary>
    public static int IdOrNone() => Current()?.loadID ?? -1;

    /// <summary>
    /// The colony a writer acts for: <see cref="Current"/> in a tick or a synced command, null in the interface, where
    /// Faction.OfPlayer is the viewer and no simulated value may be written for the viewer.
    /// </summary>
    public static Faction? Actor() => Simulating() ? Current() : null;

    // A whitelist, not "not in the interface": InInterface is also false while reloading, while the program is not Playing and
    // during a long event, and those states are neither a tick nor a command.
    // Hazard: Multiplayer.Ticking also counts ConstantTicker.ticking (the ship countdown and the autosave), where Faction.OfPlayer is the
    // local player's faction, not an executing context's. A writer that takes Actor() there would stamp the local colony's row on one client
    // only. Nothing in the colony stamp writers runs in that ticker today; nothing may write a colony row from it.
    private static bool Simulating() =>
        ColonyContextRule.Simulating(Multiplayer.Client == null, Multiplayer.Ticking, Multiplayer.ExecutingCmds);

    /// <summary>
    /// The quests a colony sees. The manager's own list when there is no client, the game is not multifaction or no colony is
    /// known; else a new list of the quests whose colony (QuestOwners.ColonyOf) is the context's colony, in the manager's
    /// order. A quest with no colony counts for nobody.
    /// </summary>
    public static List<Quest> QuestsOfColony(QuestManager manager)
    {
        var all = manager.QuestsListForReading;
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true }) return all;

        var colony = Current();
        if (colony == null) return all;

        var kept = ColonyContextRule.Owned(colony.loadID, all.Select(q => QuestOwners.ColonyOf(q)));
        return kept.Select(i => all[i]).ToList();
    }
}
