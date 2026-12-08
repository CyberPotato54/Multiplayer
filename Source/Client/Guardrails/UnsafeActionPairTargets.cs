using HarmonyLib;
using Multiplayer.Client.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    // The pairs of guard and cancel, one answer each (UnsafeActionPairs). Every guard class and every cancel class of the
    // pair returns the pair's Whole from its Prepare.

    /// <summary>ARCHON-MOVE: ArchonexusAcceptGuard (the button) and ArchonexusAcceptCancel (the command).</summary>
    internal static class ArchonexusPair
    {
        internal static readonly bool Whole = UnsafeActionPairs.Resolve("ARCHON-MOVE",
            new UnsafeActionPairs.Target("QuestUtility.CanAcceptQuest",
                () => AccessTools.DeclaredMethod(typeof(QuestUtility), nameof(QuestUtility.CanAcceptQuest)), "quest"),
            new UnsafeActionPairs.Target("Quest.Accept",
                () => AccessTools.DeclaredMethod(typeof(Quest), nameof(Quest.Accept))));
    }

    /// <summary>
    /// ORBIT-TRAVEL: the five guards (OrbitTravelGuard, OrbitTravelSiteGuard, OrbitTravelAttackGuard, OrbitTravelMapGuard,
    /// OrbitTravelShuttleMapGuard) and OrbitTravelCancel with the four launches it patches, each by the parameter name its
    /// prefix reads (arrivalAction) or the guard reads (parent, site, settlement).
    /// </summary>
    internal static class OrbitPair
    {
        internal static readonly bool Whole = UnsafeActionPairs.Resolve("ORBIT-TRAVEL",
            new UnsafeActionPairs.Target("TransportersArrivalAction_VisitSpace.GetFloatMenuOptions",
                () => AccessTools.DeclaredMethod(typeof(TransportersArrivalAction_VisitSpace),
                    nameof(TransportersArrivalAction_VisitSpace.GetFloatMenuOptions)), "parent"),
            new UnsafeActionPairs.Target("TransportersArrivalAction_VisitSite.GetFloatMenuOptions",
                () => AccessTools.DeclaredMethod(typeof(TransportersArrivalAction_VisitSite),
                    nameof(TransportersArrivalAction_VisitSite.GetFloatMenuOptions)), "site"),
            new UnsafeActionPairs.Target("TransportersArrivalAction_AttackSettlement.GetFloatMenuOptions",
                () => AccessTools.DeclaredMethod(typeof(TransportersArrivalAction_AttackSettlement),
                    nameof(TransportersArrivalAction_AttackSettlement.GetFloatMenuOptions)), "settlement"),
            new UnsafeActionPairs.Target("MapParent.GetTransportersFloatMenuOptions",
                () => AccessTools.DeclaredMethod(typeof(MapParent), nameof(MapParent.GetTransportersFloatMenuOptions))),
            new UnsafeActionPairs.Target("MapParent.GetShuttleFloatMenuOptions",
                () => AccessTools.DeclaredMethod(typeof(MapParent), nameof(MapParent.GetShuttleFloatMenuOptions))),
            new UnsafeActionPairs.Target("CompLaunchable.TryLaunch",
                () => AccessTools.Method(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch)), "arrivalAction"),
            new UnsafeActionPairs.Target("CaravanShuttleUtility.LaunchShuttle",
                () => AccessTools.Method(typeof(CaravanShuttleUtility), nameof(CaravanShuttleUtility.LaunchShuttle)), "arrivalAction"),
            new UnsafeActionPairs.Target("ShipJob_Wait.Launch",
                () => AccessTools.Method(typeof(ShipJob_Wait), "Launch"), "arrivalAction"),
            new UnsafeActionPairs.Target("RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan Launch",
                () => MpMethodUtil.GetLocalFunc(typeof(RoyalTitlePermitWorker_CallShuttle),
                    nameof(RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan), localFunc: "Launch"), "arrivalAction"));
    }
}
