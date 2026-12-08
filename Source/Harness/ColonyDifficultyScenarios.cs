using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rig rows of colony difficulty (v0.1.3, Task 9): R-CD1 to R-CD6 of the plan and the rows the final check asked for.
///
/// Frame of every row on the two-colony seed (two-colony-trade, async time, multifaction, both colonies on Peaceful and
/// Cassandra): A plays the host colony, B joins its own; both switch on dev mode and view their own map; then `mark start`.
/// A's row steps start at ActAt, after B has joined (B plays about 2,000 timers after the seed's start). Each plan ends with
/// `expect-no-error` just before its end. The digests and the rig's verdict apply to every row with no extra step.
///
/// How a row decides. The two roles' check texts are only compared by the operator, so every reading that must be equal on
/// both roles is checked against a constant both roles share (a def name, a dial the plan sets or the def fixes), and a reading
/// that the plan cannot know in advance is kept by `*>name` and compared with the same role's later reading. No step waits for
/// a signal (a plan is one sequential cursor): the one watcher of a row (cd-new-colony, cd-draft) is pre-bound to a constant
/// reading, rebinds its name to the timer when it fires, and the end read compares the constant against that name.
public static class ColonyDifficultyScenarios
{
    public const string ChangeRow = "cd-change", RefusalsRow = "cd-refusals", NewColonyRow = "cd-new-colony",
        RejoinRow = "cd-rejoin", MapsRow = "cd-maps", StorytellerRow = "cd-storyteller", DraftRow = "cd-draft",
        PlainRow = "cd-plain", WorldPinRow = "cd-world-pin";

    public static readonly IReadOnlyList<string> Names =
    [
        ChangeRow, RefusalsRow, NewColonyRow, RejoinRow, MapsRow, StorytellerRow, DraftRow, PlainRow, WorldPinRow,
    ];

    /// The seeds: the two-colony seed for the rows that need two colonies with their own maps, `mf` (multifaction, async time,
    /// one colony, a spectator B who makes the second) for the new colony, `plain` (no colonies) for the last.
    public const string TradeSeed = "two-colony-trade", MfSeed = "mf", PlainSeed = "plain";

    /// A's row steps start at this timer of play, after B has joined.
    public const int ActAt = 3600;

    // The end check runs this many timers before the end mark.
    private const int EndCheckBefore = 120;

    // The hold of B's map (unequal clocks), as the hand-off rows hold it.
    private const int HoldBefore = 300, ResumeAt = 3300;

    /// The def and storyteller of the economy seeds: the seeds run on Peaceful and Cassandra (EconSeedRules).
    private const string SeedDifficulty = EconSeedRules.DifficultyDefName, SeedStoryteller = EconSeedRules.StorytellerDefName;

    /// The values of the built-in defs that the rows read (Core Difficulties.xml of RimWorld 1.6.4871, as the product's tests
    /// transcribe them), as a reading prints a float.
    private const string PeacefulThreat = "0.1", PeacefulMood = "10", PeacefulCrop = "1.2";

    /// <summary>The difficulty def the plain seed runs on (the seed verb's default: Rough, as every seed) and the name of the
    /// game's custom def (DifficultyRig.CustomDefName).</summary>
    private const string PlainSeedDifficulty = "Rough", CustomDef = DifficultyRig.CustomDefName;
    private const string RoughThreat = "1", RoughMood = "0", RoughCrop = "1", RoughScaria = "0.6";

    /// The Randy storyteller: a listed storyteller of the core game whose comps differ from Cassandra's.
    private const string OtherStoryteller = "Randy";

    private static readonly IReadOnlyList<string> Base = ["aFaction", "bFaction", "aMap", "bMap"];

