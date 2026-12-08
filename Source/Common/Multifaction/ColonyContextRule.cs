#nullable enable
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The colony a piece of simulation code acts for (v0.1.3 DLC clocks), from synced facts only. Pure.
/// </summary>
public static class ColonyContextRule
{
    /// <summary>
    /// The colony: the routing owner of the map the code runs for when that is a real colony, else the faction of the
    /// executing context (the command's faction, or the map's faction in a map tick) when that is a real colony, else nobody.
    /// A map with no owner in the spectator's context, the world tick, and a faction that is gone all give null.
    /// </summary>
    public static int? Pick(int? mapOwner, int? contextFaction, IReadOnlyCollection<int> real)
    {
        if (mapOwner is { } owner && Contains(real, owner)) return owner;
        if (contextFaction is { } faction && Contains(real, faction)) return faction;
        return null;
    }

    /// <summary>
    /// The positions, in order, of the quests that belong to <paramref name="colony"/>. A quest with no colony counts for
    /// nobody, as <see cref="QuestGatingRule.BeenGivenTo"/> counts it.
    /// </summary>
    public static IReadOnlyList<int> Owned(int colony, IEnumerable<int?> questColonies)
    {
        var kept = new List<int>();
        var index = 0;
        foreach (var questColony in questColonies)
        {
            if (questColony == colony) kept.Add(index);
            index++;
        }

        return kept;
    }

    /// <summary>
    /// Whether code runs as simulation: there is no client (a single player game), a tick is running, or a synced command is
    /// executing. Only then is Faction.OfPlayer the context faction every client holds and not the local viewer's colony.
    /// </summary>
    public static bool Simulating(bool noClient, bool ticking, bool executingCommand) => noClient || ticking || executingCommand;

    /// <summary>
    /// Whether the context faction may be read: in simulation, and in the interface, where it is the viewer (for code that only
    /// displays). While a game reloads, loads or runs a long event it is neither, and the local viewer must not leak into a value.
    /// </summary>
    public static bool MayReadContextFaction(bool simulating, bool inInterface) => simulating || inInterface;

    private static bool Contains(IReadOnlyCollection<int> real, int id)
    {
        foreach (var r in real)
            if (r == id)
                return true;
        return false;
    }
}
