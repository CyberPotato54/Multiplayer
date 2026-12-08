using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The fields one digest line collects (G53).</summary>
    internal sealed class DigestFields
    {
        public List<KeyValuePair<string, string>> Items { get; } = new List<KeyValuePair<string, string>>();

        public void Add(string key, string value)
        {
            Items.Add(new KeyValuePair<string, string>(key, value));
        }

        public void AddSet(string key, SetHash set)
        {
            Add(key, set.ToString());
        }
    }

    /// <summary>The digest field registry (G53). A later plan adds a field with one entry. Rule 3: every entry reads
    /// the field behind a value and draws nothing.</summary>
    internal static class Digest
    {
        // Level 0 (G51): world, maps, ids, in this order.
        public static readonly List<Action<DigestFields>> Level0 = new List<Action<DigestFields>>
        {
            WorldLine,
            MapLines,
            IdLine,
            VisitLinkLine
        };

        // Level 1 (G52): per map the five sets, then the world's two, then each faction's research, then the three sets of
        // economy stage 1, then each faction's archived letters (world news design 8.2).
        public static readonly List<Action<DigestFields>> Level1 = new List<Action<DigestFields>>
        {
            MapSets,
            WorldSets,
            ResearchSets,
            ExchangeDigest.AllowedSets,
            ExchangeDigest.HeldSets,
            ExchangeDigest.CaravanItemSets,
            WorldNewsDigest.LetterSets
        };

        public static string Line(int timer, bool sampled)
        {
            var fields = new DigestFields();
            foreach (var entry in sampled ? Level1 : Level0)
                entry(fields);
            return DigestLine.Format(new DigestRecord(sampled, timer, fields.Items));
        }

        private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static void WorldLine(DigestFields fields)
        {
            fields.Add("w", Number(Mp.WorldTicks()) + ":" + Mp.WorldRandState().ToString(CultureInfo.InvariantCulture));
        }

        // The visit link's record and the speeds, as one hash (plan visit link, Task 25a). It reads values and draws
        // nothing; the maps' tick counts are in the m<id> fields already.
        private static void VisitLinkLine(DigestFields fields)
        {
            fields.Add("visitlink", Number(Mp.VisitLinkDigest()));
        }

        private static void MapLines(DigestFields fields)
        {
            var maps = Find.Maps;
            if (maps == null)
                return;
            foreach (var map in maps.OrderBy(m => m.uniqueID))
                fields.Add("m" + Number(map.uniqueID),
                    Number(Mp.MapTicks(map)) + ":" + Mp.MapRandState(map).ToString(CultureInfo.InvariantCulture));
        }

        // A bool adds 0 or 1, a float its IEEE bits, a missing reference -1 (G52).
        private static int B(bool value) => value ? 1 : 0;

        private static int F(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

        private static int FactionId(Faction faction) => faction == null ? -1 : faction.loadID;

        private static int[] ThingInts(Thing t)
        {
            // A flyer's position is written by drawing, so it differs between a viewing and a non-viewing client (FlyerDigest).
            var cell = FlyerDigest.Cell(t is PawnFlyer, t.positionInt.x, t.positionInt.y, t.positionInt.z);
            return new[]
            {
                t.thingIDNumber, t.def.shortHash, cell[0], cell[1], cell[2], t.stackCount,
                t.hitPointsInt, FactionId(t.factionInt)
            };
        }

        private static int ThingId(LocalTargetInfo target) => target.HasThing ? target.Thing.thingIDNumber : -1;

        private static int[] Concat(int[] a, params int[] b)
        {
            var all = new int[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        private static void MapSets(DigestFields fields)
        {
            var maps = Find.Maps;
            if (maps == null)
                return;
            foreach (var map in maps.OrderBy(m => m.uniqueID))
            {
                var prefix = "m" + Number(map.uniqueID) + ".";
                var things = new SetHash();
                var pawns = new SetHash();
                var jobs = new SetHash();
                var designations = new SetHash();
                var zones = new SetHash();

                foreach (var t in map.listerThings.AllThings)
                {
                    if (t.def.HasThingIDNumber && t.def.isSaveable && t.thingIDNumber >= 0)
                        things.Add(Fnv64.OfInts(ThingInts(t)));
                }

                foreach (var p in map.mapPawns.AllPawnsSpawned)
                {
                    var job = p.jobs == null ? null : p.jobs.curJob;
                    pawns.Add(Fnv64.OfInts(Concat(ThingInts(p), job == null ? -1 : job.loadID,
                        job == null ? -1 : job.def.shortHash)));
                    if (job != null)
                        jobs.Add(Fnv64.OfInts(p.thingIDNumber, job.loadID, job.def.shortHash, ThingId(job.targetA),
                            job.targetA.Cell.x, job.targetA.Cell.z));
                }

                // AllDesignations clears and refills a static list inside the game and returns it. The write is harmless
                // here: the mod never calls it, the game's other caller reads the list at once, and nothing loops over
                // the list while this loop runs. Every faction's managers are hashed, each item keyed by its faction id,
                // so the value does not depend on the faction the PC has current (ruling A188).
                foreach (var entry in Mp.FactionDesignations(map))
                    foreach (var d in entry.Value.AllDesignations)
                        designations.Add(FactionScope.ItemHash(entry.Key, d.def.shortHash, ThingId(d.target),
                            d.target.Cell.x, d.target.Cell.z));

                foreach (var entry in Mp.FactionZones(map))
                    foreach (var z in entry.Value.AllZones)
                    {
                        var cells = z.cells;
                        zones.Add(FactionScope.ItemHash(entry.Key, z.ID, cells.Count,
                            cells.Count == 0 ? -1 : cells[0].x, cells.Count == 0 ? -1 : cells[0].z));
                    }

                fields.AddSet(prefix + "things", things);
                fields.AddSet(prefix + "pawns", pawns);
                fields.AddSet(prefix + "jobs", jobs);
                fields.AddSet(prefix + "designations", designations);
                fields.AddSet(prefix + "zones", zones);
            }
        }

        private static void WorldSets(DigestFields fields)
        {
            var objects = new SetHash();
            var factions = new SetHash();
            if (Find.World != null)
            {
                foreach (var o in Find.WorldObjects.AllWorldObjects)
                    objects.Add(Fnv64.OfInts(o.ID, o.def.shortHash, o.Tile, FactionId(o.Faction)));

                foreach (var f in Find.FactionManager.AllFactionsListForReading)
                {
                    factions.Add(Fnv64.OfInts(f.loadID, f.def.shortHash, B(f.defeated)));
                    foreach (var r in f.relations)
                        factions.Add(Fnv64.OfInts(f.loadID, FactionId(r.other), r.baseGoodwill, (int)r.kind));
                }
            }

            fields.AddSet("world.objects", objects);
            fields.AddSet("world.factions", factions);
        }

        private static void ResearchSets(DigestFields fields)
        {
            foreach (var entry in Mp.FactionResearch())
            {
                var set = new SetHash();
                var manager = entry.Value;
                if (manager != null)
                {
                    foreach (var progress in manager.progress)
                        set.Add(Fnv64.OfInts(progress.Key.shortHash, F(progress.Value)));
                    set.Add(Fnv64.OfInts(-1, manager.currentProj == null ? -1 : manager.currentProj.shortHash));
                }

                fields.AddSet("f" + Number(entry.Key) + ".research", set);
            }
        }

        private static void IdLine(DigestFields fields)
        {
            var ids = Find.UniqueIDsManager;
            if (ids == null)
                return;
            fields.Add("ids", Number(ids.nextThingID) + ":" + Number(ids.nextJobID));
        }
    }

    /// <summary>Digest.Line into an AppendBuffer (G50).</summary>
    internal sealed class DigestWriter
    {
        private readonly AppendBuffer buffer;
        private readonly int sample;

        public DigestWriter(string path, int sample)
        {
            buffer = new AppendBuffer(path);
            this.sample = sample;
        }

        public string Path => buffer.Path;

        public void OnTick(int timer)
        {
            buffer.Add(Digest.Line(timer, false));
            if (TickSchedule.SampledAt(timer, sample))
                buffer.Add(Digest.Line(timer, true));
        }

        public void SwitchTo(string path) => buffer.SwitchTo(path);

        public void Flush() => buffer.Flush();
    }
}
