#nullable enable
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>The real player factions of a multifaction game: player factions other than the spectator.</summary>
public static class PlayerFactions
{
    public static bool IsReal(Faction? f) =>
        f != null && f.IsPlayer && f != Multiplayer.game?.worldComp?.spectatorFaction;

    public static IEnumerable<Faction> AllReal() =>
        Find.FactionManager.AllFactions.Where(IsReal).OrderBy(f => f.loadID);
}
