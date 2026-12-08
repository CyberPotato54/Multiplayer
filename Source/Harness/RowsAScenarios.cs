using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rig rows of the v0.1.3 carry-over streams that were built after the merge (branch fix/v013-rows-a): the viewer
/// count after a rejoin (R-VTR1, R-VTR2), the forged faction ids (R-FID1) and the held caravans (R-CAR1 to R-CAR4 and the new, unproven R-CAR5 `car-pods`).
///
/// Frame: A plays the host faction, B joins its own colony (or the host faction on a seed with one colony); each views its
/// own map; `mark start`. The steps of a row start at ActAt, after B has joined. Each plan ends with `expect-no-error`
/// just before its end. The digests and the rig's verdict apply to every row with no extra step.
public static class RowsAScenarios
{
    public const string VtrRow = "vtr-rejoin", VtrLongRow = "vtr-rejoin-long";

    /// R-VTR3: the viewer counts after a server stop and start. `vtr-restart` has a console join point before the stop (the
    /// replay starts at it); `vtr-restart-nojp` has none (the replay starts at timer 0).
    public const string VtrRestartRow = "vtr-restart", VtrRestartNoJpRow = "vtr-restart-nojp";

    /// R-FID1 (F4): forged moves into a faction id, then an honest new colony.
    public const string FactionIdsRow = "faction-ids";

    public static readonly IReadOnlyList<string> Names = [VtrRow, VtrLongRow, VtrRestartRow, VtrRestartNoJpRow, FactionIdsRow, CarHoldRow, CarJoinRow, CarMemberRow, CarPodsRow];

    /// A's row steps start at this timer of play, after B has joined.
    public const int ActAt = 3600;

    // The end check runs this many timers before the end mark.
    private const int EndCheckBefore = 120;

    // ---- R-VTR1 and R-VTR2: the viewer count after a rejoin ----

    /// The timers after ActAt: the console join point, B's rejoin from it, the readings after the return, A's move to B's
    /// map and the readings after the move. The rejoin comes JoinPointGap timers after the join point: the server builds the
    /// join point asynchronously (a client snapshots, compresses and uploads two maps, which takes some seconds), and a rejoin
    /// before it completed is served the older world, which replays every count, so the suspected defect would never be exercised.
    /// 800 timers are 15 to 27 s at the rig's 30 to 53 timers a second; the rig also checks the order (JoinOrderCheck: the server's
    /// `Join point completed` line must precede B's rejoin step, else the run is inconclusive `joinpoint-order`).
    /// B's return takes 60 to 90 s, which is 1,800 to 4,800 timers; ReadAt lies after the slowest return and the settle step
    /// (RejoinAt + 4,800 + SettleTimers is before it), and A moves a full 1,200 timers after the readings, so a reading never
    /// follows a move of A that it does not expect.
    public const int JoinPointAt = ActAt + 200, JoinPointGap = 800, RejoinAt = JoinPointAt + JoinPointGap, SettleTimers = 300,
        ReadAt = ActAt + 7000, MoveAt = ReadAt + 1200, MovedReadAt = MoveAt + 600;

    /// The timers R-VTR2 keeps running after the readings. A thing that ticks every tick on one PC and every 15th tick on
    /// another draws a different number of random numbers, so the digest of the two PCs differs soon after, and the digest
    /// runs the whole window. 30,000 timers are about 180,000 ticks of a map at speed 3 (six ticks a timer), three game days,
    /// the span in which every pawn needs, hediffs and mind states have run thousands of intervals; the run takes about
    /// ten minutes of rig time.
    public const int LongWindow = 30000;

