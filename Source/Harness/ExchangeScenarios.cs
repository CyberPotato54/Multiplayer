using System.Text;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The scenarios of economy stage 1 (deliveries) as two plans, server settings and rig actions (economy plan Task 10).
/// EX0 is stock-read, EX1 is pods-usable; econ-seed-b and econ-seed-c are the runs of the seed chain that make the
/// seeds econ-ab and two-colony-trade. A plan names the ids of a seed by `$name`; the facts of the seed fill in every
/// name they hold, and a name they lack stays for the runner, which binds it during the run.
public static class ExchangeScenarios
{
    /// The caravan run's last timer; with SeedGeneration.JoinPointGrace the run plays 39,000 ticks, and
    /// Guard.PlannedMinutes(39000) is 15, within the 15 of maxMinutes.
    public const int CaravanRunTicks = 36000;

    /// B's settlement lies 2 to 3 tiles from A's (deviation 19).
    public static readonly (int Min, int Max) SeedTileBand = (2, 3);

    public static readonly IReadOnlyList<string> Names =
        ["stock-read", "pods-usable", "econ-seed-b", "econ-seed-c", "stock-paused", "leave-split", "quit-window-spike",
            SplitOwner];

    /// The honest-owner split row (v0.1.2 session checks): the owner of the seed's caravan splits it the way the dialog
    /// does, and both PCs read two caravans.
    public const string SplitOwner = "split-owner";

    // The EX frame (spec 5.3): a forced join point, an autosave every minute and B's in-process rejoin.
    private const int StockJoinPointTick = 4500, PodsJoinPointTick = 6000, RejoinTick = 9000;

    // stock-paused (economy item 6, row R1): the stockpiles, the dark beacon, B's own pause and the checks of both.
    private const int PausedStockpileTick = 3000, PausedDarkTick = 3600, PausedPauseTick = 4200;
    private static readonly int[] PausedCheckTicks = [4100, 5400, 9600];

    /// <summary>How many timers A's reads of B's colony may wait for B's stockpile: B plays tens of seconds after A on a slow
    /// rig (rig round 1, B7: about 90 s, so about 5,000 timers), and a read that holds at once passes at once.</summary>
    public const int PausedJoinSlack = 9000;

    private static readonly int[] StockBuildTicks = [3000, 6000, 9000, 12000, 15000];

    // leave-split (item 4 part 2, row P2-2): A opens a split of the seed's caravan here, then reads the leave list and
    // leaves; B leaves 600 timer ticks after it plays.
    private const int LeaveSplitTick = 4800, LeaveSplitTicks = 6000;

    // split-owner (v0.1.2, plan-harness-ext Task 7): A starts the split here, after B has joined (B plays about 2,000
    // timers after the seed's start), and accepts SplitAcceptDelay timers after it set the count, so the buffered count
    // command (sent 200 ms after the last change) is ahead of the accept in the command order. Both roles read the
    // result SplitOwnerCheckBefore timers before the end, so a split that never happened fails a check at a known timer
    // instead of ending the run inconclusive.
    private const int SplitOwnerTick = 3600, SplitOwnerTicks = 6000, SplitOwnerCheckBefore = 1200;
    private const int SplitAcceptDelay = 600, SplitOwnerEndCheckBefore = 120;

    // quit-window-spike (item 4 step 0, docs/harness.md): A asks the game to quit here, alone, after B has left.
    private const int QuitSpikeTicks = 4800;

    /// The facts each scenario reads from the seed, in the order the scenario needs them.
    private static readonly IReadOnlyDictionary<string, string[]> Required = new Dictionary<string, string[]>
    {
        ["stock-read"] =
        [
            "aFaction", "bFaction", "aMap", "aWall1", "aWall2", "aWall3", "aWall4", "aWall5", BeaconPower.FactKey
        ],
        ["pods-usable"] =
        [
            "aFaction", "bFaction", "aMap", "bMap", "aTile", "bTile", "pod1", "pod2", "pod1Allowed", "pod1Forbidden",
            "pod2Item", "aLandX", "aLandZ", "yardX", "yardZ"
        ],
        ["stock-paused"] = ["aFaction", "bFaction", "aMap", "bMap", "aBeacon", BeaconPower.FactKey],
        ["econ-seed-b"] = [],
        ["econ-seed-c"] = ["caravan", "bTile", "bFaction", BeaconPower.FactKey, ColonyFood.CaravanPawnsFact],
        ["leave-split"] = ["aFaction", "bFaction", "caravan"],
        ["quit-window-spike"] = ["aFaction", "bFaction"],
        [SplitOwner] = ["aFaction", "bFaction", "caravan", ColonyFood.CaravanPawnsFact],
    };

