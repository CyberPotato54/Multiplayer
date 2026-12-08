#nullable enable
using System.Linq;
using System.Reflection;
using Multiplayer.Client.Persistent;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// v0.1.3: the owner of what a synced command acts on, for the commands that had no owner check (banish, abandon, settle,
/// attack). The handler judges it with <see cref="SessionIssuer.Allows(Faction?, string)"/>, the check the session
/// commands use, in a multifaction game only. Each resolver reads the command's own arguments and synced state, never the
/// local player. A null owner is refused: a command about something no colony owns is not a colony's to give.
/// </summary>
public static class CommandOwners
{
    /// <summary>
    /// A pawn held by a colony belongs to the colony that holds it (a prisoner or slave: HostFaction, which can be another
    /// colony than the pawn's own faction when one colony captured the other's colonist), any other pawn to its faction.
    /// </summary>
    public static Faction? OfPawn(object? target, object[] args)
    {
        var pawn = (Pawn)args[0];
        return pawn.HostFaction is { IsPlayer: true } holder ? holder : pawn.Faction;
    }

    /// <summary>
    /// The game's abandon takes a MapParent: the abandon comp sits on settlements and on the escape ship of the journey quest
    /// (and on the map parents of mods), so the argument is not always a Settlement.
    /// </summary>
    public static Faction? OfSettlement(object? target, object[] args)
    {
        var mapParent = (MapParent)args[0];
        return mapParent.Faction;
    }

    /// <summary>
    /// The colony whose map the building the command is called on stands on: the launch of the ship to the stars belongs
    /// to the colony that built it, and no other colony may start it.
    /// </summary>
    public static Faction? OfThingMap(object? target, object[] args) => MapRouting.OwnerOf((target as Thing)?.Map);

    /// <summary>
    /// The same for a static method that takes the thing as its first argument (ShipUtility.StartupHibernatingParts, the
    /// ship reactor): any colony could start another colony's reactor, which brings 15 days of raids against it.
    /// </summary>
    public static Faction? OfFirstArgThingMap(object? target, object[] args) => MapRouting.OwnerOf((args[0] as Thing)?.Map);

    public static Faction? OfCaravan(object? target, object[] args)
    {
        var caravan = (Caravan)args[0];
        return caravan.Faction;
    }

    /// <summary>
    /// The routing owner of the map (<see cref="MapRouting.OwnerOf"/>: the lowest-id colony with a free non-slave colonist
    /// on it). For settling in an existing map (SettleInExistingMapUtility.Settle) that rule has two known edge cases, both
    /// accepted: (1) when the caravans of two colonies share one site map, only the lower-id colony can settle there, the
    /// other colony's command is refused; (2) a party of only slaves has no free non-slave colonist, so the owner is null and
    /// the command is refused, and such a party can never settle.
    /// </summary>
    public static Faction? OfMap(object? target, object[] args)
    {
        var map = (Map)args[0];
        return MapRouting.OwnerOf(map);
    }

    /// <summary>The caravan in the closure of a lambda that abandons or banishes from it.</summary>
    public static Faction? CaravanOfClosure(object? target, object[] args) =>
        target?.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(Caravan)).Select(f => (f.GetValue(target) as Caravan)?.Faction)
            .FirstOrDefault();
}