    // The timers after the last reading that the row keeps running (the end check and the end mark).
    private const int Tail = 1200;

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        VtrRow => 14000,
        VtrLongRow => ReadAt + LongWindow + Tail,
        VtrRestartRow or VtrRestartNoJpRow => RestartReadAt + Tail,
        FactionIdsRow => 9000,
        CarHoldRow => CarHoldRunTicks,
        CarJoinRow => CarJoinRunTicks,
        CarMemberRow => CarMemberRunTicks,
        CarPodsRow => CarPodsRunTicks,
        _ => 18000,
    };

    /// The least --ticks the row's frame fits in (the last reading and the end check).
    public static int MinTicks(string scenario) => scenario switch
    {
        VtrRow => MovedReadAt + 600,
        VtrRestartRow or VtrRestartNoJpRow => DefaultTicks(scenario),
        VtrLongRow or FactionIdsRow or CarHoldRow or CarJoinRow or CarMemberRow or CarPodsRow => DefaultTicks(scenario),
        _ => 0,
    };

    /// Whether the scenario needs the server's debug mode: the rows that form a control caravan (form-instant is a debug button).
    public static bool NeedsDebugMode(string scenario) => scenario is CarHoldRow or CarJoinRow;

    /// A text when the seed cannot carry the row, else null; null for a scenario that is no row of this class.
    public static string? Refusal(string scenario, SeedInfo seed) =>
        scenario == FactionIdsRow && !seed.Multifaction ? $"{scenario} needs a seed with multifaction"
        : scenario is CarHoldRow or CarJoinRow or CarMemberRow or CarPodsRow ? CarRefusal(scenario, seed)
        : null;

    /// The first fact the row reads that the facts lack, else null. The rows read no fact: the maps come from the seed.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        var names = scenario switch
        {
            CarHoldRow or CarJoinRow or CarMemberRow => ["aTile", "caravan"],
            CarPodsRow => PodsFacts,
            _ => Array.Empty<string>(),
        };
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    /// The map each role views: the first two colonies' maps of a seed that has two, else the seed's one map for both.
    public static (int AMap, int BMap) MapsOf(SeedInfo seed)
    {
        if (seed.Colonies is { Count: >= 2 } colonies)
            return (colonies[0].MapId, colonies[1].MapId);
        var only = seed.MapIds.Count > 0 ? seed.MapIds[0] : 0;
        return (only, only);
    }

    /// The maps the row reads, each once, in order.
    public static IReadOnlyList<int> ReadMaps(SeedInfo seed)
    {
        var (a, b) = MapsOf(seed);
        return a == b ? [a] : [a, b];
    }

    /// The number of players really looking at the map when A views `aMap` and B views `bMap`.
    public static int Looking(int map, int aMap, int bMap) => (map == aMap ? 1 : 0) + (map == bMap ? 1 : 0);

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown row '{o.Scenario}'", nameof(o));
        if (Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo != null)
            throw new ArgumentException($"--solo does not apply to {o.Scenario}", nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        return StartShift.Apply(o, o.Scenario switch
        {
            FactionIdsRow => FactionIds(o),
            CarHoldRow or CarJoinRow or CarMemberRow => CarHold(o),
            CarPodsRow => CarPods(o),
            VtrRestartRow or VtrRestartNoJpRow => VtrRestart(o),
            _ => VtrRows(o),
        });
    }

    // ---- R-FID1 `faction-ids` (F4) ----

    /// The timers of the row after the start: two console join points that give the server the world's faction list, B's reading
    /// of its own faction (RecordAt, which B takes at the rig's `faction-list` signal when that comes later), the three forged moves
    /// 100 timers apart, and the reading after them. B then runs the plan of
    /// second-colony: it founds a colony, which the server must accept, and its forced join point lists it.
    public const int ListAt = 1500, RecordAt = 2100, ForgeAt = 2150, ReadAfterAt = 2650;

    // The end read of B's faction comes this many timers before the end mark.
    private const int FactionReadBefore = 300;

    /// The moves the server must refuse, in the order B forges them (ForgedFaction.Kinds), and the colonies the honest creation adds.
    public const int ForgedMoves = 3, HonestColonies = 1;

    // The plan is the plan of second-colony (A plays the host colony, B joins as no colony's member and founds one on a tile
    // near A's, with the join points that follow the creation) with B's forged moves before the creation. B records its faction
    // and reads it again after the forgeries: a refused move leaves it as it was, and a server that lets a forged id in changes
    // it (the server's answer to an accepted move is a ServerSetFactionPacket). After the creation the read must differ from the
    // first: the honest colony was accepted. The server log is judged at the end (FactionListCheck): the list lines of the join
    // points, the three refusals, and a player colony count that grew by one with a next id that rose.
    private static ScenarioPlan FactionIds(ScenarioOptions o)
    {
        var basePlan = Scenarios.Build(o with { Scenario = "second-colony" });
        var b = basePlan.PlanB.Steps.ToList();
        // B's first forged step waits for the rig's signal that the server has the list (FactionListCheck.GateOpen), not for a
        // timer: B's timers are past when B joins late, and the console join points that give the list run only after both roles play.
        var forged = new List<PlanStep> { Event(FactionListCheck.GateSignal, "expect-read", "own-faction", "-", "*>f0") };
        for (var i = 0; i < ForgedFaction.Kinds.Count; i++)
            forged.Add(At(ForgeAt + 100 * i, "forge-set-faction", ForgedFaction.Kinds[i]));
        forged.Add(At(ReadAfterAt, "expect-read", "own-faction", "-", "$f0"));
        b.InsertRange(0, forged);
        var end = b.FindIndex(s => s.Verb == "mark" && s.Args.Count == 1 && s.Args[0] == "end");
        b.Insert(end, At(o.Ticks - FactionReadBefore, "expect-read", "own-faction", "-", "!$f0"));
        var actions = new List<RigAction>(basePlan.Actions)
        {
            new ConsoleAt(ListAt, "joinpoint"), new ConsoleAt(ListAt + 300, "joinpoint")
        };
        return basePlan with
        {
            Name = o.Scenario,
            PlanB = basePlan.PlanB with { Steps = b },
            Actions = actions,
            Output = null,
            FactionList = new FactionListExpect(ForgedMoves, HonestColonies),
        };
    }

    // ---- R-CAR1, R-CAR2 `car-hold`, R-CAR3 `car-hold-join`, R-CAR4 `car-hold-member` (A5): the held caravans ----
    // R-CAR5 (pods in flight) is `car-pods` below: new, unproven, a solo row (A is the last player at its quit). The plan-away names of
    // R-CAR3 and R-CAR4 are away-caravan-join and away-caravan-member.

    public const string CarHoldRow = "car-hold", CarJoinRow = "car-hold-join", CarMemberRow = "car-hold-member";

    /// The timers of the rows, counted as the other rows count them (ticks of play from the seed's start). A sends the seed's caravan
    /// home just before it leaves (CarGotoAt) so that little of its path is walked when the hold begins (B plays, so the hold begins when
    /// A's presence is lost, after the quit and the exit of the process, and the pause follows within a few timers: an assumption of the
    /// first run that the hold is on by CarHoldFrom, 2,400 timers after the quit step). B forms its control caravan from its own
    /// colonist (form-open, a count, form-instant, the caravan's id) and sends it toward A's tile only CarControlGoAt, shortly before the
    /// baseline, so it has the path left to walk through the window. B reads its baseline of both caravans at CarHoldFrom and again
    /// CarHeldWindow timers later. The window is 1,200 timers, 7,200 world ticks at speed 3 (six ticks a timer): food falls, rot grows
    /// and a walking caravan's cost left moves within it, and a longer window only uses up the path.
    public const int CarFormOpenAt = ActAt + 100, CarCountAt = ActAt + 300, CarFormAt = ActAt + 900, CarIdAt = ActAt + 1500,
        CarQuitAt = ActAt + 600, CarGotoAt = CarQuitAt - 30, CarHoldFrom = ActAt + 3000, CarControlGoAt = CarHoldFrom - 100,
        CarHeldWindow = 1200, CarHoldTo = CarHoldFrom + CarHeldWindow;

    /// The walking ticks a caravan must still have, and the ticks before its night rest, for a position leg to mean something: the
    /// movement of a caravan that would walk this far shows in the window. A caravan that cannot (no path left, or the night rest:
    /// 22:00 to 6:00, 20,000 ticks a day, which would hide any movement) makes the run inconclusive, never red and never a pass.
    public const int CarMoveMinTicks = 3000;

    /// The path the control caravan must still have at the baseline (`control-path-left`). The control walks from B's colony to A's tile,
    /// which is a short walk on this seed: rig round 4 read 2,100 and 2,116 left 400 timers (2,400 ticks) after its order, so the whole
    /// path is at most about 4,500 ticks (the held caravan's is far longer). The order comes CarHoldFrom - CarControlGoAt
    /// = 100 timers (600 ticks) before the baseline, which leaves about 3,900 at the baseline (2,100 plus 300 timers of 6 ticks). The
    /// bound is 2,400, 1,500 under that: it proves the control is walking and has path left when the hold is judged, and it holds with
    /// margin on a seed whose control walk is a little shorter. It stays under CarMoveMinTicks on purpose: the control proves that the
    /// world moves (its food and its position over the window), not that a far walk is left.
    public const int CarControlMinTicks = 2400;

    /// After the release a caravan may stand through a whole night rest (20,000 ticks) before it walks; the window holds the rest and
    /// a walk after it: 3,900 timers are 23,400 ticks at speed 3.
    public const int CarReleaseWindow = 3900;

    /// car-hold-join: the console join point comes during the hold, B's rejoin JoinPointGap timers after it (the order is proven by the
    /// rig, as in the viewer rows), and B reads the hold again after its return.
    public const int CarJoinPointAt = CarHoldFrom + 200, CarRejoinAt = CarJoinPointAt + JoinPointGap;

    /// car-hold-member: B joins A's colony and views its map here, and presses the speed on it after the return steps.
    public const int CarMemberAt = CarHoldFrom + 300;

    /// The seconds A stays away. It must put A's return after B's readings of the hold at the slowest pace of the rig (30 timers a
    /// second) and the end reads after A's return and its first steps at the fastest (53 timers a second). The join row waits longer: B's
    /// rejoin takes 60 to 90 s on top of its join point.
    public const int CarReturnDelaySeconds = 200, CarJoinReturnDelaySeconds = 300;

    public static int ReturnDelaySeconds(string scenario) => scenario == CarJoinRow ? CarJoinReturnDelaySeconds : CarReturnDelaySeconds;

    // The runs: the return of A has to fit (see CarReturnDelaySeconds), then A's own steps (600 and 600 timers, and the release window).
    private const int CarHoldRunTicks = ActAt + 24000, CarJoinRunTicks = ActAt + 28500, CarMemberRunTicks = ActAt + 20500,
        CarEndReadBefore = 300;

    private static string? CarRefusal(string scenario, SeedInfo seed) =>
        !seed.Multifaction || !seed.AsyncTime || seed.Colonies is not { Count: >= 2 }
            ? $"{scenario} needs a seed with async time, multifaction and two colonies"
            : null;

    // The plan of a row where A leaves and B plays: the solo frame (the admin puts A into its colony first, the server holds a
    // colony's maps while its players are away), A's second plan after the return, the digests and the end checks of both.
    private static ScenarioPlan CarFinish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> a2, List<PlanStep> b)
    {
        var n = o.Ticks;
        // B's process restarts at the rejoin of car-hold-join and repeats known startup lines (the Verse.Text GUI line and the
        // missing-assembly line), which the counting form takes as new errors: that row ends with the unknown form, as the other
        // rows with a B rejoin do. The rows where B stays keep the counting form.
        End(b, n, unknownOnly: o.Scenario == CarJoinRow);
        End(a2, n, unknownOnly: true);
        var actions = new List<RigAction>
        {
            FactionAdd(o),
            new RestartInstanceAfterQuit("a", ExchangeScenarios.MakeFilled("a", o, a2), DelaySeconds: ReturnDelaySeconds(o.Scenario)),
        };
        if (o.Scenario == CarJoinRow)
            actions.Add(new ConsoleAt(CarJoinPointAt, "joinpoint"));
        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            SoloSettings(o, new SoloOptions(), "day", o.DebugMode), actions, null, null, "WhenLast")
        {
            JoinPointBeforeRejoin = o.Scenario == CarJoinRow,
        };
    }

    // A's second plan: back in its colony, the speed that starts its map (which lifts the hold), the flag read, and the lift. The steps
    // after the return are relative to it (a step on a fixed timer would run in one pass when A returns late): the flag, the lifted hold
    // and, in the rows where the caravan still has path left at the release, a window of its own for the caravan to walk again.
    private static List<PlanStep> ReturnOfA(ScenarioOptions o, Roles r, bool walks)
    {
        var a2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.AFaction)) };
        a2.AddRange(ReturnSpeedSteps(r.AMap, o.Speed));
        a2.Add(When(Playing(), "mark", "start"));
        a2.Add(After(600, "expect-read", "held-active", "-", "1"));
        a2.Add(When(Playing(), "expect-read", "held-objects", "-", "0"));
        if (walks)
        {
            a2.Add(When(Playing(), "expect-read", "caravan-pos", "$caravan", "*>r0"));
            a2.Add(After(CarReleaseWindow, "expect-read", "caravan-pos", "$caravan", "!$r0"));
        }

        return a2;
    }

    // B's reads of the hold: the flag, the marked maps, the count of held objects. Each is a check of its own: a hook that did
    // not apply (flag 0), a hold that never began (no map, no object) and a colony that was never held all fail here, and a
    // row that passed with the hold inactive would prove nothing.
    private static void HoldChecks(List<PlanStep> b, int at, string maps = "!none")
    {
        b.Add(At(at, "expect-read", "held-active", "-", "1"));
        b.Add(At(at, "expect-read", "held-maps", "-", maps));
        b.Add(At(at, "expect-read", "held-objects", "-", ">=1"));
    }

    private static void Pre(List<PlanStep> b, int at, string key, string subject, string expected, string name, bool leg = false)
    {
        b.Add(leg ? At(at, "precondition", key, subject, expected, name, "leg") : At(at, "precondition", key, subject, expected, name));
    }

    private static readonly (string Key, string Name)[] HeldKeys =
        [("caravan-pos", "hp"), ("caravan-food", "hf"), ("caravan-health", "hh"), ("caravan-rot", "hr")];

    // The baseline of the held caravan (A's, bound by the seed's fact): every reading must be a real value before it is compared (a
    // caravan that does not exist reads none twice, and none equals none), the caravan must have path left and not be in its night
    // rest (else an equal position says nothing), and what it carries must include something that rots (the rot leg is empty
    // otherwise: a leg precondition, the other legs still decide). Then the readings are kept.
    private static void HeldBaseline(List<PlanStep> b, int at)
    {
        Pre(b, at, "caravan-pos", "$caravan", "!none", "held-pos-real");
        Pre(b, at, "caravan-food", "$caravan", "!none", "held-food-real");
        Pre(b, at, "caravan-health", "$caravan", "!none", "held-health-real");
        Pre(b, at, "caravan-rot", "$caravan", "!none", "held-rot-real");
        Pre(b, at, "caravan-path", "$caravan", ">=" + Num(CarMoveMinTicks), "held-path-left", leg: true);
    }

    private static void HeldKeeps(List<PlanStep> b, int at)
    {
        foreach (var (key, name) in HeldKeys)
            b.Add(At(at, "expect-read", key, "$caravan", "*>" + name));
    }

    private static ScenarioPlan CarHold(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var n = o.Ticks;
        var map = Num(r.BMap);
        var join = o.Scenario == CarJoinRow;
        var member = o.Scenario == CarMemberRow;

        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(StartSteps(r, "a", o.Speed));
        a.AddRange(ViewSteps(r.AMap));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(At(ActAt, "expect-read", "held-active", "-", "1"));
        a.Add(At(CarGotoAt, "caravan-goto", "$caravan", "$aTile"));
        a.Add(At(CarQuitAt, "quit-save"));
        a.Add(When(MenuCondition(), "quit"));

        var a2 = ReturnOfA(o, r, walks: !member);

        var b = new List<PlanStep> { When(Playing(), "devmode", "1") };
        b.AddRange(StartSteps(r, "b", o.Speed));
        b.AddRange(ViewSteps(r.BMap));
        b.Add(When(Playing(), "mark", "start"));

        if (!member)
        {
            // The control: a caravan of the colony that stays, which nothing holds. B needs a second colonist (forming a caravan from
            // the only one would leave its map with none).
            Pre(b, ActAt, "colonists", Num(r.BMap), ">=2", "b-colonists");
            b.Add(At(ActAt, "bind-thing", "bp", "Human", map, "oldest"));
            b.Add(At(CarFormOpenAt, "form-open", map));
            b.Add(At(CarCountAt, "transfer-count", "$bp", "1"));
            b.Add(At(CarFormAt, "form-instant", map));
            b.Add(At(CarIdAt, "expect-read", "caravan-of", "$bp", "*>bcar"));
            b.Add(At(CarControlGoAt, "caravan-goto", "$bcar", "$aTile"));
        }

        // The baseline of the hold: the flag, the maps and the count are checks; the readings of the caravans are preconditions and keeps.
        HoldChecks(b, CarHoldFrom, member ? Num(r.AMap) : "!none");
        HeldBaseline(b, CarHoldFrom);
        if (!member)
        {
            Pre(b, CarHoldFrom, "caravan-rest", "$caravan", ">=" + Num(CarMoveMinTicks), "held-not-resting", leg: true);
            Pre(b, CarHoldFrom, "caravan-pos", "$bcar", "!none", "control-pos-real");
            Pre(b, CarHoldFrom, "caravan-food", "$bcar", "!none", "control-food-real");
            Pre(b, CarHoldFrom, "caravan-path", "$bcar", ">=" + Num(CarControlMinTicks), "control-path-left");
            Pre(b, CarHoldFrom, "caravan-rest", "$bcar", ">=" + Num(CarMoveMinTicks), "control-not-resting");
            Pre(b, CarHoldFrom, "caravan-rotting", "$caravan", ">=1", "rot-items", leg: true);
        }

        HeldKeeps(b, CarHoldFrom);
        if (!member)
        {
            b.Add(At(CarHoldFrom, "expect-read", "caravan-pos", "$bcar", "*>cp"));
            b.Add(At(CarHoldFrom, "expect-read", "caravan-food", "$bcar", "*>cf"));
            b.Add(At(CarHoldFrom, "expect-read", "world-ticks", "-", "*>w0"));
        }

        if (member)
            MemberLeg(b, o, r);
        else if (join)
            JoinLeg(b, o, r);
        else
        {
            // The same readings after the window: the held caravan's must be equal, the control's food must differ (a frozen world
            // fails here) and, observed, its position (a precondition: a control that did not walk makes the equal position of the
            // held caravan mean nothing).
            b.Add(At(CarHoldTo, "expect-read", "held-objects", "-", ">=1"));
            foreach (var (key, name) in HeldKeys)
                b.Add(At(CarHoldTo, "expect-read", key, "$caravan", "$" + name));
            Pre(b, CarHoldTo, "caravan-pos", "$bcar", "!$cp", "control-moved", leg: true);
            b.Add(At(CarHoldTo, "expect-read", "caravan-food", "$bcar", "!$cf"));
            b.Add(At(CarHoldTo, "expect-read", "world-ticks", "-", "!$w0"));
        }

        if (!member)
        {
            // The release. The watcher writes the `readmatch` event with the timer the hold ended at on this PC; no step waits for its
            // signal (a plan is one sequential cursor), the end reads decide: the held count is 0 and the caravan is off its held
            // position, long after A's return (the end lies 6,000 timers or more after the latest release).
            b.Add(At(CarHoldTo + 300, "wait-read", "held-objects", "-", "0", "released"));
            b.Add(At(n - CarEndReadBefore, "expect-read", "held-objects", "-", "0"));
            b.Add(At(n - CarEndReadBefore, "expect-read", "caravan-pos", "$caravan", "!$hp"));
            b.Add(At(n - CarEndReadBefore + 60, "cancel-read", "released"));
        }

        return CarFinish(o, a, a2, b);
    }

    // car-hold-join (R-CAR3): B reloads from a join point taken in the middle of the hold. The held set is derived from state the join
    // point carries (the server's marks and the objects), nothing from B's own view, so after the reload B reads the same hold: the flag,
    // the marked maps, the count of held objects and the four readings of the held caravan equal to its baseline. B takes its own map's
    // speed (never A's: that would lift the hold), its own view, and reads the clock after a settle.
    private static void JoinLeg(List<PlanStep> b, ScenarioOptions o, Roles r)
    {
        b.Add(At(CarRejoinAt, "rejoin"));
        b.AddRange(OwnSpeedSteps(r.BMap, o.Speed));
        b.AddRange(ViewSteps(r.BMap));
        b.Add(After(SettleTimers, "expect-read", "world-ticks", "-", "*"));
        // Liveness after the reload, as car-hold reads it: with the world stood still between the baseline and the reload every
        // equality below holds on its own. The clock and the control caravan's food must have moved since the baseline.
        b.Add(At(CarRejoinAt, "expect-read", "world-ticks", "-", "!$w0"));
        b.Add(At(CarRejoinAt, "expect-read", "caravan-food", "$bcar", "!$cf"));
        HoldChecks(b, CarRejoinAt);
        foreach (var (key, name) in HeldKeys)
            b.Add(At(CarRejoinAt, "expect-read", key, "$caravan", "$" + name));
    }

    // car-hold-member (R-CAR4): B joins A's colony while A is away. The colony is then partial: B is present, A is not. B views A's map;
    // the maps stay held until B presses the speed on one (the hold is the server's pause, which a player's start lifts), then the
    // caravan is no longer held and walks (in a window that holds a night rest and a walk). A's own reading after its return is the
    // flag and the lift only: the caravan has arrived by then.
    private static void MemberLeg(List<PlanStep> b, ScenarioOptions o, Roles r)
    {
        b.Add(At(CarMemberAt, "join-faction", Num(r.AFaction)));
        b.AddRange(ViewSteps(r.AMap));
        b.Add(After(300, "expect-read", "held-maps", "-", Num(r.AMap)));
        b.Add(When(Playing(), "expect-read", "held-objects", "-", ">=1"));
        b.AddRange(ReturnSpeedSteps(r.AMap, o.Speed));
        b.Add(After(300, "expect-read", "held-maps", "-", "none"));
        b.Add(When(Playing(), "expect-read", "held-objects", "-", "0"));
        b.Add(When(Playing(), "expect-read", "caravan-pos", "$caravan", "*>r0"));
        b.Add(After(CarReleaseWindow, "expect-read", "caravan-pos", "$caravan", "!$r0"));
    }

    // ---- R-CAR5 `car-pods`: pods in flight when the colony becomes held ----

    public const string CarPodsRow = "car-pods";

    /// The facts the row reads (the seed's pods, B's tile and yard: the pods-usable facts the pod rows read, without the loading ones).
    private static readonly string[] PodsFacts = ["aFaction", "bFaction", "aMap", "bMap", "aTile", "bTile", "pod2", "pod2Item", "yardX", "yardZ"];

    /// The timers of car-pods. B leaves first (PodsBQuitAt) so that A is the last player when it quits; A launches the pods to B's yard
    /// and quits in the same pass (PodsLaunchAt), 1,500 timers later (B's exit takes seconds of rig time, which at 30 timers a second is
    /// well under that). The server marks the colony of the last player leaving at once (OfflinePolicy.BeginLeave, in HandleQuit) and
    /// sends the pause in the next tick that carries no command, or after PassOverTicks = 300 busy ticks (BeforeAdvance); a flight of
    /// the seed's 8.2 tiles lasts about 330 ticks, 55 timers at speed 3. Then nobody plays and the server clock stands.
    /// B returns first (PodsBReturnSeconds after A's exit), reads before it presses a speed, then runs its own map for PodsWindow timers
    /// while A's colony is still held; A returns PodsAReturnSeconds after B plays and lifts the hold.
    public const int PodsBQuitAt = ActAt + 300, PodsLaunchAt = ActAt + 1800, PodsWindow = 1200;

    /// The signal A's watcher raises when the launched pods are in flight (the world object exists).
    public const string PodsLeft = "pods-left";

    public const int PodsBReturnSeconds = 30, PodsAReturnSeconds = 200;

    private const int CarPodsRunTicks = ActAt + 24500;

    private static ScenarioPlan CarPods(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var n = o.Ticks;

        var a = new List<PlanStep>();
        a.AddRange(StartSteps(r, "a", o.Speed));
        a.AddRange(ViewSteps(r.AMap));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(At(ActAt, "expect-read", "held-active", "-", "1"));
        // The pods go to B's yard (a tile with no map cannot be named by launch-pods: the arrival action must be valid at landing, so
        // B's tile is the farthest destination there is). A launched pod is not in flight yet: it is a FlyShipLeaving thing on A's map
        // that rises for 220 map ticks (37 timers) and only then makes the world object (FlyShipLeaving.LeaveMap). The first form quit in
        // the pass of the launch, the server's pause came 9 timers later, and the pods were still rising on a paused map: rig round 4 read
        // `pods-progress none` on B for that reason (see docs/harness.md, "R-CAR5"). So A watches for the pods to be in flight (a watcher
        // on `pods-progress`, which raises PodsLeft and writes the `readmatch` event with the timer and the count), writes the state of
        // the transporters (`pods-state`: the ids and the factions of what is in flight) and only then quits; the pause then comes about
        // 9 timers into a flight of about 55.
        a.Add(At(PodsLaunchAt, "launch-pods", "$pod2", "$bTile", Num(r.BMap), "$yardX,$yardZ"));
        a.Add(At(PodsLaunchAt, "wait-read", "pods-progress", "-", "!none", PodsLeft));
        a.Add(Event(PodsLeft, "expect-read", "pods-state", "-", "*"));
        a.Add(Event(PodsLeft, "quit-save"));
        a.Add(When(MenuCondition(), "quit"));

        var a2 = ReturnOfA(o, r, walks: false);
        a2.Add(At(n - CarEndReadBefore, "expect-read", "pods-progress", "-", "none"));
        a2.Add(At(n - CarEndReadBefore, "expect-read", "thing-cell", "$pod2Item", "!gone"));
        End(a2, n, unknownOnly: true);

        var b = new List<PlanStep>();
        b.AddRange(StartSteps(r, "b", o.Speed));
        b.AddRange(ViewSteps(r.BMap));
        b.Add(When(Playing(), "mark", "start"));
        b.Add(At(PodsBQuitAt, "quit-save"));
        b.Add(When(MenuCondition(), "quit"));

        // B's return. Its first readings come before any speed is pressed: every map is paused (A's by the leave pause, B's by its
        // own leave), so the world has not ticked since the pause and the pods read what they were when the hold began. A precondition:
        // pods that were not in flight there landed before the hold began (or never left), and the row can say nothing.
        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.Add(When(Playing(), "expect-read", "held-active", "-", "1"));
        // The transporters of the join point world B loaded, as an event (the check line holds the reading): rising on a map
        // (`leaving`), in flight (`flying`, `ids`, `fac`, `held`), or landing (`incoming`). A reading of none of them with the item
        // landed at the end would mean the join point lost them.
        b2.Add(When(Playing(), "expect-read", "pods-state", "-", "*"));
        b2.Add(When(Playing(), "precondition", "pods-progress", "-", "!none", "pods-in-flight"));
        b2.Add(When(Playing(), "expect-read", "held-maps", "-", "!none"));
        b2.Add(When(Playing(), "expect-read", "held-objects", "-", ">=1"));
        b2.Add(When(Playing(), "expect-read", "pods-progress", "-", "*>p0"));
        b2.Add(When(Playing(), "expect-read", "world-ticks", "-", "*>w0"));
        b2.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        // B's map has run for the window and the world with it (the clock moved: a frozen world cannot pass); the pods did not.
        b2.Add(After(PodsWindow, "expect-read", "world-ticks", "-", "!$w0"));
        b2.Add(When(Playing(), "expect-read", "held-objects", "-", ">=1"));
        b2.Add(When(Playing(), "expect-read", "pods-progress", "-", "$p0"));
        // After A's return lifted the hold the pods land.
        b2.Add(At(n - CarEndReadBefore, "expect-read", "held-objects", "-", "0"));
        b2.Add(At(n - CarEndReadBefore, "expect-read", "pods-progress", "-", "none"));
        b2.Add(At(n - CarEndReadBefore, "expect-read", "pods-state", "-", "*"));
        b2.Add(At(n - CarEndReadBefore, "expect-read", "thing-cell", "$pod2Item", "!gone"));
        End(b2, n, unknownOnly: true);

        var actions = new List<RigAction>
        {
            FactionAdd(o),
            new RestartInstanceAfterQuit("b", ExchangeScenarios.MakeFilled("b", o, b2), DelaySeconds: PodsBReturnSeconds, AfterExitOf: "a"),
            new RestartInstanceAfterQuit("a", ExchangeScenarios.MakeFilled("a", o, a2), DelaySeconds: PodsAReturnSeconds, AfterPlayingOf: "b"),
        };
        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            SoloSettings(o, new SoloOptions(), "day", o.DebugMode), actions, null, null, "WhenLast");
    }

    // ---- the frame ----

    private static List<PlanStep> AFrame(ScenarioOptions o, int aMap)
    {
        var a = new List<PlanStep>(ExchangeScenarios.AStart(o));
        a.AddRange(ViewSteps(aMap));
        a.Add(When(Playing(), "mark", "start"));
        return a;
    }

    private static List<PlanStep> BFrame(ScenarioOptions o, int bMap)
    {
        var b = new List<PlanStep>();
        if (o.Seed.Multifaction)
            b.Add(When(Playing(), "join-faction", Num(JoinFactionOf(o.Seed))));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(ViewSteps(bMap));
        b.Add(When(Playing(), "mark", "start"));
        return b;
    }

    // The faction B joins: the second colony of a seed that has two, else the host faction.
    private static int JoinFactionOf(SeedInfo seed) =>
        seed.Colonies is { Count: >= 2 } colonies ? colonies[1].FactionId : seed.HostFactionId;

    private static IEnumerable<PlanStep> ViewSteps(int map) =>
        [When(Playing(), "world-view", "off"), When(Playing(), "view-map", Num(map))];

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    private static void End(List<PlanStep> steps, int n, bool unknownOnly = false)
    {
        steps.Add(unknownOnly
            ? Timer(n - EndCheckBefore, "expect-no-error", DlcChecks.UnknownOnly)
            : Timer(n - EndCheckBefore, "expect-no-error"));
        AddEnd(steps, n);
    }

    private static ScenarioPlan Finish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b,
        List<RigAction>? actions = null) =>
        new(o.Scenario, o.Ticks, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), actions ?? []);

    // ---- R-VTR1 `vtr-rejoin` and R-VTR2 `vtr-rejoin-long` ----

    // Both roles read `viewers <map>` for every map, first as a raw reading (the check text of `*` holds the number, so the
    // operator sees every PC's count in the events whatever the verdict) and then against the number of players that really
    // look at the map. The expected number is the same on both roles, so a role whose reading differs from the other's fails
    // its own check. R-VTR1 then moves A to B's map and reads again. R-VTR2 reads the same numbers after a long window.
    private static void Readings(List<PlanStep> role, int at, int aMap, int bMap, IEnumerable<int> maps, int? aMovedTo = null)
    {
        foreach (var map in maps)
        {
            var a = aMovedTo ?? aMap;
            role.Add(At(at, "expect-read", "viewers", Num(map), "*"));
            role.Add(At(at, "expect-read", "viewers", Num(map), Num(Looking(map, a, bMap))));
        }
    }

    // ---- R-VTR3 `vtr-restart` and `vtr-restart-nojp`: the viewer counts after a server stop and start ----

    /// The timers after ActAt: the console join point (the first row only), the reading before the stop, the stop (`mark restart`)
    /// and the reading after the reconnect. The join point comes RestartJoinPointAt - ActAt timers into the run and is done long
    /// before the stop. The server stops and starts, both roles connect again, replay from the join point (or from timer 0) to the stop
    /// tick and play on; the views are sent again at once after the return and executed some timers later. The readings after do not
    /// stand on a fixed timer (a slow rig's restart came after it was due): they follow the rig's `returned` signal by SettleTimers.
    /// RestartReadAt only sizes the run's default length (RestartReadAt + Tail).
    /// The timers after the end check of the restart rows: a settle for the end after the readings.
    public const int RestartEndAfter = 600;

    public const int RestartJoinPointAt = ActAt + 1200, RestartPreReadAt = ActAt + 3000, RestartAt = ActAt + 4000,
        RestartReadAt = ActAt + 8000;

    // Both roles play, read their counts, and the server stops and starts again (the rig's `mark restart`: it stops the server
    // after both roles marked, starts it and lets the roles connect again). What a reconnecting client replays is the log the
    // server kept: it must hold the PlayerCount commands that were played, else the replayed time ticks the viewed maps at the
    // rate of an unwatched map and the history differs from the live one (the digest of a role's second pass of a timer differs
    // from its first: `repeat-a`). The reading after the return is the count of players really looking, as in R-VTR1. The
    // verdict's digest comparison (the run's whole length, the repeated timers included) is what tells the builds apart: the
    // readings pass on both.
    private static ScenarioPlan VtrRestart(ScenarioOptions o)
    {
        var (aMap, bMap) = MapsOf(o.Seed);
        var maps = ReadMaps(o.Seed);
        var withJoinPoint = o.Scenario == VtrRestartRow;
        var address = $"127.0.0.1:{Num(o.Port)}";
        var a = AFrame(o, aMap);
        var b = BFrame(o, bMap);

        // Before the stop: raw readings only (as before the rejoin of R-VTR1); the row judges the counts after the return.
        foreach (var role in new[] { a, b })
            foreach (var map in maps)
                role.Add(At(RestartPreReadAt, "expect-read", "viewers", Num(map), "*"));

        foreach (var (role, isB) in new[] { (a, false), (b, true) })
        {
            role.Add(At(RestartAt, "mark", "restart"));
            role.Add(Event("reconnect", "connect", address));
            if (isB && o.Seed.Multifaction)
                role.Add(When(Playing(), "join-faction", Num(JoinFactionOf(o.Seed))));
            role.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
            role.AddRange(ViewSteps(isB ? bMap : aMap));
            // The rig's `returned` signal comes when every role plays again. The readings and the end follow it by a settle: on a slow
            // rig (round 10, rig B) the restart came after every fixed timer was due, so A read before its own view command ran and
            // before B was back.
            role.Add(Event(JoinOrderCheck.ReturnedSignal, "mark", "returned"));
            var first = true;
            foreach (var map in maps)
            {
                role.Add(After(first ? SettleTimers : 0, "expect-read", "viewers", Num(map), "*"));
                role.Add(After(0, "expect-read", "viewers", Num(map), Num(Looking(map, aMap, bMap))));
                first = false;
            }

            role.Add(After(RestartEndAfter, "expect-no-error", DlcChecks.UnknownOnly));
            role.Add(After(EndCheckBefore, "mark", "end"));
            role.Add(Event("end", "quit"));
        }

        // With a console join point the stop waits for it to complete (it aborts one in flight, and the replay would then start at the seed:
        // the shape of the row without one), and the rig judges that order (`inconclusive joinpoint-order`).
        List<RigAction> actions = [new RestartServerAfterMark("restart", withJoinPoint)];
        if (withJoinPoint)
            actions.Insert(0, new ConsoleAt(RestartJoinPointAt, "joinpoint"));
        return Finish(o, a, b, actions) with { ViewerAgree = true, JoinPointBeforeRejoin = withJoinPoint };
    }

    private static ScenarioPlan VtrRows(ScenarioOptions o)
    {
        var (aMap, bMap) = MapsOf(o.Seed);
        var maps = ReadMaps(o.Seed);
        var longRun = o.Scenario == VtrLongRow;
        var a = AFrame(o, aMap);
        var b = BFrame(o, bMap);

        // Before the rejoin: raw readings only. The row judges the counts after the return; what the PCs held before it is
        // in the events to tell a count that was already off from one the rejoin broke.
        foreach (var role in new[] { a, b })
            foreach (var map in maps)
                role.Add(At(ActAt, "expect-read", "viewers", Num(map), "*"));

        // A keeps viewing its map. B reloads from the console join point (the rig proves it completed first) and takes its view
        // again, as a player who rejoined does. Its own view command executes some timers after the step, so B reads the clock
        // a settle after the view steps (the check line also tells the operator when B was back) and reads the counts after that.
        b.Add(At(RejoinAt, "rejoin"));
        // The map the reloaded game points at, read before any speed or view step: the event line (`check ... current-map -: expected *,
        // read map=<id>,world=<0|1>`) says which map B landed on, so the run folder shows whether B's first view step moved a count off
        // that map. A raw reading (`*`): it cannot fail and changes no check of the row.
        b.Add(When(Playing(), "expect-read", "current-map", "-", "*"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(ViewSteps(bMap));
        b.Add(After(SettleTimers, "expect-read", "world-ticks", "-", "*"));

        Readings(a, ReadAt, aMap, bMap, maps);
        Readings(b, ReadAt, aMap, bMap, maps);

        if (longRun)
        {
            // The same readings after the window: a count that drifted, or a rate that differed meanwhile, shows here, and the
            // digest has compared every window in between.
            Readings(a, ReadAt + LongWindow, aMap, bMap, maps);
            Readings(b, ReadAt + LongWindow, aMap, bMap, maps);
        }
        else if (aMap != bMap)
        {
            // A moves to B's map: map A has nobody, B's map has two.
            a.Add(At(MoveAt, "view-map", Num(bMap)));
            Readings(a, MovedReadAt, aMap, bMap, maps, aMovedTo: bMap);
            Readings(b, MovedReadAt, aMap, bMap, maps, aMovedTo: bMap);
        }

        End(a, o.Ticks);
        // B's process restarts at the rejoin and repeats known startup lines, which the counting form takes as new errors.
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(JoinPointAt, "joinpoint")]) with { ViewerAgree = true, JoinPointBeforeRejoin = true };
    }
}
