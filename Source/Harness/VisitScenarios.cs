using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The scenarios of the visit link as two plans, server settings, rig actions and the expectations of the link checks
/// (plan visit-link, Tasks 26a and 26b): the gate rows VL1 to VL6 and VL14, then VL7 to VL13 and VL15 to VL19. A = Colonies[0] (faction Fa, map aMap) and
/// B = Colonies[1] (Fb, bMap). Every number a row names is an offset from the lead-in LeadIn: "at N" is
/// `when timer >= LeadIn + N`, "tick N" is `when tick == LeadIn + N` and the run is LeadIn + n ticks. The lead-in lets
/// B play, join its faction and set its baseline before anything of A's changes a speed or makes an edge (common head
/// rule 5). The marks count from the seed's start timer (StartShift); the series expectations hold absolute timers
/// and add it themselves.
public static class VisitScenarios
{
    /// The lead-in of every row (common head rule 5), in timer ticks.
    public const int LeadIn = 3600;

    /// The settings tables of every row (common head, "Settings and logs the rig depends on").
    public const string VisitToml =
        "[identity]\nfactions = \"Remember\"\n[lag]\nwaitSeconds = 20\n[offline]\nholdMaps = true\nmapSpeed = \"Owners\"\n";

    public static readonly IReadOnlyList<string> Names =
    [
        "vl1", "vl1b", "vl1s", "vl2", "vl3", "vl4", "vl5", "vl6", "vl14", "vl14v", "vl7", "vl7r", "vl8", "vl9", "vl10",
        "vl11", "vl12", "vl13", "vl15", "vl16", "vl17", "vl18", "vl19"
    ];

    // The row's n; the run is LeadIn + n.
    private static readonly IReadOnlyDictionary<string, int> RunLengths = new Dictionary<string, int>
    {
        ["vl1"] = 3000, ["vl1b"] = 3000, ["vl1s"] = 3000, ["vl2"] = 4800, ["vl3"] = 4800, ["vl4"] = 3600,
        ["vl5"] = 9300, ["vl6"] = 7200, ["vl14"] = 8700, ["vl14v"] = 5400, ["vl7"] = 12000, ["vl7r"] = 12000,
        ["vl8"] = 7500, ["vl9"] = 7500, ["vl10"] = 6600, ["vl11"] = 6000, ["vl12"] = 3000, ["vl13"] = 3600,
        ["vl15"] = 5400, ["vl16"] = 9000, ["vl17"] = 7500, ["vl18"] = 7200, ["vl19"] = 7200
    };

    // The rig budget table of the plan (revision 3: the lead-in is in the figures).
    private static readonly IReadOnlyDictionary<string, int> Minutes = new Dictionary<string, int>
    {
        ["vl1"] = 6, ["vl1b"] = 6, ["vl1s"] = 6, ["vl4"] = 6, ["vl2"] = 7, ["vl3"] = 7, ["vl14v"] = 7, ["vl5"] = 13,
        ["vl6"] = 10, ["vl14"] = 11, ["vl7"] = 11, ["vl7r"] = 11, ["vl8"] = 11, ["vl9"] = 11, ["vl10"] = 9,
        ["vl11"] = 7, ["vl12"] = 7, ["vl13"] = 7, ["vl15"] = 7, ["vl16"] = 11, ["vl17"] = 11, ["vl18"] = 11,
        ["vl19"] = 11
    };

    /// The ticks a run of the scenario plays when --ticks is not given: LeadIn + n.
    public static int DefaultTicks(string scenario) => LeadIn + RunLengths[scenario];

    /// The fewest ticks the row fits in: its default length. 0 for a scenario that is not a visit row.
    public static int MinTicks(string scenario) => RunLengths.ContainsKey(scenario) ? DefaultTicks(scenario) : 0;

    /// Every visit row builds with god mode and the debug tools (the visit and destroy verbs), so it needs
    /// `--debugmode`.
    public static bool NeedsDebugMode(string scenario) => Names.Contains(scenario);

    /// The planned minutes: the guard's figure for the ticks plus what the row's budget adds (the join and the
    /// restarts).
    public static int PlannedMinutes(string scenario, int ticks) =>
        Guard.PlannedMinutes(ticks) + Minutes[scenario] - Guard.PlannedMinutes(DefaultTicks(scenario));

