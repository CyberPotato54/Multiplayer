#nullable enable
namespace Multiplayer.Common.Multifaction;

/// <summary>
/// Whose world data (storyteller, difficulty, story watcher and the rest) a map is generated under in a multifaction game. Pure.
/// It is the rule AsyncTimeComp.PreContext follows for a map's ticks, so a map is made under the data it is later ticked under.
/// </summary>
public static class MapGenOwnerRule
{
    /// <summary>
    /// The owner whose data is installed: the faction of the map's parent when that is a player colony (a settle, a gravship
    /// that makes a home, an escape ship), else the spectator's, the world default (an enemy settlement, a site, no parent). An escape ship
    /// is the visiting colony's: vanilla makes it the colony's before it generates the map.
    /// </summary>
    public static T Pick<T>(T? parentFaction, bool parentIsPlayer, T spectator) where T : class =>
        parentFaction != null && parentIsPlayer ? parentFaction : spectator;
}