    /// The survival meals colony B's create-faction adds to its first pawn's possessions (ledger ruling A93 c): the kit
    /// gives 57 meals, the budget is ColonyFood.BudgetColonists colonists over ColonyFood.BudgetTicks ticks, and the
    /// top-up fills the difference in whole stacks.
    public static readonly string SeedBTopUp = ColonyFood.MealDefName + ":" + ColonyFood.TopUpMeals(
        ColonyFood.MealsFor(ColonyFood.BudgetColonists, ColonyFood.BudgetTicks, 0), ColonyFood.CrashlandedKitMeals)
        .ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// A text when the scenario sends the seed's caravan and the caravan holds fewer than two pawns (ledger ruling A93
    /// c), else null. A missing fact is MissingFact's to name.
    public static string? CaravanRefusal(string scenario, SeedInfo seed, SeedFacts? facts)
    {
        if (facts == null || !Required.TryGetValue(scenario, out var names) ||
            !names.Contains(ColonyFood.CaravanPawnsFact) || !facts.Has(ColonyFood.CaravanPawnsFact))
            return null;
        return ColonyFood.CaravanRefusal(seed.Name, facts[ColonyFood.CaravanPawnsFact],
            facts.Has("caravan") ? facts["caravan"] : null);
    }

    /// A text when the scenario reads the beacon's stock or makes the seed that does and the seed's beacon is not
    /// powered (ledger ruling A93 b), else null. A missing fact is MissingFact's to name: the scenarios that need the
    /// beacon list the key in Required, and this check passes while no facts exist.
    public static string? BeaconRefusal(string scenario, SeedInfo seed, SeedFacts? facts)
    {
        if (facts == null || !Required.TryGetValue(scenario, out var names) || !names.Contains(BeaconPower.FactKey))
            return null;
        if (!facts.Has(BeaconPower.FactKey)) return null;
        return BeaconPower.Refusal(seed.Name, facts[BeaconPower.FactKey],
            facts.Has("aBeacon") ? facts["aBeacon"] : null, facts.Has("aMap") ? facts["aMap"] : null);
    }

