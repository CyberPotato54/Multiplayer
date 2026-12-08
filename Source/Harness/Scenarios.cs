using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// Create: the options of B's create-faction step in second-colony (design-sync 2.7); its name is ignored.
public sealed record ScenarioOptions(string Scenario, SeedInfo Seed, string RunDir, int Ticks = 18000, int Speed = 3,
    StandaloneDesyncCheck Mode = StandaloneDesyncCheck.Report, int Port = 30512, bool Password = false,
    int Sample = 600, bool Digest = true, string OutSeed = "two-colony", int Checkpoints = 0, string? DevMode = null,
    SeedFacts? Facts = null, bool DebugMode = false, LaunchMode ModeA = LaunchMode.Batch,
    SoloOptions? Solo = null, CreateFactionArgs? Create = null);

public abstract record RigAction;

public sealed record ConsoleAt(int Tick, string Command) : RigAction;

/// Restarts the server once every role marked Mark. AfterJoinPoint: the plan sent a console join point (JoinPointBeforeRejoin), so the
/// stop first waits for "Join point completed" (a stop before it aborts the join point and the replay would start at the seed), within
/// the phase limit; with none the restart goes on and the verdict is `inconclusive joinpoint-order`.
public sealed record RestartServerAfterMark(string Mark, bool AfterJoinPoint = false) : RigAction;

/// Restarts Role's instance with Plan after its process exited after done. A role's restarts run in list order, one
/// per exit. DelaySeconds runs from the latest event the restart needs (RestartDue): the role's own exit and, when
/// AfterExitOf or AfterPlayingOf names the other role, that role's later exit or playing event.
public sealed record RestartInstanceAfterQuit(string Role, Plan Plan, int DelaySeconds = 0, string? AfterExitOf = null,
    string? AfterPlayingOf = null) : RigAction;

/// Restarts the server in the gap that starts when every role's process has exited after done; gaps count from 1.
/// No reconnect signal goes out. Kill ends the server process through its handle instead of a stop, and only when
/// KillSafe allows it.
public sealed record RestartServerInGap(int Gap, bool Kill = false) : RigAction;

/// Sends a console command once, DelaySeconds after the rig first read an event named Event from Role. It cannot be
/// keyed on `beat` or `window`: the rig handles those two before it records an event's first read. A send that throws
/// is not retried, as with ConsoleAt.
public sealed record ConsoleAfterEvent(string Role, string Event, int DelaySeconds, string Command) : RigAction;

/// Stands for the operator's settings change at a mark (plan U, dlc-unsafe-reload): once every role holds the mark, the
/// rig writes the server's settings.toml again with allowUnsafeActions set to AllowUnsafeActions and sends `reload` to
/// the console, the command `mpctl reload` sends on a Linux server. It runs once; a send that throws is not retried.
public sealed record ReloadSettingsAfterMark(string Mark, bool AllowUnsafeActions) : RigAction;

/// The seed a passing run writes: its name and the seed it grew from.
public sealed record SeedOutput(string Name, string From);

public sealed record ScenarioPlan(string Name, int EndTick, Plan PlanA, Plan PlanB, ServerSettingsSpec Settings,
    IReadOnlyList<RigAction> Actions, RigTimings? Timings = null, SeedOutput? Output = null,
    string ClientSaveOnQuit = "Never", IReadOnlyDictionary<string, IReadOnlyList<int>>? OwnMaps = null,
    IReadOnlyList<HeldHash>? HeldHashes = null, IReadOnlyList<int>? CheckpointTicks = null,
    IReadOnlyList<LinkExpect>? LinkExpects = null, LinkSeriesExpects? LinkSeries = null,
    IReadOnlyList<string>? AbsentServerLines = null, HealKind Heal = HealKind.None,
    FactionListExpect? FactionList = null, bool ViewerAgree = false, bool JoinPointBeforeRejoin = false, int ViewRestores = 0);

/// The scenarios of the first slices (spec section 3.3) as two plans, server settings and rig actions.
public static class Scenarios
{
    public static readonly IReadOnlyList<string> Names =
        new[]
        {
            "pair-run", "fault-trace", "fault-count", "fault-heal", "fault-heal-twice", "joinpoint", "autosave", "rejoin", "restart", "fault-state", "aa",
            "hook-one-sided",
            "second-colony", "lag-stall", "lag-joinpoint", "held-reload",
            "stock-view", "cable-first-use", "raid-delay",
            "offline-hold", "hold-refuse-restart", "solo-cycles", "pair-speeds", "pair-churn", "pair-lag", "pair-long",
            "presence", "presence-rejoin", "presence-restart", "presence-late"
        };

    /// The scenarios of the solo sessions plan: they run with the solo settings (SS5) on a seed with async time,
    /// multifaction and two colonies.
    public static readonly IReadOnlyList<string> SoloNames =
        new[] { "offline-hold", "hold-refuse-restart", "solo-cycles", "pair-speeds", "pair-churn", "pair-lag", "pair-long" };

    /// The Paused limit of the heal rows, in seconds. The rule ends a run when the last reference opinion stands for this
    /// long while the clock moves and every role plays; during a heal reload B's windows are not compared, so the opinion
    /// stands. Rig round 2, run B4r: B joined at tick 5030, the join point was at 8630, no reference opinion came after
    /// 8641 and the reload on the slower rig took over the default 60 s, so the run ended Paused. The Hang rule still
    /// catches a stopped clock at its own limit. RigTimings.Scaled and phaseScale are not touched.
    public const int HealPausedSeconds = 240;

    private static readonly RigTimings HealTimings =
        RigTimings.Default with { Paused = TimeSpan.FromSeconds(HealPausedSeconds) };

    /// The B faction name of second-colony's create-faction step.
    public const string ColonyBName = "HarnessColonyB";

    /// The building whose first spawn in a process runs CompCableConnection's class constructor (audit R21, row D5).
    public const string CableBuilding = "Electroharvester";

    /// The ticks a run of the scenario plays when --ticks is not given (G57).
    public static int DefaultTicks(string scenario) => VisitScenarios.Names.Contains(scenario)
        ? VisitScenarios.DefaultTicks(scenario)
        : ExchangeScenarios.Names.Contains(scenario)
        ? ExchangeScenarios.DefaultTicks(scenario)
        : WorldNewsScenarios.Names.Contains(scenario)
        ? WorldNewsScenarios.DefaultTicks(scenario)
        : DlcScenarios.Names.Contains(scenario)
        ? DlcScenarios.DefaultTicks(scenario)
        : GameStateScenarios.Names.Contains(scenario)
        ? GameStateScenarios.DefaultTicks(scenario)
        : RowsAScenarios.Names.Contains(scenario)
        ? RowsAScenarios.DefaultTicks(scenario)
        : ColonyDifficultyScenarios.Names.Contains(scenario)
        ? ColonyDifficultyScenarios.DefaultTicks(scenario)
        : SitterScenarios.Names.Contains(scenario)
        ? SitterScenarios.DefaultTicks(scenario)
        : MapGenDialsScenarios.Names.Contains(scenario)
        ? MapGenDialsScenarios.DefaultTicks(scenario)
        : DlcRowsScenarios.Names.Contains(scenario)
        ? DlcRowsScenarios.DefaultTicks(scenario)
        : scenario switch
        {
            "second-colony" or "cable-first-use" or "raid-delay" => 9000,
            "held-reload" => 6000,
            "hold-refuse-restart" => 24000,
            // fault-heal-twice: both faults count from B's join, which can be about 5,000 timers late on a slow rig, and the
            // second needs room for the cap decision and the compared ticks after it (rig round 1, B4).
            "fault-heal-twice" => 24000,
            "pair-churn" => 26000,
            "pair-long" => 240000,
            "solo-cycles" => new SoloOptions().Ticks,
            _ => 18000
        };

