#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Exchange;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Exchange;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// S9, the command side: what every client does when the launch command of pods arrives. CompLaunchable.TryLaunch is
/// already a synced method (its arrival action travels as an exposable), so no handler is added. v0.1.2 checked only the
/// opening of a loading session, so a modified client could launch another colony's loaded pods and could name any sender.
/// This prefix refuses the launch by the same rule as the session (TransporterLoadingOpenRule: the sender's own pods, a
/// pod or shuttle of no faction only when the sender's colony is on its map, a call with no command passes) and stamps
/// the sender from the command's own faction id. It runs in the command path of a multifaction game only: a launch from
/// the simulation (a job) is not a command. The sync transpiler puts its send at the start of the method body, so a
/// prefix of the first priority runs before it on the sender and before the body on every client.
/// </summary>
[HarmonyPatch(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch))]
[HarmonyPriority(Priority.First)]
static class GiftLaunchInCommand
{
    internal static LaunchActionKind KindOf(TransportersArrivalAction? action)
    {
        var type = action?.GetType();
        if (type == typeof(TransportersArrivalAction_LandWithNote)) return LaunchActionKind.Note;
        return type == typeof(TransportersArrivalAction_LandInSpecificCell) ? LaunchActionKind.Plain : LaunchActionKind.Other;
    }

    private static FieldInfo? giveToCaravanField;
    private static bool fieldsResolved;

    /// <summary>
    /// Finds the private field that holds the caravan of a gift to a caravan, once, when the sync handlers are registered.
    /// A field the game no longer has logs one error and is recorded in <see cref="SitterGuard.MissingGuards"/>, as the other
    /// guards do, and the guard fails closed: a sitter's gift of pods to a caravan is refused until the field is found again
    /// (every client runs the same build, so every client refuses alike, and only a sitter's command is affected).
    /// </summary>
    internal static void ResolveSitterFields()
    {
        if (fieldsResolved) return;
        fieldsResolved = true;

        giveToCaravanField = AccessTools.Field(typeof(TransportersArrivalAction_GiveToCaravan), "caravan");
        if (giveToCaravanField != null && giveToCaravanField.FieldType == typeof(Caravan)) return;

        giveToCaravanField = null;
        Log.Error($"Sitter guard TransportersArrivalAction_GiveToCaravan.caravan is not applied: the field was not found. " +
                  "A sitter's gift of pods to a caravan is refused until it is.");
        SitterGuard.NoteMissing("TransportersArrivalAction_GiveToCaravan.caravan");
    }

    /// <summary>
    /// D7: a colony sitter's launch is refused when it gives goods or people away or attacks: pods to a faction's settlement,
    /// to a caravan or onto the map of another colony, and an attack on a settlement, by pods or by a shuttle (the pure rule is
    /// SitterRules.RefusesLaunch). The arrival action is read from the command's own payload and the owners from synced
    /// state. With an empty sitter table it returns before it reads the action.
    /// </summary>
    internal static bool SitterLaunchRefused(TransportersArrivalAction? action)
    {
        if (!SitterGuard.Active) return false;
        if (action == null) return false;

        var sender = SessionIssuer.ExecutingFaction;
        var target = SitterRules.LaunchTarget.Other;
        var another = false;
        switch (action)
        {
            case TransportersArrivalAction_GiveGift:
                target = SitterRules.LaunchTarget.GiveGift;
                break;
            case TransportersArrivalAction_AttackSettlement:
                target = SitterRules.LaunchTarget.AttackSettlement;
                break;
            case TransportersArrivalAction_GiveToCaravan:
                target = SitterRules.LaunchTarget.GiveToCaravan;
                var caravan = giveToCaravanField?.GetValue(action) as Caravan;
                another = SitterRules.GiveToCaravanIsAnotherColonys(giveToCaravanField != null,
                    caravan?.Faction != null && caravan.Faction != sender);
                break;
            case TransportersArrivalAction_TransportShip ship:
                // a shuttle: the game's "AttackShuttle" at a settlement of another faction, a landing on a map otherwise
                var atAnother = ship.mapParent is Settlement settlement && settlement.Faction != sender;
                target = SitterRules.TransportShipTarget(atAnother);
                var shipOwner = MapRouting.OwnerOf(ship.mapParent?.Map);
                another = shipOwner != null && shipOwner != sender;
                break;
            case TransportersArrivalAction_LandInSpecificCell land:
                target = SitterRules.LaunchTarget.LandOnMap;
                var owner = MapRouting.OwnerOf(land.mapParent?.Map);
                another = owner != null && owner != sender;
                break;
        }

        return SitterRules.RefusesLaunch(target, another) && SitterGuard.Refuses("Launch " + action.GetType().Name);
    }

    static bool Prefix(CompLaunchable __instance, ref TransportersArrivalAction arrivalAction)
    {
        if (Multiplayer.Client == null || !Multiplayer.ExecutingCmds || Multiplayer.ShouldSync) return true;
        if (!SessionIssuer.Applies) return true;

        if (SitterLaunchRefused(arrivalAction)) return false;

        if (!TransporterLoadingOpenRule.Allows(__instance.TransportersInGroup)) return false;

        var kind = KindOf(arrivalAction);
        if (kind == LaunchActionKind.Other) return true;

        // The payload may be the note action with any sender and any note. Only its note is read, and the rule cleans it.
        var land = (TransportersArrivalAction_LandInSpecificCell)arrivalAction!;
        var forged = arrivalAction as TransportersArrivalAction_LandWithNote;
        var sender = SessionIssuer.ExecutingFaction;
        var owner = MapRouting.OwnerOf(land.mapParent?.Map);
        var eligible = sender != null && owner != null && owner != sender && ExchangeFactions.CanExchange(sender, owner);

        var plan = GiftLaunchRule.ForTryLaunch(kind, SessionIssuer.executingFactionId, eligible, forged?.note);
        if (plan.Outcome == LaunchOutcome.ToNote)
            arrivalAction = new TransportersArrivalAction_LandWithNote(land.mapParent, land.cell, land.rotation,
                land.landInShuttle, plan.SenderFactionId, plan.Note);
        else if (plan.Outcome == LaunchOutcome.ToPlain)
            arrivalAction = new TransportersArrivalAction_LandInSpecificCell(land.mapParent, land.cell, land.rotation,
                land.landInShuttle);

        return true;
    }
}