    /// The ticks a run of the scenario plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        "econ-seed-b" => 9000,
        "econ-seed-c" => CaravanRunTicks,
        "stock-paused" => 12000,
        "leave-split" => LeaveSplitTicks,
        "quit-window-spike" => QuitSpikeTicks,
        SplitOwner => SplitOwnerTicks,
        _ => 18000
    };

    /// The fewest ticks the scenario's frame fits in; 0 for a scenario without a frame.
    public static int MinTicks(string scenario) => scenario switch
    {
        "stock-read" => StockBuildTicks[^1] + 1000,
        "pods-usable" => RejoinTick + 3000,
        "stock-paused" => PausedCheckTicks[^1] + 1000,
        "leave-split" => LeaveSplitTicks,
        "quit-window-spike" => QuitSpikeTicks,
        SplitOwner => SplitOwnerTicks,
        _ => 0
    };

    /// Scenarios that build with god mode need the server's debug mode (`--debugmode`).
    public static bool NeedsDebugMode(string scenario) => scenario is "stock-read" or "econ-seed-b" or "stock-paused";

    /// The first fact the scenario reads that the facts lack (every fact when there are none), else null.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        if (!Required.TryGetValue(scenario, out var names)) return null;
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    /// The seed econ-seed-b writes: econ-ab from econ-a, econ-ab-sync from econ-a-sync.
    public static string OutputSeedName(SeedInfo seed) => seed.Name == "econ-a-sync" ? "econ-ab-sync" : "econ-ab";

    /// The steps after a return of B: speed v, then per map of the seed speed v <map>, with 0 for heldMap. A seed
    /// without async time has one speed for the world, so the held map has no step of its own there.
    public static IReadOnlyList<PlanStep> ReturnSpeeds(SeedInfo seed, int speed, int? heldMap)
    {
        var steps = new List<PlanStep> { When(Playing(), "speed", Num(speed)) };
        if (seed.AsyncTime)
            foreach (var map in seed.MapIds)
                steps.Add(When(Playing(), "speed", Num(map == heldMap ? 0 : speed), Num(map)));
        return steps;
    }

    // A's first steps: the speeds, then a watcher that presses play after a letter pause (ledger rulings A88 and A91).
    // Cassandra's intro threat comes at 204,000 map ticks and her intro raid at 324,000, each a letter that pauses the
    // map, and any other pausing letter can come at any map tick. A map may open at any age and A's watchers cover every
    // map. A map that stays paused ends the run in the rig's paused rule once the last map stops.
    internal static List<PlanStep> AStart(ScenarioOptions o, int? heldMap = null)
    {
        var steps = new List<PlanStep>(SpeedStepPlaying(o.Speed, o.Seed));
        steps.AddRange(ResumeSteps(o.Seed, o.Speed, heldMap));
        return steps;
    }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown economy scenario '{o.Scenario}'", nameof(o));
        if (o.Solo != null && o.Scenario != "pods-usable")
            throw new ArgumentException("--solo belongs to pods-usable and caravan-delivery", nameof(o));
        if (Scenarios.Refusal(o.Scenario, o.Seed, o.Solo != null) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo?.Refusal() is { } soloRefusal)
            throw new ArgumentException(soloRefusal, nameof(o));
        if (o.Solo is { Trade: true })
            throw new ArgumentException("--trade belongs to solo-cycles", nameof(o));
        if (Scenarios.TicksRefusal(o.Scenario, o.Ticks) is { } ticksRefusal)
            throw new ArgumentException(ticksRefusal, nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        if (MissingFact(o.Scenario, o.Facts) is { } missing)
            throw new ArgumentException(
                $"{o.Scenario} reads the fact {missing}, which the facts of seed {o.Seed.Name} lack", nameof(o));
        if (BeaconRefusal(o.Scenario, o.Seed, o.Facts) is { } dark)
            throw new ArgumentException(dark, nameof(o));
        if (CaravanRefusal(o.Scenario, o.Seed, o.Facts) is { } alone)
            throw new ArgumentException(alone, nameof(o));

        // The marks of a plan count from the seed's start timer (StartShift).
        return StartShift.Apply(o, o.Scenario switch
        {
            "stock-read" => StockRead(o),
            "stock-paused" => StockPaused(o),
            "pods-usable" => o.Solo != null ? PodsUsableSolo(o, o.Solo) : PodsUsable(o),
            "econ-seed-b" => SeedB(o),
            "leave-split" => LeaveSplit(o),
            "quit-window-spike" => QuitWindowSpike(o),
            SplitOwner => SplitOwnerRow(o),
            _ => SeedC(o),
        });
    }

    // EX0: A builds walls over the run while B reads the stock window of A's colony.
    private static ScenarioPlan StockRead(ScenarioOptions o)
    {
        var seed = o.Seed;
        var n = o.Ticks;
        var a = AStart(o);
        a.Add(When(Playing(), "god-mode", "on"));
        if (o.ModeA == LaunchMode.Windowed)
            a.Add(When(Playing(), "stock-open", "$aFaction"));
        for (var k = 0; k < StockBuildTicks.Length; k++)
            a.Add(Timer(StockBuildTicks[k], "build", "$aMap", "Wall", "Steel", "$aWall" + Num(k + 1)));
        EndSteps(a, n);

        var b = new List<PlanStep>
        {
            When(Playing(), "join-faction", "$bFaction"), When(Playing(), "stock-read", "$aFaction", "1")
        };
        var items = new List<Item>();
        items.AddRange(SpeedStepTimer(n / 4, 2, seed));
        items.AddRange(SpeedStepTimer(n / 2, o.Speed, seed));
        items.AddRange(Rejoin(seed, o.Speed));
        b.AddRange(Sorted(items));
        EndSteps(b, n);

        return Framed(o, a, b, StockJoinPointTick);
    }

    // EX0p (design-econ.md R1), split by colony. The beacon half: A makes a stockpile over its beacon's goods and
    // loses the beacon's power cell, and B checks A's window at 4,100 (readout alone, which both builds pass, then
    // the beacon groups and the unpowered count), after the join point (5,400) and after B's own rejoin (9,600).
    // The readout half: B makes a stockpile over its own survival meals and pauses its own map at 4,200, the state a
    // hold makes, and A checks B's window while B's map still runs (4,100: the goods form counts, on both builds),
    // after the join point (5,400) and after B's rejoin (9,600). The first player faction's counter is refreshed at
    // load, so A is never the away colony here. Nothing resumes B's map (A's watcher covers A's map only) and B's
    // return speeds hold it.
    private static ScenarioPlan StockPaused(ScenarioOptions o)
    {
        var n = o.Ticks;
        var bMap = int.Parse(o.Facts!["bMap"], System.Globalization.CultureInfo.InvariantCulture);
        var a = AStart(o, bMap);
        a.Add(When(Playing(), "god-mode", "on"));
        a.Add(When(Playing(), "stock-read", "$bFaction", "30"));
        var aItems = new List<Item>
        {
            new(PausedStockpileTick, Timer(PausedStockpileTick, "stockpile", "$aMap", "$aBeacon")),
            new(PausedDarkTick, Timer(PausedDarkTick, "deconstruct", "$aMap", BeaconPower.PowerDefName))
        };
        foreach (var tick in PausedCheckTicks)
            aItems.Add(new Item(tick, Timer(tick, "wait-stock", "$bFaction", "1", "0",
                PausedJoinSlack.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        a.AddRange(Sorted(aItems));
        EndSteps(a, n);

        var b = new List<PlanStep>
        {
            When(Playing(), "join-faction", "$bFaction"), When(Playing(), "stock-read", "$aFaction", "30")
        };
        var items = new List<Item>
        {
            new(PausedStockpileTick,
                Timer(PausedStockpileTick, "stockpile", "$bMap", "goods:" + ColonyFood.MealDefName)),
            new(PausedPauseTick, Timer(PausedPauseTick, "speed", "0", "$bMap")),
            new(PausedCheckTicks[0], Timer(PausedCheckTicks[0], "expect-stock", "$aFaction", "1", "0"))
        };
        foreach (var tick in PausedCheckTicks)
            items.Add(new Item(tick, Timer(tick, "expect-stock", "$aFaction", "1", "1", "1")));
        items.AddRange(Rejoin(o.Seed, o.Speed, bMap));
        b.AddRange(Sorted(items));
        EndSteps(b, n);

        return Framed(o, a, b, StockJoinPointTick);
    }

    // EX1: pods land on A's map and on B's map; the allowed sets of both colonies are checked on the landing.
    private static ScenarioPlan PodsUsable(ScenarioOptions o)
    {
        var seed = o.Seed;
        var n = o.Ticks;
        var a = new List<PlanStep>(AStart(o))
        {
            Timer(1200, "launch-pods", "$pod1", "$aTile", "$aMap", "$aLandX,$aLandZ"),
            Timer(1200, "wait-thing", "$aMap", "$pod1Allowed", "landed1"),
            Timer(1500, "launch-pods", "$pod2", "$bTile", "$bMap", "$yardX,$yardZ"),
            Timer(1500, "wait-thing", "$bMap", "$pod2Item", "landed2"),
            Event("landed1", "expect-allowed", "$aMap", "$aFaction", "yes", "$pod1Allowed"),
            Event("landed1", "expect-allowed", "$aMap", "$bFaction", "no", "$pod1Allowed"),
            Event("landed1", "expect-allowed", "$aMap", "$aFaction", "no", "$pod1Forbidden"),
            Event("landed1", "expect-allowed", "$aMap", "$bFaction", "no", "$pod1Forbidden"),
            Event("landed2", "expect-allowed", "$bMap", "$bFaction", "yes", "$pod2Item"),
            Event("landed2", "expect-allowed", "$bMap", "$aFaction", "no", "$pod2Item"),
        };
        EndSteps(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, seed));
        b.AddRange(Sorted(Rejoin(seed, o.Speed).ToList()));
        EndSteps(b, n);

        return Framed(o, a, b, PodsJoinPointTick);
    }

    /// The tick of A's pods for B's yard under --solo. B plays about 2,000 timer ticks after the seed's start (A117) and,
    /// with the hold on, its map is paused until then, so the pods leave once B is online.
    private const int SoloBPodsTick = 2700;

    /// The scenario checkpoint ticks of `pods-usable --solo` (section 3.5, P6): clear of the frame's join point at 6,000
    /// and of B's rejoin at 9,000.
    public static readonly IReadOnlyList<int> SoloCheckpointTicks = [3000, 7500, 12000, 16500];

    // EX1 under the solo settings (P6): both stay in, each with a watcher for its own map only, B's map at --speed-b.
    // A's pods land on its own map at 1,200 and on B's yard once B is online. B's in-process rejoin at 9,000 is the only
    // break, and its own-map speed and watcher follow 600 timers after the return (SS6).
    private static ScenarioPlan PodsUsableSolo(ScenarioOptions o, SoloOptions s)
    {
        var r = RolesOf(o);
        var bSpeed = s.SpeedB ?? o.Speed;
        var n = o.Ticks;
        var a = new List<PlanStep>(OwnSpeedSteps(r.AMap, o.Speed))
        {
            Timer(1200, "launch-pods", "$pod1", "$aTile", "$aMap", "$aLandX,$aLandZ"),
            Timer(1200, "wait-thing", "$aMap", "$pod1Allowed", "landed1"),
            Timer(SoloBPodsTick, "launch-pods", "$pod2", "$bTile", "$bMap", "$yardX,$yardZ"),
            Timer(SoloBPodsTick, "wait-thing", "$bMap", "$pod2Item", "landed2"),
            Event("landed1", "expect-allowed", "$aMap", "$aFaction", "yes", "$pod1Allowed"),
            Event("landed1", "expect-allowed", "$aMap", "$bFaction", "no", "$pod1Allowed"),
            Event("landed1", "expect-allowed", "$aMap", "$aFaction", "no", "$pod1Forbidden"),
            Event("landed1", "expect-allowed", "$aMap", "$bFaction", "no", "$pod1Forbidden"),
            Event("landed2", "expect-allowed", "$bMap", "$bFaction", "yes", "$pod2Item"),
            Event("landed2", "expect-allowed", "$bMap", "$aFaction", "no", "$pod2Item"),
        };
        foreach (var t in SoloCheckpointTicks)
            a.Add(TickStep(t));
        EndSteps(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(OwnSpeedSteps(r.BMap, bSpeed));
        var items = new List<Item> { new(RejoinTick, Timer(RejoinTick, "rejoin")) };
        items.Add(new Item(RejoinTick, ReturnSpeedSteps(r.BMap, bSpeed).First()));
        items.Add(new Item(RejoinTick, When(Playing(), "resume-paused", Num(r.BMap), Num(bSpeed))));
        foreach (var t in SoloCheckpointTicks)
            items.Add(new Item(t, TickStep(t)));
        b.AddRange(Sorted(items));
        EndSteps(b, n);

        IReadOnlyList<RigAction> actions = [FactionAdd(o), new ConsoleAt(PodsJoinPointTick, "joinpoint")];
        return new ScenarioPlan(o.Scenario, n, MakeFilled("a", o, a), MakeFilled("b", o, b),
            SoloSettings(o, s, "day", o.DebugMode), actions, null, null, "WhenLast", r.OwnMaps, null,
            SoloCheckpointTicks);
    }

    // Item 4 part 2 (row P2-2): B leaves first through its quit save with an empty leave list, and its quit save ends
    // Skipped while A plays. A opens a split of the seed's caravan, reads the list (the caravan and the splitting
    // session), and leaves through its quit save as the last player. Both clients save on quit WhenLast. Each role waits
    // at the main menu with its end mark until the rig ends the run: a process that exits before every role marked end
    // is a crash in the rig.
    private static ScenarioPlan LeaveSplit(ScenarioOptions o)
    {
        var a = AStart(o);
        a.Add(Timer(LeaveSplitTick, "split-open", "$caravan"));
        a.Add(When(Playing(), "leavecheck"));
        a.Add(When(Playing(), "quit-save"));
        MenuEnd(a);

        return new ScenarioPlan(o.Scenario, o.Ticks, MakeFilled("a", o, a), MakeFilled("b", o, LeavesFirst(o)),
            Settings(o, 0f, AutosaveUnit.Days), [], null, null, "WhenLast");
    }

    // v0.1.2, plan-session-auth Task 2 (row split-owner): the owner of the seed's caravan splits it the way the dialog does
    // (open, set the last pawn's count to 1, accept), so the honest owner's count and accept both pass the session checks.
    // Both roles bind the caravan's pawns, keep the caravan the mover started in and read two caravans afterwards, the
    // mover in another caravan than the stayer. B reads the same keys; its wait-read on the count shows when A's synced
    // count reached it. No debug mode: the row sends no debug command.
    private static ScenarioPlan SplitOwnerRow(ScenarioOptions o)
    {
        var n = o.Ticks;
        var check = n - SplitOwnerCheckBefore;
        var a = AStart(o);
        a.Add(Timer(SplitOwnerTick, "bind-caravan-pawn", "mover", "$caravan", "last"));
        a.Add(When(Playing(), "bind-caravan-pawn", "stayer", "$caravan", "first"));
        a.Add(When(Playing(), "expect-read", "caravan-of", "$mover", DlcChecks.BindPrefix + "origin"));
        a.Add(When(Playing(), "expect-read", "caravan-of", "$stayer", "$origin"));
        a.Add(When(Playing(), "expect-read", "caravans", "-", "1"));
        a.Add(When(Playing(), "split-open", "$caravan"));
        a.Add(When(Playing(), "transfer-count", "$mover", "1"));
        a.Add(When(Playing(), "wait-read", "transfer-count", "$mover", "1", "counted"));
        a.Add(Event("counted", "expect-read", "transfer-count", "$mover", "1"));
        a.Add(new PlanStep(new PlanCondition(ConditionKind.TimerAfter, SplitAcceptDelay), "split-accept", []));
        a.Add(When(Playing(), "wait-read", "caravans", "-", "2", "split"));
        a.Add(Timer(check, "expect-read", "caravans", "-", "2"));
        a.Add(Event("split", "expect-read", "caravan-of", "$mover", DlcChecks.DiffersPrefix + "$origin"));
        a.Add(Event("split", "expect-read", "caravan-of", "$stayer", "$origin"));
        a.Add(Event("split", "expect-read", "caravans", "-", "2"));
        a.Add(Timer(n - SplitOwnerEndCheckBefore, "expect-no-error", DlcChecks.UnknownOnly));
        EndSteps(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(Timer(SplitOwnerTick, "bind-caravan-pawn", "mover", "$caravan", "last"));
        b.Add(When(Playing(), "bind-caravan-pawn", "stayer", "$caravan", "first"));
        b.Add(When(Playing(), "expect-read", "caravan-of", "$mover", DlcChecks.BindPrefix + "origin"));
        b.Add(When(Playing(), "expect-read", "caravan-of", "$stayer", "$origin"));
        b.Add(When(Playing(), "wait-read", "transfer-count", "$mover", "1", "counted"));
        b.Add(When(Playing(), "wait-read", "caravans", "-", "2", "split"));
        b.Add(Timer(check, "expect-read", "caravans", "-", "2"));
        b.Add(Event("split", "expect-read", "caravan-of", "$mover", DlcChecks.DiffersPrefix + "$origin"));
        b.Add(Event("split", "expect-read", "caravan-of", "$stayer", "$origin"));
        b.Add(Event("split", "expect-read", "caravans", "-", "2"));
        b.Add(Timer(n - SplitOwnerEndCheckBefore, "expect-no-error", DlcChecks.UnknownOnly));
        EndSteps(b, n);

        return new ScenarioPlan(o.Scenario, n, MakeFilled("a", o, a), MakeFilled("b", o, b),
            Settings(o, 0f, AutosaveUnit.Days), []);
    }

    // The step 0 spike (item 4 part 1, docs/harness.md): B leaves first, so A is the last player. A marks its end and
    // then asks the game to quit with Application.Quit(), the call the window's X and Alt+F4 end in, so the client's
    // wantsToQuit gate decides. The gate begins the leave path: the leave list (a batch instance presses Leave anyway,
    // a windowed one waits for the owner) and the quit save, which quits to the OS. The end mark comes first because a
    // process that exits before every role marked end is a crash in the rig; the quit save takes seconds, and the rig
    // reads the marks within a quarter second and waits its grace for the exit. A has no quit step.
    private static ScenarioPlan QuitWindowSpike(ScenarioOptions o)
    {
        var a = AStart(o);
        a.Add(Timer(o.Ticks, "mark", "end"));
        a.Add(When(Playing(), "quit-window"));

        return new ScenarioPlan(o.Scenario, o.Ticks, MakeFilled("a", o, a), MakeFilled("b", o, LeavesFirst(o)),
            Settings(o, 0f, AutosaveUnit.Days), [], null, null, "WhenLast");
    }

    // B joins its faction and leaves through its quit save 600 timer ticks after it plays, then waits at the menu.
    private static List<PlanStep> LeavesFirst(ScenarioOptions o)
    {
        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(new PlanStep(new PlanCondition(ConditionKind.TimerAfter, 600), "quit-save", []));
        MenuEnd(b);
        return b;
    }

    // The end of a role that left through its quit save: the end mark at the main menu, and the quit at the rig's end.
    private static void MenuEnd(List<PlanStep> steps)
    {
        steps.Add(When(MenuCondition(), "mark", "end"));
        steps.Add(Event("end", "quit"));
    }

    // The run that gives B a colony 2 to 3 tiles from A's and a walled yard, then exports the two-colony seed.
    private static ScenarioPlan SeedB(ScenarioOptions o)
    {
        var seed = o.Seed;
        var n = o.Ticks;
        // The run makes colony B's map, which can meet a pausing letter at any map tick (a ThreatBig letter paused it at
        // 12,042), so A's watcher takes every map, those that open later too. B holds nothing it would undo.
        var a = new List<PlanStep>(SpeedStepPlaying(o.Speed, seed));
        a.AddRange(ResumeAllSteps(seed, o.Speed));
        SeedEndSteps(a, n);

        // B's new map starts paused and only a speed that names it makes it tick.
        var b = new List<PlanStep>
        {
            When(Playing(), "select-tile", Num(SeedTileBand.Min), Num(SeedTileBand.Max)),
            When(Playing(), "create-faction", "HarnessColonyB", SeedBTopUp),
        };
        b.AddRange(SpeedStepPlaying(o.Speed, seed));
        b.Add(When(Playing(), "speed", Num(o.Speed), "colony"));
        b.Add(When(Playing(), "bind-colony", "b"));
        b.Add(When(Playing(), "bind-spectators"));
        // Vanilla forbids the starting items. B allows its survival meals and medicine by the gizmo's synced call
        // before the yard, so the yard square avoids the kit and the join point saves them allowed (A93 c, A96 c).
        b.Add(When(Playing(), "unforbid", "$bMap", string.Join(",", ColonyFood.KitDefs)));
        b.Add(When(Playing(), "god-mode", "on"));
        b.Add(When(Playing(), "yard-build", "$bMap", "Wall", "Steel"));
        b.Add(When(Playing(), "god-mode", "off"));
        SeedEndSteps(b, n);

        var settings = Settings(o, 0f, AutosaveUnit.Days);
        // The server skips a console join point when no player may issue it; the yard event comes when the yard
        // stands, so the join point follows the colony and the walls. The run ends with a join point at its last
        // timer, so the seed it stores starts there and the facts describe it (ruling A96 d).
        IReadOnlyList<RigAction> actions = [new ConsoleAfterEvent("b", "yard", 2, "joinpoint"), LastJoinPoint(n)];
        var timings = RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) };
        return new ScenarioPlan(o.Scenario, n, MakeFilled("a", o, a), MakeFilled("b", o, b), settings, actions, timings,
            new SeedOutput(OutputSeedName(seed), seed.Name));
    }

    // The run that sends A's caravan to B's settlement and stops with it standing there.
    private static ScenarioPlan SeedC(ScenarioOptions o)
    {
        var seed = o.Seed;
        var n = o.Ticks;
        var a = new List<PlanStep>(AStart(o))
        {
            When(Playing(), "caravan-goto", "$caravan", "$bTile"),
            When(Playing(), "wait-caravan", "$caravan", "$bTile", "arrived"),
        };
        SeedEndSteps(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, seed));
        SeedEndSteps(b, n);

        // The caravan's join point comes 2 s after it arrives; the run's last join point at its last timer stores the
        // seed, so the seed starts there and the facts describe it (ruling A96 d).
        IReadOnlyList<RigAction> actions = [new ConsoleAfterEvent("a", "caravan", 2, "joinpoint"), LastJoinPoint(n)];
        return new ScenarioPlan(o.Scenario, n, MakeFilled("a", o, a), MakeFilled("b", o, b),
            Settings(o, 0f, AutosaveUnit.Days),
            actions);
    }

    // B's in-process rejoin at the frame tick, then the speeds a return needs (Part C, the return speeds).
    private static IEnumerable<Item> Rejoin(SeedInfo seed, int speed, int? heldMap = null)
    {
        yield return new Item(RejoinTick, Timer(RejoinTick, "rejoin"));
        foreach (var step in ReturnSpeeds(seed, speed, heldMap))
            yield return new Item(RejoinTick, step);
    }

    // A run that makes a seed plays SeedGeneration.JoinPointGrace ticks past its last timer, so the join point sent at
    // the last timer completes before the clients quit.
    private static void SeedEndSteps(List<PlanStep> steps, int n) => EndSteps(steps, n + SeedGeneration.JoinPointGrace);

    private static RigAction LastJoinPoint(int n) => new ConsoleAt(n, "joinpoint");

    private static void EndSteps(List<PlanStep> steps, int n)
    {
        steps.Add(Timer(n, "mark", "end"));
        steps.Add(Event("end", "quit"));
    }

    // The frame: the server autosaves every minute and the console sends the join point at the frame tick.
    private static ScenarioPlan Framed(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b, int joinPointTick)
    {
        IReadOnlyList<RigAction> actions = [new ConsoleAt(joinPointTick, "joinpoint")];
        return new ScenarioPlan(o.Scenario, o.Ticks, MakeFilled("a", o, a), MakeFilled("b", o, b),
            Settings(o, 1f, AutosaveUnit.Minutes), actions);
    }

    internal static ServerSettingsSpec Settings(ScenarioOptions o, float autosaveInterval, AutosaveUnit unit) =>
        new(o.Port, o.Seed.Multifaction, o.Seed.AsyncTime, o.Mode, autosaveInterval, unit,
            o.Password ? "harness" : null, o.DebugMode);

    internal static Plan MakeFilled(string role, ScenarioOptions o, List<PlanStep> steps) =>
        MakePlan(role, o, steps.Select(s => Filled(s, o.Facts)).ToList());

    private static PlanStep Filled(PlanStep step, SeedFacts? facts) =>
        facts == null || step.Args.All(a => a.IndexOf('$') < 0)
            ? step
            : step with { Args = step.Args.Select(a => Fill(a, facts)).ToList() };

    /// Replaces every $name the facts hold; a name they lack stays, as the runner binds it during the run. A name is
    /// the longest run of name characters after the dollar sign, as the runner reads it.
    private static string Fill(string arg, SeedFacts facts)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < arg.Length)
        {
            if (arg[i] != '$')
            {
                sb.Append(arg[i++]);
                continue;
            }

            var end = i + 1;
            while (end < arg.Length && PlanText.IsBindName(arg.Substring(i + 1, end - i)))
                end++;
            var name = arg.Substring(i + 1, end - i - 1);
            sb.Append(name.Length > 0 && facts.Has(name) ? facts[name] : arg.Substring(i, end - i));
            i = end;
        }

        return sb.ToString();
    }
}
