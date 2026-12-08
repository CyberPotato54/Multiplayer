using HarmonyLib;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace Multiplayer.Client.Factions;

[HarmonyPatch(typeof(SettlementUtility), nameof(SettlementUtility.AttackNow))]
static class AttackNowPatch
{
    static void Prefix(Caravan caravan)
    {
        FactionContext.Push(caravan.Faction);
    }

    static void Finalizer()
    {
        FactionContext.Pop();
    }
}

static class MapGenContext
{
    // The faction contexts of map generation apply to a client in a multifaction game only: a single player game and a game
    // with one colony behave as before.
    public static bool Applies => Multiplayer.Client != null && Multiplayer.game?.gameComp is { multifaction: true };
}

// The state the map generation prefix hands its finalizer: what to put back.
struct MapGenState
{
    public bool installed;
    public WorldDataSnapshot saved;
}

// Map generation for a settle, a site visit, an attack and a gravship landing runs in a queued long event, between ticks,
// where the game holds the local colony's storyteller, difficulty, story watcher and the rest of what SetFaction swaps. Each
// client would then generate with its own colony's dials. So the generation runs under the data of the map's owner, by the
// rule a map's ticks use (AsyncTimeComp.PreContext): a parent that belongs to a player colony gives that colony's data, every
// other parent (an enemy settlement, a site) and no parent give the spectator's, the world default. An escape ship is the
// visiting colony's: vanilla makes the ship the colony's (SetFaction(OfPlayer)) before it generates the map.
// Faction.OfPlayer stays the acting faction (the caravan's or the gravship's), which vanilla's OfPlayer checks and MapSetup
// need. The world data is not installed with PushFaction/PopFaction: FactionContext.Push pushes null for a null faction or
// the acting one, and PopFaction then restores nothing. The references that were installed are saved and put back by
// the finalizer, so an exception cannot leak a colony's data into the next tick.
// The rest of the long event runs under the local colony's data once GetOrGenerateMap returns. In the site visit (DoEnter: the
// letters, the threat text, Notify_GeneratedPotentiallyHostileMap) and CaravanEnterMapUtility.Enter nothing reads a storyteller
// dial or draws a random number (decompile 1.6.4871); only text of letters that no state depends on. A mod that does would see
// the local colony's data there.
// The site visit runs in the world tick or in a long event, where Faction.OfPlayer is the local colony of each client, not the
// caravan's. GetFactionAt then cannot find another colony's caravan, DoEnter reads the local colony for the goodwill change of
// a site that counts as an attack, and MapSetup builds the data of the local colony. The caravan's faction makes it the same
// on every client. Only in a multifaction game: nothing else has more than one colony.
[HarmonyPatch(typeof(CaravanArrivalAction_VisitSite), "DoEnter")]
static class CaravanVisitSiteFactionPatch
{
    static void Prefix(Caravan caravan, out bool __state)
    {
        __state = MapGenContext.Applies;
        if (__state)
            FactionContext.Push(caravan.Faction);
    }

    static void Finalizer(bool __state)
    {
        if (__state)
            FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(CaravanArrivalAction_VisitEscapeShip), "DoArrivalAction")]
static class CaravanVisitEscapeShipFactionPatch
{
    static void Prefix(Caravan caravan, out bool __state)
    {
        __state = MapGenContext.Applies;
        if (__state)
            FactionContext.Push(caravan.Faction);
    }

    static void Finalizer(bool __state)
    {
        if (__state)
            FactionContext.Pop();
    }
}

// Pods and shuttles arrive in the same way: in a queued long event when the arrival action makes a map, where Faction.OfPlayer is the
// local colony of each client. The arrival actions read it for the goodwill of an attack (VisitSite, AttackSettlement), the
// letters and the landing spot (TransportShip, VisitSpace), and GetFactionAt finds the transporters only by their faction. The
// world object's faction is the sending colony and the same on every client.
[HarmonyPatch(typeof(TravellingTransporters), "DoArrivalAction")]
static class TravellingTransportersArrivalFactionPatch
{
    static void Prefix(TravellingTransporters __instance, out bool __state)
    {
        __state = MapGenContext.Applies;
        if (__state)
            FactionContext.Push(__instance.Faction);
    }

    static void Finalizer(bool __state)
    {
        if (__state)
            FactionContext.Pop();
    }
}

// The peace talks outcomes that run in the world tick (backfire, flounder, success, triumph) change the goodwill and write the letter
// of Faction.OfPlayer, which in the world tick is the spectator. The caravan's colony is the one that talked. The push is on the four
// outcome methods and not on Notify_CaravanArrived, so the quest's Resolved signal, the skill learning and Destroy keep their context.
// (The disaster outcome only queues a long event: PeaceTalksDisasterFactionPatch.)
[HarmonyPatch]
static class PeaceTalksOutcomeFactionPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(PeaceTalks), "Outcome_Backfire");
        yield return AccessTools.Method(typeof(PeaceTalks), "Outcome_TalksFlounder");
        yield return AccessTools.Method(typeof(PeaceTalks), "Outcome_Success");
        yield return AccessTools.Method(typeof(PeaceTalks), "Outcome_Triumph");
    }

    static void Prefix(Caravan caravan, out bool __state)
    {
        __state = MapGenContext.Applies;
        if (__state)
            FactionContext.Push(caravan.Faction);
    }

    static void Finalizer(bool __state)
    {
        if (__state)
            FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(GetOrGenerateMapUtility), nameof(GetOrGenerateMapUtility.GetOrGenerateMap), [typeof(PlanetTile), typeof(IntVec3), typeof(WorldObjectDef), typeof(IEnumerable<GenStepWithParams>), typeof(bool)])]