    /// The facts each row reads from its seed: the rows on the two-colony seed read the four base facts; the others bind their
    /// own colony with bind-colony.
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Required =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [ChangeRow] = Base,
            [RefusalsRow] = Base,
            [RejoinRow] = Base,
            [MapsRow] = Base,
            [StorytellerRow] = Base,
            [DraftRow] = Base,
            [WorldPinRow] = Base,
        };

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        ChangeRow or MapsRow => 8000,
        RefusalsRow => 10000,
        _ => 12000,
    };

    /// A new colony's map is made while the clock waits, as in second-colony.
    public static int ExtraMinutes(string scenario) => scenario == NewColonyRow ? 3 : 0;

    /// The plain row and the world pin row send a debug action (set-classic-mortars, set-world-classic-mortars), which the server
    /// relays in debug mode.
    public static bool NeedsDebugMode(string scenario) => scenario is PlainRow or WorldPinRow;

    /// The seed the row runs on, null for a scenario that is no colony difficulty row.
    public static string? SeedOf(string scenario) => scenario switch
    {
        NewColonyRow => MfSeed,
        PlainRow => PlainSeed,
        _ when Names.Contains(scenario) => TradeSeed,
        _ => null,
    };

    /// A text when the seed cannot carry the row, else null; null for a scenario that is no colony difficulty row.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario))
            return null;
        if (scenario == PlainRow)
            return seed.Multifaction ? $"{scenario} runs on a game without multifaction (the plain seed), not {seed.Name}" : null;
        if (!seed.Multifaction)
            return $"{scenario} needs a seed with multifaction";
        if (scenario == NewColonyRow)
            return !seed.AsyncTime ? $"{scenario} needs a seed with async time (the mf seed)"
                : seed.Colonies is not { Count: not 1 } ? null // a seed read from a zip always lists its colonies; no list is no claim
                : $"{scenario} needs a seed that holds exactly one colony (the end read judges a count of two), " +
                  $"{seed.Name} holds {seed.Colonies.Count}";
        if (!seed.AsyncTime || seed.Colonies is not { Count: >= 2 })
            return $"{scenario} needs a seed with async time, multifaction and two colonies";
        return seed.Name == TradeSeed ? null : $"{scenario} runs on the seed {TradeSeed}, not {seed.Name}";
    }

    /// The first fact the row reads that the facts lack, else null; null for a scenario that is no colony difficulty row.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        if (!Required.TryGetValue(scenario, out var names)) return null;
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown colony difficulty scenario '{o.Scenario}'", nameof(o));
        if (Scenarios.Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo != null)
            throw new ArgumentException("--solo belongs to pods-usable and caravan-delivery", nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        if (MissingFact(o.Scenario, o.Facts) is { } missing)
            throw new ArgumentException(
                $"{o.Scenario} reads the fact {missing}, which the facts of seed {o.Seed.Name} lack", nameof(o));

        // The marks of a plan count from the seed's start timer (StartShift).
        return StartShift.Apply(o, o.Scenario switch
        {
            ChangeRow => Change(o),
            RefusalsRow => Refusals(o),
            NewColonyRow => NewColony(o),
            RejoinRow => Rejoin(o),
            MapsRow => Maps(o),
            StorytellerRow => Storyteller(o),
            DraftRow => Draft(o),
            WorldPinRow => WorldPin(o),
            _ => Plain(o),
        });
    }

    // ---- the frame ----

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    // A plays the host faction: dev mode, its speeds and the resume-paused watchers (none for B's map, which B holds at
    // speed 0 on purpose), the view of its own map, `mark start`.
    internal static List<PlanStep> AFrame(ScenarioOptions o, bool holdsB)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(ExchangeScenarios.AStart(o, holdsB ? RolesOf(o).BMap : null));
        a.AddRange(ViewSteps("$aMap"));
        a.Add(When(Playing(), "mark", "start"));
        return a;
    }

    // B joins its own colony: dev mode, the join, its speeds, the view of its own map, `mark start`.
    internal static List<PlanStep> BFrame(ScenarioOptions o)
    {
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(ViewSteps("$bMap"));
        b.Add(When(Playing(), "mark", "start"));
        return b;
    }

    private static IEnumerable<PlanStep> ViewSteps(string ownMap) =>
        [When(Playing(), "world-view", "off"), When(Playing(), "view-map", ownMap)];

    internal static void End(List<PlanStep> steps, int n, bool unknownOnly = false)
    {
        steps.Add(unknownOnly
            ? Timer(n - EndCheckBefore, "expect-no-error", DlcChecks.UnknownOnly)
            : Timer(n - EndCheckBefore, "expect-no-error"));
        AddEnd(steps, n);
    }

    internal static ScenarioPlan Finish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b,
        List<RigAction>? actions = null, RigTimings? timings = null) =>
        new(o.Scenario, o.Ticks, ExchangeScenarios.MakeFilled("a", o, Ordered(a)),
            ExchangeScenarios.MakeFilled("b", o, Ordered(b)), ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days),
            actions ?? [], timings);

    // A plan runs its steps in list order, each waiting for its condition. The steps after `mark start` are sorted by
    // timer, stable, so the steps the row adds role by role run in the order of their timers. A step with no timer of
    // its own takes the timer of the step before it.
    private static List<PlanStep> Ordered(List<PlanStep> steps)
    {
        var start = steps.FindIndex(s => s.Verb == "mark" && s.Args.Count == 1 && s.Args[0] == "start") + 1;
        var items = new List<Item>();
        var key = 0;
        for (var i = start; i < steps.Count; i++)
        {
            if (steps[i].Condition.Kind == ConditionKind.TimerAtLeast)
                key = steps[i].Condition.Number;
            items.Add(new Item(key, steps[i]));
        }

        var result = steps.Take(start).ToList();
        result.AddRange(Sorted(items));
        return result;
    }

    // B holds its own map at speed 0 from ActAt - 300 until ActAt + 3,300, so the two maps' clocks differ by about 3,000
    // ticks while the colonies change their dials (the world commands run on the world's clock).
    private static void HoldB(ScenarioOptions o, List<PlanStep> b)
    {
        b.Add(At(ActAt - HoldBefore, "speed", "0", "$bMap"));
        b.Add(At(ActAt + ResumeAt, "speed", Num(o.Speed), "$bMap"));
    }

    // The same read on both roles.
    private static void Both(List<PlanStep> a, List<PlanStep> b, int at, string key, string subject, string expected)
    {
        a.Add(At(at, "expect-read", key, subject, expected));
        b.Add(At(at, "expect-read", key, subject, expected));
    }

    // The seed's own state: both colonies on the seed's difficulty and storyteller, the world default the same, no colony on
    // cooldown, the mode free, no two colonies sharing a Difficulty. A row that reads a change reads this first, so a change
    // it sees is the row's own.
    private static void Baseline(List<PlanStep> a, List<PlanStep> b, int at)
    {
        foreach (var colony in new[] { "$aFaction", "$bFaction" })
        {
            Both(a, b, at, "difficulty-def", colony, SeedDifficulty);
            Both(a, b, at, "storyteller-def", colony, SeedStoryteller);
            Both(a, b, at, "dial", colony + ":threatScale", PeacefulThreat);
        }

        // The world default is whatever the seed holds; it is kept and compared with its later reading. Its classic mortars are
        // the target of the pin, and the seed holds them off: a precondition, so that the `true` a change sends is told from it.
        foreach (var role in new[] { a, b })
        {
            role.Add(At(at, "expect-read", "difficulty-def", "spectator", "*>wdDef"));
            role.Add(At(at, "expect-read", "dial", "spectator:threatScale", "*>wdThreat"));
            role.Add(At(at, "precondition", "dial", "spectator:classicMortars", "false", "world-classic-off"));
            role.Add(At(at, "expect-read", "dial", "spectator:classicMortars", "*>wdMortars"));
        }

        Both(a, b, at, "last-change", "$aFaction", "none");
        Both(a, b, at, "last-change", "$bFaction", "none");
        Both(a, b, at, "difficulty-mode", "-", "free");
        Both(a, b, at, "difficulty-aliases", "-", "0");
        // The seed holds its two colonies: a count above one proves the reads see them.
        Both(a, b, at, "colonies", "-", ">1");
    }

    // ---- R-CD1: the change lands the same on both clients ----

    // A applies a built-in difficulty (Rough), B a custom one with several dials changed, while B's map clock is 3,000 ticks
    // behind. The dials the custom change sends past the rule are a dial the game does not save (childShamblersAllowed: a
    // reload gives true) and the pinned classicMortars (the world default's false): the command carries false and true, and
    // both roles read true and false. Each colony's change leaves the other colony and the world default as they were.
    private static ScenarioPlan Change(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: true);
        var b = BFrame(o);
        HoldB(o, b);
        Baseline(a, b, ActAt + 100);
        a.Add(At(ActAt + 300, "difficulty-set", "$aFaction", "Rough"));
        b.Add(At(ActAt + 600, "difficulty-set", "$bFaction", "Custom", "threatScale=2.5", "cropYieldFactor=0.5",
            "colonistMoodOffset=-7", "allowTraps=false", "childShamblersAllowed=false", "classicMortars=true"));

        const int at = ActAt + 1500;
        Both(a, b, at, "difficulty-def", "$aFaction", "Rough");
        Both(a, b, at, "dial", "$aFaction:threatScale", RoughThreat);
        Both(a, b, at, "dial", "$aFaction:colonistMoodOffset", RoughMood);
        Both(a, b, at, "dial", "$aFaction:cropYieldFactor", RoughCrop);
        Both(a, b, at, "dial", "$aFaction:scariaRotChance", RoughScaria);
        Both(a, b, at, "dial", "$aFaction:allowTraps", "true");
        Both(a, b, at, "difficulty-def", "$bFaction", "Custom");
        Both(a, b, at, "dial", "$bFaction:threatScale", "2.5");
        Both(a, b, at, "dial", "$bFaction:cropYieldFactor", "0.5");
        Both(a, b, at, "dial", "$bFaction:colonistMoodOffset", "-7");
        Both(a, b, at, "dial", "$bFaction:allowTraps", "false");
        Both(a, b, at, "dial", "$bFaction:childShamblersAllowed", "true");
        Both(a, b, at, "dial", "$bFaction:classicMortars", "$wdMortars");
        Both(a, b, at, "dial", "$aFaction:classicMortars", "$wdMortars");
        // The storytellers and the world default are as the seed had them; each colony holds its own object.
        Both(a, b, at, "storyteller-def", "$aFaction", SeedStoryteller);
        Both(a, b, at, "storyteller-def", "$bFaction", SeedStoryteller);
        Both(a, b, at, "difficulty-def", "spectator", "$wdDef");
        Both(a, b, at, "dial", "spectator:threatScale", "$wdThreat");
        Both(a, b, at, "same-difficulty", "$aFaction:$bFaction", "false");
        Both(a, b, at, "difficulty-aliases", "-", "0");
        // Each colony is on its own cooldown, and the spectator, which no command named, is on none.
        Both(a, b, at, "last-change", "$aFaction", "!none");
        Both(a, b, at, "last-change", "$bFaction", "!none");
        Both(a, b, at, "cooldown-left", "$aFaction", ">0");
        Both(a, b, at, "cooldown-left", "$bFaction", ">0");
        Both(a, b, at, "last-change", "spectator", "none");
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- R-CD2: the refusals, the same on both clients ----

    // Five refusals and two changes (the numbers are those of docs/harness.md), each followed by a read of what must not have
    // moved and, where the command arrives, by the count of its refusal line (the read key refusals: every PC logs the refusal,
    // so a refused command and one that never arrived read differently). B's colony and A's are on the seed's difficulty. (1) B
    // sends A's colony a change (the issuer is not the colony): the `forged` line. (2) A sends the admin command for its own
    // colony and B the mode switch: both are host only, and the rig's server has no admin, so the server drops them before any
    // client and no line is logged. (3) A changes its colony, which applies, then (4) changes it again at once (the cooldown
    // line). (5, 6) B sends two dials past their range for its own colony, one at a time (the `range` line each). (7) B then
    // makes an honest in-range change of its own colony, which must be accepted and read on both roles: B's channel works, no
    // refusal of B's before it spent a cooldown (a spent one would refuse it), and nothing else blocks B. The timers of the cooldown: A's accepted change at +1,500 starts its day (60,000 world
    // ticks), the refused one at +2,100 is inside it; B's colony has no record until (7), so the range refusals spent none.
    private static ScenarioPlan Refusals(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: false);
        var b = BFrame(o);
        Baseline(a, b, ActAt + 100);
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 100, "expect-read", "dial-hash", "$aFaction", "*>aHash"));
            role.Add(At(ActAt + 100, "expect-read", "dial-hash", "$bFaction", "*>bHash"));
            // No refusal has been logged yet on this client.
            role.Add(At(ActAt + 100, "expect-read", "refusals", "any", "0"));
        }

        // (1) forged for another colony: the issuer's own line, on both roles.
        b.Add(At(ActAt + 300, "forge-difficulty-set", "$aFaction", "Extreme"));
        Unchanged(a, b, ActAt + 700, "$aFaction", SeedDifficulty, "$aHash", "none");
        Both(a, b, ActAt + 700, "refusals", "forged", "1");
        Both(a, b, ActAt + 700, "refusals", "any", "1");
        // (2) the admin command and the mode switch: dropped by the server, so nothing arrives and the count stays.
        a.Add(At(ActAt + 900, "forge-admin-apply", "$aFaction", "Extreme"));
        b.Add(At(ActAt + 900, "forge-difficulty-mode", "locked"));
        Unchanged(a, b, ActAt + 1300, "$aFaction", SeedDifficulty, "$aHash", "none");
        Both(a, b, ActAt + 1300, "difficulty-mode", "-", "free");
        Both(a, b, ActAt + 1300, "refusals", "any", "1");
        // (3) the honest change applies; the roles keep the hash and the tick of it.
        a.Add(At(ActAt + 1500, "difficulty-set", "$aFaction", "Rough"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 1900, "expect-read", "difficulty-def", "$aFaction", "Rough"));
            role.Add(At(ActAt + 1900, "expect-read", "dial-hash", "$aFaction", "*>aRough"));
            role.Add(At(ActAt + 1900, "expect-read", "last-change", "$aFaction", "*>aTick"));
            role.Add(At(ActAt + 1900, "expect-read", "refusals", "any", "1"));
        }

        // (4) the second change inside the cooldown: refused for the cooldown, and the ticks left say so.
        a.Add(At(ActAt + 2100, "difficulty-set", "$aFaction", "Extreme"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 2500, "expect-read", "difficulty-def", "$aFaction", "Rough"));
            role.Add(At(ActAt + 2500, "expect-read", "dial-hash", "$aFaction", "$aRough"));
            role.Add(At(ActAt + 2500, "expect-read", "last-change", "$aFaction", "$aTick"));
            role.Add(At(ActAt + 2500, "expect-read", "cooldown-left", "$aFaction", ">0"));
            role.Add(At(ActAt + 2500, "expect-read", "refusals", "cooldown", "1"));
            role.Add(At(ActAt + 2500, "expect-read", "refusals", "any", "2"));
        }

        // (5, 6) B's own colony, with a dial past its range each time, one command and one read at a time.
        b.Add(At(ActAt + 2700, "difficulty-set", "$bFaction", "Custom", "threatScale=9"));
        Unchanged(a, b, ActAt + 3000, "$bFaction", SeedDifficulty, "$bHash", "none");
        Both(a, b, ActAt + 3000, "refusals", "range", "1");
        b.Add(At(ActAt + 3100, "difficulty-set", "$bFaction", "Custom", "colonistMoodOffset=-50"));
        Unchanged(a, b, ActAt + 3400, "$bFaction", SeedDifficulty, "$bHash", "none");
        Both(a, b, ActAt + 3400, "refusals", "range", "2");
        Both(a, b, ActAt + 3400, "refusals", "any", "4");

        // (7) the honest change of B's own colony ends the row: accepted and read on both roles, with no new refusal and A's
        // colony as it was.
        b.Add(At(ActAt + 3600, "difficulty-set", "$bFaction", "Custom", "threatScale=2"));
        const int end = ActAt + 4200;
        Both(a, b, end, "difficulty-def", "$bFaction", CustomDef);
        Both(a, b, end, "dial", "$bFaction:threatScale", "2");
        Both(a, b, end, "last-change", "$bFaction", "!none");
        Both(a, b, end, "cooldown-left", "$bFaction", ">0");
        Both(a, b, end, "refusals", "any", "4");
        Both(a, b, end, "difficulty-def", "$aFaction", "Rough");
        Both(a, b, end, "dial-hash", "$aFaction", "$aRough");
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // What a refusal leaves: the colony's difficulty def, its dials (by hash) and its record of the last change.
    private static void Unchanged(List<PlanStep> a, List<PlanStep> b, int at, string colony, string def, string hash, string last)
    {
        Both(a, b, at, "difficulty-def", colony, def);
        Both(a, b, at, "dial-hash", colony, hash);
        Both(a, b, at, "last-change", colony, last);
    }

    // ---- R-CD3: a new colony shares no object ----

    private const string NewColonyWatch = "aliased";

    // B, a spectator, makes a second colony on the mf seed, and A changes its own colony to Extreme. The new colony reads the
    // world default's difficulty and dials and holds a Difficulty object of its own. The aliasing a build before the fix gives is
    // a state that A's own change can end (A's object is replaced), so the end read alone could pass on it: a watcher reads the
    // number of colony pairs that share an object every frame, is pre-bound to the baseline reading (0), rebinds the name to the
    // timer if a pair ever shares, and the end read compares the constant 0 against the name. The count of colonies at the end
    // proves the new colony existed, so a creation that did not land fails and does not pass blind.
    private static ScenarioPlan NewColony(ScenarioOptions o)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        a.Add(When(Playing(), "bind-colony", "a"));
        a.Add(When(Playing(), "mark", "start"));
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "select-tile", "6", "12") };
        b.Add(When(Playing(), "create-faction", ColonyBName));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "speed", Num(o.Speed), "colony"));
        b.Add(When(Playing(), "mark", "start"));

        // The world default and A's colony before anything happens (the new colony does not exist yet on A's PC; B's PC has
        // only the spectator's own data to read, so B reads the world default too). B is a spectator and has no $aFaction:
        // B reads the world default only.
        const int baseAt = 600;
        a.Add(At(baseAt, "expect-read", "dial", "spectator:threatScale", "*>wdThreat"));
        a.Add(At(baseAt, "expect-read", "difficulty-def", "spectator", "*>wdDef"));
        a.Add(At(baseAt, "expect-read", "difficulty-def", "$aFaction", "!Extreme"));
        b.Add(At(baseAt, "expect-read", "dial", "spectator:threatScale", "*>wdThreat"));
        b.Add(At(baseAt, "expect-read", "difficulty-def", "spectator", "*>wdDef"));
        // The name is bound to a reading no pawn can answer (0), not to the count of aliasing pairs: a count taken after the
        // colony exists on a build that aliases would bind the aliasing itself and the end read would agree with it.
        // The seed holds one colony: that is a fact of the seed, so it is refused at plan build (Refusal), not read here. A read
        // of the count after B's own creation reads two, and a read before it races the creation.
        foreach (var role in new[] { a, b })
        {
            role.Add(At(baseAt, "expect-read", "job-count", "NoSuchJob", "*>" + NewColonyWatch));
            role.Add(At(baseAt, "wait-read", "difficulty-aliases", "-", ">0", NewColonyWatch));
        }

        a.Add(At(1500, "difficulty-set", "$aFaction", "Extreme"));

        // The reads at the end: the new colony exists (a count of two), reads the world default, and shares no object.
        const int endRead = 9400;
        foreach (var role in new[] { a, b })
        {
            role.Add(At(endRead, "cancel-read", NewColonyWatch));
            role.Add(At(endRead, "expect-read", "colonies", "-", "2"));
            role.Add(At(endRead, "expect-read", "difficulty-aliases", "-", "$" + NewColonyWatch));
            role.Add(At(endRead, "expect-read", "difficulty-def", "newest", "$wdDef"));
            role.Add(At(endRead, "expect-read", "dial", "newest:threatScale", "$wdThreat"));
            role.Add(At(endRead, "expect-read", "same-difficulty", "newest:spectator", "false"));
        }

        a.Add(At(endRead, "expect-read", "difficulty-def", "$aFaction", "Extreme"));
        a.Add(At(endRead, "expect-read", "dial", "$aFaction:threatScale", "!$wdThreat"));
        a.Add(At(endRead, "expect-read", "same-difficulty", "newest:$aFaction", "false"));
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b, timings: RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) });
    }

    // ---- R-CD4: live equals reloaded ----

    // A takes a custom difficulty with many dials, B a built-in one with a custom threat sent (the rebuild must drop it). Both
    // roles keep the hash of every dial of both colonies, the dials the plan knows are read as constants, a console join point
    // makes every client save and reload, B rejoins from it, and both roles read the same hashes, the same constants and the
    // unsaved dial's reload value. A live object that a reload does not reproduce changes the hash.
    private static ScenarioPlan Rejoin(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: false);
        var b = BFrame(o);
        a.Add(At(ActAt + 300, "difficulty-set", "$aFaction", "Custom", "threatScale=3.5", "cropYieldFactor=0.4",
            "colonistMoodOffset=-12", "allowTraps=false", "allowTurrets=false", "adaptationEffectFactor=0.3",
            "nomadicMineableResourcesFactor=1.5", "fixedWealthMode=true", "childShamblersAllowed=false", "classicMortars=true"));
        b.Add(At(ActAt + 600, "difficulty-set", "$bFaction", "Rough", "threatScale=4", "cropYieldFactor=0.3"));

        void Dials(List<PlanStep> role, int at, bool keep)
        {
            foreach (var colony in new[] { "a", "b" })
                role.Add(At(at, "expect-read", "dial-hash", "$" + colony + "Faction", keep ? "*>" + colony + "Pre" : "$" + colony + "Pre"));
        }

        // The constants of the live state, then the same constants after the reload.
        void Constants(List<PlanStep> role, int at)
        {
            role.Add(At(at, "expect-read", "difficulty-def", "$aFaction", "Custom"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:threatScale", "3.5"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:cropYieldFactor", "0.4"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:colonistMoodOffset", "-12"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:allowTraps", "false"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:allowTurrets", "false"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:adaptationEffectFactor", "0.3"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:nomadicMineableResourcesFactor", "1.5"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:fixedWealthMode", "true"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:childShamblersAllowed", "true"));
            role.Add(At(at, "expect-read", "dial", "$aFaction:classicMortars", "false"));
            role.Add(At(at, "expect-read", "difficulty-def", "$bFaction", "Rough"));
            role.Add(At(at, "expect-read", "dial", "$bFaction:threatScale", RoughThreat));
            role.Add(At(at, "expect-read", "dial", "$bFaction:cropYieldFactor", RoughCrop));
            role.Add(At(at, "expect-read", "last-change", "$aFaction", "!none"));
            role.Add(At(at, "expect-read", "last-change", "$bFaction", "!none"));
        }

        foreach (var role in new[] { a, b })
        {
            Constants(role, ActAt + 1200);
            Dials(role, ActAt + 1200, keep: true);
            role.Add(At(ActAt + 1200, "expect-read", "dial-line", "$aFaction", "*"));
            role.Add(At(ActAt + 1200, "expect-read", "dial-line", "$bFaction", "*"));
        }

        // The join point is every client's save and reload; B then loads the same point after it.
        b.Add(At(ActAt + 1800, "rejoin"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        foreach (var role in new[] { a, b })
        {
            Constants(role, ActAt + 3200);
            Dials(role, ActAt + 3200, keep: false);
            role.Add(At(ActAt + 3200, "expect-read", "dial-line", "$aFaction", "*"));
            role.Add(At(ActAt + 3200, "expect-read", "dial-line", "$bFaction", "*"));
            role.Add(At(ActAt + 3200, "expect-read", "cooldown-left", "$aFaction", ">0"));
        }

        End(a, o.Ticks);
        // B's restart at the rejoin repeats known startup lines, which the counting form takes as new errors.
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(ActAt + 1700, "joinpoint")]);
    }

    // ---- R-CD5: the dials of the colony land on the threat points of its map ----

    // A takes Custom with the threat scale at the range maximum (5), B stays on Peaceful (0.1), B's map clock is 3,000 ticks behind.
    // The game's formula (StorytellerUtility.DefaultThreatPointsNow) is Clamp(colonist and wealth points x threat scale x adaptation
    // x the days factor, GlobalPointsMin(), 10000), where GlobalPointsMin is a seeded value from 35 to MinThreatPointsCeiling, which
    // never exceeds the difficulty's minThreatPointsRangeCeiling dial (a curve of the days since the settle; the field's default is 70,
    // but the Peaceful def of the game sets 45, which is what the seed's colonies read: rig round 4 read 45 on B). Both
    // maps are read on this PC under their owner's dials. By the formula, whatever floor each map drew: A's points are the
    // unclamped value once they stand above both colonies' ceiling dials (the precondition: otherwise the run ends inconclusive,
    // since the scale could not show), B's points sit at or under B's own ceiling dial (a Peaceful scale of 0.1 puts them on the
    // floor; a map read under A's dials would stand far above it), and B's are below A's. No absolute bound is used.
    // The limit is stated, not hidden: the key pushes the map's owner faction itself (not the map's clock and random state, which AsyncTimeComp.PreContext also swaps in), so what this row
    // proves is that the dial lands on the owner's Difficulty object and that the points follow it. It cannot see a map tick that
    // pushes the wrong faction: that leg is BLOCKED (docs/harness.md, "What the rows do not cover").
    // The ceiling dial of the seed's Peaceful (the DifficultyDef sets it: Core Defs/Misc/DifficultyDefs/Difficulties.xml) and the bound of
    // B's probe that follows from it: B's scale is 0.1 against the probe's 5, so B's points are the probe over 50 and stay under the ceiling
    // when the probe is under 50 times the ceiling (the formula's own bound). The first form assumed 70 (the field default) and ended
    // `inconclusive` on the real value 45 with every claim held. The precondition names the value so that a seed whose Peaceful differs
    // ends the run inconclusive with its reading, and the claims below read the ceiling that the PC holds (`$ceilB`) and not this one.
    private const string PeacefulCeiling = "45";
    private const string MapsProbeBound = "2250";

    private static ScenarioPlan Maps(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: true);
        var b = BFrame(o);
        HoldB(o, b);
        // The start: both colonies on the seed's difficulty (a precondition), the ceilings kept, the ratio for the eye.
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 100, "precondition", "difficulty-def", "$aFaction", SeedDifficulty, "a-on-seed-difficulty"));
            role.Add(At(ActAt + 100, "precondition", "difficulty-def", "$bFaction", SeedDifficulty, "b-on-seed-difficulty"));
            role.Add(At(ActAt + 100, "expect-read", "dial", "$aFaction:minThreatPointsRangeCeiling", "*>ceilA"));
            role.Add(At(ActAt + 100, "expect-read", "dial", "$bFaction:minThreatPointsRangeCeiling", "*>ceilB"));
            role.Add(At(ActAt + 100, "expect-read", "threat-ratio", "$aMap:$bMap", "*"));
        }

        a.Add(At(ActAt + 300, "difficulty-set", "$aFaction", "Custom", "threatScale=5"));
        const int at = ActAt + 1500;
        Both(a, b, at, "difficulty-def", "$aFaction", CustomDef);
        Both(a, b, at, "dial", "$aFaction:threatScale", "5");
        Both(a, b, at, "difficulty-def", "$bFaction", SeedDifficulty);
        Both(a, b, at, "dial", "$bFaction:threatScale", PeacefulThreat);
        foreach (var role in new[] { a, b })
        {
            // The preconditions are seed facts, read with the probe (the owner's other dials at a scale of 5, whatever the colony's
            // own): they hold or not whatever the product did, so a wrong product reaches the claims and fails them.
            role.Add(At(at, "precondition", "threat-probe", "$aMap", ">$ceilA", "probe-a-above-ceil-a"));
            role.Add(At(at, "precondition", "threat-probe", "$aMap", ">$ceilB", "probe-a-above-ceil-b"));
            role.Add(At(at, "precondition", "dial", "$bFaction:minThreatPointsRangeCeiling", PeacefulCeiling, "ceiling-b-is-peaceful-45"));
            role.Add(At(at, "precondition", "threat-probe", "$bMap", "<" + MapsProbeBound, "probe-b-small"));
            // The claims.
            role.Add(At(at, "expect-read", "threat-points", "$aMap", "*>pA"));
            role.Add(At(at, "expect-read", "threat-points", "$aMap", ">$ceilA"));
            role.Add(At(at, "expect-read", "threat-points", "$aMap", ">$ceilB"));
            role.Add(At(at, "expect-read", "threat-points", "$bMap", "<=$ceilB"));
            role.Add(At(at, "expect-read", "threat-points", "$bMap", "<$pA"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- R-CD6: the storyteller itself ----

    // A changes only its storyteller def. Both roles read A's def and its comp list changed and B's unchanged, the dials of A's
    // colony as they were, then a join point and B's rejoin: the lists are as before the reload. A comp list that was not
    // rebuilt on the live PCs reads Cassandra's after the change and Randy's after the reload.
    private static ScenarioPlan Storyteller(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: false);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 100, "expect-read", "comps", "$aFaction", "*>aCompsOld"));
            role.Add(At(ActAt + 100, "expect-read", "comps", "$bFaction", "*>bComps"));
            role.Add(At(ActAt + 100, "expect-read", "dial-hash", "$aFaction", "*>aHash"));
        }

        a.Add(At(ActAt + 300, "storyteller-set", "$aFaction", OtherStoryteller));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 1000, "expect-read", "storyteller-def", "$aFaction", OtherStoryteller));
            role.Add(At(ActAt + 1000, "expect-read", "storyteller-def", "$bFaction", SeedStoryteller));
            role.Add(At(ActAt + 1000, "expect-read", "comps", "$aFaction", "!$aCompsOld"));
            role.Add(At(ActAt + 1000, "expect-read", "comps", "$aFaction", "*>aComps"));
            role.Add(At(ActAt + 1000, "expect-read", "comps", "$bFaction", "$bComps"));
            role.Add(At(ActAt + 1000, "expect-read", "dial-hash", "$aFaction", "$aHash"));
            role.Add(At(ActAt + 1000, "expect-read", "difficulty-def", "$aFaction", SeedDifficulty));
        }

        b.Add(At(ActAt + 1800, "rejoin"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 3200, "expect-read", "storyteller-def", "$aFaction", OtherStoryteller));
            role.Add(At(ActAt + 3200, "expect-read", "storyteller-def", "$bFaction", SeedStoryteller));
            role.Add(At(ActAt + 3200, "expect-read", "comps", "$aFaction", "$aComps"));
            role.Add(At(ActAt + 3200, "expect-read", "comps", "$bFaction", "$bComps"));
            role.Add(At(ActAt + 3200, "expect-read", "dial-hash", "$aFaction", "$aHash"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(ActAt + 1700, "joinpoint")]);
    }

    // ---- R-CD7: the draft build leaves the sync flag as it was ----

    private const string Slipped = "slipped";

    // A opens and closes the colony difficulty window for its colony (the draft build), then sends an ordinary synced order for
    // its own pawn. The order must reach B: B's watcher on the pawn's Goto count is pre-bound to the constant 0 reading and
    // rebinds its name to the timer when the count rises above the base, and the end read compares the constant against the
    // name (the shape of R-CLAIM4). A's own flag is read before and after, and the step fails when the flag is set or the draft
    // is not whole.
    private static ScenarioPlan Draft(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: false);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
            role.Add(When(Playing(), "bind-thing", "pawn", "Human", "$aMap", "oldest"));
        Both(a, b, ActAt + 100, "dont-sync", "-", "false");
        a.Add(At(ActAt + 200, "difficulty-draft", "$aFaction"));
        Both(a, b, ActAt + 300, "dont-sync", "-", "false");
        foreach (var role in new[] { a, b })
            role.Add(At(ActAt + 300, "expect-read", "name-state", "$pawn", "!none"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 480, "expect-read", "pawn-job", "$pawn:Goto", "*>base"));
            role.Add(At(ActAt + 480, "expect-read", "pawn-job", "$pawn:NoSuchJob", "*>" + Slipped));
            role.Add(At(ActAt + 480, "wait-read", "pawn-job", "$pawn:Goto", ">$base", Slipped));
        }

        a.Add(At(ActAt + 500, "order-pawn", "$pawn"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 1200, "cancel-read", Slipped));
            role.Add(At(ActAt + 1200, "expect-read", "pawn-job", "$pawn:NoSuchJob", "!$" + Slipped));
        }

        Both(a, b, ActAt + 1300, "dont-sync", "-", "false");
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- R-CD8: a game without colonies is untouched ----

    // The plain seed runs on Rough, a built-in difficulty that the game rebuilds from its def at every load (Storyteller.ExposeData),
    // which would lose the host's classic mortars with or without the product's load step. So the row first makes the game's
    // difficulty the custom one, which the game saves whole, and sets classic mortars on it the way the 0.1.2 host-only path leaves
    // it (a debug action: the rig has no admin); both are read back before anything else. Then A sends the new command, which must
    // refuse in a game without colonies: its refusal line is counted on both roles (the command arrived and was refused for that
    // reason) and nothing moves. A console join point makes every client reload, B rejoins, and the readings are as they were: the
    // load step must not copy the spectator's stale value over the host's (final check I-1). The preconditions (the seed's
    // difficulty is built in, classic mortars start off, the mode is free) end the run inconclusive when they do not hold.
    private static ScenarioPlan Plain(ScenarioOptions o)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        a.Add(When(Playing(), "bind-colony", "a"));
        a.Add(When(Playing(), "mark", "start"));
        var b = new List<PlanStep> { When(Playing(), "devmode", "1") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "bind-colony", "a"));
        b.Add(When(Playing(), "mark", "start"));

        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 100, "precondition", "difficulty-def", "$aFaction", PlainSeedDifficulty, "plain-seed-difficulty"));
            role.Add(At(ActAt + 100, "precondition", "dial", "$aFaction:classicMortars", "false", "plain-classic-off"));
            role.Add(At(ActAt + 100, "precondition", "difficulty-mode", "-", "free", "plain-mode-free"));
            role.Add(At(ActAt + 100, "expect-read", "storyteller-def", "$aFaction", "*>teller0"));
        }

        a.Add(At(ActAt + 300, "set-classic-mortars"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 800, "expect-read", "difficulty-def", "$aFaction", CustomDef));
            role.Add(At(ActAt + 800, "expect-read", "dial", "$aFaction:classicMortars", "true"));
            role.Add(At(ActAt + 800, "expect-read", "dial-hash", "$aFaction", "*>hash1"));
        }

        // The new command in a game without colonies: it arrives and is refused, nothing moves.
        a.Add(At(ActAt + 1000, "difficulty-set", "$aFaction", "Extreme"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 1400, "expect-read", "refusals", "multifaction", "1"));
            role.Add(At(ActAt + 1400, "expect-read", "refusals", "any", "1"));
            role.Add(At(ActAt + 1400, "expect-read", "difficulty-def", "$aFaction", CustomDef));
            role.Add(At(ActAt + 1400, "expect-read", "dial-hash", "$aFaction", "$hash1"));
            role.Add(At(ActAt + 1400, "expect-read", "dial", "$aFaction:classicMortars", "true"));
            role.Add(At(ActAt + 1400, "expect-read", "last-change", "$aFaction", "none"));
            role.Add(At(ActAt + 1400, "expect-read", "cooldown-left", "$aFaction", "0"));
        }

        b.Add(At(ActAt + 2000, "rejoin"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 3200, "expect-read", "dial", "$aFaction:classicMortars", "true"));
            role.Add(At(ActAt + 3200, "expect-read", "dial-hash", "$aFaction", "$hash1"));
            role.Add(At(ActAt + 3200, "expect-read", "difficulty-def", "$aFaction", CustomDef));
            role.Add(At(ActAt + 3200, "expect-read", "storyteller-def", "$aFaction", "$teller0"));
            role.Add(At(ActAt + 3200, "expect-read", "difficulty-mode", "-", "free"));
            role.Add(At(ActAt + 3200, "expect-read", "last-change", "$aFaction", "none"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(ActAt + 1900, "joinpoint")]);
    }

    // ---- R-CD9: the load step pins a colony of a built-in difficulty to the world default ----

    // The load-time pin of the world-wide dial (claim 2 of the brief, third part). A built-in difficulty is rebuilt from its def at
    // every load, which loses a pinned classic mortars the def does not have; the load step (ColonyDifficulty.PinAfterLoad) copies the
    // world default's value into every colony again. The rig has no admin, so A gives the world default a custom difficulty with
    // classic mortars on and pins every colony to it with set-world-classic-mortars, the state an admin's change leaves (the world
    // default must be custom: a built-in one would lose the value at the load before the step could copy it). Both colonies keep
    // their built-in Peaceful. Before the join point both roles read the pin (the live path); after the join point and B's rejoin
    // the colonies are rebuilt from their def (classic mortars off) and only the load step can make them read the world default's
    // true again. The seed's values are preconditions (the world default and both colonies start with classic mortars off).
    private static string PinName(string colony) => colony.Replace("Faction", "").TrimStart('$');

    private static ScenarioPlan WorldPin(ScenarioOptions o)
    {
        var a = AFrame(o, holdsB: false);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
        {
            foreach (var colony in new[] { "$aFaction", "$bFaction", "spectator" })
                role.Add(At(ActAt + 100, "precondition", "difficulty-def", colony, colony == "spectator" ? "!" + CustomDef : SeedDifficulty, "pin-def-" + PinName(colony)));
            foreach (var colony in new[] { "$aFaction", "$bFaction", "spectator" })
                role.Add(At(ActAt + 100, "precondition", "dial", colony + ":classicMortars", "false", "pin-classic-off-" + PinName(colony)));
        }

        a.Add(At(ActAt + 300, "set-world-classic-mortars"));

        void Reads(List<PlanStep> role, int at)
        {
            role.Add(At(at, "expect-read", "difficulty-def", "spectator", CustomDef));
            role.Add(At(at, "expect-read", "dial", "spectator:classicMortars", "true"));
            role.Add(At(at, "expect-read", "difficulty-def", "$aFaction", SeedDifficulty));
            role.Add(At(at, "expect-read", "difficulty-def", "$bFaction", SeedDifficulty));
            role.Add(At(at, "expect-read", "dial", "$aFaction:classicMortars", "true"));
            role.Add(At(at, "expect-read", "dial", "$bFaction:classicMortars", "true"));
        }

        foreach (var role in new[] { a, b })
            Reads(role, ActAt + 800);
        b.Add(At(ActAt + 1800, "rejoin"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        foreach (var role in new[] { a, b })
            Reads(role, ActAt + 3200);

        End(a, o.Ticks);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(ActAt + 1700, "joinpoint")]);
    }
}
