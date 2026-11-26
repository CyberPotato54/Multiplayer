using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Multiplayer.Harness.Shared;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The verbs of the later visit link scenarios (plan
    // visit link, Task 25b). The command verbs send what a player sends, so every client runs it in command order. The
    // spawn and removal verbs send debug tool commands with a forced cell chosen by a fixed scan, as visit does, and
    // draw nothing from the game's random state.

    /// <summary>vote v m: one TimeSpeedVote of v (0 to 4) for the tickable m, as the time buttons send it under
    /// LowestWins.</summary>
    internal sealed class VoteVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("vote needs a playing client, state is " + Mp.ClientState());
            Mp.SendVote(VerbArgs.Int("vote", args[0]), VerbArgs.Int("map id", args[1]));
        }
    }

    /// <summary>end-link m f, keep-link m f and link-again m f: the synced intent methods of the link record for the host
    /// map m and the visitor faction f, as the strip's buttons call them.</summary>
    internal sealed class LinkActionVerb : Verb
    {
        private readonly string kind;

        public LinkActionVerb(string kind)
        {
            this.kind = kind;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException(kind + " needs a playing client, state is " + Mp.ClientState());
            if (Mp.WorldCompMissing())
                throw new InvalidOperationException(kind + " needs a loaded game");
            var map = VerbArgs.Int("map id", args[0]);
            var faction = VerbArgs.Int("faction id", args[1]);
            if (kind == "end-link")
                Mp.EndLink(map, faction);
            else if (kind == "keep-link")
                Mp.KeepLink(map, faction);
            else
                Mp.LinkAgain(map, faction);
        }
    }

    internal static class HostileCells
    {
        /// <summary>The first free cell within radius cells of the centre, by square rings, so the choice depends on the
        /// map and not on any random state.</summary>
        public static IntVec3 Near(Map map, IntVec3 centre, int radius)
        {
            for (var r = 1; r <= radius; r++)
            {
                for (var dz = -r; dz <= r; dz++)
                {
                    for (var dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r)
                            continue;
                        var cell = new IntVec3(centre.x + dx, 0, centre.z + dz);
                        if (PodArgs.CellFree(map, cell))
                            return cell;
                    }
                }
            }
            throw new InvalidOperationException(
                "no free cell within " + radius.ToString(CultureInfo.InvariantCulture) + " cells of " + centre);
        }

        public static string Ids(List<Pawn> pawns)
        {
            if (pawns.Count == 0)
                return "-";
            var text = new StringBuilder();
            foreach (var pawn in pawns)
            {
                if (text.Length > 0)
                    text.Append('.');
                text.Append(pawn.thingIDNumber.ToString(CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
    }

    /// <summary>force-normal m: spawns one hostile pawn (the pirate kind of the spawn tool) at a free cell within 15
    /// cells of a colonist of the map's own faction. The game then holds the map at normal speed while the hostile
    /// lives. It finishes when the new pawn stands on the map and writes hostile ids=&lt;ids&gt;, the hostiles on the
    /// map.</summary>
    internal sealed class ForceNormalVerb : Verb
    {
        private const string Kind = "Pirate";
        private const int Reach = 15;

        private readonly PlanRunner runner;
        private Map map;
        private int before;

        public ForceNormalVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("force-normal needs a playing client, state is " + Mp.ClientState());
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            var anchors = Mp.HomeColonists(map);
            if (anchors.Count == 0)
                throw new InvalidOperationException("no colonist of the map's faction stands on map " + map.uniqueID);
            var path = Mp.SpawnKindPath(Kind);
            if (path == null)
                throw new InvalidOperationException("the debug tree has no spawn pawn node with a " + Kind + " child");
            runner.Events.Write("visitnodes", ("verb", "force-normal"), (EventLine.TextKey, "spawn=" + path));
            before = Mp.Hostiles(map).Count;
            Mp.SendDebugTool(path, map, HostileCells.Near(map, anchors[0].Position, Reach));
        }

        public override bool Poll()
        {
            var hostiles = Mp.Hostiles(map);
            if (hostiles.Count <= before)
                return false;
            runner.Events.Write("hostile", ("verb", "force-normal"),
                ("map", map.uniqueID.ToString(CultureInfo.InvariantCulture)), ("ids", HostileCells.Ids(hostiles)));
            return true;
        }
    }

    /// <summary>hostile-clear m: removes every hostile pawn on m with the debug Destroy tool, one command per pawn at its
    /// cell, and sends again for a pawn that moved, as visit-leave does (20 sends at most). It writes hostile
    /// ids=&lt;ids&gt;, the pawns it found, and finishes when none is left.</summary>
    internal sealed class HostileClearVerb : Verb
    {
        private const int Interval = 30, MaxSends = 20;

        private readonly PlanRunner runner;
        private readonly Dictionary<int, IntVec3> sentAt = new Dictionary<int, IntVec3>();
        private Map map;
        private string path;
        private int frames;
        private int sends;

        public HostileClearVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException(
                    "hostile-clear needs a playing client, state is " + Mp.ClientState());
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            path = Mp.DestroyToolPath();
            if (path == null)
                throw new InvalidOperationException("the debug tree has no Destroy tool node");
            runner.Events.Write("hostile", ("verb", "hostile-clear"),
                ("map", map.uniqueID.ToString(CultureInfo.InvariantCulture)),
                ("ids", HostileCells.Ids(Mp.Hostiles(map))));
        }

        public override bool Poll()
        {
            if (frames++ % Interval != 0)
                return false;
            var hostiles = Mp.Hostiles(map);
            if (hostiles.Count == 0)
                return true;
            foreach (var pawn in hostiles)
            {
                var cell = pawn.Position;
                if (sentAt.TryGetValue(pawn.thingIDNumber, out var last) && last == cell)
                    continue;
                if (sends >= MaxSends)
                    throw new InvalidOperationException(
                        "hostile-clear sent " + sends.ToString(CultureInfo.InvariantCulture) + " Destroy commands and " +
                        hostiles.Count.ToString(CultureInfo.InvariantCulture) + " hostile(s) are still on the map");
                Mp.SendDebugTool(path, map, cell);
                sentAt[pawn.thingIDNumber] = cell;
                sends++;
            }
            return false;
        }
    }

    /// <summary>set-relation f kind: the local faction's relation to faction f becomes hostile or neutral (the relation
    /// gizmo's private synced SetRelation).</summary>
    internal sealed class SetRelationVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("set-relation needs a playing client, state is " + Mp.ClientState());
            Mp.SetRelation(VerbArgs.Int("faction id", args[0]), args[1]);
        }
    }

    /// <summary>remove-map m: removes map m through the debug action list. The Destroy map node of the tree opens a
    /// lister of the maps (sent as a tree command and run on every client); the verb picks the map's option when the
    /// lister shows on this client and finishes when the map is gone.</summary>
    internal sealed class RemoveMapVerb : Verb
    {
        private readonly PlanRunner runner;
        private int mapId;
        private bool picked;

        public RemoveMapVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("remove-map needs a playing client, state is " + Mp.ClientState());
            mapId = VerbArgs.Int("map id", args[0]);
            PodArgs.FindMap(mapId);
            var path = Mp.DebugActionPath("destroymap");
            if (path == null)
                throw new InvalidOperationException("the debug tree has no Destroy map node");
            runner.Events.Write("visitnodes", ("verb", "remove-map"), (EventLine.TextKey, "destroymap=" + path));
            Mp.SendDebugTree(path);
        }

        public override bool Poll()
        {
            if (!picked)
            {
                var lister = Mp.OpenLister();
                if (lister != null)
                {
                    if (!Mp.PickMapOption(lister, mapId))
                        throw new InvalidOperationException("the Destroy map list has no option for map " + mapId);
                    picked = true;
                }
                return false;
            }
            return PodArgs.TryFindMap(mapId) == null;
        }
    }

    /// <summary>found-home tile: founds a second home map for the local faction. The debug tree's Generate Map action
    /// (a 50 by 50 player settlement on a random starting tile, run for the sender's faction on every client) makes it;
    /// the tile argument is recorded in the foundhome event and the action picks its own tile. It finishes when the
    /// faction has a home map it did not have before, binds that map's id as $newHome and writes the id and the tile
    /// in a foundhomemap event. Map generation takes minutes, so the step may run 300 seconds.</summary>
    internal sealed class FoundHomeVerb : Verb
    {
        private readonly PlanRunner runner;
        private List<int> before = new List<int>();

        public FoundHomeVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 300f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("found-home needs a playing client, state is " + Mp.ClientState());
            var path = Mp.DebugActionPath("generatemap");
            if (path == null)
                throw new InvalidOperationException("the debug tree has no Generate Map node");
            before = Mp.HomeMapIds();
            runner.Events.Write("foundhome", ("tile", args[0]), (EventLine.TextKey, "node=" + path));
            Mp.SendDebugTree(path);
        }

        public override bool Poll()
        {
            foreach (var id in Mp.HomeMapIds())
            {
                if (before.Contains(id))
                    continue;
                var text = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var map = PodArgs.TryFindMap(id);
                var tile = map == null ? -1 : map.Tile.tileId;
                runner.Bind("newHome", text);
                runner.Events.Write("foundhomemap", ("map", text),
                    ("tile", tile.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                return true;
            }
            return false;
        }
    }

    /// <summary>visit-limit ticks: sets the census limit (VisitLinkCensus.MaxRunningOverride). It is not a tick verb and
    /// refuses when the record already holds an edge.</summary>
    internal sealed class VisitLimitVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args) => Mp.SetVisitLimit(VerbArgs.Int("ticks", args[0]));
    }

    /// <summary>visit-pods from to n: sends n colonists in transport pods from home map from to host map to. The pod
    /// path has not been driven in one session yet (the spike of Task 25b, stop rule 7), so the verb refuses with that
    /// reason and the lead decides whether VL7 stays an owner check.</summary>
    internal sealed class VisitPodsVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            throw new InvalidOperationException(
                "visit-pods: the spike for pods and caravans that carry colonists has not run (stop rule 7)");
        }
    }

    /// <summary>probe name m: writes one probe event per free colonist on map m (ProbeLine), each with the map's
    /// tick count.</summary>
    internal sealed class ProbeVerb : Verb
    {
        private readonly PlanRunner runner;

        public ProbeVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Mp.WorldCompMissing())
                throw new InvalidOperationException("probe needs a loaded game, state is " + Mp.ClientState());
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[1]));
            foreach (var reading in Mp.ReadProbe(args[0], map))
                runner.Events.Write(ProbeLine.EventName, ProbeLine.Fields(reading));
        }
    }
}
