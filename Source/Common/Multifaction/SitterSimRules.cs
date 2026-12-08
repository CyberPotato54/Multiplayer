using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The simulated side of the colony sitter (D7), pure. The table is the pairs of player id and faction id that the server's
/// Sitters command carries; every client replaces its table by the command's whole table at the same point of the command
/// order, and saves it with the game comp, so a client that joins later holds the table a running client holds.
/// Nothing here reads a clock, a random number or a local player.
/// </summary>
public static class SitterSimRules
{
    /// <summary>
    /// Replaces <paramref name="table"/> by the table of a Sitters payload. A malformed payload (see
    /// <see cref="SittersPayload.TryRead"/>) leaves the table as it was, so every client holds the same table whatever
    /// arrives. Returns whether the table was replaced.
    /// </summary>
    public static bool TryReplace(Dictionary<int, int> table, byte[]? payload)
    {
        var pairs = SittersPayload.TryRead(payload);
        if (pairs == null) return false;

        table.Clear();
        foreach (var (player, faction) in pairs)
            table[player] = faction;
        return true;
    }

    /// <summary>
    /// Whether the executing command is a sitter's: his player id is in the table, and the colony he sits is the colony the
    /// command carries. A stale entry (his faction is another one now) never refuses. An empty table, or a command that
    /// has no player or no faction, refuses nothing, before anything else is read.
    /// </summary>
    public static bool IsSittingFor(IReadOnlyDictionary<int, int>? table, int? playerId, int? factionId)
    {
        if (table == null || table.Count == 0) return false;
        if (playerId is not { } player || factionId is not { } faction) return false;
        return table.TryGetValue(player, out var sat) && sat == faction;
    }

    /// <summary>The two saved lists of a table, in ascending player id, so equal tables save equal bytes.</summary>
    public static void ToLists(IReadOnlyDictionary<int, int> table, out List<int> players, out List<int> factions)
    {
        var sorted = table.OrderBy(p => p.Key).ToList();
        players = sorted.Select(p => p.Key).ToList();
        factions = sorted.Select(p => p.Value).ToList();
    }

    /// <summary>
    /// The table of two saved lists. A save from before the sitter has no lists and loads an empty table. Lists of different
    /// length, a negative id, a player twice or more than <see cref="SittersPayload.MaxPairs"/> pairs are damage: the table
    /// is empty then, never half of it.
    /// </summary>
    public static Dictionary<int, int> FromLists(IReadOnlyList<int>? players, IReadOnlyList<int>? factions)
    {
        var table = new Dictionary<int, int>();
        if (players == null || factions == null || players.Count != factions.Count) return table;
        if (players.Count > SittersPayload.MaxPairs) return table;

        for (var i = 0; i < players.Count; i++)
        {
            if (players[i] < 0 || factions[i] < 0 || table.ContainsKey(players[i]))
                return new Dictionary<int, int>();
            table[players[i]] = factions[i];
        }

        return table;
    }
}
