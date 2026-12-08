using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The owner rule of the void monolith and the sequence it starts: only the colony that owns the monolith's map presses its
/// buttons and answers its dialogs. The synced gates (G2) and the interface (G3) both ask this one rule.
/// </summary>
public static class MonolithGate
{
    /// <summary>
    /// owner: the load id of the monolith colony's faction, or null when there is none. issuer: the executing command's
    /// faction id (ScheduledCommand.NoFaction when unset). realIds: the real player factions' load ids. True when the owner
    /// is a real player faction and the issuer is that faction.
    /// </summary>
    public static bool Allows(int? owner, int issuer, IReadOnlyCollection<int> realIds) =>
        owner is { } o && realIds.Contains(o) && issuer == o;
}
