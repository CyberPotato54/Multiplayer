#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Persistent;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// D7: a caravan's arrival action does its work on arrival, in the simulation, where no command is executing to judge the
/// sitter. So the order is judged where it is given: a sitter's command that starts a path starts nothing when the arrival
/// action attacks a settlement (CaravanArrivalAction_AttackSettlement.Arrived calls SettlementUtility.Attack), or enters a
/// map of another colony (Enter, the visit of an escape ship or of a site: on arrival the colony's pawns unload everything
/// onto that map, which the spectator patch of Map.IsPlayerHome counts as a home, or the caravan arrives drafted at a hostile
/// colony). A map is judged by the colony that owns it (MapRouting.OwnerOf) and, while it does not exist yet, by the faction
/// of the map parent, the same rule as the launch's landing on another colony's map. It fails loudly and changes nothing when
/// the game's method is not there, and it leaves an arrival action open, loudly, whose map parent field is not there: the
/// guard has no hook without the patch, so it cannot fail closed.
/// </summary>
[HarmonyPatch]
static class SitterCaravanPath
{
    private static MethodBase? target;

    // The arrival actions that enter a map, and the private field of each that holds the map parent
    private static readonly (Type Action, string Field)[] entering =
    [
        (typeof(CaravanArrivalAction_Enter), "mapParent"),
        (typeof(CaravanArrivalAction_VisitEscapeShip), "target"),
        (typeof(CaravanArrivalAction_VisitSite), "site")
    ];

    private static readonly Dictionary<Type, FieldInfo> mapParentFields = new();

    static bool Prepare()
    {
        mapParentFields.Clear();
        foreach (var (action, name) in entering)
        {
            var field = AccessTools.Field(action, name);
            if (field != null && typeof(MapParent).IsAssignableFrom(field.FieldType))
            {
                mapParentFields[action] = field;
                continue;
            }

            Log.Error($"Sitter guard {action.Name}.{name} is not applied: the field was not found. " +
                      "A sitter can still send a caravan to enter another colony's map with it.");
            SitterGuard.NoteMissing($"{action.Name}.{name}");
        }

        target = AccessTools.Method(typeof(Caravan_PathFollower), nameof(Caravan_PathFollower.StartPath),
            [typeof(PlanetTile), typeof(CaravanArrivalAction), typeof(bool), typeof(bool)]);
        if (target != null) return true;

        Log.Error("Sitter guard Caravan_PathFollower.StartPath is not applied: the method was not found. " +
                  "A sitter can still send a caravan to attack or to enter another colony's map.");
        SitterGuard.NoteMissing("Caravan_PathFollower.StartPath");
        return false;
    }

    static MethodBase TargetMethod() => target!;

    /// <summary>
    /// Whether the arrival action enters a map of a colony other than the executing one. The owner of the map when it
    /// exists, else the faction of the map parent when that is a colony.
    /// </summary>
    internal static bool EntersAnotherColonysMap(CaravanArrivalAction? action)
    {
        if (action == null) return false;

        foreach (var (type, field) in mapParentFields)
        {
            if (!type.IsInstanceOfType(action)) continue;
            if (field.GetValue(action) is not MapParent parent) return false;

            var owner = parent.HasMap ? MapRouting.OwnerOf(parent.Map) : parent.Faction is { IsPlayer: true } f ? f : null;
            return owner != null && owner != SessionIssuer.ExecutingFaction;
        }

        return false;
    }

    static bool Prefix(CaravanArrivalAction? arrivalAction, ref bool __result)
    {
        if (!SitterGuard.Active) return true;

        string what;
        if (arrivalAction is CaravanArrivalAction_AttackSettlement) what = "Caravan attack order";
        else if (EntersAnotherColonysMap(arrivalAction)) what = "Caravan order to another colony's map";
        else return true;

        if (!SitterGuard.Refuses(what)) return true;

        __result = false;
        return false;
    }
}
