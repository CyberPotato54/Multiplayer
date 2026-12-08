using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// ORBIT-TRAVEL (ODY-12), the space destinations. Decompile 1.6.4871:
    /// TransportersArrivalAction_VisitSpace.GetFloatMenuOptions(launchAction, pods, parent) is the "Launch to place" option
    /// of every space site and every orbit map parent, for pods and shuttles alike. Orbit travel generates a space map in the
    /// world tick or a command and is not safe in multiplayer yet, so each live option becomes a dead one with the tooltip;
    /// the options of a destination that vanilla already refuses stay as they are. The other guards are OrbitTravelSiteGuard,
    /// OrbitTravelAttackGuard, OrbitTravelMapGuard and OrbitTravelShuttleMapGuard; the cancel is OrbitTravelCancel. The six
    /// are one pair (OrbitPair): all on or all off. All of them ask OrbitTravelRule: the block applies only where the rule
    /// says (OrbitTravelRule.Applies), and a map that is a colony's home is not blocked (OrbitTravelRule.IsColonyHome). The
    /// destination of this guard is any space map parent, so it needs no layer test.
    /// </summary>
    [HarmonyPatch(typeof(TransportersArrivalAction_VisitSpace), nameof(TransportersArrivalAction_VisitSpace.GetFloatMenuOptions))]
    static class OrbitTravelGuard
    {
        public const string Id = "ORBIT-TRAVEL";

        static bool Prepare() => OrbitPair.Whole;

        static void Postfix(MapParent parent, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies || OrbitTravelRule.IsColonyHome(parent)) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }

    /// <summary>
    /// ORBIT-TRAVEL (ODY-12), the sites in orbit: TransportersArrivalAction_VisitSite.GetFloatMenuOptions(launchAction, pods,
    /// site) offers "Drop at edge" and "Drop in center" for a site, and asks the same orbit-layer question for its warning
    /// (TransportersArrivalAction_VisitSite.cs:100-105). Only a site whose tile is on a space layer (the layer def's isSpace) is
    /// greyed; a site on the surface keeps its live options.
    /// </summary>
    [HarmonyPatch(typeof(TransportersArrivalAction_VisitSite), nameof(TransportersArrivalAction_VisitSite.GetFloatMenuOptions))]
    static class OrbitTravelSiteGuard
    {
        public const string Id = "ORBIT-TRAVEL";

        static bool Prepare() => OrbitPair.Whole;

        static void Postfix(Site site, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies || site == null || !OrbitTravelRule.IsSpace(site.Tile) ||
                OrbitTravelRule.IsColonyHome(site)) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }

    /// <summary>
    /// ORBIT-TRAVEL (ODY-12), a settlement in orbit: TransportersArrivalAction_AttackSettlement generates a map on arrival
    /// (GeneratesMap is true), so the "attack and drop" options of a settlement whose tile is on a space layer are greyed
    /// like the other arrivals that make a map there. A settlement on the surface keeps its options.
    /// </summary>
    [HarmonyPatch(typeof(TransportersArrivalAction_AttackSettlement), nameof(TransportersArrivalAction_AttackSettlement.GetFloatMenuOptions))]
    static class OrbitTravelAttackGuard
    {
        public const string Id = "ORBIT-TRAVEL";

        static bool Prepare() => OrbitPair.Whole;

        static void Postfix(Settlement settlement, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies || settlement == null || !OrbitTravelRule.IsSpace(settlement.Tile) ||
                OrbitTravelRule.IsColonyHome(settlement)) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }

    /// <summary>
    /// ORBIT-TRAVEL (ODY-12), an orbit map that already exists: MapParent.GetTransportersFloatMenuOptions adds "Land in
    /// existing map" (TransportersArrivalAction_LandInSpecificCell) for any map parent with a map, and SpaceMapParent takes
    /// it from its base. A map parent whose tile is on a space layer gets those options dead, unless its map is a colony's
    /// home (the way back to a colony that lives in orbit); only the part that comes from MapParent is wrapped, so a
    /// subclass's own options (a settlement's gift) stay as they are.
    /// </summary>
    [HarmonyPatch(typeof(MapParent), nameof(MapParent.GetTransportersFloatMenuOptions))]
    static class OrbitTravelMapGuard
    {
        public const string Id = "ORBIT-TRAVEL";

        static bool Prepare() => OrbitPair.Whole;

        static void Postfix(MapParent __instance, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies || !OrbitTravelRule.IsSpace(__instance.Tile) ||
                OrbitTravelRule.IsColonyHome(__instance)) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }

    /// <summary>ORBIT-TRAVEL (ODY-12), as OrbitTravelMapGuard, for a shuttle: MapParent.GetShuttleFloatMenuOptions.</summary>
    [HarmonyPatch(typeof(MapParent), nameof(MapParent.GetShuttleFloatMenuOptions))]
    static class OrbitTravelShuttleMapGuard
    {
        public const string Id = "ORBIT-TRAVEL";

        static bool Prepare() => OrbitPair.Whole;

        static void Postfix(MapParent __instance, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !OrbitTravelRule.Applies || !OrbitTravelRule.IsSpace(__instance.Tile) ||
                OrbitTravelRule.IsColonyHome(__instance)) return;
            __result = UnsafeActions.Dead(__result, _ => true, UnsafeActionTable.TooltipOf(Id));
        }
    }
}
