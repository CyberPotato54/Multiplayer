using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. This file holds game types and plain values, calls
    // neither Verse.Rand nor RimWorld.UniqueIDsManager (the game's own makers and utilities do) and sends no command:
    // the setup runs in single player before the game is hosted, when no session exists and no command can run.

    /// <summary>econ-seed-a seed mapSize coverage multifaction async out difficulty: the seed verb's colony stage, then
    /// colony A's setup of economy stage 1, then the seed verb's hosting and saving stages (plan Task 9). The game
    /// starts with storyteller Cassandra on the difficulty the last argument names, Peaceful in the seed plans (ledger
    /// ruling A96 b); the plain, mf and solo seeds go through the seed verb and keep Rough.</summary>
    internal sealed class EconSeedAVerb : SeedVerb
    {
        private readonly PlanRunner runner;

        public EconSeedAVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        protected override DifficultyDef DifficultyFor(IReadOnlyList<string> args)
        {
            var name = args[6];
            return DefDatabase<DifficultyDef>.GetNamedSilentFail(name) ??
                   throw new ArgumentException("difficulty '" + name + "' is no DifficultyDef (the economy seeds use " +
                                               EconSeedRules.DifficultyDefName + ")");
        }

        protected override string TimeControlFor(IReadOnlyList<string> args) => null;

        protected override StorytellerDef StorytellerFor(IReadOnlyList<string> args) =>
            DefDatabase<StorytellerDef>.GetNamed(EconSeedRules.StorytellerDefName);

        protected override ScenarioDef ScenarioFor(IReadOnlyList<string> args) => ScenarioDefOf.Crashlanded;

        protected override void AfterColony()
        {
            new ColonyASetup(runner, Find.CurrentMap).Run();
        }
    }

    /// <summary>The colony A setup. Free cells come in GenRadial.RadialCellsAround(map.Center, 40, true) order; a
    /// building takes the first position whose whole footprint is free. Every cell a placement takes is remembered, so
    /// later placements keep clear of it.</summary>
    internal sealed class ColonyASetup
    {
        private const float SearchRadius = 40f;
        private const float TradeRadius = 7.9f;
        private const int CargoStacks = 40;
        private const int CargoStackCount = 5;

        private readonly PlanRunner runner;
        private readonly Map map;
        private readonly List<IntVec3> radial;
        private readonly HashSet<IntVec3> taken = new HashSet<IntVec3>();
        private IntVec3 beaconCell;

        public ColonyASetup(PlanRunner runner, Map map)
        {
            this.runner = runner;
            this.map = map;
            radial = GenRadial.RadialCellsAround(map.Center, SearchRadius, true).ToList();
        }

        private static ThingDef Def(string name) => DefDatabase<ThingDef>.GetNamed(name);

        private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

        private void Bind(string name, int value) => runner.Bind(name, Num(value));

        private void Bind(string name, IntVec3 cell) => runner.Bind(name, Num(cell.x) + "," + Num(cell.z));

        // Standable, unroofed, unfogged, and no building, item or pawn on it.
        private bool Free(IntVec3 c)
        {
            return !taken.Contains(c) && PodArgs.CellFree(map, c);
        }

        private bool FootprintFree(ThingDef def, IntVec3 c, Rot4 rot)
        {
            foreach (var cell in GenAdj.OccupiedRect(c, rot, def.Size))
                if (!Free(cell))
                    return false;
            return true;
        }

        private void Take(ThingDef def, IntVec3 c, Rot4 rot)
        {
            foreach (var cell in GenAdj.OccupiedRect(c, rot, def.Size))
                taken.Add(cell);
        }

        private IntVec3 FindSpot(ThingDef def, Func<IntVec3, bool> accept, string rule = null)
        {
            foreach (var c in radial)
            {
                if (FootprintFree(def, c, Rot4.North) && (accept == null || accept(c)))
                    return c;
            }
            throw new InvalidOperationException("no free place for " + def.defName + " within " +
                                                SearchRadius.ToString(CultureInfo.InvariantCulture) + " cells" +
                                                (rule == null ? "" : " (" + rule + ")"));
        }

        private Thing SpawnBuilding(ThingDef def, IntVec3 c, Rot4 rot)
        {
            var thing = ThingMaker.MakeThing(def);
            thing.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(thing, c, map, rot);
            Take(def, c, rot);
            return thing;
        }

        // Refuel multiplies the amount by the difficulty's factor, so it repeats until the tank is full.
        private static void Fill(CompRefuelable fuel)
        {
            var capacity = fuel.Props.fuelCapacity;
            for (var i = 0; i < 50 && fuel.Fuel < capacity - 0.01f; i++)
                fuel.Refuel(capacity);
        }

        private static Thing MakeStack(ThingDef def, int count)
        {
            var thing = ThingMaker.MakeThing(def);
            thing.stackCount = count;
            return thing;
        }

        private void PlaceNearBeacon(Thing thing)
        {
            if (!GenPlace.TryPlaceThing(thing, beaconCell, map, ThingPlaceMode.Near))
                throw new InvalidOperationException("no place near the beacon for " + thing.def.defName);
        }

        public void Run()
        {
            var settlement = map.Parent as Settlement;
            if (settlement == null)
                throw new InvalidOperationException("the colony map has no settlement");
            var pawns = map.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).Take(2).ToList();
            if (pawns.Count < 2)
                throw new InvalidOperationException("the colony has " + pawns.Count + " spawned colonists, needs 2");

            // The beacon, its power cell and the console.
            var beaconDef = Def("OrbitalTradeBeacon");
            beaconCell = FindSpot(beaconDef, null);
            var beacon = SpawnBuilding(beaconDef, beaconCell, Rot4.North);

            // A vanometric power cell burns no fuel, so the beacon stays lit for the whole run (ledger ruling A93 b).
            // The game connects a connector to a transmitter within BeaconPower.ConnectMaxDist cells
            // (PowerConnectionMaker); the cell's nearest footprint cell lies within BeaconPower.PowerCellReach, which
            // leaves a margin. The terrain under it must carry the def's affordance (Medium), as GenConstruct checks
            // for a blueprint; the spot search reads the map, so the game's own check runs here.
            var powerDef = Def(BeaconPower.PowerDefName);
            var powerCell = FindSpot(powerDef, c =>
            {
                if (!GenConstruct.CanBuildOnTerrain(powerDef, c, map, Rot4.North))
                    return false;
                foreach (var cell in GenAdj.OccupiedRect(c, Rot4.North, powerDef.Size))
                    if (cell.DistanceTo(beaconCell) <= BeaconPower.PowerCellReach)
                        return true;
                return false;
            }, "its footprint must stand on terrain that supports " +
               (powerDef.terrainAffordanceNeeded?.defName ?? "its affordance") +
               " (GenConstruct.CanBuildOnTerrain) and a footprint cell must lie within " +
               BeaconPower.PowerCellReach.ToString(CultureInfo.InvariantCulture) + " cells of the beacon");
            SpawnBuilding(powerDef, powerCell, Rot4.North);

            var consoleDef = Def("CommsConsole");
            var consoleCell = FindSpot(consoleDef, c =>
            {
                var distance = (c - beaconCell).LengthHorizontal;
                return distance >= 8f && distance <= 12f;
            }, "8 to 12 cells from the beacon");
            var console = SpawnBuilding(consoleDef, consoleCell, Rot4.North);

            // The game connects a new connector to a transmitter in its next power net update.
            map.powerNetManager.UpdatePowerNetsAndConnections_First();

            // The two pod launchers, each with a transport pod on its fueling port.
            var launcherDef = Def("PodLauncher");
            var podDef = Def("TransportPod");
            var pod1 = SpawnLauncherAndPod(launcherDef, podDef);
            var pod2 = SpawnLauncherAndPod(launcherDef, podDef);

            // The goods on the beacon's cells.
            PlaceNearBeacon(MakeStack(Def("Steel"), 75));
            PlaceNearBeacon(MakeStack(Def("ComponentIndustrial"), 10));
            PlaceNearBeacon(MakeStack(Def("Silver"), 300));
            PlaceNearBeacon(MakeStack(Def("Pemmican"), 30));
            PlaceNearBeacon(MakeRifle(QualityCategory.Normal));
            PlaceNearBeacon(MakeRifle(QualityCategory.Excellent));
            PlaceNearBeacon(MakeMinifiedSculpture());

            // Five free cells next to the beacon's area, for EX0's walls, that also accept the steel wall (ledger
            // ruling A96 a): the yard's own test, a Designator_Build for the wall and its stuff with the map current,
            // as YardBuildVerb asks it. Some terrain refuses a wall (marsh, shallow water, and on the -sync map 4 of
            // the 5 first cells). The cells keep the radial order; a wider ring only adds cells behind the first
            // ring's.
            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var wallDesignator = new Designator_Build(Def("Wall")) { stuffDef = Def("Steel") };
            var walls = new List<IntVec3>();
            foreach (var ring in new[] { TradeRadius + 3f, TradeRadius + 15f })
            {
                walls = WallCells.Pick(
                    GenRadial.RadialCellsAround(beaconCell, ring, true)
                        .Where(c => (c - beaconCell).LengthHorizontal > TradeRadius),
                    Free, c => wallDesignator.CanDesignateCell(c).Accepted, WallCells.Count).ToList();
                if (walls.Count == WallCells.Count)
                    break;
            }
            if (walls.Count < WallCells.Count)
                throw new InvalidOperationException("only " + walls.Count + " free cells beside the beacon's area " +
                                                    "accept a steel wall (terrain that refuses it is skipped)");
            foreach (var c in walls)
                taken.Add(c);

            // The landing cell of pod1: free, outside the beacon's area and clear of everything placed.
            IntVec3? landing = null;
            foreach (var c in radial)
            {
                if ((c - beaconCell).LengthHorizontal > TradeRadius + 1f && Free(c) && ClearAround(c))
                {
                    landing = c;
                    break;
                }
            }
            if (landing == null)
                throw new InvalidOperationException("no free landing cell for pod1");
            taken.Add(landing.Value);

            // Two colonists stay at home while the caravan takes two (ledger ruling A96 c).
            AddHomeColonists(pawns, landing.Value);

            // Colony A's food and medicine (ledger rulings A93 c and A96 c).
            FeedColony(landing.Value);

            // The pod contents. MedicineUltratech carries its raw forbidden flag.
            var hyperweave = Def("Hyperweave");
            var allowed1 = MakeStack(hyperweave, 10);
            var forbidden1 = MakeStack(Def("MedicineUltratech"), 2);
            var forbiddable = forbidden1.TryGetComp<CompForbiddable>();
            if (forbiddable == null)
                throw new InvalidOperationException("MedicineUltratech has no forbiddable comp");
            forbiddable.forbiddenInt = true;
            var item2 = MakeStack(hyperweave, 5);
            var allowed1Id = allowed1.thingIDNumber;
            var forbidden1Id = forbidden1.thingIDNumber;
            var item2Id = item2.thingIDNumber;
            var holder1 = pod1.TryGetComp<CompTransporter>();
            var holder2 = pod2.TryGetComp<CompTransporter>();
            if (!holder1.innerContainer.TryAdd(allowed1, false) || !holder1.innerContainer.TryAdd(forbidden1, false))
                throw new InvalidOperationException("pod1 took no cargo");
            if (!holder2.innerContainer.TryAdd(item2, false))
                throw new InvalidOperationException("pod2 took no cargo");

            // The caravan: the two colonists with the 40 cargo stacks.
            var caravan = FormCaravan(pawns, out var cargo);
            var apparel = pawns[0].apparel.WornApparel.OrderBy(a => a.thingIDNumber).FirstOrDefault();
            if (apparel == null)
                throw new InvalidOperationException("the first caravan pawn wears no apparel");

            Bind("aFaction", Faction.OfPlayer.loadID);
            Bind("aSettlement", settlement.ID);
            Bind("aMap", map.uniqueID);
            Bind("aTile", map.Tile.tileId);
            Bind("aBeacon", beacon.thingIDNumber);
            Bind("aBeaconX", beaconCell.x);
            Bind("aBeaconZ", beaconCell.z);
            Bind("aConsole", console.thingIDNumber);
            for (var i = 0; i < walls.Count; i++)
                Bind("aWall" + Num(i + 1), walls[i]);
            Bind("pod1", pod1.thingIDNumber);
            Bind("pod2", pod2.thingIDNumber);
            Bind("pod1Allowed", allowed1Id);
            Bind("pod1Forbidden", forbidden1Id);
            Bind("pod2Item", item2Id);
            Bind("aLandX", landing.Value.x);
            Bind("aLandZ", landing.Value.z);
            Bind("caravan", caravan.ID);
            Bind("caravanPawn1", pawns[0].thingIDNumber);
            Bind("caravanPawn2", pawns[1].thingIDNumber);
            Bind("caravanApparel1", apparel.thingIDNumber);
            for (var i = 0; i < cargo.Count; i++)
            {
                var n = Num(i + 1);
                Bind("cargo" + n, cargo[i].Id);
                runner.Bind("cargoDef" + n, cargo[i].DefName);
                Bind("cargoCount" + n, cargo[i].Count);
            }
        }

        // Colony A keeps EconSeedRules.HomeColonists colonists at home while the caravan takes two of its starting
        // colonists (ledger ruling A96 c): the missing ones are generated here as adult colonists of A's faction, in
        // single player before hosting (no command and no session exist yet), with the game's own generator and a
        // biological age of 20 to 40 and Doctor work enabled (rescue and tending), and spawned on the nearest free
        // cells around the colonist at home, clear of the landing cell. The kit stays as it is: no item is given,
        // taken or allowed here.
        private void AddHomeColonists(List<Pawn> caravanPawns, IntVec3 landing)
        {
            var colonists = map.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).ToList();
            var toAdd = EconSeedRules.ColonistsToAdd(colonists.Count);
            var home = colonists.Where(p => !caravanPawns.Contains(p)).ToList();
            var near = home.Count > 0 ? home[0].Position : caravanPawns[0].Position;
            for (var i = 0; i < toAdd; i++)
            {
                var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(Faction.OfPlayer.def.basicMemberKind,
                    Faction.OfPlayer, PawnGenerationContext.PlayerStarter, forceGenerateNewPawn: true,
                    canGeneratePawnRelations: false, allowPregnant: false,
                    forcedXenotype: ModsConfig.BiotechActive ? XenotypeDefOf.Baseliner : null,
                    developmentalStages: DevelopmentalStage.Adult, biologicalAgeRange: new FloatRange(20f, 40f),
                    validatorPostGear: p => !p.WorkTypeIsDisabled(WorkTypeDefOf.Doctor)));
                if (pawn.DevelopmentalStage != DevelopmentalStage.Adult || pawn.ageTracker.AgeBiologicalYears < 18)
                    throw new InvalidOperationException("the added colonist is no adult: " + pawn.LabelShort + ", " +
                                                        pawn.ageTracker.AgeBiologicalYears + " years");
                if (pawn.WorkTypeIsDisabled(WorkTypeDefOf.Doctor))
                    throw new InvalidOperationException("the added colonist cannot do Doctor work (rescue and " +
                                                        "tend): " + pawn.LabelShort);
                var cell = IntVec3.Invalid;
                foreach (var c in GenRadial.RadialCellsAround(near, SearchRadius, true))
                {
                    if ((c - landing).LengthHorizontal <= 3f || !Free(c)) continue;
                    cell = c;
                    break;
                }

                if (!cell.IsValid)
                    throw new InvalidOperationException("no free cell for the added colonist near " + near.x + "," +
                                                        near.z);
                GenSpawn.Spawn(pawn, cell, map);
                taken.Add(cell);
            }
        }

        // Vanilla forbids every Crashlanded starting item (DropThingGroupsNear with forbid: true), so the colony could
        // not eat its kit. The kit's survival meals and medicine (ColonyFood.KitDefs) are allowed here, in single
        // player before hosting: hosting copies the flags into faction A's allowed set, so every client loads the same
        // set and no command is needed. The top-up brings the meals to the budget (ColonyFood.BudgetColonists
        // colonists over ColonyFood.BudgetTicks ticks) in stacks of ten on free cells beyond the beacon's trade radius
        // and clear of the landing cell, so the beacon's stock stays what it was.
        private void FeedColony(IntVec3 landing)
        {
            var mealDef = Def(ColonyFood.MealDefName);
            var kit = 0;
            foreach (var defName in ColonyFood.KitDefs)
                foreach (var thing in map.listerThings.ThingsOfDef(Def(defName)).ToList())
                {
                    thing.SetForbidden(false, false);
                    if (thing.def == mealDef)
                        kit += thing.stackCount;
                }

            var needed = ColonyFood.MealsFor(ColonyFood.BudgetColonists, ColonyFood.BudgetTicks, 0);
            var meals = ColonyFood.TopUpMeals(needed, kit);
            for (var i = 0; i < ColonyFood.Stacks(meals); i++)
            {
                IntVec3? cell = null;
                foreach (var c in radial)
                {
                    if ((c - beaconCell).LengthHorizontal > TradeRadius + 1f && (c - landing).LengthHorizontal > 2f &&
                        Free(c))
                    {
                        cell = c;
                        break;
                    }
                }
                if (cell == null)
                    throw new InvalidOperationException("no free cell for a stack of survival meals");
                GenSpawn.Spawn(MakeStack(mealDef, ColonyFood.StackSize), cell.Value, map);
                taken.Add(cell.Value);
            }
        }

        // The cells around c that nothing placed or built holds, so a landing pod finds room.
        private bool ClearAround(IntVec3 c)
        {
            foreach (var cell in GenRadial.RadialCellsAround(c, 1.5f, true))
                if (taken.Contains(cell) || !cell.InBounds(map) || !cell.Standable(map))
                    return false;
            return true;
        }

        private Thing SpawnLauncherAndPod(ThingDef launcherDef, ThingDef podDef)
        {
            var rot = Rot4.North;
            IntVec3 launcherCell = default;
            var found = false;
            foreach (var c in radial)
            {
                if (!FootprintFree(launcherDef, c, rot))
                    continue;
                var port = FuelingPortUtility.GetFuelingPortCell(c, rot);
                if (!Free(port) || GenAdj.OccupiedRect(c, rot, launcherDef.Size).Contains(port))
                    continue;
                launcherCell = c;
                found = true;
                break;
            }
            if (!found)
                throw new InvalidOperationException("no free place for a pod launcher and its pod");
            var portCell = FuelingPortUtility.GetFuelingPortCell(launcherCell, rot);
            var launcher = SpawnBuilding(launcherDef, launcherCell, rot);
            Fill(launcher.TryGetComp<CompRefuelable>());
            var pod = SpawnBuilding(podDef, portCell, podDef.defaultPlacingRot);
            // One transporter group of one pod, ready to launch.
            TransporterUtility.InitiateLoading(new List<CompTransporter> { pod.TryGetComp<CompTransporter>() });
            return pod;
        }

        private static Thing MakeRifle(QualityCategory quality)
        {
            var rifle = ThingMaker.MakeThing(Def("Gun_AssaultRifle"));
            var comp = rifle.TryGetComp<CompQuality>();
            if (comp == null)
                throw new InvalidOperationException("Gun_AssaultRifle has no quality comp");
            comp.SetQuality(quality, ArtGenerationContext.Colony);
            return rifle;
        }

        private static Thing MakeMinifiedSculpture()
        {
            var def = Def("SculptureSmall");
            var sculpture = ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def));
            var minified = sculpture.MakeMinified();
            if (minified == null)
                throw new InvalidOperationException("SculptureSmall did not minify");
            return minified;
        }

        private sealed class CargoStack
        {
            public int Id;
            public string DefName;
            public int Count;
        }

        // The first 39 official item defs that no pawn eats, takes, uses or burns: the Core defs first by defName
        // (ordinal), then the DLC defs by defName (ordinal). A def with CompProperties_Usable or
        // CompProperties_Explosive is left out, so no cargo stack is an activatable item (the Biotech mechanoid
        // transponder) or a fuel (Chemfuel). Core alone has only 30 that qualify on 1.6.4871 (rulings A81 and A82);
        // before A82's comp filters it was 31.
        private static List<ThingDef> CargoDefs()
        {
            var excluded = new HashSet<string> { "Steel", "Silver", "Hyperweave", "MedicineUltratech" };
            return DefDatabase<ThingDef>.AllDefsListForReading
                .Where(d => d.modContentPack != null && d.modContentPack.IsOfficialMod)
                .Where(d => d.category == ThingCategory.Item && d.EverHaulable && d.stackLimit >= CargoStackCount &&
                            d.BaseMass <= 0.1f && !d.MadeFromStuff && !d.IsIngestible && !d.IsDrug && !d.IsMedicine)
                .Where(d => d.GetCompProperties<CompProperties_Rottable>() == null &&
                            d.GetCompProperties<CompProperties_Usable>() == null &&
                            d.GetCompProperties<CompProperties_Explosive>() == null && !excluded.Contains(d.defName))
                .OrderBy(d => d.modContentPack.IsCoreMod ? 0 : 1)
                .ThenBy(d => d.defName, StringComparer.Ordinal)
                .Take(CargoStacks - 1)
                .ToList();
        }

        private Caravan FormCaravan(List<Pawn> pawns, out List<CargoStack> cargo)
        {
            cargo = new List<CargoStack>();
            foreach (var pawn in pawns)
                pawn.inventory.innerContainer.ClearAndDestroyContents();

            var defs = CargoDefs();
            if (defs.Count < CargoStacks - 1)
                throw new InvalidOperationException("only " + defs.Count + " cargo defs qualify, needs " +
                                                    (CargoStacks - 1));
            // Cargo 1 is Steel 74, cargo 2 to 40 are the defs; the stacks alternate between the two colonists.
            var stacks = new List<Thing> { MakeStack(Def("Steel"), 74) };
            foreach (var def in defs)
                stacks.Add(MakeStack(def, CargoStackCount));
            for (var i = 0; i < stacks.Count; i++)
            {
                var stack = stacks[i];
                cargo.Add(new CargoStack { Id = stack.thingIDNumber, DefName = stack.def.defName, Count = stack.stackCount });
                if (!pawns[i % 2].inventory.innerContainer.TryAdd(stack, false))
                    throw new InvalidOperationException("a colonist took no cargo " + stack.def.defName);
            }
            // Food that is no cargo.
            foreach (var pawn in pawns)
            {
                if (!pawn.inventory.innerContainer.TryAdd(MakeStack(Def("Pemmican"), 20), false))
                    throw new InvalidOperationException("a colonist took no pemmican");
            }

            // Survival meals beside the pemmican (ledger rulings A93 c and A94): not cargo, no bind. The pawns' own
            // food level and the pemmican count as carried. The caravan takes as many whole stacks of ten as fit
            // under its capacity with ColonyFood.CaravanSpareMass kg to spare after the mass it carries (worn gear
            // and inventory, as the game counts them), and no more than the budget's ticks need. A seed whose
            // caravan's food then lasts under min(the budget's ticks, ColonyFood.CaravanMinTicks) world ticks for
            // its pawns is refused here, before hosting.
            var carried = pawns.Sum(p => (double)p.needs.food.CurLevel) +
                          pawns.Sum(p => p.inventory.innerContainer.Where(t => t.def.defName == "Pemmican")
                              .Sum(t => (double)t.stackCount)) * ColonyFood.PemmicanNutrition;
            var plan = ColonyFood.CaravanMeals(pawns.Count, ColonyFood.BudgetTicks, carried,
                pawns.Sum(p => (double)MassUtility.GearAndInventoryMass(p)),
                pawns.Sum(p => (double)MassUtility.Capacity(p)));
            if (plan.Refusal != null)
                throw new InvalidOperationException(plan.Refusal);
            for (var i = 0; i < plan.PawnStacks.Count; i++)
                foreach (var size in plan.PawnStacks[i])
                    if (!pawns[i].inventory.innerContainer.TryAdd(MakeStack(Def(ColonyFood.MealDefName), size), false))
                        throw new InvalidOperationException("a colonist took no survival meals");

            CaravanFormingUtility.FormAndCreateCaravan(pawns, Faction.OfPlayer, map.Tile, map.Tile, PlanetTile.Invalid);
            var caravan = Find.WorldObjects.Caravans.FirstOrDefault(c => c.PawnsListForReading.Contains(pawns[0]));
            if (caravan == null)
                throw new InvalidOperationException("no caravan formed");
            if (caravan.MassUsage > caravan.MassCapacity)
                throw new InvalidOperationException("the caravan is immobilized by mass: " +
                                                    caravan.MassUsage.ToString("F1", CultureInfo.InvariantCulture) +
                                                    " of " + caravan.MassCapacity.ToString("F1", CultureInfo.InvariantCulture));
            return caravan;
        }
    }
}
