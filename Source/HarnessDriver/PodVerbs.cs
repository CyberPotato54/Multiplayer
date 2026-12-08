using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. These verbs call the game's own methods, which the
    // mod syncs, the way the interface does: a designator, CompLaunchable.TryLaunch and WorldSelector.AutoOrderToTileNow.
    // They add no patch, call neither Verse.Rand nor RimWorld.UniqueIDsManager and define no game type; the watchers are
    // MonoBehaviours on the runner's object, as stage 0's StockReader is.

    internal static class PodArgs
    {
        public static Map FindMap(int mapId)
        {
            var map = TryFindMap(mapId);
            if (map == null)
                throw new InvalidOperationException("no map " + mapId.ToString(CultureInfo.InvariantCulture));
            return map;
        }

        public static Map TryFindMap(int mapId)
        {
            foreach (var map in Find.Maps)
                if (map.uniqueID == mapId)
                    return map;
            return null;
        }

        /// <summary>A free cell: in bounds, standable, unroofed, unfogged, and no building, item or pawn on it. Plants
        /// and filth are ignored.</summary>
        public static bool CellFree(Map map, IntVec3 c)
        {
            if (!c.InBounds(map) || !c.Standable(map) || c.Roofed(map) || c.Fogged(map))
                return false;
            var things = c.GetThingList(map);
            for (var i = 0; i < things.Count; i++)
            {
                var category = things[i].def.category;
                if (category == ThingCategory.Building || category == ThingCategory.Item ||
                    category == ThingCategory.Pawn)
                    return false;
            }
            return true;
        }

        /// <summary>An x,z cell.</summary>
        public static IntVec3 Cell(string text)
        {
            var parts = text.Split(',');
            if (parts.Length != 2)
                throw new ArgumentException("cell '" + text + "' is not x,z");
            return new IntVec3(VerbArgs.Int("x", parts[0]), 0, VerbArgs.Int("z", parts[1]));
        }

        public static ThingDef ThingDefNamed(string name)
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            if (def == null)
                throw new ArgumentException("no thing def " + name);
            return def;
        }

        public static Thing FindThing(Map map, int id)
        {
            var all = map.listerThings.AllThings;
            for (var i = 0; i < all.Count; i++)
                if (all[i].thingIDNumber == id)
                    return all[i];
            return null;
        }

        public static Thing FindThingOnAnyMap(int id, out Map map)
        {
            foreach (var m in Find.Maps)
            {
                var thing = FindThing(m, id);
                if (thing != null)
                {
                    map = m;
                    return thing;
                }
            }
            map = null;
            return null;
        }

        public static Caravan FindCaravan(int id)
        {
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.ID == id)
                    return caravan;
            throw new InvalidOperationException("no caravan " + id.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>A signal is a plan event name, so `when event &lt;name&gt;` can wait for it.</summary>
        public static string Signal(string text)
        {
            if (text.Length == 0)
                throw new ArgumentException("the signal name is empty");
            foreach (var c in text)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-'))
                    throw new ArgumentException("signal '" + text + "' is not [a-z0-9-]+");
            return text;
        }

        /// <summary>The designator the build menu makes for a def and its stuff, used at the cell with the map current.
        /// It sends the Designator command, which executes at once under god mode.</summary>
        public static void Designate(Map map, BuildableDef def, ThingDef stuff, IntVec3 cell)
        {
            Mp.RequireInterface("build " + def.defName + " designation");
            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_Build(def);
            if (stuff != null)
                designator.stuffDef = stuff;
            var report = designator.CanDesignateCell(cell);
            if (!report.Accepted)
                throw new InvalidOperationException("cannot build " + def.defName + " at " + cell.x + "," + cell.z + ": " +
                                                    report.Reason);
            designator.DesignateSingleCell(cell);
        }
    }

    /// <summary>god-mode on|off: the debug-only synced SetGodMode for the local player.</summary>
    internal sealed class GodModeVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("god-mode needs a playing client, state is " + Mp.ClientState());
            Mp.SetGodMode(args[0] == "on");
        }
    }

    /// <summary>build mapId def stuff x,z: Designator_Build for the def and its stuff at the cell, the call the build
    /// menu makes. The stuff is - for a def without one.</summary>
    internal sealed class BuildVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("build needs a playing client, state is " + Mp.ClientState());
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            BuildableDef def = DefDatabase<ThingDef>.GetNamedSilentFail(args[1]);
            if (def == null)
                def = DefDatabase<TerrainDef>.GetNamedSilentFail(args[1]);
            if (def == null)
                throw new ArgumentException("no buildable def " + args[1]);
            var stuff = args[2] == "-" ? null : PodArgs.ThingDefNamed(args[2]);
            PodArgs.Designate(map, def, stuff, PodArgs.Cell(args[3]));
        }
    }

    /// <summary>yard-build mapId wallDef stuff: picks the first 7 by 7 square in radial order from the map's center whose
    /// cells are standable, unroofed, unfogged and free of buildings, items and pawns (plants and filth do not
    /// count: god mode building clears them and they do not block a pod landing; the rule of the colony A seed),
    /// builds its 24 border cells, and finishes when all 24 walls stand. It binds yardX and yardZ (the center) and
    /// yardWall (the first wall's id; the border is read row by row, from the lowest z and x), and writes the yard
    /// event. The square also needs every border cell to accept the wall: the designator for the wall and its stuff
    /// says yes for the cell (marsh and shallow water refuse one; ledger ruling A91). The search is
    /// YardSquare.Find in HarnessShared: the game's radial list, which this verb cuts at radius 50, first, then the
    /// cells past it to the edge of the map, so a map whose near squares are taken gives a farther one (Night 1 row
    /// 17). With a fourth argument `nowait` the verb finishes once the blueprints stand and binds yardX and yardZ,
    /// without the wall id or the yard event: a plan that plays on while the colonists build (solo sessions plan,
    /// Task 11). With a fifth argument `optional` (after nowait) a map with no square left writes the event
    /// yard-none (map, timer) and the verb finishes without a yard, instead of ending the run with a plan error: a
    /// 120 by 120 map holds fewer than eight yards (P7, Night 1 row 17). A cell that holds a blueprint or a frame is
    /// not free for the search, so a second yard on the same map takes another square.</summary>
    internal sealed class YardBuildVerb : Verb
    {
        private const int Half = YardSquare.Half;

        private readonly PlanRunner runner;
        private int mapId;
        private ThingDef wallDef;
        private IntVec3 center;
        private readonly List<IntVec3> border = new List<IntVec3>();

        public YardBuildVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 600f;

        private bool noWait;
        private bool optional;
        private bool none;

        private static bool Empty(Map map, IntVec3 c)
        {
            if (!PodArgs.CellFree(map, c))
                return false;
            var things = c.GetThingList(map);
            for (var i = 0; i < things.Count; i++)
                if (things[i].def.IsBlueprint || things[i].def.IsFrame)
                    return false;
            return true;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("yard-build needs a playing client, state is " + Mp.ClientState());
            mapId = VerbArgs.Int("map id", args[0]);
            var map = PodArgs.FindMap(mapId);
            wallDef = PodArgs.ThingDefNamed(args[1]);
            var stuff = PodArgs.ThingDefNamed(args[2]);
            noWait = args.Count >= 4;
            optional = args.Count == 5;

            var radius = Mathf.Min(50f, map.Size.x / 2f - Half - 1f);
            var width = map.Size.x;
            // The wall test asks what Designate asks: the designator for the wall and its stuff, with the map current.
            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_Build(wallDef) { stuffDef = stuff };
            // The game's radial list, then the ring past it to the edge of the map (YardSquare.Ring).
            var centers = GenRadial.RadialCellsAround(map.Center, radius, true)
                .Select(c => CellIndicesUtility.CellToIndex(c, width))
                .Concat(YardSquare.Ring(map.Center.x, map.Center.z, width, map.Size.z, radius));
            var picked = YardSquare.Find(centers, width,
                i => Empty(map, CellIndicesUtility.IndexToCell(i, width)),
                i => designator.CanDesignateCell(CellIndicesUtility.IndexToCell(i, width)).Accepted, Half);
            if (picked == null)
            {
                if (!optional)
                    throw new InvalidOperationException(YardSquare.NoSquareMessage(map.uniqueID));
                none = true;
                runner.Events.Write("yard-none", ("map", mapId.ToString(CultureInfo.InvariantCulture)),
                    ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
                return;
            }
            center = CellIndicesUtility.IndexToCell(picked.Value, width);

            foreach (var i in YardSquare.Border(picked.Value, width, Half))
                border.Add(CellIndicesUtility.IndexToCell(i, width));
            foreach (var cell in border)
                PodArgs.Designate(map, wallDef, stuff, cell);
            if (noWait)
            {
                runner.Bind("yardX", center.x.ToString(CultureInfo.InvariantCulture));
                runner.Bind("yardZ", center.z.ToString(CultureInfo.InvariantCulture));
            }
        }

        private Thing WallAt(Map map, IntVec3 cell)
        {
            var things = cell.GetThingList(map);
            for (var i = 0; i < things.Count; i++)
                if (things[i].def == wallDef)
                    return things[i];
            return null;
        }

        public override bool Poll()
        {
            if (noWait || none)
                return true;
            // The map is found again each frame: a join point may have replaced the Map object.
            var map = PodArgs.TryFindMap(mapId);
            if (map == null)
                return false;
            Thing first = null;
            foreach (var cell in border)
            {
                var wall = WallAt(map, cell);
                if (wall == null)
                    return false;
                if (first == null)
                    first = wall;
            }
            var x = center.x.ToString(CultureInfo.InvariantCulture);
            var z = center.z.ToString(CultureInfo.InvariantCulture);
            var id = first.thingIDNumber.ToString(CultureInfo.InvariantCulture);
            runner.Bind("yardX", x);
            runner.Bind("yardZ", z);
            runner.Bind("yardWall", id);
            runner.Events.Write("yard", ("x", x), ("z", z), ("wall", id),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            return true;
        }
    }

    /// <summary>bind-spectators: binds spectators, the spectator faction's id.</summary>
    internal sealed class BindSpectatorsVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindSpectatorsVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.HasClient() || Current.Game == null)
                throw new InvalidOperationException("bind-spectators needs a game with a client, state is " +
                                                    Mp.ClientState());
            if (!Mp.Multifaction())
                throw new InvalidOperationException("bind-spectators needs a multifaction game");
            runner.Bind("spectators", Mp.SpectatorFactionId().ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>unforbid mapId Def[,Def]: allows the starting items of the given defs on the map for the player's
    /// faction (ledger ruling A93 c). Vanilla forbids every Crashlanded starting item, so a new colony cannot eat its
    /// kit. The verb waits until the map holds no falling DropPodIncoming and no unopened ActiveDropPod and the defs
    /// have spawned stacks (ColonyFood.PodsSettled), then calls SetForbidden(false) on each spawned thing of those defs
    /// that is not yet in the faction's allowed set: the call of the gizmo's toggle, which the mod syncs as
    /// CompForbiddable.Forbidden, so it runs as a command on every client. It finishes when every one of those things
    /// is in the faction's allowed set (Mp.InAllowedSet) and writes the unforbid event with the map, the faction, the
    /// number of things and the meals they hold. It changes no state directly: a direct write would desync the
    /// m&lt;id&gt;.allowed digest.</summary>
    internal sealed class UnforbidVerb : Verb
    {
        private readonly PlanRunner runner;
        private int mapId;
        private int factionId;
        private string[] defNames;
        private List<int> ids;
        private int count;

        public UnforbidVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 600f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("unforbid needs a playing client, state is " + Mp.ClientState());
            if (!Mp.Multifaction())
                throw new InvalidOperationException("unforbid needs a multifaction game");
            mapId = VerbArgs.Int("map id", args[0]);
            PodArgs.FindMap(mapId);
            defNames = ColonyFood.ParseDefList(args[1]);
            foreach (var name in defNames)
                PodArgs.ThingDefNamed(name);
            factionId = Mp.MyFactionId();
        }

        private List<Thing> KitThings(Map map)
        {
            var things = new List<Thing>();
            foreach (var name in defNames)
                things.AddRange(map.listerThings.ThingsOfDef(PodArgs.ThingDefNamed(name)));
            return things;
        }

        public override bool Poll()
        {
            // The map is found again each frame: a join point may have replaced the Map object.
            var map = PodArgs.TryFindMap(mapId);
            if (map == null)
                return false;
            var kit = KitThings(map);
            if (ids == null)
            {
                var falling = map.listerThings.ThingsOfDef(ThingDefOf.DropPodIncoming).Count;
                var unopened = map.listerThings.ThingsOfDef(ThingDefOf.ActiveDropPod).Count;
                if (!ColonyFood.PodsSettled(falling, unopened, kit.Count))
                    return false;
                ids = new List<int>();
                foreach (var thing in kit)
                {
                    if (Mp.InAllowedSet(map, factionId, thing))
                        continue;
                    ids.Add(thing.thingIDNumber);
                    thing.SetForbidden(false, false);
                }
                return false;
            }

            count = 0;
            foreach (var thing in kit)
                count += thing.stackCount;
            foreach (var id in ids)
            {
                var thing = PodArgs.FindThing(map, id);
                if (thing == null || !Mp.InAllowedSet(map, factionId, thing))
                    return false;
            }
            runner.Events.Write("unforbid", ("map", mapId.ToString(CultureInfo.InvariantCulture)),
                ("faction", factionId.ToString(CultureInfo.InvariantCulture)),
                ("things", ids.Count.ToString(CultureInfo.InvariantCulture)),
                ("count", count.ToString(CultureInfo.InvariantCulture)));
            return true;
        }
    }

    /// <summary>launch-pods podThingId destTile destMapId x,z [note:text]: the synced CompLaunchable.TryLaunch with a
    /// TransportersArrivalAction_LandInSpecificCell, the call the world targeter makes. With note:text the action is the
    /// gift action with that note, as the note window builds it (the launch command stamps the sender). The same verb
    /// under the names forge-launch-other (the pods of another colony, past the Load gizmo: the command refuses it) and
    /// forge-launch-pods (... senderFactionId note: a gift action with a forged sender and a note, `len:N` for N
    /// characters, which the command overwrites and cuts). In a note an underscore is a space.</summary>
    internal sealed class LaunchPodsVerb : Verb
    {
        private readonly bool forgeSender;

        public LaunchPodsVerb(bool forgeSender = false)
        {
            this.forgeSender = forgeSender;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("launch-pods needs a playing client, state is " + Mp.ClientState());
            var podId = VerbArgs.Int("pod id", args[0]);
            var destTile = VerbArgs.Int("destination tile", args[1]);
            var destMap = PodArgs.FindMap(VerbArgs.Int("destination map id", args[2]));
            var cell = PodArgs.Cell(args[3]);

            string note = null;
            int? sender = null;
            if (forgeSender)
            {
                sender = VerbArgs.Int("sender faction id", args[4]);
                note = NoteText(args[5]);
            }
            else if (args.Count > 4)
            {
                if (!args[4].StartsWith("note:", StringComparison.Ordinal))
                    throw new ArgumentException("the fifth argument of launch-pods is note:<text>, got '" + args[4] + "'");
                note = NoteText(args[4].Substring("note:".Length));
            }

            var pod = PodArgs.FindThingOnAnyMap(podId, out _);
            if (pod == null)
                throw new InvalidOperationException("no spawned thing " + podId.ToString(CultureInfo.InvariantCulture));
            var launchable = pod.TryGetComp<CompLaunchable>();
            if (launchable == null)
                throw new InvalidOperationException("thing " + podId.ToString(CultureInfo.InvariantCulture) +
                                                    " has no launchable comp");
            var report = launchable.CanLaunch();
            if (!report.Accepted)
                throw new InvalidOperationException("the pod cannot launch: " + report.Reason);
            Mp.LaunchPods(launchable, destTile, destMap.Parent, cell, sender, note);
        }

        private static string NoteText(string text)
        {
            if (text.StartsWith("len:", StringComparison.Ordinal))
                return new string('x', VerbArgs.Int("note length", text.Substring(4)));
            return text.Replace('_', ' ');
        }
    }

    /// <summary>forge-launch-orbit podThingId (v0.1.3, ODY-12): the synced CompLaunchable.TryLaunch of the loaded pod with the arrival action
    /// the launch menu offers for a generated location in orbit (TransportersArrivalAction_VisitSpace), called without the menu, whose
    /// options are greyed while the server does not allow unsafe actions. The target is the lowest id of a map parent on a space layer
    /// that no colony calls home. The step sends only when the launch can be made (the pod can launch, a target exists, it is in range of
    /// the pod's fuel: the read key orbit-launch says which) and writes `forge-launch-orbit` with the target; else it sends nothing and
    /// writes `forge-launch-orbit-skip` with the reason, which the row's leg precondition on `orbit-launch` turns into an inconclusive run.
    /// A command that is refused is refused in the command on every PC: nothing is consumed.</summary>
    internal sealed class ForgeLaunchOrbitVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeLaunchOrbitVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-launch-orbit needs a playing client, state is " + Mp.ClientState());
            var podId = VerbArgs.Int("pod id", args[0]);
            var verdict = Mp.ForgeLaunchToOrbit(podId, out var target);
            runner.Events.Write(verdict == "ok" ? "forge-launch-orbit" : "forge-launch-orbit-skip", ("pod", args[0]),
                ("target", target), ("verdict", verdict));
        }
    }

    /// <summary>caravan-goto caravanId tile: the synced WorldSelector.AutoOrderToTileNow.</summary>
    internal sealed class CaravanGotoVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("caravan-goto needs a playing client, state is " + Mp.ClientState());
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[0]));
            var tile = VerbArgs.Int("tile", args[1]);
            Find.WorldSelector.AutoOrderToTileNow(caravan, tile);
        }
    }

    /// <summary>caravan-teleport caravanId: the caravan's own debug command "DEV: Teleport to destination" (the synced, debug-only
    /// lambda of Caravan.GetGizmos: the caravan's tile becomes its path's destination and it stops). The caravan must be on its way
    /// (a `caravan-goto` before) and this PC must show dev gizmos (dev mode and god mode: `god-mode on` first); the server needs its
    /// debug mode. It finishes at once; `wait-caravan` sees the arrival.</summary>
    internal sealed class CaravanTeleportVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("caravan-teleport needs a playing client, state is " + Mp.ClientState());
            if (SettleTileFilter.CheckTeleport(args) is { } refusal)
                throw new ArgumentException(refusal);
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[0]));
            if (!caravan.pather.Moving)
                throw new InvalidOperationException("caravan-teleport: caravan " + args[0] + " has no destination (send caravan-goto first)");
            if (!DebugSettings.ShowDevGizmos)
                throw new InvalidOperationException("caravan-teleport needs dev mode and god mode on this PC (god-mode on)");
            foreach (var gizmo in caravan.GetGizmos())
            {
                if (gizmo is Command command && command.defaultLabel == "DEV: Teleport to destination")
                {
                    command.ProcessInput(Event.current ?? new Event());
                    return;
                }
            }

            throw new InvalidOperationException("caravan-teleport: caravan " + args[0] + " offers no \"DEV: Teleport to destination\" command");
        }
    }

    /// <summary>wait-caravan caravanId tile signal: finishes at once. A watcher raises the signal locally, binds it to the
    /// timer and writes the caravan event when the caravan is spawned, not moving and on the tile.</summary>
    internal sealed class WaitCaravanVerb : Verb
    {
        private readonly PlanRunner runner;

        public WaitCaravanVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var id = VerbArgs.Int("caravan id", args[0]);
            var tile = VerbArgs.Int("tile", args[1]);
            var signal = PodArgs.Signal(args[2]);
            runner.gameObject.AddComponent<CaravanWatcher>().Init(runner, id, tile, signal);
        }
    }

    /// <summary>wait-thing mapId thingId signal: the same, when the thing is spawned on the map. It writes no event
    /// besides the bind.</summary>
    internal sealed class WaitThingVerb : Verb
    {
        private readonly PlanRunner runner;

        public WaitThingVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var mapId = VerbArgs.Int("map id", args[0]);
            var thingId = VerbArgs.Int("thing id", args[1]);
            var signal = PodArgs.Signal(args[2]);
            runner.gameObject.AddComponent<ThingWatcher>().Init(runner, mapId, thingId, signal);
        }
    }

    /// <summary>Raises its signal once, when the caravan stands on the tile, then removes itself.</summary>
    internal sealed class CaravanWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private int caravanId;
        private int tile;
        private string signal;

        public void Init(PlanRunner runner, int caravanId, int tile, string signal)
        {
            this.runner = runner;
            this.caravanId = caravanId;
            this.tile = tile;
            this.signal = signal;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            Caravan found = null;
            foreach (var caravan in Find.WorldObjects.Caravans)
            {
                if (caravan.ID == caravanId)
                {
                    found = caravan;
                    break;
                }
            }
            if (found == null || !found.Spawned || found.pather.Moving || found.Tile.tileId != tile)
                return;
            var timer = Mp.Timer().ToString(CultureInfo.InvariantCulture);
            runner.Signal(signal);
            runner.Bind(signal, timer);
            runner.Events.Write("caravan", ("id", caravanId.ToString(CultureInfo.InvariantCulture)),
                ("tile", tile.ToString(CultureInfo.InvariantCulture)), ("signal", signal), ("timer", timer));
            Destroy(this);
        }
    }

    /// <summary>Raises its signal once, when the thing is spawned on the map, then removes itself.</summary>
    internal sealed class ThingWatcher : MonoBehaviour
    {
        private const int EveryFrames = 5;

        private PlanRunner runner;
        private int mapId;
        private int thingId;
        private string signal;
        private int frame;

        public void Init(PlanRunner runner, int mapId, int thingId, string signal)
        {
            this.runner = runner;
            this.mapId = mapId;
            this.thingId = thingId;
            this.signal = signal;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            frame++;
            if (frame % EveryFrames != 0)
                return;
            Map map = null;
            foreach (var m in Find.Maps)
            {
                if (m.uniqueID == mapId)
                {
                    map = m;
                    break;
                }
            }
            if (map == null || PodArgs.FindThing(map, thingId) == null)
                return;
            runner.Signal(signal);
            runner.Bind(signal, Mp.Timer().ToString(CultureInfo.InvariantCulture));
            Destroy(this);
        }
    }

    /// <summary>bind-settle-tile name caravanId [rock [teleport]]: binds $name to the valid empty settlement tile that the caravan reaches soonest by the
    /// game's own arrival estimate (terrain and night rest; among the ten nearest within 6 tiles; none ends the step in error). With `rock`
    /// only a tile with plain rock counts (`Mp.TileHasPlainRock`: SmallHills or more, no ore mutator) and the search reaches 14 tiles.
    /// When the estimate is longer than SitterRows.SettleWalkTimers it writes the run-scope precondition `settle-walk`. The tile has no settlement on it or next to it, so a row can walk the
    /// caravan there (`caravan-goto`, `wait-caravan`) and settle it: `select-tile` measures from map 0, not from the caravan, and a
    /// caravan standing on another colony's settlement cannot settle where it stands. Writes the event `settle-tile`.</summary>
    internal sealed class BindSettleTileVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindSettleTileVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("bind-settle-tile needs a playing client, state is " + Mp.ClientState());
            if (SettleTileFilter.Check(args) is { } refusal)
                throw new ArgumentException(refusal);
            var rock = args.Count >= 3 && args[2] == SettleTileFilter.Rock;
            var teleport = args.Count == 4;
            var maxDistance = SettleTileFilter.MaxDistance(rock);
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[1]));
            var tile = Mp.NearestSettleTile(caravan, maxDistance, out var eta, rock);
            if (tile < 0)
                throw new InvalidOperationException("bind-settle-tile: no valid empty tile " + (rock ? "with plain rock " : "") + "within " +
                                                    maxDistance.ToString(CultureInfo.InvariantCulture) + " tiles of caravan " + args[1]);
            runner.Bind(args[0], tile.ToString(CultureInfo.InvariantCulture));
            runner.Events.Write("settle-tile", ("name", args[0]), ("tile", tile.ToString(CultureInfo.InvariantCulture)),
                ("from", caravan.Tile.tileId.ToString(CultureInfo.InvariantCulture)),
                ("eta", eta.ToString(CultureInfo.InvariantCulture)),
                ("filter", (rock ? SettleTileFilter.Rock : "none") + (teleport ? "," + SettleTileFilter.Teleport : "")),
                ("tile-kind", Mp.TileKindText(tile)));
            // The row gives the walk SettleWalkTimers: a longer walk would end the row red on the reads after it, so it is a
            // run-scope precondition (inconclusive) instead.
            // A caravan that is teleported (caravan-teleport) is not walked, so a long estimate is no precondition.
            if (!teleport && eta > SitterRows.SettleWalkTimers)
                Checks.WritePrecondition(runner, "settle-walk", false, "run", "settle-walk: the walk to tile " +
                    tile.ToString(CultureInfo.InvariantCulture) + " is estimated at " + eta.ToString(CultureInfo.InvariantCulture) +
                    " ticks, the row gives it " + SitterRows.SettleWalkTimers.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>bind-colony prefix: binds the prefix with Faction, Settlement, Map and Tile appended, of the local
    /// player's faction's settlement with the lowest id.</summary>
    internal sealed class BindColonyVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindColonyVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("bind-colony needs a playing client, state is " + Mp.ClientState());
            var prefix = args[0];
            var factionId = Mp.MyFactionId();
            var faction = Mp.FactionById(factionId);
            if (faction == null)
                throw new InvalidOperationException("no faction with id " + factionId.ToString(CultureInfo.InvariantCulture));
            Settlement settlement = null;
            foreach (var s in Find.WorldObjects.Settlements)
            {
                if (s.Faction == faction && (settlement == null || s.ID < settlement.ID))
                    settlement = s;
            }
            if (settlement == null)
                throw new InvalidOperationException("faction " + factionId.ToString(CultureInfo.InvariantCulture) +
                                                    " has no settlement");
            if (!settlement.HasMap)
                throw new InvalidOperationException("the settlement " + settlement.ID.ToString(CultureInfo.InvariantCulture) +
                                                    " has no map");
            runner.Bind(prefix + "Faction", factionId.ToString(CultureInfo.InvariantCulture));
            runner.Bind(prefix + "Settlement", settlement.ID.ToString(CultureInfo.InvariantCulture));
            runner.Bind(prefix + "Map", settlement.Map.uniqueID.ToString(CultureInfo.InvariantCulture));
            runner.Bind(prefix + "Tile", settlement.Tile.tileId.ToString(CultureInfo.InvariantCulture));
        }
    }
}