/// <summary>
/// S9, the interface side: a launch the local player confirms onto a friend's map opens the note window first and sends
/// nothing; the window's buttons call TryLaunch again with the wrapped action (Dialog_GiftNote.proceeding stops a second
/// window). An own map, a map with no colony owner and a colony that cannot exchange land as before.
/// </summary>
[HarmonyPatch(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch))]
[HarmonyPriority(Priority.First)]
static class GiftLaunchInInterface
{
    static bool Prefix(CompLaunchable __instance, PlanetTile destinationTile, TransportersArrivalAction arrivalAction)
    {
        if (!Multiplayer.ShouldSync || Dialog_GiftNote.proceeding) return true;
        if (Multiplayer.game?.gameComp is not { multifaction: true }) return true;
        if (arrivalAction == null || arrivalAction.GetType() != typeof(TransportersArrivalAction_LandInSpecificCell))
            return true;

        var land = (TransportersArrivalAction_LandInSpecificCell)arrivalAction;
        var local = Multiplayer.RealPlayerFaction;
        var owner = MapRouting.OwnerOf(land.mapParent?.Map);
        if (owner == null || owner == local || !ExchangeFactions.CanExchange(local, owner)) return true;

        // Only the owner of the pods gets the window: another player meets the game's normal refusal in the command.
        var group = __instance.TransportersInGroup;
        if (group == null || group.Any(t => TransporterLoadingOpenRule.DisabledReason(t, local) != null)) return true;

        Find.WindowStack.Add(new Dialog_GiftNote(__instance, destinationTile, land, owner));
        return false;
    }
}

/// <summary>
/// S9: the other synced launches that carry an arrival action as an exposable of any type name: the caravan shuttle
/// launch from the world map, the launch of a loaded (Royalty) shuttle, and the permit shuttle called to a caravan. A note
/// is made by the TryLaunch path only, so in the command path they replace any note action by the plain one; and they
/// refuse a launch by a colony that does not own the shuttle or caravan, by the rule of the loading session (a shuttle of
/// no faction only when the sender's colony is on its map). The gravship launches (the pilot console lambdas, greyed
/// out while the server forbids unsafe actions) and the launch of the ship to the stars (Building_ShipComputerCore.TryLaunch,
/// which is not a gravship and is not greyed out) carry no arrival action, so there is no note to strip, and this rule does
/// not touch them; the ship's launch has an owner check and a sitter refusal on its registration. "Send loaded shuttle" (ShipJob_Wait.GetJobGizmos lambda 1) is a ForceJob(FlyAway) and carries no
/// arrival action, so a colony sitter's press of it is refused by the flag on its registration (D7); the launch that does
/// carry an action is ShipJob_Wait.Launch, patched here.
/// </summary>
[HarmonyPatch]
[HarmonyPriority(Priority.First)]
static class GiftLaunchOnOtherPaths
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CaravanShuttleUtility), nameof(CaravanShuttleUtility.LaunchShuttle));
        yield return AccessTools.Method(typeof(ShipJob_Wait), "Launch");
        yield return MpMethodUtil.GetLocalFunc(typeof(RoyalTitlePermitWorker_CallShuttle),
            nameof(RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan), localFunc: "Launch");
    }

    static bool Prefix(object? __instance, object[] __args, ref TransportersArrivalAction arrivalAction)
    {
        if (Multiplayer.Client == null || !Multiplayer.ExecutingCmds || Multiplayer.ShouldSync) return true;
        if (!SessionIssuer.Applies) return true;

        if (GiftLaunchInCommand.SitterLaunchRefused(arrivalAction)) return false;

        if (!OwnerAllows(__instance, __args)) return false;

        if (GiftLaunchRule.ForOtherLaunch(GiftLaunchInCommand.KindOf(arrivalAction)) == LaunchOutcome.ToPlain)
        {
            var land = (TransportersArrivalAction_LandInSpecificCell)arrivalAction;
            arrivalAction = new TransportersArrivalAction_LandInSpecificCell(land.mapParent, land.cell, land.rotation,
                land.landInShuttle);
        }

        return true;
    }

    // The caravan of a caravan shuttle launch (an argument, or the closure of the permit's local function) must be the
    // sender's; a loaded shuttle follows the loading rule. A target that holds neither is not judged here.
    private static bool OwnerAllows(object? instance, object[] args)
    {
        var caravan = args.OfType<Caravan>().FirstOrDefault() ?? CaravanOfClosure(instance);
        if (caravan != null) return SessionIssuer.Allows(caravan.Faction, "Shuttle launch");

        if (instance is ShipJob_Wait wait && wait.transportShip?.TransporterComp is { } comp)
            return TransporterLoadingOpenRule.Allows(new List<CompTransporter> { comp });

        return true;
    }

    private static Caravan? CaravanOfClosure(object? closure) =>
        closure?.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(Caravan)).Select(f => f.GetValue(closure) as Caravan).FirstOrDefault();
}