    /// The --checkpoints K a run uses when the flag is not given: pair-long compares a save hash every 30,000 ticks
    /// (P7 measures "checkpoints equal" and the checkpoint part of M9; Night 1 row 17 ran without and measured
    /// neither). Every other scenario takes none unless the flag asks.
    public static int DefaultCheckpoints(string scenario) => scenario == "pair-long" ? 30000 : 0;

    /// Every scenario a rig run takes: the scenarios of the first slices, the economy scenarios and the visit link's.
    public static IReadOnlyList<string> AllNames =>
        Names.Concat(ExchangeScenarios.Names).Concat(VisitScenarios.Names).Concat(WorldNewsScenarios.Names)
            .Concat(DlcScenarios.Names).Concat(GameStateScenarios.Names).Concat(RowsAScenarios.Names)

            .Concat(ColonyDifficultyScenarios.Names).Concat(SitterScenarios.Names).Concat(DlcRowsScenarios.Names).Concat(MapGenDialsScenarios.Names).ToList();

    /// Scenarios that build with god mode or the debug tools need the server's debug mode (`--debugmode`): three of
    /// the economy scenarios, every visit link scenario and cable-first-use.
    public static bool NeedsDebugMode(string scenario) =>
        ExchangeScenarios.NeedsDebugMode(scenario) || VisitScenarios.NeedsDebugMode(scenario) ||
        WorldNewsScenarios.NeedsDebugMode(scenario) || DlcScenarios.NeedsDebugMode(scenario) ||
        GameStateScenarios.NeedsDebugMode(scenario) || RowsAScenarios.NeedsDebugMode(scenario) ||
        ColonyDifficultyScenarios.NeedsDebugMode(scenario) || SitterScenarios.NeedsDebugMode(scenario) ||
        DlcRowsScenarios.NeedsDebugMode(scenario) || MapGenDialsScenarios.NeedsDebugMode(scenario) ||
        scenario is "cable-first-use";

    /// G66: the planned minutes of a rig scenario. Both instances generate a 250 by 250 map in second-colony while the
    /// clock waits (deviation 16).
    public static int PlannedMinutes(string scenario, int ticks, SoloOptions? solo = null) =>
        VisitScenarios.Names.Contains(scenario)
            ? VisitScenarios.PlannedMinutes(scenario, ticks)
            : scenario == SoloScenarios.Name
            ? SoloScenarios.PlannedMinutes(ticks, solo ?? new SoloOptions())
            : Guard.PlannedMinutes(ticks + (SeedGeneration.MakesSeed(scenario) ? SeedGeneration.JoinPointGrace : 0)) +
              (scenario is "second-colony" or "econ-seed-b" ? 3 : 0) + SoloExtraMinutes(scenario) +
              ColonyDifficultyScenarios.ExtraMinutes(scenario) + SitterScenarios.ExtraMinutes(scenario) +
              DlcRowsScenarios.ExtraMinutes(scenario) + MapGenDialsScenarios.ExtraMinutes(scenario);

    // Guard + 2 for offline-hold and pair-churn, Guard + 4 for hold-refuse-restart (a server restart and two returns),
    // Guard + 1 for the pair rows (section 5, Task 11).
    private static int SoloExtraMinutes(string scenario) => scenario switch
    {
        "offline-hold" or "pair-churn" => 2,
        "hold-refuse-restart" => 4,
        "pair-speeds" or "pair-lag" or "pair-long" => 1,
        _ => 0
    };

    /// G57: a text when the seed cannot carry the scenario, else null.
    /// `solo` is the --solo flag of an economy scenario, which then needs the solo scenarios' seed too.
    public static string? Refusal(string scenario, SeedInfo seed, bool solo = false) =>
        VisitScenarios.Refusal(scenario, seed) ?? DlcScenarios.Refusal(scenario, seed) ??
        GameStateScenarios.Refusal(scenario, seed) ?? RowsAScenarios.Refusal(scenario, seed) ??
        ColonyDifficultyScenarios.Refusal(scenario, seed) ?? SitterScenarios.Refusal(scenario, seed) ??
        DlcRowsScenarios.Refusal(scenario, seed) ?? MapGenDialsScenarios.Refusal(scenario, seed) ??
        ((SoloNames.Contains(scenario) || WorldNewsScenarios.Names.Contains(scenario)) && !HasSoloSeed(seed)
            ? $"{scenario} needs a seed with async time, multifaction and two colonies"
            : WorldNewsScenarios.Refusal(scenario, seed) is { } worldNews
                ? worldNews
            : solo && !HasSoloSeed(seed)
                ? $"{scenario} --solo needs a seed with async time, multifaction and two colonies"
                : (scenario == "second-colony" || ExchangeScenarios.Names.Contains(scenario)) && !seed.Multifaction
                    ? $"{scenario} needs a seed with multifaction"
                    : scenario is "held-reload" or "cable-first-use" && !HasTwoColonies(seed)
                        ? $"{scenario} needs a seed with two colonies"
                        : scenario == "stock-paused" && !seed.AsyncTime
                            ? "stock-paused needs a seed with async time"
                            : null);

    private static bool HasTwoColonies(SeedInfo seed) => seed.AsyncTime && seed.Colonies is { Count: >= 2 };

    // The seed of the solo scenarios: async time, multifaction and two colonies.
    private static bool HasSoloSeed(SeedInfo seed) => seed.Multifaction && HasTwoColonies(seed);

    /// The timer of fault-heal-twice's second fault, on B (the first is at 3,000). The arithmetic, at the rig's pace of about
    /// 53 ticks a second (18,000 ticks in 340 s) with slack for 30 ticks a second:
    /// - the first fault is seen at tick 3,030 to 3,090; the heal waits 10 s (DriftHealer.SettleSeconds), makes the join
    ///   point (a few seconds) and sends the reload; B loads and catches up within about 50 s, so B is playing again by about
    ///   tick 6,500 at the latest (at 30 ticks a second: tick 5,000);
    /// - the second detection can only be handled once B has rejoined and compared a window again (Forget clears its
    ///   state at the rejoin, and a player in the Reloading phase ignores a new difference), so the second fault must
    ///   come well after tick 6,500: at 11,000 there are 4,500 ticks (about 85 s) of margin, and 4,500 compared ticks for
    ///   the digest check, which asks for 3,000;
    /// - the cap decision is taken 10 s after the second detection, before the 60 s spacing of heal runs
    ///   (DriftHealer.Step checks the limit before Ready), so the cap line and its chat come about 530 ticks after the
    ///   fault, at tick 11,600 at the latest (11,300 at 30 ticks a second); the run ends at 18,000, which leaves 6,400
    ///   ticks (about 120 s, 210 s at the slow pace) of slack.
    public const int SecondFaultTimer = 11000;

    /// The tick of fault-state's fault, on B (spec 3.7).
    public const int FaultStateTick = 3000;

