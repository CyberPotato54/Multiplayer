using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. These classes hold game types (Verse,
    // RimWorld) and plain values.
    internal static class VerbArgs
    {
        public static int Int(string name, string text)
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new ArgumentException(name + " '" + text + "' is not a number");
            return value;
        }

        public static float Float(string name, string text)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new ArgumentException(name + " '" + text + "' is not a number");
            return value;
        }

        public static bool Bool(string name, string text)
        {
            switch (text.ToLowerInvariant())
            {
                case "1":
                case "true":
                    return true;
                case "0":
                case "false":
                    return false;
                default:
                    throw new ArgumentException(name + " '" + text + "' is not true or false");
            }
        }
    }

    /// <summary>seed s m c mf async out [scenario|timeControl]: a new colony from fixed inputs, hosted without a
    /// network, saved as a replay zip and copied to out. The seventh argument is told apart by its value: a time
    /// control (EveryoneControls, LowestWins or HostOnly; the mf-lw seed names LowestWins) or a ScenarioDef name (the
    /// mf-tribe seed names LostTribe). Without it the scenario is Crashlanded and the time control the
    /// default.</summary>
    internal class SeedVerb : Verb
    {
        private enum Stage { Colony, Hosting, Saving, Done }

        private Stage stage = Stage.Colony;
        private bool multifaction;
        private bool asyncTime;
        private string timeControl;
        private string outPath;
        private readonly SaveJob save = new SaveJob();

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!PlanRunner.AtMenu())
                throw new InvalidOperationException("seed needs the main menu, state is " + Current.ProgramState);
            var difficulty = DifficultyFor(args);
            var storyteller = StorytellerFor(args);
            timeControl = TimeControlFor(args);
            var seed = args[0];
            var mapSize = VerbArgs.Int("map size", args[1]);
            var coverage = VerbArgs.Float("planet coverage", args[2]);
            multifaction = VerbArgs.Bool("multifaction", args[3]);
            asyncTime = VerbArgs.Bool("async", args[4]);
            outPath = args[5];
            QueueColony(seed, mapSize, coverage, storyteller, difficulty, ScenarioFor(args));
        }

        /// <summary>The difficulty of the new game: Rough, as every seed; the economy seed verb names its
        /// own.</summary>
        protected virtual DifficultyDef DifficultyFor(IReadOnlyList<string> args) => DifficultyDefOf.Rough;

        /// <summary>The time control names the plain verb's optional arguments can carry (the mf-lw seed names
        /// LowestWins).</summary>
        private static readonly string[] TimeControls = { "EveryoneControls", "LowestWins", "HostOnly" };

        private static bool IsTimeControl(string arg) => Array.IndexOf(TimeControls, arg) >= 0;

        /// <summary>The time control the game is hosted with: the optional argument after the sixth that names a
        /// time control, null for the default. The economy seed verb's seventh argument is its difficulty, so it
        /// overrides this with null.</summary>
        protected virtual string TimeControlFor(IReadOnlyList<string> args) =>
            args.Skip(6).FirstOrDefault(IsTimeControl);

        /// <summary>The scenario of the new game: the optional argument after the sixth that is no time control,
        /// else Crashlanded. The economy seed verb's seventh argument is its difficulty, so it keeps
        /// Crashlanded.</summary>
        protected virtual ScenarioDef ScenarioFor(IReadOnlyList<string> args)
        {
            var name = args.Skip(6).FirstOrDefault(arg => !IsTimeControl(arg));
            if (name == null)
                return ScenarioDefOf.Crashlanded;
            return DefDatabase<ScenarioDef>.GetNamedSilentFail(name) ??
                   throw new ArgumentException("scenario '" + name + "' is no ScenarioDef");
        }

        /// <summary>The storyteller of the new game: Cassandra, as every seed.</summary>
        protected virtual StorytellerDef StorytellerFor(IReadOnlyList<string> args) => StorytellerDefOf.Cassandra;

        /// <summary>Runs once when the colony is ready, before the game is hosted. econ-seed-a sets colony A up
        /// here.</summary>
        protected virtual void AfterColony()
        {
        }

        // The calls Root_Play.SetupForQuickTestPlay makes, with fixed inputs, queued the way
        // PageUtility.InitGameStart queues a new colony.
        private static void QueueColony(string seed, int mapSize, float coverage, StorytellerDef storyteller,
            DifficultyDef difficulty, ScenarioDef scenario)
        {
            LongEventHandler.QueueLongEvent(() =>
            {
                Current.ProgramState = ProgramState.Entry;
                Game.ClearCaches();
                Current.Game = new Game();
                Current.Game.InitData = new GameInitData();
                Current.Game.Scenario = scenario.scenario;
                Find.Scenario.PreConfigure();
                Current.Game.storyteller = new Storyteller(storyteller, difficulty);
                Current.Game.World = WorldGenerator.GenerateWorld(coverage, seed, OverallRainfall.Normal,
                    OverallTemperature.Normal, OverallPopulation.Normal, LandmarkDensity.Normal);
                Find.GameInitData.ChooseRandomStartingTile();
                Find.GameInitData.mapSize = mapSize;
                Find.Scenario.PostIdeoChosen();
                Find.GameInitData.PrepForMapGen();
                Find.Scenario.PreMapGenerate();
            }, "Play", "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
        }

        private static bool ColonyReady()
        {
            if (Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting)
                return false;
            var map = Find.CurrentMap;
            return map != null && map.mapPawns != null && map.mapPawns.FreeColonistsSpawnedCount > 0;
        }

        public override bool Poll()
        {
            switch (stage)
            {
                case Stage.Colony:
                    if (!ColonyReady())
                        return false;
                    AfterColony();
                    if (!Mp.Host("Harness", multifaction, asyncTime, timeControl))
                        throw new InvalidOperationException("HostProgrammatically returned false");
                    stage = Stage.Hosting;
                    return false;

                case Stage.Hosting:
                    if (!Mp.Hosting() || LongEventHandler.AnyEventNowOrWaiting)
                        return false;
                    save.Queue();
                    stage = Stage.Saving;
                    return false;

                case Stage.Saving:
                    if (!save.Ran)
                        return false;
                    save.CopyTo(outPath);
                    stage = Stage.Done;
                    return true;

                default:
                    return true;
            }
        }
    }

    /// <summary>The save of a seed: one long event that runs Mp.SaveReplay under MpSaving. The seed and save-replay
    /// verbs use it.</summary>
    internal sealed class SaveJob
    {
        private bool queued;
        private string savedPath;
        private Exception error;

        public bool Ran { get; private set; }

        public void Queue()
        {
            if (queued)
                return;
            queued = true;
            LongEventHandler.QueueLongEvent(() =>
            {
                try
                {
                    savedPath = Mp.SaveReplay("harness-seed");
                }
                catch (Exception e)
                {
                    error = e;
                }
                Ran = true;
            }, "MpSaving", false, null);
        }

        /// <summary>Throws the save's failure, else copies the saved zip to outPath.</summary>
        public void CopyTo(string outPath)
        {
            if (error != null)
                throw new InvalidOperationException(error.Message, error);
            var folder = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            File.Copy(savedPath, outPath, true);
        }
    }

    /// <summary>host zip port debug: hosts a replay zip on 127.0.0.1:port with fixed settings (G64). Finished when the
    /// local server runs and the host's client plays.</summary>
    internal sealed class HostVerb : Verb
    {
        private readonly PlanRunner runner;
        private int port;

        public HostVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 300f;

        public override void Begin(IReadOnlyList<string> args)
        {
            var zip = args[0];
            if (!File.Exists(zip))
                throw new InvalidOperationException("no replay zip at " + zip);
            port = VerbArgs.Int("port", args[1]);
            var debug = VerbArgs.Bool("debug", args[2]);
            if (!PlanRunner.AtMenu())
                throw new InvalidOperationException("host needs the main menu, state is " + Current.ProgramState);
            var refusal = Mp.HostReplay(zip, port, debug);
            if (refusal != null)
                throw new InvalidOperationException(refusal);
        }

        public override bool Poll()
        {
            if (!Mp.Hosting() || !Mp.Playing())
                return false;
            runner.Events.Write("hosting", ("port", port.ToString(CultureInfo.InvariantCulture)));
            return true;
        }
    }

    /// <summary>save-replay outZip: saves the running game as a replay zip in the long event of the seed verb's save
    /// and copies it to outZip.</summary>
    internal sealed class SaveReplayVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly SaveJob save = new SaveJob();
        private string outPath;

        public SaveReplayVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("save-replay needs a playing client, state is " + Mp.ClientState());
            outPath = args[0];
            save.Queue();
        }

        public override bool Poll()
        {
            if (!save.Ran)
                return false;
            save.CopyTo(outPath);
            runner.Events.Write("saved", ("zip", outPath));
            return true;
        }
    }

    /// <summary>devmode 0|1: writes the field the Options checkbox sets. Prefs.Apply is not called, because it sets the
    /// resolution again (G65).</summary>
    internal sealed class DevModeVerb : Verb
    {
        private readonly PlanRunner runner;

        public DevModeVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var on = VerbArgs.Bool("value", args[0]);
            Prefs.data.devMode = on;
            runner.Events.Write("devmode", ("value", on ? "1" : "0"));
        }
    }

    internal sealed class JoinFactionVerb : Verb
    {
        private int factionId;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("join-faction needs a playing client, state is " + Mp.ClientState());
            factionId = VerbArgs.Int("faction id", args[0]);
            Mp.JoinFaction(factionId);
        }

        public override bool Poll() => Mp.MyFactionId() == factionId;
    }

    internal sealed class RejoinVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("rejoin needs a playing client, state is " + Mp.ClientState());
            Mp.Rejoin();
        }
    }

    internal sealed class JoinPointVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("joinpoint needs a playing client, state is " + Mp.ClientState());
            Mp.RequestJoinPoint();
        }
    }

    /// <summary>stall s: blocks the Unity main thread for s seconds (1 to 59), so the game neither ticks nor sends.
    /// The transport threads keep answering pings, so the server sees a slow player and no leave. The event is
    /// written and flushed before the sleep, so the orchestrator can act on it during the stall.</summary>
    internal sealed class StallVerb : Verb
    {
        private readonly PlanRunner runner;

        public StallVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("stall needs a playing client, state is " + Mp.ClientState());
            var seconds = VerbArgs.Int("seconds", args[0]);
            if (seconds < 1 || seconds > 59)
                throw new ArgumentException("stall seconds '" + args[0] + "' is not 1 to 59");
            runner.Events.Write("stall", ("seconds", seconds.ToString(CultureInfo.InvariantCulture)),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            runner.Events.Flush();
            System.Threading.Thread.Sleep(seconds * 1000);
        }
    }

    /// <summary>world-view on|off|nomap: switches the world map view as the world button does, which sends the server's
    /// world travel request. A server with map streaming off ignores that request and logs one line for it (at most
    /// one a minute), so no join point is written. With map streaming on, the server writes a `world view` join point
    /// when none was written within `travelSaveMinSeconds` (300 s) before it. nomap turns the world view on and then
    /// leaves no current map (Mp.SetNoMap), so a synced action that reads Find.CurrentMap reads null on this PC: the
    /// Add Game Condition debug action then adds to the world (world-condition). off after nomap leaves the world view
    /// on, as a game with no current map shows the world.</summary>
    internal sealed class WorldViewVerb : Verb
    {
        private readonly PlanRunner runner;

        public WorldViewVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.ClientPlaying())
                throw new InvalidOperationException("world-view needs a playing client, state is " + Mp.ClientState());
            runner.Events.Write("worldview", ("mode", args[0]),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            runner.Events.Flush();
            if (args[0] == "nomap")
                Mp.SetNoMap();
            else
                Mp.SetWorldView(args[0] == "on");
        }
    }

    /// <summary>throttle ms seconds: sleeps ms milliseconds in every Update for the next seconds of real time, so the
    /// client runs slow without blocking its transport threads. The verb finishes at once; the watcher ends itself.</summary>
    internal sealed class ThrottleVerb : Verb
    {
        private readonly PlanRunner runner;

        public ThrottleVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.ClientPlaying())
                throw new InvalidOperationException("throttle needs a playing client, state is " + Mp.ClientState());
            var ms = VerbArgs.Int("ms", args[0]);
            if (ms < 1 || ms > 500)
                throw new ArgumentException("throttle ms '" + args[0] + "' is not 1 to 500");
            var seconds = VerbArgs.Int("seconds", args[1]);
            if (seconds < 1 || seconds > 3600)
                throw new ArgumentException("throttle seconds '" + args[1] + "' is not 1 to 3600");
            runner.Events.Write("throttle", ("ms", ms.ToString(CultureInfo.InvariantCulture)),
                ("seconds", seconds.ToString(CultureInfo.InvariantCulture)),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            runner.Events.Flush();
            var go = new UnityEngine.GameObject("HarnessThrottle");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<ThrottleWatcher>().Init(runner, ms, UnityEngine.Time.realtimeSinceStartupAsDouble + seconds);
        }
    }

    internal sealed class ThrottleWatcher : UnityEngine.MonoBehaviour
    {
        private PlanRunner runner;
        private int ms;
        private double until;

        public void Init(PlanRunner runner, int ms, double until)
        {
            this.runner = runner;
            this.ms = ms;
            this.until = until;
        }

        private void Update()
        {
            if (UnityEngine.Time.realtimeSinceStartupAsDouble >= until)
            {
                try
                {
                    runner.Events.Write("throttled", ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
                    runner.Events.Flush();
                }
                finally
                {
                    Destroy(gameObject);
                }
                return;
            }
            System.Threading.Thread.Sleep(ms);
        }
    }

    /// <summary>quit-save: asks the menu's own quit to main menu, which runs the client's quit save when its
    /// saveOnQuit setting says so. It finishes once no flow runs and the game is at the entry state. The flow's own
    /// limits (10, 120 and 120 s) add up below the verb's 300 s. `quit-save anyway` also presses the leave list's Leave anyway on a
    /// windowed instance (a batch instance does it without the argument), for a role that quits with a caravan out.</summary>
    internal sealed class QuitSaveVerb : Verb
    {
        private readonly PlanRunner runner;
        private bool begun;

        public QuitSaveVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 300f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.ClientPlaying())
                throw new InvalidOperationException("quit-save needs a playing client, state is " + Mp.ClientState());
            LeaveEvents.PressWhenWindowed = args.Count == 1 && args[0] == LeaveCheckLine.AnywayArgument;
            runner.Events.Write("quit-save", ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            runner.Events.Flush();
            Mp.BeginQuitSave();
            begun = true;
        }

        public override bool Poll() =>
            begun && !Mp.QuitSaveRunning() && Current.ProgramState == ProgramState.Entry;
    }

    /// <summary>chat text...: joins its arguments with one space and sends the text as the claim reporter sends its
    /// chat. It finishes at once.</summary>
    internal sealed class ChatVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.ClientPlaying())
                throw new InvalidOperationException("chat needs a playing client, state is " + Mp.ClientState());
            Mp.SendChat(string.Join(" ", args));
        }
    }

    /// <summary>Calls the debug action that bumps the world randState and adds a stack trace entry.</summary>
    internal sealed class FaultTraceVerb : Verb
    {
        private readonly PlanRunner runner;

        public FaultTraceVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("fault-trace needs a playing client, state is " + Mp.ClientState());
            var before = Mp.WorldRandState();
            Mp.TriggerDesync();
            runner.Events.Write("fault", ("verb", "fault-trace"), ("field", "world.randState"),
                ("before", before.ToString(CultureInfo.InvariantCulture)),
                ("after", Mp.WorldRandState().ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Moves the world randState by 2^32 and leaves the stack trace table alone, so the client hash
    /// differs and no trace entry exists.</summary>
    internal sealed class FaultCountVerb : Verb
    {
        private readonly PlanRunner runner;

        public FaultCountVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("fault-count needs a playing client, state is " + Mp.ClientState());
            Apply(runner);
        }

        /// <summary>The timer of the last fault this process applied, or -1.</summary>
        internal static int LastTimer = -1;

        // The fault itself. It writes the timer the fault was applied at: a heal row's fault is relative to B's join, and
        // the oracle reads the timer from the event.
        internal static void Apply(PlanRunner runner)
        {
            var before = Mp.WorldRandState();
            Mp.SetWorldRandState(before + (1UL << 32));
            LastTimer = Mp.Timer();
            runner.Events.Write("fault", ("verb", "fault-count"), ("field", "world.randState"),
                ("timer", LastTimer.ToString(CultureInfo.InvariantCulture)),
                ("before", before.ToString(CultureInfo.InvariantCulture)),
                ("after", Mp.WorldRandState().ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>fault-count-later timers: the fault-count fault again, once the timer is `timers` past the timer of the first
    /// fault this process applied. A `timer +=` step counts from the step before it, and the speed steps between two faults
    /// would move it, so the second fault of fault-heal-twice is timed from the first fault, which is timed from B's join
    /// (rig round 1, B4). Throws when no fault came first.</summary>
    internal sealed class FaultCountLaterVerb : Verb
    {
        private readonly PlanRunner runner;
        private int target;

        public FaultCountLaterVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 600f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("fault-count-later needs a playing client, state is " + Mp.ClientState());
            if (FaultCountVerb.LastTimer < 0)
                throw new InvalidOperationException("fault-count-later needs a fault-count before it");
            target = FaultCountVerb.LastTimer + VerbArgs.Int("distance", args[0]);
        }

        public override bool Poll()
        {
            if (Mp.Timer() < target)
                return false;
            FaultCountVerb.Apply(runner);
            return true;
        }
    }

    /// <summary>Raises one item stack by one: a fault that only the digest's level 1 and the sync check can see.
    /// It needs a game with a client and does not need a playing one, because a tick step may fire during a catch-up,
    /// and it never reads Find.CurrentMap, which a multifaction joiner can lack during its catch-up. It draws nothing.
    /// </summary>
    internal sealed class FaultStateVerb : Verb
    {
        private readonly PlanRunner runner;

        public FaultStateVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.HasClient() || Current.Game == null)
                throw new InvalidOperationException("fault-state needs a game with a client, state is " + Mp.ClientState());
            var maps = Find.Maps.OrderBy(m => m.uniqueID).ToList();

            Thing target = null;
            Map targetMap = null;
            if (args.Count > 0)
            {
                var id = VerbArgs.Int("thing id", args[0]);
                foreach (var map in maps)
                {
                    target = map.listerThings.AllThings.FirstOrDefault(t => t.thingIDNumber == id);
                    if (target != null)
                    {
                        targetMap = map;
                        break;
                    }
                }
                if (target == null)
                    throw new InvalidOperationException("no thing " + id);
            }
            else
            {
                foreach (var map in maps)
                {
                    target = map.listerThings.AllThings
                        .Where(t => t.thingIDNumber >= 0 && t.def.category == ThingCategory.Item &&
                                    t.def.stackLimit > 1 && t.stackCount < t.def.stackLimit)
                        .OrderBy(t => t.thingIDNumber).FirstOrDefault();
                    if (target != null)
                    {
                        targetMap = map;
                        break;
                    }
                }
                if (target == null)
                    throw new InvalidOperationException("no item stack below its limit on any map");
            }

            var before = target.stackCount;
            target.stackCount = before + 1;
            runner.Events.Write("fault", ("verb", "fault-state"),
                ("field", "thing." + target.thingIDNumber.ToString(CultureInfo.InvariantCulture) + ".stackCount"),
                ("before", before.ToString(CultureInfo.InvariantCulture)),
                ("after", target.stackCount.ToString(CultureInfo.InvariantCulture)),
                ("map", targetMap.uniqueID.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>select-tile min max: selects the first valid settlement tile between min and max tiles from the
    /// tile of the map with the lowest id (G48), skipping a tile whose map has no room for a yard (Mountainous or
    /// Impassable hilliness, or the Mountain mutator; YardTile). It draws no random number and fills no traversal
    /// cache.</summary>
    internal sealed class SelectTileVerb : Verb
    {
        private readonly PlanRunner runner;

        public SelectTileVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var min = VerbArgs.Int("min", args[0]);
            var max = VerbArgs.Int("max", args[1]);
            var map = Find.Maps.OrderBy(m => m.uniqueID).FirstOrDefault();
            if (map == null)
                throw new InvalidOperationException("select-tile needs a map");
            var grid = Find.WorldGrid;
            var reference = map.Tile;
            for (var tile = 0; tile < grid.TilesCount; tile++)
            {
                // The band test is cheap and the validity test scans the world objects, so the band goes first.
                var distance = grid.ApproxDistanceInTiles(tile, reference);
                if (distance < min || distance > max)
                    continue;
                if (!TileFinder.IsValidTileForNewSettlement(tile))
                    continue;
                // A mountain map has no room for the yards of a run (A141, econ-seed-b on tile 373).
                var info = grid[tile];
                if (!YardTile.Suits(info.hilliness.ToString(), info.Mutators.Select(m => m.defName)))
                    continue;
                runner.ChosenTile = tile;
                Find.WorldInterface.SelectedTile = tile;
                runner.Events.Write("tile", ("id", tile.ToString(CultureInfo.InvariantCulture)),
                    ("distance", distance.ToString("0.0", CultureInfo.InvariantCulture)),
                    ("from", map.uniqueID.ToString(CultureInfo.InvariantCulture)));
                return;
            }
            throw new InvalidOperationException("no valid tile " + min + " to " + max + " tiles from map " +
                                                map.uniqueID);
        }
    }

    /// <summary>create-faction name [Def:count] [options]: makes a faction and its map the way the sidebar does, as a
    /// spectator. The item, when given, joins the first starting pawn's possessions before the pawns page moves on, so
    /// it travels in the synced CreateFaction command and every client drops the same pods (ledger ruling A93 c). The
    /// options are those of CreateFactionArgs: the scenario of the Create Faction tab (Crashlanded when absent), the
    /// preset and the structure of the ideoligion page, and a scenario whose pages open and are cancelled
    /// CreateFactionArgs.CancelWaitTicks timer ticks before the creation.</summary>
    internal sealed class CreateFactionVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly HashSet<Window> knownDialogs = new HashSet<Window>();
        private readonly HashSet<Window> answered = new HashSet<Window>();
        private int spectatorId;
        private CreateFactionArgs parsed;
        private ThingDef item;
        private int count;
        private ScenarioDef scenario;
        private IdeoPresetDef preset;
        private MemeDef structure;
        private int createAt = -1;
        private bool started;

        public CreateFactionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 300f;

        private static ScenarioDef ScenarioNamed(string name)
        {
            var def = DefDatabase<ScenarioDef>.GetNamedSilentFail(name);
            if (def == null)
                throw new ArgumentException("no scenario def " + name);
            return def;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            parsed = CreateFactionArgs.Parse(args);
            var name = parsed.Name;
            if (!Mp.Playing())
                throw new InvalidOperationException("create-faction needs a playing client, state is " + Mp.ClientState());
            if (!Mp.Multifaction())
                throw new InvalidOperationException("create-faction needs a multifaction game");
            spectatorId = Mp.SpectatorFactionId();
            if (Mp.MyFactionId() != spectatorId)
                throw new InvalidOperationException("create-faction needs a spectator; the player is in faction " +
                                                    Mp.MyFactionId());
            var tile = runner.ChosenTile;
            if (tile < 0)
                throw new InvalidOperationException("create-faction needs a chosen tile: run select-tile first");
            var reason = new StringBuilder();
            if (!TileFinder.IsValidTileForNewSettlement(tile, reason))
                throw new InvalidOperationException(reason.ToString());
            if (Find.FactionManager.AllFactions.Any(f => f.Name == name))
                throw new InvalidOperationException("the faction name " + name + " is taken");
            foreach (var window in Find.WindowStack.Windows)
                if (window is Dialog_MessageBox)
                    knownDialogs.Add(window);
            if (parsed.Item != null)
            {
                var (def, n) = ColonyFood.ParseStartingItem(parsed.Item);
                item = PodArgs.ThingDefNamed(def);
                count = n;
            }
            scenario = parsed.Scenario == null ? ScenarioDefOf.Crashlanded : ScenarioNamed(parsed.Scenario);
            if (parsed.Ideo != null)
            {
                preset = DefDatabase<IdeoPresetDef>.GetNamedSilentFail(parsed.Ideo);
                if (preset == null)
                    throw new ArgumentException("no ideoligion preset " + parsed.Ideo);
            }
            if (parsed.Structure != null && parsed.Structure != CreateFactionArgs.RandomStructure)
            {
                structure = DefDatabase<MemeDef>.GetNamedSilentFail(parsed.Structure);
                if (structure == null || structure.category != MemeCategory.Structure)
                    throw new ArgumentException("no structure meme " + parsed.Structure);
            }
            if (parsed.CancelFirst != null)
            {
                var look = ScenarioNamed(parsed.CancelFirst);
                Find.WorldInterface.SelectedTile = tile;
                var closed = Mp.OpenAndCancelCreationPages(name, look);
                createAt = Mp.Timer() + CreateFactionArgs.CancelWaitTicks;
                runner.Events.Write("pages-cancelled", ("scenario", look.defName),
                    ("closed", closed.ToString(CultureInfo.InvariantCulture)),
                    ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
                return;
            }
            Start();
        }

        private void Start()
        {
            started = true;
            Find.WorldInterface.SelectedTile = runner.ChosenTile;
            var refusal = Mp.StartCreateFaction(parsed.Name, scenario, preset, structure, parsed.MapSizeOrDefault, item,
                count);
            if (refusal != null)
                throw new InvalidOperationException(refusal);
        }

        public override bool Poll()
        {
            if (!started)
            {
                if (!Mp.Playing() || Mp.Timer() < createAt)
                    return false;
                if (Find.FactionManager.AllFactions.Any(f => f.Name == parsed.Name))
                    throw new InvalidOperationException("the faction name " + parsed.Name + " is taken");
                Start();
                return false;
            }

            // The work-type confirmation of Page_ConfigureStartingPawns.DoNext: its first button, once.
            foreach (var window in Find.WindowStack.Windows.ToList())
            {
                if (window is Dialog_MessageBox box && !knownDialogs.Contains(box) && answered.Add(box))
                {
                    box.buttonAAction?.Invoke();
                    box.Close();
                }
            }
            var factionId = Mp.MyFactionId();
            if (factionId == spectatorId)
                return false;
            var faction = Mp.FactionById(factionId);
            if (faction == null || !faction.IsPlayer || LongEventHandler.AnyEventNowOrWaiting)
                return false;
            var colony = Find.Maps.Where(m => m.ParentFaction == faction).OrderBy(m => m.uniqueID).FirstOrDefault();
            if (colony == null)
                return false;
            runner.ColonyMapId = colony.uniqueID;
            runner.Events.Write("colony", ("faction", factionId.ToString(CultureInfo.InvariantCulture)),
                ("map", colony.uniqueID.ToString(CultureInfo.InvariantCulture)),
                ("tile", colony.Tile.tileId.ToString(CultureInfo.InvariantCulture)),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            return true;
        }
    }

    /// <summary>replay zip ticks speed [digestPath]: loads a replay zip at the menu, simulates its log, then
    /// simulates <c>ticks</c> more timer ticks at the given speed (G48). The tick hook writes the digest for every
    /// tick. A <c>ticks</c> that would run the timer past int.MaxValue fails the step.</summary>
    internal sealed class ReplayVerb : Verb
    {
        private enum Stage { Menu, Log, After }

        private readonly PlanRunner runner;
        private Stage stage = Stage.Menu;
        private string zip;
        private string digestPath;
        private int ticks;
        private int speed;
        private int end;
        private bool logEnded;
        private bool done;

        public ReplayVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 1800f;

        public override void Begin(IReadOnlyList<string> args)
        {
            zip = args[0];
            if (!File.Exists(zip))
                throw new InvalidOperationException("no replay zip at " + zip);
            ticks = int.Parse(args[1], CultureInfo.InvariantCulture);
            speed = int.Parse(args[2], CultureInfo.InvariantCulture);
            if (args.Count > 3)
            {
                digestPath = args[3];
                if (runner.Digest == null)
                    throw new InvalidOperationException("a digest file needs the digest header");
            }
            if (Current.ProgramState != ProgramState.Entry)
                GenScene.GoToMainMenu();
        }

        public override bool Poll()
        {
            switch (stage)
            {
                case Stage.Menu:
                    if (!PlanRunner.AtMenu())
                        return false;
                    // Lines the first digest file could not take stay with its path (G50). A first file that stays
                    // unwritable therefore blocks the second one too.
                    if (digestPath != null)
                        runner.Digest.SwitchTo(digestPath);
                    // The callback only records the end: CheckFinishSimulating clears the simulation right after
                    // onFinish, so one set inside it would be lost.
                    Mp.LoadReplay(zip, () => logEnded = true);
                    stage = Stage.Log;
                    return false;
                case Stage.Log:
                    if (!logEnded)
                        return false;
                    var logEnd = Mp.ReplayLogEnd();
                    if (ticks > int.MaxValue - logEnd)
                        throw new InvalidOperationException("replay: " + ticks + " ticks after the log's end " + logEnd
                            + " pass the largest timer");
                    end = logEnd + ticks;
                    runner.Events.Write("replay", ("logEnd", logEnd.ToString(CultureInfo.InvariantCulture)),
                        ("end", end.ToString(CultureInfo.InvariantCulture)),
                        ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
                    Mp.SetAllSpeeds(speed);
                    Mp.SimulateTo(end, () => done = true);
                    stage = Stage.After;
                    return false;
                default:
                    return done && !Mp.Simulating() && Mp.Timer() >= end;
            }
        }
    }

    /// <summary>savehash [xml]: the canonical save of the tick just done, hashed on a background thread (G60).</summary>
    internal sealed class SaveHashVerb : Verb
    {
        private readonly PlanRunner runner;

        public SaveHashVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            CanonicalSave.Take(runner, TickStepClock.Timer(runner, "savehash"), "", args.Count > 0);
        }
    }

    /// <summary>reload: SaveLoad.SaveAndReload, the join point's save and reload (G48).</summary>
    internal sealed class ReloadVerb : Verb
    {
        private readonly PlanRunner runner;

        public ReloadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var tick = TickStepClock.Timer(runner, "reload");
            Mp.SaveAndReload();
            runner.Events.Write("reload", ("tick", tick.ToString()));
        }
    }

    /// <summary>roundtrip [xml]: a save, a reload and a second save in one long event, so the second save comes before
    /// the tick that LoadPatch queues with ExecuteWhenFinished (deviation 13).</summary>
    internal sealed class RoundTripVerb : Verb
    {
        private readonly PlanRunner runner;

        public RoundTripVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var tick = TickStepClock.Timer(runner, "roundtrip");
            var xml = args.Count > 0;
            CanonicalSave.Take(runner, tick, SaveFiles.Before, xml);
            Mp.SaveAndReload();
            CanonicalSave.Take(runner, tick, SaveFiles.After, xml);
            runner.Events.Write("roundtrip", ("tick", tick.ToString()),
                ("before", SaveFiles.Sha(tick, SaveFiles.Before)), ("after", SaveFiles.Sha(tick, SaveFiles.After)));
        }
    }

    internal static class TickStepClock
    {
        /// <summary>The timer N of the tick step that runs, or a failure for a verb called outside one.</summary>
        public static int Timer(PlanRunner runner, string verb)
        {
            if (runner.TickStepTimer < 0)
                throw new InvalidOperationException(verb + " runs only at tick == N");
            return runner.TickStepTimer;
        }
    }
}
