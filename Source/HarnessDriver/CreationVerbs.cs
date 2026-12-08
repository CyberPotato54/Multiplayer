using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The read verbs read game state and change nothing;
    // they run as tick steps, so both roles read at the same timer and the rig compares their reads (design-sync 2.7
    // and 14a).

    internal static class Reads
    {
        /// <summary>Writes a read event: what was read, the timer, and the value as the text.</summary>
        public static void Write(PlanRunner runner, string what, string value)
        {
            var tick = runner.TickStepTimer >= 0 ? runner.TickStepTimer : Mp.Timer();
            runner.Events.Write(ReadTargets.ReadEvent, ("what", what), ("tick", tick.ToString(CultureInfo.InvariantCulture)),
                (EventLine.TextKey, value.Length == 0 ? "-" : value));
        }

        public static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

        // The player factions by load id. The temporary faction of an open pawn page is one of them.
        public static List<Faction> PlayerFactions() =>
            Find.FactionManager.AllFactionsListForReading.Where(f => f.IsPlayer).OrderBy(f => f.loadID).ToList();
    }

    /// <summary>scenario-read: the name of the scenario the game holds (Find.Scenario), which the world tick, the
    /// incidents, the quests and later map generations read.</summary>
    internal sealed class ScenarioReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public ScenarioReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Current.Game == null)
                throw new InvalidOperationException("scenario-read needs a game");
            var scenario = Find.Scenario;
            Reads.Write(runner, "scenario", scenario == null ? "none" : scenario.name);
        }
    }

    /// <summary>ideo-read: each player faction's primary ideoligion (id, culture, memes) and, per player faction, the
    /// ideoligion id of each humanlike pawn of that faction on a map, by thing id. It reads no Faction.OfPlayer, which
    /// differs between the roles of a multifaction game.</summary>
    internal sealed class IdeoReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public IdeoReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Current.Game == null)
                throw new InvalidOperationException("ideo-read needs a game");
            foreach (var faction in Reads.PlayerFactions())
            {
                var key = "f" + Reads.Num(faction.loadID);
                var ideo = faction.ideos?.PrimaryIdeo;
                Reads.Write(runner, "ideo." + key, ideo == null
                    ? "none"
                    : "id=" + Reads.Num(ideo.id) + " culture=" + (ideo.culture?.defName ?? "none") + " memes=" +
                      string.Join(",", ideo.memes.Select(m => m.defName)));

                var pawns = new List<string>();
                foreach (var map in Find.Maps.OrderBy(m => m.uniqueID))
                    foreach (var pawn in map.mapPawns.AllPawns.Where(p => p.Faction == faction && p.RaceProps.Humanlike)
                                 .OrderBy(p => p.thingIDNumber))
                        pawns.Add(Reads.Num(pawn.thingIDNumber) + ":" +
                                  (pawn.Ideo == null ? "none" : Reads.Num(pawn.Ideo.id)));
                Reads.Write(runner, "colonists." + key, string.Join(",", pawns));
            }
        }
    }

    /// <summary>pawn-read pawnId: the pawn's id, full name and whether it lives, as one read event (what=pawn).
    /// Both roles run it as a tick step at one timer, so the verdict compares the two names (Verdict.ReadDifferences).
    /// Writes no game state.</summary>
    internal sealed class PawnReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public PawnReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Current.Game == null)
                throw new InvalidOperationException("pawn-read needs a game");
            var id = VerbArgs.Int("pawn id", args[0]);
            var pawn = DlcReads.FindAnyThing(id) as Pawn;
            Reads.Write(runner, "pawn", DlcChecks.PawnReadText(pawn != null, id,
                pawn == null || pawn.Name == null ? null : pawn.Name.ToStringFull, pawn != null && pawn.Dead));
        }
    }

    /// <summary>bind-newborn name mapId: binds $name to the id of the one spawned pawn of the map that still awaits a
    /// name (a naming deadline of 0 or more) and writes bind. Throws when none does, or when several do, naming the
    /// count. Writes no game state.</summary>
    internal sealed class BindNewbornVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindNewbornVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Current.Game == null)
                throw new InvalidOperationException("bind-newborn needs a game");
            if (DlcChecks.CheckDrive("bind-newborn", args) is { } refusal)
                throw new ArgumentException(refusal);
            var pawns = DlcReads.AwaitingName(VerbArgs.Int("map id", args[1]));
            if (pawns.Count != 1)
                throw new InvalidOperationException("bind-newborn: " + Reads.Num(pawns.Count) +
                                                    " pawns of map " + args[1] + " await a name, not one");
            runner.Bind(args[0], Reads.Num(pawns[0].thingIDNumber));
        }
    }

    /// <summary>static-read name: a static the game sets once per process (audit R20). Reading it runs its class
    /// constructor when no code of the process has, as the game's own first read would.</summary>
    internal sealed class StaticReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public StaticReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            switch (args[0])
            {
                case "RaidDelayTicks":
                    Reads.Write(runner, "static.RaidDelayTicks",
                        Reads.Num(QuestNode_Root_AncientSignalActivation.RaidDelayTicks));
                    break;
                default:
                    throw new ArgumentException("static-read does not know '" + args[0] + "'");
            }
        }
    }

    /// <summary>cctor class [timer]: a driver-only test hook that runs the class constructor in this process, outside
    /// any tick, as a process that met the class earlier (a loaded save, an earlier game) has run it (row D5). With a
    /// timer it also writes a check that it ran before that timer.</summary>
    internal sealed class ClassConstructorVerb : Verb
    {
        private readonly PlanRunner runner;

        public ClassConstructorVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Mp.TickingOrExecuting())
                throw new InvalidOperationException("cctor runs outside the tick");
            Type type;
            switch (args[0])
            {
                case "CompCableConnection":
                    type = typeof(CompCableConnection);
                    break;
                case "QuestNode_Root_AncientSignalActivation":
                    type = typeof(QuestNode_Root_AncientSignalActivation);
                    break;
                default:
                    throw new ArgumentException("cctor does not know '" + args[0] + "'");
            }
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            var timer = Mp.Timer();
            runner.Events.Write("cctor", ("class", args[0]), ("timer", Reads.Num(timer)));
            if (args.Count > 1)
            {
                var before = VerbArgs.Int("timer", args[1]);
                runner.Events.Write("check", ("verb", "cctor"), ("ok", timer < before ? "true" : "false"),
                    (EventLine.TextKey, "cctor " + args[0] + " ran at timer " + Reads.Num(timer) + ", before " +
                                       Reads.Num(before) + " is needed"));
            }
        }
    }

    /// <summary>build-free mapId def stuff: Designator_Build for the def at the first cell, in radial order from the
    /// map's center, whose footprint is free (PodArgs.CellFree) and that the designator accepts. Under god mode it
    /// stands at once. The stuff is - for a def without one. It writes the built event with the cell.</summary>
    internal sealed class BuildFreeVerb : Verb
    {
        private readonly PlanRunner runner;

        public BuildFreeVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("build-free needs a playing client, state is " + Mp.ClientState());
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            var def = PodArgs.ThingDefNamed(args[1]);
            var stuff = args[2] == "-" ? null : PodArgs.ThingDefNamed(args[2]);
            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_Build(def);
            if (stuff != null)
                designator.stuffDef = stuff;
            var radius = Math.Min(40, map.Size.x / 2 - 2);
            var count = GenRadial.NumCellsInRadius(radius);
            for (var i = 0; i < count; i++)
            {
                var cell = map.Center + GenRadial.RadialPattern[i];
                var footprint = GenAdj.OccupiedRect(cell, Rot4.North, def.Size);
                if (!footprint.All(c => PodArgs.CellFree(map, c)))
                    continue;
                if (!designator.CanDesignateCell(cell).Accepted)
                    continue;
                Mp.RequireInterface("build-free designation");
                designator.DesignateSingleCell(cell);
                runner.Events.Write("built", ("def", def.defName), ("map", Reads.Num(map.uniqueID)),
                    ("cell", Reads.Num(cell.x) + "," + Reads.Num(cell.z)), ("timer", Reads.Num(Mp.Timer())));
                return;
            }
            throw new InvalidOperationException("no free cell for " + def.defName + " within " + radius +
                                                " cells of the center of map " + map.uniqueID);
        }
    }
}
