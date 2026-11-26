using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The verbs of the visit link (plan visit link,
    // Task 25a) send the debug tool commands a player sends, so every client runs them in command order: visit spawns
    // colonists of the local faction on a host map, visit-leave removes them, link-read writes the link event and
    // double sends two speed commands or two votes and reads their Timer stamps. None draws from the game's random
    // state: the cells are chosen by a fixed scan and sent as the forced cell.

    /// <summary>A scheduled command as the session holds it, without a mod type. Ref is the command itself, kept as an
    /// object.</summary>
    internal sealed class CommandStamp
    {
        public readonly object Ref;
        public readonly string Type;
        public readonly int MapId;
        public readonly int Ticks;
        public readonly int PlayerId;
        public readonly byte[] Data;

        public CommandStamp(object reference, string type, int mapId, int ticks, int playerId, byte[] data)
        {
            Ref = reference;
            Type = type;
            MapId = mapId;
            Ticks = ticks;
            PlayerId = playerId;
            Data = data;
        }
    }

    internal static class VisitCells
    {
        /// <summary>The first count free cells of a scan that walks square rings around the map's centre, ring by ring
        /// and row by row, so the choice depends on the map and not on any random state. A cell next to a chosen one is
        /// skipped, so the spawned pawns stand apart.</summary>
        public static List<IntVec3> Free(Map map, int count)
        {
            var cells = new List<IntVec3>();
            var centre = map.Center;
            var limit = Math.Max(map.Size.x, map.Size.z) / 2;
            for (var r = 0; r <= limit && cells.Count < count; r++)
            {
                for (var dz = -r; dz <= r && cells.Count < count; dz++)
                {
                    for (var dx = -r; dx <= r && cells.Count < count; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r)
                            continue;
                        var cell = new IntVec3(centre.x + dx, 0, centre.z + dz);
                        if (!PodArgs.CellFree(map, cell) || NextToAny(cells, cell))
                            continue;
                        cells.Add(cell);
                    }
                }
            }
            if (cells.Count < count)
                throw new InvalidOperationException(
                    "only " + cells.Count.ToString(CultureInfo.InvariantCulture) + " free cells on map " +
                    map.uniqueID.ToString(CultureInfo.InvariantCulture) + ", " +
                    count.ToString(CultureInfo.InvariantCulture) + " wanted");
            return cells;
        }

        private static bool NextToAny(List<IntVec3> cells, IntVec3 cell)
        {
            for (var i = 0; i < cells.Count; i++)
            {
                if (Math.Abs(cells[i].x - cell.x) <= 1 && Math.Abs(cells[i].z - cell.z) <= 1)
                    return true;
            }
            return false;
        }
    }

    /// <summary>visit f m n: n debug commands (the spawn tool's Colonist node, source Tree) that spawn one colonist of
    /// the local faction f each on host map m, at distinct free cells chosen here and sent as the forced cell. It
    /// throws when the local faction is not f and finishes when n more free colonists of f stand on m. The tool's node
    /// path is found in the running game and written in a visitnodes event.</summary>
    internal sealed class VisitVerb : Verb
    {
        private readonly PlanRunner runner;
        private Map map;
        private int factionId;
        private int target;

        public VisitVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("visit needs a playing client, state is " + Mp.ClientState());
            factionId = VerbArgs.Int("faction id", args[0]);
            var mapId = VerbArgs.Int("map id", args[1]);
            var count = VerbArgs.Int("count", args[2]);
            if (Mp.MyFactionId() != factionId)
                throw new InvalidOperationException(
                    "visit runs on the instance of faction " + factionId.ToString(CultureInfo.InvariantCulture) +
                    ", the local faction is " + Mp.MyFactionId().ToString(CultureInfo.InvariantCulture));
            map = PodArgs.FindMap(mapId);
            var path = Mp.SpawnColonistPath();
            if (path == null)
                throw new InvalidOperationException("the debug tree has no spawn pawn node with a Colonist child");
            runner.Events.Write("visitnodes", ("verb", "visit"), (EventLine.TextKey, "spawn=" + path));
            target = Mp.Visitors(map, factionId).Count + count;
            foreach (var cell in VisitCells.Free(map, count))
                Mp.SendDebugTool(path, map, cell);
        }

        public override bool Poll() => Mp.Visitors(map, factionId).Count >= target;
    }

    /// <summary>visit-leave f m: removes every free colonist of f on m with the debug Destroy tool, one command per
    /// pawn at its cell. The tool acts on the cell chosen on the sender and a command runs several ticks after it was sent,
    /// so a pawn that walked away is missed: the verb re-reads the pawns every 30 frames, sends again for each pawn
    /// that stands at a cell it was not sent for and gives up after 20 sends. It finishes when none is left.</summary>
    internal sealed class VisitLeaveVerb : Verb
    {
        private const int Interval = 30, MaxSends = 20;

        private readonly PlanRunner runner;
        private readonly Dictionary<int, IntVec3> sentAt = new Dictionary<int, IntVec3>();
        private Map map;
        private int factionId;
        private string path;
        private int frames;
        private int sends;

        public VisitLeaveVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("visit-leave needs a playing client, state is " + Mp.ClientState());
            factionId = VerbArgs.Int("faction id", args[0]);
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[1]));
            path = Mp.DestroyToolPath();
            if (path == null)
                throw new InvalidOperationException("the debug tree has no Destroy tool node");
            runner.Events.Write("visitnodes", ("verb", "visit-leave"), (EventLine.TextKey, "destroy=" + path));
        }

        public override bool Poll()
        {
            if (frames++ % Interval != 0)
                return false;
            var visitors = Mp.Visitors(map, factionId);
            if (visitors.Count == 0)
                return true;
            foreach (var pawn in visitors)
            {
                var cell = pawn.Position;
                if (sentAt.TryGetValue(pawn.thingIDNumber, out var last) && last == cell)
                    continue;
                if (sends >= MaxSends)
                    throw new InvalidOperationException(
                        "visit-leave sent " + sends.ToString(CultureInfo.InvariantCulture) + " Destroy commands and " +
                        visitors.Count.ToString(CultureInfo.InvariantCulture) + " colonist(s) of faction " +
                        factionId.ToString(CultureInfo.InvariantCulture) + " are still on the map");
                Mp.SendDebugTool(path, map, cell);
                sentAt[pawn.thingIDNumber] = cell;
                sends++;
            }
            return false;
        }
    }

    /// <summary>link-read name: writes the link event, the record and speeds of this client at the tick step's Timer
    /// value. It is a tick-only verb, so both instances read at the same Timer value.</summary>
    internal sealed class LinkReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public LinkReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Mp.WorldCompMissing())
                throw new InvalidOperationException("link-read needs a loaded game, state is " + Mp.ClientState());
            // At a tick step the timer is N, the tick just done; TickPatch.Timer already shows N + 1 there.
            var timer = runner.TickStepTimer >= 0 ? runner.TickStepTimer : Mp.Timer();
            runner.Events.Write(LinkLine.EventName, LinkLine.Fields(Mp.ReadLink(args[0], timer)));
        }
    }

    /// <summary>double kind a va b vb: two commands in one call, two MapTimeSpeed for maps a and b or two TimeSpeedVote
    /// for the tickables a and b. It reads both commands' Timer stamps from the session's held command list and writes
    /// the double event. It waits for both stamps for at most DoubleLine.TimeoutTicks timer ticks (or a minute of real
    /// time, when the Timer stands still), so a command the server refused stalls no plan: the event then has same=0
    /// and a dash for the missing stamp.</summary>
    internal sealed class DoubleVerb : Verb
    {
        private const float RealSecondsLimit = 60f;

        private readonly PlanRunner runner;
        private readonly HashSet<object> before = new HashSet<object>();
        private string kind;
        private int mapA, mapB, valueA, valueB;
        private int startTimer;
        private float startReal;

        public DoubleVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("double needs a playing client, state is " + Mp.ClientState());
            kind = args[0];
            mapA = VerbArgs.Int("map id", args[1]);
            valueA = VerbArgs.Int("speed", args[2]);
            mapB = VerbArgs.Int("map id", args[3]);
            valueB = VerbArgs.Int("speed", args[4]);
            startTimer = Mp.Timer();
            startReal = Time.realtimeSinceStartup;
            foreach (var key in Keys())
                foreach (var stamp in Mp.CommandStamps(key))
                    before.Add(stamp.Ref);

            if (kind == "vote")
            {
                Mp.SendVote(valueA, mapA);
                Mp.SendVote(valueB, mapB);
            }
            else
            {
                Mp.SendSpeed(valueA, mapA);
                Mp.SendSpeed(valueB, mapB);
                NoteWatchers(mapA, valueA);
                NoteWatchers(mapB, valueB);
            }
        }

        // A watcher must not undo a speed the plan sets, as the speed verb tells it.
        private void NoteWatchers(int mapId, int speed)
        {
            foreach (var watcher in runner.GetComponents<ResumeWatcher>())
            {
                if (watcher.MapId == mapId)
                    watcher.NotePlanSpeed(speed);
            }
        }

        // The held list a command lands in: the map's for a speed, the world's (-1) for a vote.
        private IEnumerable<int> Keys()
        {
            if (kind == "vote")
            {
                yield return -1;
                yield break;
            }
            yield return mapA;
            if (mapB != mapA)
                yield return mapB;
        }

        private string Type => kind == "vote" ? "TimeSpeedVote" : "MapTimeSpeed";

        private int Key(int mapId) => kind == "vote" ? -1 : mapId;

        private byte[] Payload(int mapId, int value)
        {
            if (kind != "vote")
                return new[] { (byte)value };
            var id = BitConverter.GetBytes(mapId);
            return new[] { (byte)value, id[0], id[1], id[2], id[3] };
        }

        private CommandStamp StampFor(int mapId, int value, object except)
        {
            var wanted = Payload(mapId, value);
            var me = Mp.PlayerId();
            foreach (var stamp in Mp.CommandStamps(Key(mapId)))
            {
                if (before.Contains(stamp.Ref) || ReferenceEquals(stamp.Ref, except) || stamp.Type != Type ||
                    stamp.PlayerId != me || stamp.Data == null || stamp.Data.Length != wanted.Length)
                    continue;
                var same = true;
                for (var i = 0; i < wanted.Length; i++)
                    if (stamp.Data[i] != wanted[i])
                        same = false;
                if (same)
                    return stamp;
            }
            return null;
        }

        public override bool Poll()
        {
            var a = StampFor(mapA, valueA, null);
            var b = StampFor(mapB, valueB, a?.Ref);
            var waited = Mp.Timer() - startTimer;
            if (Time.realtimeSinceStartup - startReal > RealSecondsLimit)
                waited = Math.Max(waited, DoubleLine.TimeoutTicks);
            var fields = DoubleLine.Resolve(kind, a?.Ticks, b?.Ticks, waited);
            if (fields == null)
                return false;
            runner.Events.Write(DoubleLine.EventName, fields);
            return true;
        }
    }
}