    /// fault-state has no oracle but the digest (spec 3.7): a run with no sampled timer after the fault would pass with
    /// the fault applied. The end mark fires once the hook has seen timer ticks - 1 (G47, G51), so the last timer the
    /// run is sure to digest is the last multiple of `sample` up to ticks - 1. A text when none lies after
    /// FaultStateTick, else null.
    public static string? FaultStateSampleRefusal(int ticks, int sample)
    {
        var sure = ticks - 1;
        if (sure <= FaultStateTick)
            return $"fault-state needs --ticks above {FaultStateTick + 1}: it needs a digested timer after its fault " +
                   $"at {FaultStateTick}";
        if (sure / sample * sample > FaultStateTick) return null;
        return $"--sample {sample} leaves no sampled timer from {FaultStateTick + 1} to {sure}: " +
               $"fault-state needs one after its fault at {FaultStateTick}";
    }

    /// A text when the seed's facts lack one the economy scenario reads, or say the beacon it uses is dark or the
    /// caravan it sends holds fewer than two pawns, else null.
    public static string? FactsRefusal(string scenario, SeedInfo seed, SeedFacts? facts) =>
        (ExchangeScenarios.MissingFact(scenario, facts) ??
         WorldNewsScenarios.MissingFact(scenario, facts) ??
         DlcScenarios.MissingFact(scenario, facts) ??
         GameStateScenarios.MissingFact(scenario, facts) ??
         RowsAScenarios.MissingFact(scenario, facts) ??
         ColonyDifficultyScenarios.MissingFact(scenario, facts) ??
         SitterScenarios.MissingFact(scenario, facts) ??
         DlcRowsScenarios.MissingFact(scenario, facts) ??
         MapGenDialsScenarios.MissingFact(scenario, facts)) is { } missing
            ? $"seed {seed.Name} has no fact {missing} (the scenario {scenario} reads it): " +
              $"run facts <run folder> {seed.Name}"
            : ExchangeScenarios.BeaconRefusal(scenario, seed, facts)
              ?? ExchangeScenarios.CaravanRefusal(scenario, seed, facts);

    /// A text when an economy scenario's frame does not fit in the ticks, else null.
    public static string? TicksRefusal(string scenario, int ticks) =>
        Math.Max(Math.Max(ExchangeScenarios.MinTicks(scenario), SoloMinTicks(scenario)),
            Math.Max(Math.Max(VisitScenarios.MinTicks(scenario), RowsAScenarios.MinTicks(scenario)),
                Math.Max(SitterScenarios.Names.Contains(scenario) ? SitterScenarios.MinTicks(scenario) : 0,
                    MapGenDialsScenarios.Names.Contains(scenario) ? MapGenDialsScenarios.MinTicks(scenario) : 0))) is var min && ticks < min
            ? $"{scenario} needs --ticks of at least {min}"
            : null;

    // The frames of the hold and pair scenarios hold marks up to their default length; pair-long only needs its first
    // checkpoint, and solo-cycles takes its length from its options.
    private static int SoloMinTicks(string scenario) => scenario switch
    {
        "offline-hold" or "pair-speeds" or "pair-lag" => 18000,
        "hold-refuse-restart" => 24000,
        "pair-churn" => 26000,
        "pair-long" => 6000,
        _ => 0
    };

    // The faction B joins: the second colony of a seed that has two, else the host faction (G58).
    private static int JoinFactionId(SeedInfo seed) =>
        seed.Colonies is { Count: >= 2 } colonies ? colonies[1].FactionId : seed.HostFactionId;

    // The scenarios that run with a waitSeconds of 20 (Plan 4, Task 16; with the default 0 nobody is skipped).
    private const string LagWaitToml = "[lag]\nwaitSeconds = 20\n";

    /// The rig scenarios that run alone also with concurrentRuns 2 (design-parallel-rig.md section 11): their checks
    /// are wall-clock bounds, which the load of a second run moves.
    public static readonly IReadOnlyList<string> ExclusiveNames = new[] { "lag-stall", "lag-joinpoint" };

    /// The seed a passing run of the scenario writes, known before its plan is built; null for one that writes none.
    /// Build(...).Output?.Name gives the same name (ScenariosTest pins it for every scenario).
    public static string? WrittenSeed(string scenario, string outSeed, SeedInfo seed) => scenario switch
    {
        "second-colony" => outSeed,
        "econ-seed-b" => ExchangeScenarios.OutputSeedName(seed),
        _ => null
    };