    /// A text when the seed cannot carry the row, else null: a seed without async time, multifaction and two
    /// colonies, and for vl14v and vl16 the seed that is not the LowestWins one.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario)) return null;
        if (!(seed.Multifaction && seed.AsyncTime && seed.Colonies is { Count: >= 2 }))
            return $"{scenario} needs a seed with async time, multifaction and two colonies";
        if (scenario is "vl14v" or "vl16" && seed.Name != "two-colony-lw")
            return $"{scenario} needs the seed two-colony-lw";
        return null;
    }

    /// A text when the launch modes cannot carry the row, else null: vl12 reads the strip a windowed A draws, so A is
    /// windowed and B batch (`--mixed`). `run` refuses the other modes; the builder does not read the mode.
    public static string? ModeRefusal(string scenario, LaunchMode a, LaunchMode b) =>
        scenario == "vl12" && !(a == LaunchMode.Windowed && b == LaunchMode.Batch)
            ? "vl12 needs a windowed A and a batch B: run it with --mixed"
            : null;

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown visit scenario '{o.Scenario}'", nameof(o));
        if (Scenarios.Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo != null)
            throw new ArgumentException("--solo belongs to pods-usable and caravan-delivery", nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        if (Scenarios.TicksRefusal(o.Scenario, o.Ticks) is { } ticksRefusal)
            throw new ArgumentException(ticksRefusal, nameof(o));

        var r = RolesOf(o);
        return o.Scenario switch
        {
            "vl1" or "vl1b" or "vl1s" => Vl1(o, r),
            "vl2" => Vl2(o, r),
            "vl3" => Vl3(o, r),
            "vl4" => Vl4(o, r),
            "vl5" => Vl5(o, r),
            "vl6" => Vl6(o, r),
            "vl14" => Vl14(o, r),
            "vl14v" => Vl14V(o, r),
            "vl7" or "vl7r" => Vl7(o, r),
            "vl8" or "vl9" => Vl8(o, r),
            "vl10" => Vl10(o, r),
            "vl11" => Vl11(o, r),
            "vl12" => Vl12(o, r),
            "vl13" => Vl13(o, r),
            "vl15" => Vl15(o, r),
            "vl16" => Vl16(o, r),
            "vl17" => Vl17(o, r),
            _ => Vl18(o, r),
        };
    }

    // ---- The pieces every row shares ----

    private static string Toml(string mapSpeed, bool holdMaps = true) =>
        VisitToml.Replace("mapSpeed = \"Owners\"", $"mapSpeed = \"{mapSpeed}\"")
            .Replace("holdMaps = true", $"holdMaps = {(holdMaps ? "true" : "false")}");

    // `at N`: a timer step LeadIn + N. Its key orders it with the steps around it.
    private static Item At(int offset, string verb, params string[] args) =>
        new(offset, Timer(LeadIn + offset, verb, args));

    // `tick N`: a tick step at LeadIn + N; the cursor walks past it (G47), so its key only keeps the plan readable.
    private static Item TickAt(int offset, string verb, params string[] args) =>
        new(offset, new PlanStep(new PlanCondition(ConditionKind.TickEquals, LeadIn + offset), verb, args));

    private static Item Read(int offset, string name) => TickAt(offset, "link-read", name);

    private static Item Reconnect(int key, ScenarioOptions o) =>
        new(key, Event("reconnect", "connect", $"127.0.0.1:{Num(o.Port)}"));

    private static PlanStep After(int ticks, string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.TimerAfter, ticks), verb, args);

    // The start part (common head rule 2): devmode, the own faction, then the baseline speed (600 timer ticks after
    // the role's own playing, 300 for a restart's plan2) and, for a watcher row, the watcher right after it.
    // vl13 adds `visit-limit` after the faction (a playing step, before any edge); a restart of vl16 votes instead.
    private static List<PlanStep> StartPart(int faction, int map, int baseline, bool watcher, int delay = 600,
        int? limit = null, string baselineVerb = "speed")
    {
        var steps = new List<PlanStep>
        {
            When(Playing(), "devmode", "1"), When(Playing(), "join-faction", Num(faction))
        };
        if (limit is { } ticks) steps.Add(When(Playing(), "visit-limit", Num(ticks)));
        steps.Add(After(delay, baselineVerb, Num(baseline), Num(map)));
        if (watcher) steps.Add(After(0, "resume-paused", Num(map), Num(baseline)));
        return steps;
    }

    // vl1s' instance b: the spectator faction, no baseline and no watcher.
    private static List<PlanStep> SpectatorStart() =>
    [
        When(Playing(), "devmode", "1"), When(Playing(), "bind-spectators"),
        When(Playing(), "join-faction", "$spectators")
    ];

    private static List<PlanStep> Assemble(List<PlanStep> start, IEnumerable<Item> items, int end, bool ends = true)
    {
        var steps = new List<PlanStep>(start);
        steps.AddRange(Sorted(items.ToList()));
        if (ends) AddEnd(steps, end);
        return steps;
    }

    private static LinkExpect Ready(string? mode, params (int Map, int Speed)[] speeds) =>
        new("ready", Edges: 0, Held: [], Declined: 0, Dismissed: 0, Speeds: speeds, Mode: mode);

    private static int Abs(ScenarioOptions o, int offset) => StartShift.StartOf(o.Scenario, o.Seed) + LeadIn + offset;

    private static ScenarioPlan Finish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b, List<RigAction> actions,
        List<LinkExpect> expects, LinkSeriesExpects? series = null, string mapSpeed = "Owners",
        string? timeControl = null, IReadOnlyList<string>? absentServerLines = null, bool holdMaps = true,
        RigTimings? timings = null)
    {
        actions.Insert(0, FactionAdd(o));
        var settings = new ServerSettingsSpec(o.Port, o.Seed.Multifaction, o.Seed.AsyncTime, o.Mode, 0f,
            AutosaveUnit.Days, o.Password ? "harness" : null, true, Toml(mapSpeed, holdMaps), timeControl);
        return StartShift.Apply(o, new ScenarioPlan(o.Scenario, o.Ticks, MakePlan("a", o, a), MakePlan("b", o, b),
            settings, actions, Timings: timings, LinkExpects: expects, LinkSeries: series,
            AbsentServerLines: absentServerLines));
    }

    // ---- The rows ----

    // vl1: the plain link. vl1b: A's baseline is a pause and nobody watches, so the group starts paused. vl1s: B is a
    // spectator, the stand-in for client S (the local faction differs, the census must not).
    private static ScenarioPlan Vl1(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var paused = o.Scenario == "vl1b";
        var spectator = o.Scenario == "vl1s";
        var plain = o.Scenario == "vl1";
        var aSpeed = paused ? 0 : 2;

        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), Read(1140, "linked"),
            Read(1800, "steady")
        };
        if (plain) aItems.Add(At(2700, "save-replay", "vl1.zip"));
        var a = Assemble(StartPart(r.AFaction, r.AMap, aSpeed, watcher: !paused), aItems, n);

        var bItems = new List<Item> { Read(0, "ready"), Read(1140, "linked"), Read(1800, "steady") };
        var b = Assemble(spectator ? SpectatorStart() : StartPart(r.BFaction, r.BMap, 1, watcher: plain), bItems, n);

        var ready = spectator ? Ready(null, (r.AMap, aSpeed)) : Ready(null, (r.AMap, aSpeed), (r.BMap, 1));
        IReadOnlyList<(int Map, int Speed)>? linkedSpeeds = null;
        if (!spectator)
            linkedSpeeds = paused ? [(r.AMap, 0), (r.BMap, 0)] : [(r.AMap, 1), (r.BMap, 1)];
        var linked = new LinkExpect("linked", Edges: 1, Group: [r.AMap, r.BMap], Speeds: linkedSpeeds,
            Started: 1);
        var steady = linked with
        {
            Name = "steady", RunningFrom = plain ? new LinkRunningFrom("linked", 600, 720) : null
        };
        return Finish(o, a, b, [], [ready, linked, steady]);
    }

    // vl2: no watcher, so the speed requests are the only pauses. The four commands route to the sender's own map.
    private static ScenarioPlan Vl2(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1320, "c1"), (1620, "c2"), (1920, "c3"), (2220, "c4") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(1200, "speed", "2", Num(r.AMap)), At(1800, "speed", "0", Num(r.AMap))
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(1500, "speed", "1", Num(r.BMap)), At(2100, "speed", "1", Num(r.BMap))
        };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n);

        var expects = new List<LinkExpect> { Ready(null, (r.AMap, 1), (r.BMap, 1)) };
        var speeds = new[] { 2, 1, 0, 1 };
        for (var i = 0; i < reads.Length; i++)
        {
            var both = new[] { (r.AMap, speeds[i]), (r.BMap, speeds[i]) };
            expects.Add(new LinkExpect(reads[i].Item2, "a", Edges: 1, Speeds: both, Route: r.AMap));
            expects.Add(new LinkExpect(reads[i].Item2, "b", Edges: 1, Speeds: both, Route: r.BMap));
        }

        var series = new LinkSeriesExpects(Ticks:
            [new LinkTicksExpect(Abs(o, 2400), Abs(o, 3000), [r.AMap, r.BMap], 300)]);
        return Finish(o, a, b, [], expects, series, absentServerLines: ["Time control: dropped "]);
    }

    // vl3: B's colony meets a hostile pawn; the shared slowdown holds both maps at Normal, then lifts. Beats fall on
    // multiples of 600, so a series timer at offset 2100 reads a beat in [1800, 2400] (inside the slowdown) and one at
    // 3300 reads a beat in [3000, 3600] (after the slowdown ends at 2900 or later). Autosave is off (Finish).
    private static ScenarioPlan Vl3(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), At(1200, "speed", "2", Num(r.AMap)),
            Read(1700, "forced"), Read(3100, "cleared")
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(1500, "force-normal", Num(r.BMap)), At(2100, "hostile-clear", Num(r.BMap)),
            Read(1700, "forced"), Read(3100, "cleared")
        };
        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 2, true), bItems, n);

        var both = new[] { (r.AMap, 2), (r.BMap, 2) };
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 2)), new("forced", Edges: 1, Speeds: both),
            new("cleared", Edges: 1, Speeds: both)
        };
        var series = new LinkSeriesExpects(Rates:
        [
            new LinkRateExpect(Abs(o, 2100), [r.AMap, r.BMap], 1.0),
            new LinkRateExpect(Abs(o, 3300), [r.AMap, r.BMap], 3.0)
        ]);
        return Finish(o, a, b, [], expects, series);
    }

    // vl4: the linger and the end; unlinked maps split, each at its own speed.
    private static ScenarioPlan Vl4(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1200, "linked"), (2100, "ended"), (2500, "apart") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(1500, "visit-leave", Num(r.AFaction), Num(r.BMap)), At(2200, "speed", "0", Num(r.AMap))
        };
        var bItems = new List<Item> { Read(0, "ready") };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), new("linked", Edges: 1),
            new("ended", Edges: 0, Ended: 1, Reason: "visitors_left"),
            new("apart", Edges: 0, Speeds: [(r.AMap, 0), (r.BMap, 1)])
        };
        return Finish(o, a, b, [], expects);
    }

    // The plan2 of a restarted B (common head rule 6): the start part and the row's step 300 ticks after its return.
    private static Plan RestartPlan(ScenarioOptions o, Roles r, IEnumerable<Item> items, int end, string role = "b",
        string baselineVerb = "speed") =>
        MakePlan(role, o, Assemble(StartPart(r.FactionOf(role), r.MapOf(role), 1, false, delay: 300,
            baselineVerb: baselineVerb), items, end));

    // vl5: a console join point (A and B reload), a rejoin of B and a fresh process for B, all while linked.
    private static ScenarioPlan Vl5(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1400, "before-jp"), (1700, "after-jp"), (2900, "after-rejoin") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), At(1800, "speed", "3", Num(r.AMap)),
            Read(8700, "after-restart")
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(2100, "speed", "1", Num(r.BMap)), At(2400, "rejoin"),
            new(2400, After(300, "speed", "1", Num(r.BMap))), At(4200, "quit")
        };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n, ends: false);
        var plan2 = RestartPlan(o, r, [Read(8700, "after-restart")], n);

        List<RigAction> actions =
        [
            new ConsoleAt(LeadIn + 1500, "joinpoint"), new RestartInstanceAfterQuit("b", plan2, DelaySeconds: 20)
        ];
        var linked = new[] { r.AMap, r.BMap };
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)),
            new("before-jp", Edges: 1, Group: linked), new("after-jp", Edges: 1, Group: linked),
            new("after-rejoin", Edges: 1, Group: linked, RunningFrom: new LinkRunningFrom("after-jp", 1100, 1300)),
            new("after-restart", Edges: 1, Suspended: 0, Held: [])
        };
        return Finish(o, a, b, actions, expects);
    }

    // vl6: holds on, no watcher. A rejoin of B, then a server restart that both roles reconnect to.
    private static ScenarioPlan Vl6(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[]
        {
            (1700, "before-rejoin"), (2500, "after-rejoin"), (2990, "before-restart"), (3900, "held"),
            (5100, "resumed")
        };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), TickAt(3000, "mark", "restart"),
            Reconnect(3000, o), At(4200, "speed", "1", Num(r.AMap))
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(1800, "rejoin"), TickAt(3000, "mark", "restart"), Reconnect(3000, o),
            At(4500, "speed", "1", Num(r.BMap))
        };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n);

        var one = new[] { (r.AMap, 1), (r.BMap, 1) };
        var maps = new[] { r.AMap, r.BMap };
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)),
            new("before-rejoin", Edges: 1, Declined: 0, Dismissed: 0, Speeds: one),
            new("after-rejoin", Edges: 1, Declined: 0, Dismissed: 0, Speeds: one,
                RunningFrom: new LinkRunningFrom("before-rejoin", 700, 900)),
            new("before-restart", Edges: 1, Declined: 0, Dismissed: 0, Speeds: one),
            new("held", Edges: 1, Suspended: 1, Held: maps, Started: 1, Speeds: [(r.AMap, 0), (r.BMap, 0)],
                RunningFrom: new LinkRunningFrom("before-restart", 0, 600)),
            new("resumed", Edges: 1, Suspended: 0, Held: [])
        };
        return Finish(o, a, b, [new RestartServerAfterMark("restart")], expects);
    }

    // vl14: five doubled commands under mapSpeed Everyone, a resync of B and a restart of B.
    private static ScenarioPlan Vl14(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1600, "d1"), (1900, "d2"), (2200, "d3"), (2500, "d4"), (3300, "d5") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(1500, "double", "speed", Num(r.AMap), "0", Num(r.BMap), "1"),
            At(1800, "double", "speed", Num(r.BMap), "2", Num(r.AMap), "3"),
            At(2100, "double", "speed", Num(r.AMap), "1", Num(r.BMap), "3"),
            At(2400, "double", "speed", Num(r.BMap), "2", Num(r.AMap), "0"),
            At(3200, "double", "speed", Num(r.AMap), "3", Num(r.BMap), "2"), Read(8100, "d6")
        };
        var bItems = new List<Item> { Read(0, "ready"), At(3600, "quit") };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n, ends: false);
        var plan2 = RestartPlan(o, r, [Read(8100, "d6")], n);

        List<RigAction> actions =
        [
            new ConsoleAt(LeadIn + 3000, "resync HarnessB"), new RestartInstanceAfterQuit("b", plan2, DelaySeconds: 20)
        ];
        var maps = new[] { r.AMap, r.BMap };
        var expects = new List<LinkExpect> { Ready(null, (r.AMap, 1), (r.BMap, 1)) };
        expects.AddRange(reads.Select(x => new LinkExpect(x.Item2, Edges: 1)));
        expects.Add(new LinkExpect("d6", Edges: 1, Suspended: 0, Held: []));
        var lowest = new[] { 0, 2, 1, 0, 2 };
        var follows = reads.Select((x, i) => new LinkDoubleFollow(i, x.Item2, maps, lowest[i])).ToList();
        return Finish(o, a, b, actions, expects, new LinkSeriesExpects(Double: new LinkDoubleExpect(2, follows)),
            "Everyone");
    }

    // vl14v: LowestWins; votes in two orders and the lowest over A's and B's votes for the two ids.
    private static ScenarioPlan Vl14V(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1600, "v1"), (1900, "v2"), (2200, "v3") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(1500, "double", "vote", Num(r.AMap), "2", Num(r.BMap), "1"),
            At(1800, "double", "vote", Num(r.BMap), "3", Num(r.AMap), "2"),
            At(2100, "double", "vote", Num(r.AMap), "0", Num(r.BMap), "2")
        };
        var bItems = new List<Item> { Read(0, "ready"), At(1500, "vote", "2", Num(r.BMap)) };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n);

        const string mode = "LowestWins";
        var maps = new[] { r.AMap, r.BMap };
        var expects = new List<LinkExpect> { Ready(mode, (r.AMap, 1), (r.BMap, 1)) };
        expects.AddRange(reads.Select(x => new LinkExpect(x.Item2, Edges: 1, Mode: mode)));
        var lowest = new[] { 1, 2, 0 };
        var follows = reads.Select((x, i) => new LinkDoubleFollow(i, x.Item2, maps, lowest[i])).ToList();
        return Finish(o, a, b, [], expects, new LinkSeriesExpects(Double: new LinkDoubleExpect(2, follows)),
            "Everyone", mode);
    }

    // ---- Task 26b: the remaining rows ----

    // The most a rise in a counter may show: DrawsFrom with this maximum reads "grew".
    private const int Many = 1_000_000;

    private static LinkExpect For(string role, LinkExpect x) => x with { Role = role };

    // vl7 and vl7r: no watchers, a baseline of speed 4 on the old map and 0 on the other, so the old map's date runs
    // 100,000 ticks ahead. Superfast runs 12 map ticks a timer tick when nothing happens, bMap runs it from the seed's
    // start until B's baseline at about 2,610 (about 31,000 map ticks) and A's Ultrafast starts near 613, so the lead
    // passes 100,000 near offset 5,300 at 12x (later at 6x); then a probe at 5,700, the pods at 6,000 and two arrival
    // probes 600 ticks apart. vl7r has B's map as the old one and the pods go from bMap to aMap. The probes run on both roles.
    // No verdict beyond the common checks: the probe values are reported to the lead.
    private static ScenarioPlan Vl7(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reverse = o.Scenario == "vl7r";
        var (from, to) = reverse ? (r.BMap, r.AMap) : (r.AMap, r.BMap);
        var aSpeed = reverse ? 0 : 4;
        var bSpeed = reverse ? 4 : 0;
        List<Item> Items() =>
        [
            Read(0, "ready"), At(5700, "probe", "before", Num(from)), At(9300, "probe", "arrive", Num(to)),
            At(9900, "probe", "arrive", Num(to))
        ];

        var aItems = Items();
        var bItems = Items();
        (reverse ? bItems : aItems).Add(At(6000, "visit-pods", Num(from), Num(to), "2"));
        var a = Assemble(StartPart(r.AFaction, r.AMap, aSpeed, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, bSpeed, false), bItems, n);
        return Finish(o, a, b, [], [Ready(null, (r.AMap, aSpeed), (r.BMap, bSpeed))]);
    }

    // vl8: B quits at 1800 while A visits bMap; vl9 is the mirror (A quits and returns, B reads). The restart is the
    // quitter's plan2, whose reading is at 4,500 over the quit (common head rules 4 and 6).
    private static ScenarioPlan Vl8(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var mirror = o.Scenario == "vl9";
        var quitter = mirror ? "a" : "b";
        var aItems = new List<Item> { Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2") };
        var bItems = new List<Item> { Read(0, "ready") };
        var (away, stay) = mirror ? (aItems, bItems) : (bItems, aItems);
        away.Add(At(1800, "quit"));
        stay.Add(Read(3300, "held"));
        stay.Add(Read(6300, "back"));

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n, ends: !mirror);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n, ends: mirror);
        var plan2 = RestartPlan(o, r, [Read(6300, "back")], n, quitter);
        List<RigAction> actions = [new RestartInstanceAfterQuit(quitter, plan2, DelaySeconds: 20)];

        var held = mirror
            ? new LinkExpect("held", "b", Edges: 1, Suspended: 1, Held: [r.AMap], Speeds: [(r.BMap, 1)])
            : new LinkExpect("held", "a", Edges: 1, Suspended: 1, Held: [r.BMap], Speeds: [(r.AMap, 1)],
                StatsSuspended: 1);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), held, new("back", Edges: 1, Suspended: 0, Held: [])
        };
        return Finish(o, a, b, actions, expects);
    }

    // vl10: B declines, A keeps and ends, and the dismissal and the decline last across leaves and visits.
    private static ScenarioPlan Vl10(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[]
        {
            (1700, "declined"), (2900, "still-declined"), (3250, "relinked"), (3380, "kept-b"), (3500, "kept-a"),
            (3800, "dismissed"), (4700, "still-dismissed"), (6000, "relinked-again")
        };
        var pair = new[] { Num(r.BMap), Num(r.AFaction) };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "1"),
            At(1800, "visit-leave", Num(r.AFaction), Num(r.BMap)),
            At(2400, "visit", Num(r.AFaction), Num(r.BMap), "1"), At(3400, "keep-link", pair),
            At(3600, "end-link", pair), At(4000, "visit-leave", Num(r.AFaction), Num(r.BMap)),
            At(4100, "visit", Num(r.AFaction), Num(r.BMap), "1"),
            At(5000, "visit-leave", Num(r.AFaction), Num(r.BMap)),
            At(5500, "visit", Num(r.AFaction), Num(r.BMap), "1")
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(1500, "end-link", pair), At(3000, "link-again", pair), At(3300, "keep-link", pair)
        };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)),
            // kept-b: the 80 ticks after the Keep hold one or two censuses (60 running ticks each), so 0 to 120.
            new("declined", Edges: 0, Declined: 1), new("still-declined", Edges: 0, Declined: 1),
            new("relinked", Edges: 1, Declined: 0), new("kept-b", Edges: 1, Running: new LinkRange(0, 120)),
            new("kept-a", Edges: 1, Refused: 1, RunningFrom: new LinkRunningFrom("kept-b", 60, 180)),
            new("dismissed", Edges: 0, Dismissed: 1), new("still-dismissed", Edges: 0, Dismissed: 1),
            new("relinked-again", Edges: 1, Dismissed: 0)
        };
        return Finish(o, a, b, [], expects);
    }

    // vl11 (the stand-in of deviation 22): mutual visits make two edges in one group; A's End leaves the other edge.
    private static ScenarioPlan Vl11(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "1"),
            At(3000, "end-link", Num(r.BMap), Num(r.AFaction)), Read(1800, "linked"), Read(3300, "after-end")
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(1200, "visit", Num(r.BFaction), Num(r.AMap), "1"), Read(1800, "linked"),
            Read(3300, "after-end")
        };
        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);
        var group = new[] { r.AMap, r.BMap };
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), new("linked", Edges: 2, Group: group),
            new("after-end", Edges: 1, Group: group)
        };
        return Finish(o, a, b, [], expects);
    }

    // vl12: vl1's plan with A windowed (the strip is drawn) and B batch (it is not), and a reading after the leave.
    private static ScenarioPlan Vl12(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1140, "linked"), (1260, "drawn"), (1800, "steady"), (2500, "ended"), (2700, "after-leave") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(2000, "visit-leave", Num(r.AFaction), Num(r.BMap))
        };
        var bItems = new List<Item> { Read(0, "ready") };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 2, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 2), (r.BMap, 1)), new("linked", Edges: 1, Started: 1),
            For("a", new LinkExpect("drawn", Edges: 1, Messages: 1, DrawsFrom: new LinkRunningFrom("linked", 1, Many))),
            For("a", new LinkExpect("steady", Edges: 1, DrawsFrom: new LinkRunningFrom("drawn", 1, Many))),
            For("a", new LinkExpect("ended", Edges: 0)),
            For("a", new LinkExpect("after-leave", Edges: 0, Messages: 2, DrawsFrom: new LinkRunningFrom("ended", 0, 0)))
        };
        foreach (var name in new[] { "drawn", "steady", "after-leave" })
            expects.Add(For("b", new LinkExpect(name, Draws: 0)));
        return Finish(o, a, b, [], expects);
    }

    // vl13: the census limit is 600 running ticks on both instances (a playing step, before any edge), the edge ends
    // by `time_limit` with the visitors still present and the dismissal lifts after the leave.
    private static ScenarioPlan Vl13(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[] { (1800, "expired"), (2300, "still-out"), (2900, "cleared"), (3400, "relinked") };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(2400, "visit-leave", Num(r.AFaction), Num(r.BMap)), At(3000, "visit", Num(r.AFaction), Num(r.BMap), "2")
        };
        var bItems = new List<Item> { Read(0, "ready") };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true, limit: 600), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true, limit: 600), bItems, n);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)) with { Limit = 600 },
            new("expired", Edges: 0, Dismissed: 1, Ended: 1, Reason: "time_limit", Limit: 600),
            new("still-out", Edges: 0), new("cleared", Edges: 0, Dismissed: 0), new("relinked", Edges: 1)
        };
        return Finish(o, a, b, [], expects);
    }

    // vl15: a hostile relation ends the link and the dismissal stands while the visitors stay; peace and the linger
    // let the next visit link.
    private static ScenarioPlan Vl15(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var reads = new[]
        {
            (1500, "linked"), (2100, "war"), (2650, "stay"), (2950, "neutral-stay"), (3500, "calm"),
            (4500, "relinked")
        };
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"),
            At(1800, "set-relation", Num(r.BFaction), "hostile"), At(2700, "set-relation", Num(r.BFaction), "neutral"),
            At(3000, "visit-leave", Num(r.AFaction), Num(r.BMap)), At(3600, "visit", Num(r.AFaction), Num(r.BMap), "2")
        };
        var bItems = new List<Item> { Read(0, "ready") };
        foreach (var (t, name) in reads)
        {
            aItems.Add(Read(t, name));
            bItems.Add(Read(t, name));
        }

        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), new("linked", Edges: 1),
            new("war", Edges: 0, Dismissed: 1, Reason: "colonies_at_war"), new("stay", Edges: 0, Dismissed: 1),
            new("neutral-stay", Edges: 0, Dismissed: 1), new("calm", Edges: 0, Dismissed: 0),
            new("relinked", Edges: 1)
        };
        return Finish(o, a, b, [], expects);
    }

    // vl16: LowestWins on the lw seed with votes that name the voter's own map. B's quit holds bMap, A visits it while
    // it is held (the new edge starts suspended) and B's restarted instance votes (the lift and the resume).
    private static ScenarioPlan Vl16(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        const string mode = "LowestWins";
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "1"), At(1500, "vote", "0", Num(r.AMap)),
            At(2100, "visit-leave", Num(r.AFaction), Num(r.BMap)), At(3300, "vote", "2", Num(r.AMap)),
            At(3600, "visit", Num(r.AFaction), Num(r.BMap), "1"), Read(1800, "paused"), Read(2900, "apart"),
            Read(3900, "held"), Read(7500, "resumed")
        };
        var bItems = new List<Item>
        {
            Read(0, "ready"), At(2700, "vote", "1", Num(r.BMap)), At(3000, "quit"), Read(1800, "paused"),
            Read(2900, "apart")
        };
        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, false), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, false), bItems, n, ends: false);
        var plan2 = RestartPlan(o, r, [Read(7500, "resumed")], n, "b", "vote");
        List<RigAction> actions = [new RestartInstanceAfterQuit("b", plan2, DelaySeconds: 20)];

        var expects = new List<LinkExpect>
        {
            Ready(mode, (r.AMap, 1), (r.BMap, 1)),
            new("paused", Edges: 1, Speeds: [(r.AMap, 0), (r.BMap, 0)], Mode: mode),
            new("apart", Edges: 0, Speeds: [(r.AMap, 0), (r.BMap, 1)], Mode: mode),
            new("held", Edges: 1, Suspended: 1, Held: [r.BMap], Mode: mode),
            new("resumed", Edges: 1, Suspended: 0, Held: [], Mode: mode)
        };
        return Finish(o, a, b, actions, expects, timeControl: mode);
    }

    // vl17: holdMaps = false, so B's absence holds nothing; A reads the active edge, then B's restarted instance reads.
    private static ScenarioPlan Vl17(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), Read(3000, "active"),
            Read(6300, "back")
        };
        var bItems = new List<Item> { Read(0, "ready"), At(1800, "quit") };
        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n, ends: false);
        var plan2 = RestartPlan(o, r, [Read(6300, "back")], n);
        List<RigAction> actions = [new RestartInstanceAfterQuit("b", plan2, DelaySeconds: 20)];

        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), new("active", "a", Suspended: 0, Held: [], Edges: 1, Group: [r.AMap, r.BMap],
                Speeds: [(r.AMap, 1), (r.BMap, 1)]),
            new("back", Edges: 1, Suspended: 0, Held: [])
        };
        return Finish(o, a, b, actions, expects, holdMaps: false);
    }

    // The first offset at or above 4097 whose Timer (offset + L + the seed's start) is 17 modulo 60: a step there falls
    // between two censuses (common head rule 3).
    private static int NonCensusOffset(ScenarioOptions o)
    {
        var start = StartShift.StartOf(o.Scenario, o.Seed);
        var offset = 4097;
        while ((offset + LeadIn + start) % 60 != 17) offset++;
        return offset;
    }

    // vl18: A founds a second home map while linked (about 3 minutes of generation, so 180 s timings); vl19 then
    // removes it at a Timer that is not a census value. The tile argument of found-home is recorded only: the debug
    // action picks its own tile.
    private static ScenarioPlan Vl18(ScenarioOptions o, Roles r)
    {
        var n = o.Ticks;
        var remove = o.Scenario == "vl19";
        var last = remove ? "removed" : "steady";
        var aItems = new List<Item>
        {
            Read(0, "ready"), At(900, "visit", Num(r.AFaction), Num(r.BMap), "2"), Read(1500, "linked"),
            At(2000, "found-home", "0"), Read(3900, "founded"), Read(5400, last)
        };
        if (remove) aItems.Add(At(NonCensusOffset(o), "remove-map", "$newHome"));
        var bItems = new List<Item>
        {
            Read(0, "ready"), Read(1500, "linked"), Read(3900, "founded"), Read(5400, last)
        };
        var a = Assemble(StartPart(r.AFaction, r.AMap, 1, true), aItems, n);
        var b = Assemble(StartPart(r.BFaction, r.BMap, 1, true), bItems, n);

        var speeds = new[] { (r.AMap, 1), (r.BMap, 1) };
        var expects = new List<LinkExpect>
        {
            Ready(null, (r.AMap, 1), (r.BMap, 1)), new("linked", Edges: 1, HomeCount: 1),
            new("founded", Edges: 1, HomeCount: 2, Speeds: speeds),
            new(last, Edges: 1, HomeCount: remove ? 1 : 2, Speeds: speeds)
        };
        var timings = RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) };
        return Finish(o, a, b, [], expects, timings: timings);
    }
}
