#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Exchange;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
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

    static bool Prefix(CompLaunchable __instance, ref TransportersArrivalAction arrivalAction)
    {
        if (Multiplayer.Client == null || !Multiplayer.ExecutingCmds || Multiplayer.ShouldSync) return true;
        if (!SessionIssuer.Applies) return true;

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
/// no faction only when the sender's colony is on its map). The gravship launches (Building_ShipComputerCore.TryLaunch and
/// the pilot console lambdas, greyed out in v0.1.2) carry no arrival action, so there is no note to strip, and their owner
/// logic is not touched. "Send loaded shuttle" (ShipJob_Wait.GetJobGizmos lambda 1) is a ForceJob(FlyAway) and carries no
/// arrival action; the launch that does is ShipJob_Wait.Launch, patched here.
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