static class MapGenFactionPatch
{
    static void Prefix(PlanetTile tile, WorldObjectDef suggestedMapParentDef, out MapGenState __state)
    {
        __state = default;

        Faction factionToSet = GetFactionAt(tile);

        if (Multiplayer.Client != null && factionToSet == null)
            Log.Warning($"Couldn't set the faction context for map gen at {tile.tileId}: no world object and no stored faction.");

        FactionContext.Push(factionToSet);

        if (!MapGenContext.Applies) return;

        var spectator = Multiplayer.WorldComp.spectatorFaction;
        var parent = Find.WorldObjects.MapParentAt(tile);
        var parentFaction = parent != null ? parent.Faction : NewParentFaction(suggestedMapParentDef, factionToSet);
        var owner = MapGenOwnerRule.Pick(parentFaction, parentFaction is { IsPlayer: true }, spectator);

        __state.saved = WorldDataSnapshot.Capture();
        __state.installed = true;
        Multiplayer.WorldComp.SetFaction(owner);
    }

    // A camp's parent is made by GetOrGenerateMap itself, so it does not exist at the prefix. Vanilla gives it to the caravan's colony
    // right after the generation (SetupCamp: map.Parent.SetFaction(caravan.Faction)) and AsyncTimeComp.PreContext ticks the map under
    // that colony, so the camp is generated under it too: the owner is the acting faction. No other parent is made here.
    private static Faction NewParentFaction(WorldObjectDef suggestedMapParentDef, Faction acting)
    {
        return suggestedMapParentDef == WorldObjectDefOf.Camp ? acting : null;
    }

    private static Faction GetFactionAt(PlanetTile tile)
    {
        var worldObjectsHolder = Find.WorldObjects;

        var mapParent = worldObjectsHolder.MapParentAt(tile);
        if (mapParent != null && mapParent.Faction is { IsPlayer: true })
            return mapParent.Faction;

        var caravan = worldObjectsHolder.PlayerControlledCaravanAt(tile);
        if (caravan != null)
            return caravan.Faction;

        var transporters = worldObjectsHolder.TravellingTransporters.Find(t => t.destinationTile == tile && t.Faction is { IsPlayer: true });
        if (transporters != null)
            return transporters.Faction;

        var gravship = worldObjectsHolder.AllWorldObjects.Find(t => t is Gravship g && g.destinationTile == tile && t.Faction is { IsPlayer: true });
        if (gravship != null)
            return gravship.Faction;

        return TileFactionContext.GetFactionForTile(tile);
    }

    static void Finalizer(MapGenState __state)
    {
        if (__state.installed)
            __state.saved.Restore();

        FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(CaravanEnterMapUtility), nameof(CaravanEnterMapUtility.Enter), new[] { typeof(Caravan), typeof(Map), typeof(Func<Pawn, IntVec3>), typeof(CaravanDropInventoryMode), typeof(bool) })]
static class CaravanEnterFactionPatch
{
    static void Prefix(Caravan caravan)
    {
        FactionContext.Push(caravan.Faction);
    }

    static void Finalizer()
    {
        FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(WealthWatcher), nameof(WealthWatcher.ForceRecount))]
static class WealthRecountFactionPatch
{
    static void Prefix(WealthWatcher __instance)
    {
        FactionContext.Push(__instance.map.ParentFaction);
    }

    static void Finalizer()
    {
        FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(FactionIdeosTracker), nameof(FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns))]
static class RecalculateFactionIdeosContext
{
    static void Prefix(FactionIdeosTracker __instance)
    {
        FactionContext.Push(__instance.faction);
    }

    static void Finalizer()
    {
        FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(Bill), nameof(Bill.ValidateSettings))]
static class BillValidateSettingsPatch
{
    static void Prefix(Bill __instance)
    {
        if (Multiplayer.Client == null) return;
        FactionContext.Push(__instance.pawnRestriction?.Faction); // todo HostFaction, SlaveFaction?
    }

    static void Finalizer()
    {
        if (Multiplayer.Client == null) return;
        FactionContext.Pop();
    }
}

[HarmonyPatch(typeof(Bill_Production), nameof(Bill_Production.ValidateSettings))]
static class BillProductionValidateSettingsPatch
{
    static void Prefix(Bill_Production __instance, ref Map __state)
    {
        if (Multiplayer.Client == null) return;

        if (__instance.Map != null && __instance.billStack?.billGiver is Thing { Faction: { } faction })
        {
            __instance.Map.PushFaction(faction);
            __state = __instance.Map;
        }
    }