    // A step with the timer threshold that orders it. A step without a threshold of its own takes the one before it.
    internal sealed record Item(int Key, PlanStep Step);

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (ExchangeScenarios.Names.Contains(o.Scenario))
            return ExchangeScenarios.Build(o);
        if (VisitScenarios.Names.Contains(o.Scenario))
            return VisitScenarios.Build(o);
        if (WorldNewsScenarios.Names.Contains(o.Scenario))
            return WorldNewsScenarios.Build(o);
        if (DlcScenarios.Names.Contains(o.Scenario))
            return DlcScenarios.Build(o);
        if (GameStateScenarios.Names.Contains(o.Scenario))
            return GameStateScenarios.Build(o);
        if (RowsAScenarios.Names.Contains(o.Scenario))
            return RowsAScenarios.Build(o);
        if (ColonyDifficultyScenarios.Names.Contains(o.Scenario))
            return ColonyDifficultyScenarios.Build(o);
        if (SitterScenarios.Names.Contains(o.Scenario))
            return SitterScenarios.Build(o);
        if (MapGenDialsScenarios.Names.Contains(o.Scenario))
            return MapGenDialsScenarios.Build(o);
        if (DlcRowsScenarios.Names.Contains(o.Scenario))
            return DlcRowsScenarios.Build(o);
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown scenario '{o.Scenario}'", nameof(o));
        if (o.Scenario == SoloScenarios.Name)
            return SoloScenarios.Build(o);
        if (SoloNames.Contains(o.Scenario))
            return BuildHoldOrPair(o);
        if (Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));

        var n = o.Ticks;
        var seed = o.Seed;
        var address = $"127.0.0.1:{Num(o.Port)}";
        var actions = new List<RigAction>();
        var autosaveInterval = 0f;
        var autosaveUnit = AutosaveUnit.Days;
        string? extraToml = null;

        var aSteps = new List<Item>();
        var bSteps = new List<Item>();
        // The presence rows that return B to its colony at the join run with faction memory on, as a real player on a memory-on
        // server gets its colony back at the join. presence-late is the memory-off variant: B returns as a spectator.
        if (o.Scenario is "presence-rejoin" or "presence-restart")
            extraToml = PresenceMemoryToml;
        if (o.Scenario != "second-colony")
        {
            bSteps.AddRange(SpeedStepTimer(n / 4, 2, seed));
            bSteps.AddRange(SpeedStepTimer(n / 2, o.Speed, seed));
        }

        var endSteps = true;
        var secondColony = false;
        RigTimings? timings = null;
        SeedOutput? output = null;
        switch (o.Scenario)
        {
            case "pair-run":
                break;
            case "fault-trace":
                bSteps.Add(new Item(3000, Timer(3000, "fault-trace")));
                break;
            case "fault-count":
                bSteps.Add(new Item(3000, Timer(3000, "fault-count")));
                break;
            case "fault-heal":
                // The fault-count fault with the healer on: the server reloads B from a fresh join point (R-HEAL1). The
                // fault is 3,000 timers after B's first playing frame, not at the absolute timer 3,000: on a slow rig B
                // plays tens of seconds after A (rig round 1, B1), and an absolute fault then fires at the join.
                bSteps.Add(new Item(3000, After(3000, "fault-count")));
                timings = HealTimings;
                break;
            case "fault-heal-twice":
                // R-HEAL3: the same fault again after the heal, with one reload an hour allowed, so the server leaves
                // the second one as it is. fault-count draws once per call, so the verb runs twice. Both faults count from
                // B's first playing frame, so a slow join keeps their distance and the second comes after the heal (B4).
                bSteps.Add(new Item(3000, After(3000, "fault-count")));
                timings = HealTimings;
                // The second fault is timed from the first (fault-count-later), not with `timer +=`, which counts from the step
                // before it: the speed steps between the faults would move it past the end of a run with a slow join.
                bSteps.Add(new Item(SecondFaultTimer, When(Playing(), "fault-count-later", Num(SecondFaultTimer - 3000))));
                break;
            case "fault-state":
                bSteps.Add(new Item(FaultStateTick,
                    new PlanStep(new PlanCondition(ConditionKind.TickEquals, FaultStateTick), "fault-state",
                        Array.Empty<string>())));
                break;
            case "aa":
            case "hook-one-sided":
                break;
            case "cable-first-use":
            {
                // Row D5 (design-sync 14a): B's process runs CompCableConnection's class constructor outside the tick,
                // as a process that met a harvester before has, then A builds an Electroharvester with god mode. A
                // process that has not run the constructor draws two values from the map's random state when the
                // harvester spawns (audit R21); the digest compares the map's random state. B's hook must come before
                // the build, so it writes a check against the build's timer.
                var buildAt = n / 3;
                var mapA = seed.Colonies![0].MapId;
                bSteps.Add(new Item(0, When(Playing(), "cctor", "CompCableConnection",
                    Num(buildAt + StartShift.StartOf(o.Scenario, seed)))));
                aSteps.Add(new Item(0, When(Playing(), "god-mode", "on")));
                aSteps.Add(new Item(buildAt, Timer(buildAt, "build-free", Num(mapA), CableBuilding, "-")));
                break;
            }
            case "raid-delay":
            {
                // Row D6 (design-sync 14a): both read the raid delay static at the same tick. The ancient signal quest
                // copies it into its raid delay (audit R20), so a static that differs between the processes schedules
                // the raid at a different tick on each PC. The quest itself comes from hacking an ancient comms
                // console (its completedQuest), which no debug action generates, so the row reads the static alone.
                var readAt = n / 3;
                foreach (var list in new[] { aSteps, bSteps })
                    list.Add(new Item(readAt, Tick(readAt, "static-read", "RaidDelayTicks")));
                break;
            }
            case "second-colony":
                secondColony = true;
                timings = RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) };
                output = new SeedOutput(o.OutSeed, seed.Name);
                // The server skips a console join point when no player may issue it, which can happen while A still
                // catches up after the map generation. The second send covers that.
                actions.Add(new ConsoleAfterEvent("b", "colony", 2, "joinpoint"));
                actions.Add(new ConsoleAfterEvent("b", "colony", 45, "joinpoint"));
                break;
            case "joinpoint":
            case "stock-view":
            case "presence":
                for (var k = 1; 1800 * k < n; k++)
                    actions.Add(new ConsoleAt(1800 * k, "joinpoint"));
                break;
            case "held-reload":
                // B holds its own map paused across three console join points and then resumes it. The reload that
                // ends each join point must not tick the held map (fix/load-tick-paused), so its tick count and random
                // state stay constant from the hold to the resume while map 0 and the world keep running. The hold
                // starts after the generic speed steps at n / 4 and n / 2 and the resume comes after the last join point.
                var heldMap = seed.Colonies![1].MapId;
                var holdAt = n / 2 + 300;
                bSteps.Add(new Item(holdAt, Timer(holdAt, "speed", "0", Num(heldMap))));
                for (var k = 1; k <= 3; k++)
                    actions.Add(new ConsoleAt(holdAt + 300 * k, "joinpoint"));
                bSteps.Add(new Item(holdAt + 1200, Timer(holdAt + 1200, "speed", Num(o.Speed), Num(heldMap))));
                break;
            case "lag-stall":
                // B's game loop stops for 40 s; the wait rule skips B after 20 s and B catches up by itself.
                extraToml = LagWaitToml;
                bSteps.Add(new Item(n / 3, Timer(n / 3, "stall", "40")));
                break;
            case "lag-joinpoint":
                // A is the reference and the player the election picks (the rig starts A first). A join point is
                // issued to A one second into its stall; B returns later through a rejoin from that join point.
                extraToml = LagWaitToml;
                aSteps.Add(new Item(n / 3, Timer(n / 3, "stall", "30")));
                actions.Add(new ConsoleAfterEvent("a", "stall", 1, "joinpoint"));
                // B votes speed 2 300 ticks after the stall starts, while the join point is pending, so the join point's
                // command log holds a command.
                bSteps.AddRange(SpeedStepTimer(n / 3 + 300, 2, seed));
                bSteps.Add(new Item(2 * n / 3, Timer(2 * n / 3, "rejoin")));
                bSteps.AddRange(SpeedStepsAfterReturn(2 * n / 3, o.Speed, seed));
                break;
            case "autosave":
                autosaveInterval = 1f;
                autosaveUnit = AutosaveUnit.Minutes;
                break;
            case "rejoin":
            case "presence-rejoin":
                if (o.Scenario == "presence-rejoin")
                    bSteps.AddRange(PresenceViewSteps(seed));
                bSteps.Add(new Item(n / 3, Timer(n / 3, "rejoin")));
                // The return leaves B's time speed vote reset and the game paused (A61 b), so B sends the speed again.
                bSteps.AddRange(SpeedStepsAfterReturn(n / 3, o.Speed, seed));
                endSteps = false;
                break;
            case "restart":
            case "presence-restart":
            case "presence-late":
                if (o.Scenario is "presence-restart" or "presence-late")
                    bSteps.AddRange(PresenceViewSteps(seed));
                foreach (var list in new[] { aSteps, bSteps })
                {
                    list.Add(new Item(n / 2, Timer(n / 2, "mark", "restart")));
                    list.Add(new Item(n / 2, Event("reconnect", "connect", address)));
                    if (ReferenceEquals(list, bSteps) && seed.Multifaction)
                        list.Add(new Item(n / 2, When(Playing(), "join-faction", Num(JoinFactionId(seed)))));
                    list.AddRange(SpeedStepsAfterReturn(n / 2, o.Speed, seed));
                }

                actions.Add(new RestartServerAfterMark("restart"));
                break;
        }

        // G62: a savehash tick step at every multiple of K below the end, in every plan of both roles. second-colony
        // also reads the scenario and the ideoligions there (design-sync 2.7): the digest reads neither.
        var checkpoints = CheckpointTicks(o.Checkpoints, n);
        foreach (var t in checkpoints)
        {
            aSteps.Add(new Item(t, SaveHash(t)));
            bSteps.Add(new Item(t, SaveHash(t)));
            if (!secondColony) continue;
            foreach (var list in new[] { aSteps, bSteps })
            {
                list.Add(new Item(t, Tick(t, "scenario-read")));
                list.Add(new Item(t, Tick(t, "ideo-read")));
            }
        }

        var a = new List<PlanStep>();
        if (DevModeOn(o.DevMode, "a")) a.Add(DevModeStep());
        a.AddRange(SpeedStepPlaying(o.Speed, seed));
        if (CarriesLetterPauses(o.Scenario, seed))
            a.AddRange(ResumeSteps(seed, o.Speed));
        if (o.Scenario == "stock-view")
            a.Add(When(Playing(), "stock-open", Num(seed.HostFactionId)));
        a.AddRange(Sorted(aSteps));
        a.Add(Timer(n, "mark", "end"));
        a.Add(Event("end", "quit"));

        var b = new List<PlanStep>();
        if (DevModeOn(o.DevMode, "b")) b.Add(DevModeStep());
        if (secondColony)
        {
            // B's new map starts paused and only a speed that names it makes it tick (Task 9).
            b.Add(When(Playing(), "select-tile", "6", "12"));
            var create = (o.Create ?? new CreateFactionArgs(ColonyBName)) with { Name = ColonyBName };
            b.Add(When(Playing(), "create-faction", create.ToArgs().ToArray()));
            b.AddRange(SpeedStepPlaying(o.Speed, seed));
            b.Add(When(Playing(), "speed", Num(o.Speed), "colony"));
        }
        else if (seed.Multifaction && o.Scenario is "presence-rejoin" or "presence-restart")
        {
            // Faction memory is on: the host faction has no member, and the server refuses a non-admin's move into it ("No members;
            // an admin can use faction add", rig round 7). The rig's console puts A in at its first loop pass (an action runs only
            // after both roles play), so B enters once that has been executed.
            actions.Add(new ConsoleAt(0, "faction add HarnessA " + Num(JoinFactionId(seed))));
            b.Add(After(PresenceJoinAfter, "join-faction", Num(JoinFactionId(seed))));
        }
        else if (seed.Multifaction)
            b.Add(When(Playing(), "join-faction", Num(JoinFactionId(seed))));
        if (o.Scenario == "stock-view")
            b.Add(When(Playing(), "stock-read", Num(seed.HostFactionId), "1"));
        if (o.Scenario is "presence" or "presence-rejoin" or "presence-restart" or "presence-late")
        {
            // The presence stream (rows R-PRES1 to R-PRES3): B reads the Who is on facts and the snapshots, and reports each restore.
            b.Add(When(Playing(), "presence-read", "1"));
            b.Add(When(Playing(), "view-recall"));
        }
        // The heal rows: a reload that lands after B's speed steps leaves B paused (the speed vote is reset by the return), so
        // B carries the resume watchers of A (rig round 2, rig A: B joined at timer about 1,090). The watchers survive the
        // in-process rejoin: they sit on the runner's game object, which HarnessBoot marks DontDestroyOnLoad.
        if (BKeepsSpeed(o.Scenario, seed))
            b.AddRange(ResumeSteps(seed, o.Speed));
        b.AddRange(Sorted(bSteps));
        if (endSteps)
        {
            b.Add(Timer(n, "mark", "end"));
            b.Add(Event("end", "quit"));
        }
        else
        {
            b.Add(Timer(2 * n / 3, "quit"));
            var plan2 = new List<PlanStep>();
            if (DevModeOn(o.DevMode, "b")) plan2.Add(DevModeStep());
            if (seed.Multifaction)
                plan2.Add(When(Playing(), "join-faction", Num(JoinFactionId(seed))));
            plan2.AddRange(SpeedStepPlaying(o.Speed, seed));
            if (o.Scenario == "presence-rejoin")
            {
                // B is a new process here: the presence verbs run again, so the view after the restart is read.
                plan2.Add(When(Playing(), "presence-read", "1"));
                plan2.Add(When(Playing(), "view-recall"));
            }

            plan2.AddRange(checkpoints.Select(SaveHash));
            plan2.Add(Timer(n, "mark", "end"));
            plan2.Add(Event("end", "quit"));
            actions.Add(new RestartInstanceAfterQuit("b", MakePlan("b", o, plan2)));
        }

        var settings = new ServerSettingsSpec(o.Port, seed.Multifaction, seed.AsyncTime, o.Mode, autosaveInterval,
            autosaveUnit, o.Password ? "harness" : null, o.DebugMode, extraToml);
        // R-HEAL1: the healer on, with its hourly cap at 3 (the product default). Every other row leaves the switch to the
        // rig (Rig.WriteRunFiles writes heal = false on a Log row).
        var heal = o.Scenario switch
        {
            "fault-heal" => HealKind.Once, "fault-heal-twice" => HealKind.Twice, _ => HealKind.None
        };
        if (heal != HealKind.None)
            settings = settings with { DesyncHeal = true, HealsPerHour = heal == HealKind.Twice ? 1 : 3 };
        // The marks of a plan count from the seed's start timer (StartShift).
        return StartShift.Apply(o, new ScenarioPlan(o.Scenario, n, MakePlan("a", o, a), MakePlan("b", o, b), settings,
            actions, timings, output, Heal: heal, ViewRestores: PresenceRows.Returns(o.Scenario)));
    }

    /// The timers after B's first playing frame at which B enters the host faction on the memory-on presence rows (the console's
    /// `faction add HarnessA` goes out in the rig's first loop pass; 300 timers are several seconds at the rig's 30 to 53 a second).
    internal const int PresenceJoinAfter = 300;

    // The server settings of the presence rows that return B to its colony at the join: faction memory on.
    internal const string PresenceMemoryToml = "[identity]" + "\n" + "factions = \"Remember\"" + "\n";

    // R-PRES2 and R-PRES3: B gives the view memory something to remember before it leaves (a windowed client captures the view at
    // its leave): the camera away from the default (view-map with a cell, 40,40 is inside the smallest map and away from every map's
    // center) and one selected colonist (select-thing of the oldest human of the map, a colonist at the start).
    private static IEnumerable<Item> PresenceViewSteps(SeedInfo seed)
    {
        var map = Num(seed.MapIds.Count > 0 ? seed.MapIds[0] : 0);
        var at = PresenceRows.ViewAt;
        yield return new Item(at, Timer(at, "bind-thing", "viewer", "Human", map, "oldest"));
        yield return new Item(at, Timer(at, "view-map", map, "40,40"));
        yield return new Item(at, Timer(at, "select-thing", "$viewer"));
    }

    /// `--devmode a|b|ab` (Task 16): whether the role's plan starts with the devmode step.
    private static bool DevModeOn(string? devMode, string role) => devMode != null && devMode.Contains(role, StringComparison.Ordinal);

    private static PlanStep DevModeStep() => When(Playing(), "devmode", "1");

    /// G62: the timers of the savehash steps of a run on this seed, which are CheckpointTicks moved by the start of the
    /// seed (StartShift), united with the scenario's own checkpoint timers. PlanTimers are the plan's `CheckpointTicks`
    /// as the shifted plan holds them, so they are not moved again. The list is sorted and holds no repeat. The files
    /// the rig compares are named by these.
    public static IReadOnlyList<int> CheckpointTimers(string scenario, SeedInfo seed, int k, int end,
        IReadOnlyList<int>? planTimers = null)
    {
        var start = StartShift.StartOf(scenario, seed);
        return CheckpointTicks(k, end).Select(t => t + start).Concat(planTimers ?? []).Distinct().Order().ToList();
    }

    /// G62: K, 2K, 3K and so on below the end tick; none when K is 0.
    public static IReadOnlyList<int> CheckpointTicks(int k, int end)
    {
        var ticks = new List<int>();
        if (k <= 0) return ticks;
        for (var t = k; t < end; t += k)
            ticks.Add(t);
        return ticks;
    }

    private static PlanStep SaveHash(int tick) =>
        new(new PlanCondition(ConditionKind.TickEquals, tick), "savehash", Array.Empty<string>());

    internal static Plan MakePlan(string role, ScenarioOptions o, List<PlanStep> steps)
    {
        var eventsPath = Path.Combine(RunLayout.HarnessDir(o.RunDir, role), "events.log");
        // G57: every scenario has digests on both instances, except the monitor's oracle checks, `--no-digest`, and
        // B of hook-one-sided.
        if (!o.Digest || o.Scenario is "fault-trace" or "fault-count" || o.Scenario == "hook-one-sided" && role == "b")
            return new Plan(role, eventsPath, steps);
        var sample = o.Scenario == "aa" && role == "a" ? 1 : o.Sample;
        return new Plan(role, eventsPath, steps, Path.Combine(RunLayout.HarnessDir(o.RunDir, role), "digest.log"),
            sample);
    }

    // A stable sort by threshold, so ties keep the order the steps were added in.
    internal static IEnumerable<PlanStep> Sorted(List<Item> items) =>
        items.Select((item, index) => (item, index)).OrderBy(x => x.item.Key).ThenBy(x => x.index)
            .Select(x => x.item.Step);

    internal static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

    internal static PlanCondition Playing() => new(ConditionKind.Playing);

    internal static PlanStep When(PlanCondition c, string verb, params string[] args) => new(c, verb, args);

    internal static PlanStep Timer(int at, string verb, params string[] args) =>
        When(new PlanCondition(ConditionKind.TimerAtLeast, at), verb, args);

    /// A step `timers` after B's (or A's) first playing frame: the baseline is the timer at the first frame the runner asks
    /// a relative condition while playing (PlanRunner.ConditionHolds), so a slow join moves it with the join.
    internal static PlanStep After(int timers, string verb, params string[] args) =>
        When(new PlanCondition(ConditionKind.TimerAfter, timers), verb, args);

    internal static PlanStep Tick(int at, string verb, params string[] args) =>
        When(new PlanCondition(ConditionKind.TickEquals, at), verb, args);

    internal static PlanStep Event(string name, string verb, params string[] args) =>
        When(new PlanCondition(ConditionKind.Event, 0, name), verb, args);

    // A speed step v is "speed v" plus "speed v <map>" for each map id when the seed has async time.
    internal static IEnumerable<PlanStep> SpeedStepPlaying(int v, SeedInfo seed)
    {
        yield return When(Playing(), "speed", Num(v));
        if (seed.AsyncTime)
            foreach (var m in seed.MapIds)
                yield return When(Playing(), "speed", Num(v), Num(m));
    }

    // The resume-paused steps of role A (ledger ruling A88): a pausing letter stops a map and nothing in a plan presses
    // play again. One watcher per map of an async seed, one for the world on a seed without async time. A map named in
    // exceptMap is one the other role holds at speed 0 for a while, so the watcher for it starts later.
    internal static IEnumerable<PlanStep> ResumeSteps(SeedInfo seed, int speed, int? exceptMap = null)
    {
        if (!seed.AsyncTime)
        {
            yield return When(Playing(), "resume-paused", "world", Num(speed));
            yield break;
        }

        foreach (var m in seed.MapIds)
            if (m != exceptMap)
                yield return When(Playing(), "resume-paused", Num(m), Num(speed));
    }

    // The resume-paused step of role A in a run that makes a map (econ-seed-b makes colony B's map): the all form on an
    // async seed, which adds a watcher for each map as it opens, and the world form on a seed without async time (ledger
    // ruling A91).
    internal static IEnumerable<PlanStep> ResumeAllSteps(SeedInfo seed, int speed)
    {
        yield return seed.AsyncTime
            ? When(Playing(), "resume-paused", "all", Num(speed))
            : When(Playing(), "resume-paused", "world", Num(speed));
    }

    // Cassandra's intro threat (map tick 204,000) and raid (324,000) pause a map, and any pausing letter can come at
    // any map age. The older scenarios resume pauses when the two-colony seed is named, the seed the economy chain's
    // runs share; a run on a seed with one colony accepts the risk of a letter pause and carries no watcher.
    internal static bool CarriesLetterPauses(string scenario, SeedInfo seed) =>
        scenario is "joinpoint" or "autosave" or "fault-count" or "fault-heal" or "fault-heal-twice" or "cable-first-use" && seed.Colonies is { Count: >= 2 };

    // The heal rows give B the resume watchers on every seed: the reload of a heal can land after B's absolute speed steps, and
    // the watcher sends the plan's speed again when a map reads Paused. The documented run names no seed, so it runs on the
    // plain seed, which has no async time and no colony list: ResumeSteps gives the world watcher there and one per map on an
    // async seed. A's own watchers still follow CarriesLetterPauses (two colonies).
    public static bool BKeepsSpeed(string scenario, SeedInfo seed) =>
        scenario is "fault-heal" or "fault-heal-twice";

    // The speed steps that follow a return (a rejoin, a restart or a reconnect), ordered by the return's threshold.
    internal static IEnumerable<Item> SpeedStepsAfterReturn(int key, int v, SeedInfo seed) =>
        SpeedStepPlaying(v, seed).Select(step => new Item(key, step));

    internal static IEnumerable<Item> SpeedStepTimer(int at, int v, SeedInfo seed)
    {
        yield return new Item(at, Timer(at, "speed", Num(v)));
        if (seed.AsyncTime)
            foreach (var m in seed.MapIds)
                yield return new Item(at, Timer(at, "speed", Num(v), Num(m)));
    }

    // ---- The solo sessions plan, Task 11 (the hold and pair scenarios of section 3) ----

    /// The tables of SS5 that every solo scenario writes after the flat keys: the identity memory, the wait rule and
    /// the offline hold. `--factions Owned` and `--hold off` change one value each.
    public static string SoloToml(string factions = "Remember", bool hold = true) =>
        $"[identity]\nfactions = \"{factions}\"\n[lag]\nwaitSeconds = 20\n[offline]\nholdMaps = {(hold ? "true" : "false")}\n" +
        "mapSpeed = \"Owners\"\n";

    /// `--autosave day|off|<N>` (SS5): the interval and its unit, `day` being 1.0 Days, `off` an interval of 0 and a
    /// number N an autosave every N minutes. Null for any other text.
    internal static (float Interval, AutosaveUnit Unit)? AutosaveOf(string text)
    {
        if (text == "day") return (1f, AutosaveUnit.Days);
        if (text == "off") return (0f, AutosaveUnit.Days);
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes > 0)
            return (minutes, AutosaveUnit.Minutes);
        return null;
    }

    /// The server settings of a solo scenario (SS5): the solo tables and the autosave of the options (or the
    /// scenario's default), no debug mode unless the economy scenario brings its own.
    internal static ServerSettingsSpec SoloSettings(ScenarioOptions o, SoloOptions s, string defaultAutosave,
        bool debugMode = false)
    {
        var (interval, unit) = AutosaveOf(s.Autosave ?? defaultAutosave)!.Value;
        return new ServerSettingsSpec(o.Port, o.Seed.Multifaction, o.Seed.AsyncTime, o.Mode, interval, unit,
            o.Password ? "harness" : null, debugMode, SoloToml(s.Factions, s.Hold));
    }

    /// The two colonies of a solo seed: A plays the first, B the second (G58).
    internal sealed record Roles(int AMap, int BMap, int AFaction, int BFaction)
    {
        public int MapOf(string role) => role == "a" ? AMap : BMap;

        public int FactionOf(string role) => role == "a" ? AFaction : BFaction;

        public IReadOnlyDictionary<string, IReadOnlyList<int>> OwnMaps => new Dictionary<string, IReadOnlyList<int>>
        {
            ["a"] = [AMap], ["b"] = [BMap]
        };
    }

    internal static Roles RolesOf(ScenarioOptions o)
    {
        var colonies = o.Seed.Colonies!;
        return new Roles(colonies[0].MapId, colonies[1].MapId, colonies[0].FactionId, colonies[1].FactionId);
    }

    /// The rig's first action: an admin puts A into the empty host faction (SS5). A plan's `join-faction` is no admin's.
    internal static ConsoleAt FactionAdd(ScenarioOptions o) =>
        new(0, "faction add HarnessA " + (o.Facts != null && o.Facts.Has("aFaction")
            ? o.Facts["aFaction"]
            : Num(o.Seed.Colonies![0].FactionId)));

    // The role's own map speed and its watcher, all at `playing` (SS6, K13): the world's speed first, then the own
    // map's speed, then `resume-paused` for that map at that speed.
    internal static IEnumerable<PlanStep> OwnSpeedSteps(int map, int speed, int? world = null)
    {
        yield return When(Playing(), "speed", Num(world ?? speed));
        yield return When(Playing(), "speed", Num(speed), Num(map));
        yield return When(Playing(), "resume-paused", Num(map), Num(speed));
    }

    /// The speeds of a return (SS6): the own map's speed 600 timer ticks after `playing`, so the server has seen the
    /// colony attended, then the world's speed and the watcher.
    internal static IEnumerable<PlanStep> ReturnSpeedSteps(int map, int speed)
    {
        yield return new PlanStep(new PlanCondition(ConditionKind.TimerAfter, 600), "speed", [Num(speed), Num(map)]);
        yield return When(Playing(), "speed", Num(speed));
        yield return When(Playing(), "resume-paused", Num(map), Num(speed));
    }

    /// A role's steps at its first `playing`: join its colony's faction, then its speeds and watcher.
    internal static List<PlanStep> StartSteps(Roles r, string role, int speed, int? world = null)
    {
        var steps = new List<PlanStep> { When(Playing(), "join-faction", Num(r.FactionOf(role))) };
        steps.AddRange(OwnSpeedSteps(r.MapOf(role), speed, world));
        return steps;
    }

    internal static PlanCondition MenuCondition() => new(ConditionKind.Menu);

    // yard-build ... nowait: the blueprints go up and the play goes on (A85's scripted play).
    // With `optional` (P7's repeats) a map with no square left records "yard-none" and the plan goes on; the first yard
    // of a role stays required, so a seed with no square at all is still a plan error.
    private static PlanStep Yard(int map, int at, bool optional = false) => optional
        ? Timer(at, "yard-build", Num(map), "Wall", "Steel", "nowait", "optional")
        : Timer(at, "yard-build", Num(map), "Wall", "Steel", "nowait");

    // B plays about 2,000 timer ticks after the seed's start (A117), so its first yard is 600 timers after its own
    // playing.
    private static PlanStep YardAfterPlaying(int map) =>
        new(new PlanCondition(ConditionKind.TimerAfter, 600), "yard-build", [Num(map), "Wall", "Steel", "nowait"]);

    internal static PlanStep TickStep(int tick, params string[] args) =>
        new(new PlanCondition(ConditionKind.TickEquals, tick), "savehash", args);

    internal static void AddEnd(List<PlanStep> steps, int n)
    {
        steps.Add(Timer(n, "mark", "end"));
        steps.Add(Event("end", "quit"));
    }

    // The scenarios that compare checkpoints by the --checkpoints flag: both roles play from the start to the end.
    private static readonly string[] CheckpointFlagScenarios = ["pair-speeds", "pair-lag", "pair-long"];

    /// Whether `--checkpoints K` applies to the scenario: a plan with leaves has checkpoint ticks of its own.
    public static bool TakesCheckpointsFlag(string scenario) =>
        !SoloNames.Contains(scenario) || CheckpointFlagScenarios.Contains(scenario);

    private static ScenarioPlan BuildHoldOrPair(ScenarioOptions o)
    {
        if (Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (TicksRefusal(o.Scenario, o.Ticks) is { } ticksRefusal)
            throw new ArgumentException(ticksRefusal, nameof(o));
        var s = o.Solo ?? new SoloOptions();
        if (s.Refusal() is { } bad)
            throw new ArgumentException(bad, nameof(o));
        if (s.Trade)
            throw new ArgumentException("--trade belongs to solo-cycles", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        if (o.Checkpoints > 0 && !TakesCheckpointsFlag(o.Scenario))
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));

        var r = RolesOf(o);
        return o.Scenario switch
        {
            "offline-hold" => OfflineHold(o, r, s),
            "hold-refuse-restart" => HoldRefuseRestart(o, r, s),
            "pair-speeds" => PairSpeeds(o, r, s),
            "pair-churn" => PairChurn(o, r, s),
            "pair-lag" => PairLag(o, r, s),
            _ => PairLong(o, r, s),
        };
    }

    private static ScenarioPlan Finish(ScenarioOptions o, Roles r, SoloOptions s, string autosave, List<PlanStep> a,
        List<PlanStep> b, List<RigAction> actions, IReadOnlyList<HeldHash>? held = null,
        IReadOnlyList<int>? checkpoints = null)
    {
        actions.Insert(0, FactionAdd(o));
        return StartShift.Apply(o, new ScenarioPlan(o.Scenario, o.Ticks, MakePlan("a", o, a), MakePlan("b", o, b),
            SoloSettings(o, s, autosave), actions, null, null, "WhenLast", r.OwnMaps, held, checkpoints));
    }

    // The --checkpoints K steps of the scenarios that carry the flag: a savehash at every multiple below the end.
    private static IEnumerable<Item> CheckpointItems(ScenarioOptions o) =>
        CheckpointTicks(o.Checkpoints, o.Ticks).Select(t => new Item(t, TickStep(t)));

    // S1 (3.1): B leaves at 6,000 with a quit save and returns after 60 s; the held map's first reload and two held
    // hashes of A lie inside its absence.
    private static ScenarioPlan OfflineHold(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        var a = StartSteps(r, "a", o.Speed);
        a.AddRange(Sorted(
        [
            new Item(1200, Yard(r.AMap, 1200)), new Item(7200, TickStep(7200, "xml")),
            new Item(9000, Timer(9000, "chat", "/offline")), new Item(9600, TickStep(9600, "xml"))
        ]));
        AddEnd(a, n);

        var b = StartSteps(r, "b", o.Speed);
        b.Add(YardAfterPlaying(r.BMap));
        b.Add(Timer(6000, "quit-save"));
        b.Add(When(MenuCondition(), "quit"));

        // B's return: its colony is attended, its own map runs, and the chat reply shows the colony back (R32).
        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        b2.Add(When(Playing(), "chat", "/offline"));
        AddEnd(b2, n);

        List<RigAction> actions =
        [
            new ConsoleAt(6600, "joinpoint"), new ConsoleAt(8400, "joinpoint"),
            new RestartInstanceAfterQuit("b", MakePlan("b", o, b2), DelaySeconds: 60)
        ];
        return Finish(o, r, s, "day", a, b, actions, [new HeldHash("a", r.BMap, 7200, 9600)]);
    }

    // S2 (3.2): the refusals while both play, then A leaves, B leaves as the last player, the server restarts in the
    // gap and the two return.
    private static ScenarioPlan HoldRefuseRestart(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        var a = StartSteps(r, "a", o.Speed);
        a.AddRange(Sorted([new Item(1200, Yard(r.AMap, 1200)), new Item(6000, Timer(6000, "quit-save"))]));
        a.Add(When(MenuCondition(), "quit"));

        var b = StartSteps(r, "b", o.Speed);
        b.Add(YardAfterPlaying(r.BMap));
        // Steps 2 and 4: B's speeds for A's map are the only ones a plan sends to the other role's map. Under Owners the
        // first is refused (R21) and, while A is away, so is the second (R20, the map is held); `/pause` answers R23.
        b.AddRange(Sorted(
        [
            new Item(3000, Timer(3000, "speed", Num(o.Speed), Num(r.AMap))), new Item(3000, Timer(3000, "chat", "/pause")),
            new Item(7800, Timer(7800, "speed", "1", Num(r.AMap))), new Item(9000, Timer(9000, "quit-save"))
        ]));
        b.Add(When(MenuCondition(), "quit"));

        var a2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.AFaction)) };
        a2.AddRange(ReturnSpeedSteps(r.AMap, o.Speed));
        a2.Add(new PlanStep(new PlanCondition(ConditionKind.TimerAfter, 1800), "chat", ["/offline"]));
        AddEnd(a2, n);
        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        AddEnd(b2, n);

        List<RigAction> actions =
        [
            new RestartServerInGap(1),
            new RestartInstanceAfterQuit("a", MakePlan("a", o, a2), DelaySeconds: 30, AfterExitOf: "b"),
            new RestartInstanceAfterQuit("b", MakePlan("b", o, b2), DelaySeconds: 90, AfterPlayingOf: "a")
        ];
        return Finish(o, r, s, "day", a, b, actions);
    }

    // P1 (3.5): the two maps run at their own speeds; A's map stands from 6,000 to 12,000 by plan.
    private static ScenarioPlan PairSpeeds(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        var a = new List<PlanStep> { When(Playing(), "join-faction", Num(r.AFaction)) };
        a.AddRange(OwnSpeedSteps(r.AMap, 2, 3));
        var aItems = new List<Item>
        {
            new(1200, Yard(r.AMap, 1200)), new(6000, Timer(6000, "speed", "0", Num(r.AMap))),
            new(12000, Timer(12000, "speed", "3", Num(r.AMap))),
            new(12000, Timer(12000, "resume-paused", Num(r.AMap), "3"))
        };
        aItems.AddRange(CheckpointItems(o));
        a.AddRange(Sorted(aItems));
        AddEnd(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b.AddRange(OwnSpeedSteps(r.BMap, 1, 3));
        b.Add(YardAfterPlaying(r.BMap));
        var bItems = new List<Item>
        {
            new(6000, Timer(6000, "speed", "2", Num(r.BMap))), new(6000, Timer(6000, "resume-paused", Num(r.BMap), "2")),
            new(12000, Timer(12000, "speed", "1", Num(r.BMap))),
            new(12000, Timer(12000, "resume-paused", Num(r.BMap), "1"))
        };
        bItems.AddRange(CheckpointItems(o));
        b.AddRange(Sorted(bItems));
        AddEnd(b, n);
        return Finish(o, r, s, "day", a, b, []);
    }

    // P2 (3.5): the world view, B's quit and return, a console join point, B's rejoin and A's hard quit and return.
    private static ScenarioPlan PairChurn(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        int[] ticks = [3000, 13500, 16500, 25000];

        var a = StartSteps(r, "a", 3);
        a.AddRange(Sorted(
        [
            new Item(1200, Yard(r.AMap, 1200)), new Item(3000, TickStep(3000)),
            new Item(4000, Timer(4000, "world-view", "on")), new Item(4300, Timer(4300, "world-view", "off")),
            new Item(13500, TickStep(13500)), new Item(16500, TickStep(16500)), new Item(18000, Timer(18000, "quit"))
        ]));

        var b = StartSteps(r, "b", 2);
        b.Add(YardAfterPlaying(r.BMap));
        b.Add(TickStep(3000));
        b.Add(Timer(6000, "quit-save"));
        b.Add(When(MenuCondition(), "quit"));

        var a2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.AFaction)) };
        a2.AddRange(ReturnSpeedSteps(r.AMap, 3));
        a2.Add(TickStep(25000));
        AddEnd(a2, n);

        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.AddRange(ReturnSpeedSteps(r.BMap, 2));
        b2.AddRange(Sorted(
        [
            new Item(13500, TickStep(13500)), new Item(14000, Timer(14000, "rejoin")),
            new Item(14000, new PlanStep(new PlanCondition(ConditionKind.TimerAfter, 600), "speed", ["2", Num(r.BMap)])),
            new Item(14000, When(Playing(), "resume-paused", Num(r.BMap), "2")), new Item(16500, TickStep(16500)),
            new Item(25000, TickStep(25000))
        ]));
        AddEnd(b2, n);

        List<RigAction> actions =
        [
            new ConsoleAt(12000, "joinpoint"),
            new RestartInstanceAfterQuit("b", MakePlan("b", o, b2), DelaySeconds: 45),
            new RestartInstanceAfterQuit("a", MakePlan("a", o, a2), DelaySeconds: 30)
        ];
        return Finish(o, r, s, "off", a, b, actions, null, ticks);
    }

    // P3 (3.5): B stalls for 40 s at 6,000 and runs 40 ms slower per frame for 120 s at 12,000.
    private static ScenarioPlan PairLag(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        var a = StartSteps(r, "a", 3);
        var aItems = new List<Item> { new(1200, Yard(r.AMap, 1200)) };
        aItems.AddRange(CheckpointItems(o));
        a.AddRange(Sorted(aItems));
        AddEnd(a, n);

        var b = StartSteps(r, "b", 1);
        b.Add(YardAfterPlaying(r.BMap));
        var bItems = new List<Item>
        {
            new(6000, Timer(6000, "stall", "40")), new(12000, Timer(12000, "throttle", "40", "120"))
        };
        bItems.AddRange(CheckpointItems(o));
        b.AddRange(Sorted(bItems));
        AddEnd(b, n);
        return Finish(o, r, s, "day", a, b, []);
    }

    // P7 (3.5): both online from start to end, a yard every 30,000 timers per role and a console join point every
    // 60,000. The two-colony seed's map 0 is 120 by 120 and holds fewer than eight 7 by 7 yards (Night 1 row 17), so
    // the yards after each role's first are optional: a map with no square left records yard-none and the run goes
    // on. Every map that has room still gets all eight, and the yard events show how many each map took.
    private static ScenarioPlan PairLong(ScenarioOptions o, Roles r, SoloOptions s)
    {
        var n = o.Ticks;
        var a = StartSteps(r, "a", 3);
        var aItems = new List<Item> { new(1200, Yard(r.AMap, 1200)) };
        var bItems = new List<Item>();
        for (var t = 30000; t < n; t += 30000)
        {
            aItems.Add(new Item(t, Yard(r.AMap, t, optional: true)));
            bItems.Add(new Item(t, Yard(r.BMap, t, optional: true)));
        }

        aItems.AddRange(CheckpointItems(o));
        a.AddRange(Sorted(aItems));
        AddEnd(a, n);

        var b = StartSteps(r, "b", 2);
        b.Add(YardAfterPlaying(r.BMap));
        bItems.AddRange(CheckpointItems(o));
        b.AddRange(Sorted(bItems));
        AddEnd(b, n);

        var actions = new List<RigAction>();
        for (var t = 60000; t < n; t += 60000)
            actions.Add(new ConsoleAt(t, "joinpoint"));
        return Finish(o, r, s, "day", a, b, actions);
    }
}
