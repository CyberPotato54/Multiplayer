using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>resume-paused target speed: target is a map id, world or all. It adds a watcher that presses play for
    /// the plan, as a player does after a letter pauses a map (ledger ruling A88). A pausing letter sets the tickable's
    /// DesiredTimeSpeed to Paused, and nothing in a plan sends a speed again. all adds one watcher for each open map
    /// now and for each map that opens later (a colony the run makes; ledger ruling A91). It needs async time and a
    /// plan where the other role holds no map with speed 0. The verb finishes at once.</summary>
    internal sealed class ResumePausedVerb : Verb
    {
        private readonly PlanRunner runner;

        public ResumePausedVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException(
                    "resume-paused needs a playing client, state is " + Mp.ClientState());
            int? mapId = null;
            if (args[0] == "all")
            {
                if (!Mp.AsyncTime())
                    throw new InvalidOperationException(
                        "resume-paused all needs async time: without it a map speed command is ignored, use world");
                if (!int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var allSpeed) ||
                    allSpeed < 1 || allSpeed > 4)
                    throw new ArgumentException("speed '" + args[1] + "' is not 1 to 4");
                var all = runner.GetComponent<AllMapsResume>();
                if (all == null)
                    all = runner.gameObject.AddComponent<AllMapsResume>().Init(runner);
                all.Retarget(allSpeed);
                return;
            }

            if (args[0] != "world")
            {
                if (!int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    throw new ArgumentException("map id '" + args[0] + "' is not a number or world");
                mapId = id;
            }

            if (!int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var speed) ||
                speed < 1 || speed > 4)
                throw new ArgumentException("speed '" + args[1] + "' is not 1 to 4");
            if (Mp.DesiredSpeed(mapId) < 0)
                throw new InvalidOperationException("resume-paused: no map " + args[0]);

            foreach (var existing in runner.GetComponents<ResumeWatcher>())
            {
                if (existing.MapId == mapId)
                {
                    existing.Retarget(speed);
                    return;
                }
            }

            runner.gameObject.AddComponent<ResumeWatcher>().Init(runner, mapId, speed);
        }
    }

    /// <summary>The all form of resume-paused: every frame it gives each open map that has no ResumeWatcher one, so a
    /// map made during the run is covered from the frame it opens, and each watcher keeps the gate's rules
    /// (ResumeTargets picks the maps). A watcher the plan started for a map by hand is left as it is.</summary>
    internal sealed class AllMapsResume : MonoBehaviour
    {
        private PlanRunner runner;
        private int speed;
        private readonly List<ResumeWatcher> made = new List<ResumeWatcher>();

        public AllMapsResume Init(PlanRunner owner)
        {
            runner = owner;
            return this;
        }

        public void Retarget(int newSpeed)
        {
            speed = newSpeed;
            foreach (var watcher in made)
                watcher.Retarget(newSpeed);
            AddWatchers();
        }

        private void Update()
        {
            if (runner != null && Mp.Playing())
                AddWatchers();
        }

        private void AddWatchers()
        {
            var open = new List<int>();
            foreach (var map in Find.Maps)
                open.Add(map.uniqueID);
            var watched = new List<int>();
            foreach (var existing in runner.GetComponents<ResumeWatcher>())
                if (existing.MapId.HasValue)
                    watched.Add(existing.MapId.Value);
            foreach (var id in ResumeTargets.NewMaps(open, watched))
            {
                var watcher = runner.gameObject.AddComponent<ResumeWatcher>();
                watcher.Init(runner, id, speed);
                made.Add(watcher);
            }
        }
    }

    /// <summary>Reads one tickable's DesiredTimeSpeed every frame and sends the plan's speed once when it reads Paused
    /// while the gate is armed (LetterPauseGate). It reads the speeds only (Mp.DesiredSpeed: for the world, the raw
    /// speeds of the maps), so a session pause leaves the speed alone.</summary>
    internal sealed class ResumeWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private int speed;
        private LetterPauseGate gate = LetterPauseGate.Start;

        /// <summary>The map the watcher reads, or null for the world.</summary>
        public int? MapId { get; private set; }

        public void Init(PlanRunner runner, int? mapId, int speed)
        {
            this.runner = runner;
            MapId = mapId;
            this.speed = speed;
        }

        /// <summary>A second resume-paused step for the same target: the watcher keeps its state and takes the
        /// speed.</summary>
        public void Retarget(int newSpeed)
        {
            speed = newSpeed;
        }

        /// <summary>The plan itself set a speed for this tickable (the speed verb): 0 holds it, a nonzero speed waits
        /// for the tickable to run.</summary>
        public void NotePlanSpeed(int planSpeed)
        {
            gate = gate.PlanSpeed(planSpeed);
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            var read = Mp.DesiredSpeed(MapId);
            if (read < 0)
                return;
            var (next, send) = gate.Observe(read == 0);
            gate = next;
            if (!send)
                return;
            var ticks = Mp.TickableTicks(MapId);
            var (letter, letterMap, letterTicks) = LetterAt(ticks);
            runner.Events.Write("letterpause",
                ("map", MapId.HasValue ? MapId.Value.ToString(CultureInfo.InvariantCulture) : "world"),
                ("mapTicks", ticks.ToString(CultureInfo.InvariantCulture)),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)), ("letter", letter),
                ("letterMap", letterMap), ("letterMapTicks", letterTicks));
            Mp.SendSpeed(speed, MapId);
        }

        // The latest letter that arrived at or before the tick of the paused tickable or of a map of its visit link
        // group, as def@tick, with that map's id and ticks; "-" and an empty map when there is none. A letter pauses
        // only the map it arrived on and the link copies the pause to the group, so the letter may lie in another
        // map's tick base and in another faction's archive: each map is searched in its parent faction's archive
        // (the local one outside multifaction), against that map's own ticks. The newest arrival wins within a map,
        // the smallest age across maps.
        private (string Letter, string Map, string MapTicks) LetterAt(int ticks)
        {
            Letter best = null;
            var bestAge = int.MaxValue;
            var bestMap = "";
            var bestTicks = ticks;
            void Search(IEnumerable<IArchivable> archivables, int mapKey, int mapTicks)
            {
                foreach (var archivable in archivables)
                {
                    if (archivable is Letter letter && letter.def != null && letter.arrivalTick <= mapTicks &&
                        mapTicks - letter.arrivalTick < bestAge)
                    {
                        best = letter;
                        bestAge = mapTicks - letter.arrivalTick;
                        bestMap = mapKey < 0 ? "world" : mapKey.ToString(CultureInfo.InvariantCulture);
                        bestTicks = mapTicks;
                    }
                }
            }

            var ids = new List<int>();
            if (MapId.HasValue)
            {
                ids.Add(MapId.Value);
                foreach (var id in Mp.LinkGroup(MapId.Value))
                    if (!ids.Contains(id))
                        ids.Add(id);
            }

            if (ids.Count == 0)
            {
                if (Find.Archive != null)
                    Search(Find.Archive.ArchivablesListForReading, -1, ticks);
            }
            else
            {
                foreach (var id in ids)
                {
                    var archive = Mp.ArchiveOfMap(id);
                    if (archive != null)
                        Search(archive.ArchivablesListForReading, id, Mp.TickableTicks(id));
                }
            }

            return best == null
                ? ("-", "", ticks.ToString(CultureInfo.InvariantCulture))
                : (best.def.defName + "@" + best.arrivalTick.ToString(CultureInfo.InvariantCulture), bestMap,
                    bestTicks.ToString(CultureInfo.InvariantCulture));
        }
    }
}