    static void Finalizer(Map __state)
    {
        __state?.PopFaction();
    }
}

[HarmonyPatch(typeof(GravshipUtility), nameof(GravshipUtility.ArriveNewMap))]
static class GravshipArriveNewMapFactionPatch
{
    static void Prefix(Gravship gravship)
    {
        FactionContext.Push(gravship.Faction);
    }

    static void Finalizer()
    {
        FactionContext.Pop();
    }
}

// A queued long event that acts for a faction and may install the spectator's world data, for the generation that bypasses
// MapGenFactionPatch or needs the acting faction pushed first. Begin and End are one pair: End puts back exactly what Begin
// replaced, and pops only what it pushed. Nothing happens outside a multifaction client game.
struct LongEventScope
{
    private bool pushed;
    private bool installed;
    private WorldDataSnapshot saved;

    public static LongEventScope Begin(Faction acting, bool installSpectatorData)
    {
        var scope = default(LongEventScope);
        if (!MapGenContext.Applies) return scope;

        FactionContext.Push(acting);
        scope.pushed = true;

        // A throw after the push would leak it (the caller's finalizer never gets the scope): end the partial scope first
        try
        {
            if (installSpectatorData)
            {
                scope.saved = WorldDataSnapshot.Capture();
                scope.installed = true;
                Multiplayer.WorldComp.SetFaction(Multiplayer.WorldComp.spectatorFaction);
            }
        }
        catch { scope.End(); throw; }

        return scope;
    }

    public void End()
    {
        if (installed) saved.Restore();
        if (pushed) FactionContext.Pop();
    }
}

// The peace talks disaster (PeaceTalks.Outcome_Disaster) queues its raid map from the world tick. Its long event reads the local
// colony for the goodwill change, the local storyteller and story watcher for the raid's points and the local children dials for
// its pawns, and GetOrGenerateMap could not find the caravan. It is a world event: the caravan's colony acts, the spectator's
// world data (the world default) applies, and the finalizer puts the local data back.
[HarmonyPatch]
static class PeaceTalksDisasterFactionPatch
{
    static MethodBase TargetMethod() => MpMethodUtil.GetLambda(typeof(PeaceTalks), "Outcome_Disaster", lambdaOrdinal: 0);

    static void Prefix(Caravan ___caravan, out LongEventScope __state)
    {
        __state = LongEventScope.Begin(___caravan.Faction, true);
    }

    static void Finalizer(LongEventScope __state)
    {
        __state.End();
    }
}

// Set up camp: the long event inside the synced button action. The camp's parent does not exist when GetOrGenerateMap's prefix
// runs and PlayerControlledCaravanAt only finds the caravan of the faction that is Faction.OfPlayer, so every client but the
// camper's logged the warning and set the map up for its own colony. The caravan's colony acts; MapGenFactionPatch makes the
// camp's owner the acting faction (NewParentFaction), which is who ticks it afterwards.
[HarmonyPatch]
static class CampGenerationFactionPatch
{
    static MethodBase TargetMethod() => MpMethodUtil.GetLambda(typeof(SettleInEmptyTileUtility), nameof(SettleInEmptyTileUtility.SetupCamp), lambdaOrdinal: 1);

    static void Prefix(Caravan ___caravan, out LongEventScope __state)
    {
        __state = LongEventScope.Begin(___caravan.Faction, false);
    }

    static void Finalizer(LongEventScope __state)
    {
        __state.End();
    }
}

// The labyrinth (CompObelisk_Abductor.GenerateLabyrinth) queues a pocket map from a map tick. PocketMapUtility.GeneratePocketMap goes
// straight to MapGenerator.GenerateMap, so MapGenFactionPatch never sees it, and MapSetup ran for the local colony. The source
// map's colony acts; a pocket map is ticked under the spectator's data (AsyncTimeComp.PreContext), so it is made under it.
[HarmonyPatch]
static class LabyrinthGenerationFactionPatch
{
    private static FieldInfo closureThis;

    static MethodBase TargetMethod()
    {
        var lambda = MpMethodUtil.GetLambda(typeof(CompObelisk_Abductor), "GenerateLabyrinth", lambdaOrdinal: 0);
        closureThis = AccessTools.Field(lambda.DeclaringType, "<>4__this");
        return lambda;
    }

    // A source map with no player colony (a quest site, say) acts as the spectator, not as nobody
    static Faction SourceFaction(object closure)
    {
        if (!MapGenContext.Applies) return null;

        var faction = ((CompObelisk_Abductor)closureThis.GetValue(closure)).parent.MapHeld?.ParentFaction;
        return faction is { IsPlayer: true } ? faction : Multiplayer.WorldComp.spectatorFaction;
    }

    static void Prefix(object __instance, out LongEventScope __state)
    {
        __state = LongEventScope.Begin(SourceFaction(__instance), true);
    }

    static void Finalizer(LongEventScope __state)
    {
        __state.End();
    }
}

// Clean up after map generation is complete
[HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap))]
static class CleanupTileFactionContext
{
    static void Finalizer(MapParent parent)
    {
        if (parent != null)
            TileFactionContext.ClearTile(parent.Tile);
    }
}
