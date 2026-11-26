using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The DLC rows of release 5708 (design-dlc-pack section 11, plan-L7 Task 7) and the two seeds they run on.
///
/// Seeds. `dlc-seed` runs on two-colony-trade and builds the DLC seed with devactions: a 9-year-old colonist of A
/// ($child), a tamed and trained Gorilla ($animal), a fishing zone with "Pause when satisfied" ($fishZone), the void
/// monolith ($monolith) and the Anomaly level Inactive. Its last step raises the signal `arrived` (the fact that
/// `facts --export` needs) once the level reads Inactive, and a console join point follows, so `facts <run>
/// dlc-two-colony --export` writes the seed with every bound fact. `dlc-day6` runs on dlc-two-colony at speed 4
/// until a MechanoidSignal quest exists (the read key `quests`), raises `arrived` and takes a join point; `facts <run>
/// dlc-day6 --export` writes it. Make both on the 5707 control build so no 5708 behaviour is baked in.
///
/// Frame of every row (but dlc-save1, the second-colony plan): A plays the host faction, B joins $bFaction; both
/// switch on dev mode; every role takes the view its row's devactions need before the first devaction of either role
/// (`world-view off` and `view-map` of its own map for a map scope, `world-view nomap` for a world scope; Do incident
/// reads each PC's world view), then `mark start`. A's row steps start at ActAt, after B has joined (B plays about
/// 2,000 timers after the seed's start). Each plan ends with `expect-no-error` just before its end. The digests and the
/// rig's Verdict apply to every row with no extra step.
///
/// The [unsure] names (letter defs, the spawnthing label, the ritual) are constants here; the rig operator's first run
/// confirms them (docs/harness.md, "DLC rows"). The hold rows' quest script was checked against the game's defs.
public static class DlcScenarios
{
    public const string SeedMaker = "dlc-seed", Day6Maker = "dlc-day6", Save1 = "dlc-save1";

    public static readonly IReadOnlyList<string> Names =
    [
        SeedMaker, Day6Maker, "dlc-timejump", "dlc-bio1", "dlc-bio2", "dlc-ano4", "dlc-ano6", "dlc-mono1", "dlc-mono2",
        "dlc-mono3", "dlc-mono-end", "dlc-ri2", "dlc-quest1", "dlc-hold2", "dlc-hold3", "dlc-anim", "dlc-fish",
        "dlc-ransom", Save1, "dlc-save2", "dlc-guard-off", "dlc-guard-on", UnsafeForged, UnsafeReload,
        IncidentOwnTick, IncidentHeld,
    ];

    /// The rows of plan U Task 6 (S-design section 7, rows 1 and 2): forged unsafe actions while the server forbids
    /// them, from the start (forged) and after a live reload turned the flag off (reload).
    public const string UnsafeForged = "dlc-unsafe-forged", UnsafeReload = "dlc-unsafe-reload";

    /// The mark at which dlc-unsafe-reload's rig action turns allowUnsafeActions off and reloads.
    public const string UnsafeOffMark = "unsafe-off";

    /// An optional fact of the seed: a pilot console on A's map. dlc-two-colony has none (no Odyssey gravship), so
    /// dlc-unsafe-forged forges the pilot job only on a seed whose facts hold it (docs/harness.md, "DLC rows").
    public const string PilotConsoleFact = "pilotConsole";

    /// The seed names the rows need.
    public const string TradeSeed = "two-colony-trade", DlcSeed = "dlc-two-colony", Day6Seed = "dlc-day6";

    // The hold rows' quest (checked against 1.6.4871 at integration, I-3; L3's report names no other):
    // ThreatReward_Raid_Joiner (Core Scripts_JoinerThreatCore.xml) picks its map with QuestNode_GetMap, the picker
    // HELD-b filters (R-HOLD2); from generation it has a QuestPart_PawnsArrive and a QuestPart_Incident, both listed
    // map parts, so HELD-a caches it to the colony's map; its offer lasts expireDaysRange 0.3 = 18,000 ticks
    // (R-HOLD3). rootMinPoints is 0, and the "Generate quest" child for 500 points reads "500 points".
    public const string HoldScript = "ThreatReward_Raid_Joiner", HoldPoints = "500points";

    // The rig operator confirms these on the first run ([unsure] in plan-L7).
    public const string SightstealerLetter = "ThreatBig", RitualDef = "SummonAnimals";
    public const string RitualSpotLabel = "PsychicRitualSpot", CorpseDef = "UnnaturalCorpse_Human";
    public const string GrowthWindow = "GrowthMomentWindow", NodeDialog = "Dialog_NodeTree";
    public const string MessageBox = "Dialog_MessageBox", Credits = "Screen_Credits";

    // R1 lane I's rows (I-report section 8): a queued map incident runs only in its own map's tick. They share the DLC
    // rows' frame and seed (two colonies on different clocks) and add the verb queue-incident and the read keys queue
    // and map-ticks. The queued incident is a forced ResourcePodCrash: map-targeted, benign, needs no threat points,
    // and leaves a letter and a pod on the map it fires into. The rig operator confirms it fires with no error.
    public const string IncidentOwnTick = "incident-owntick", IncidentHeld = "incident-held";
    public const string QueuedDef = "ResourcePodCrash";
    public const int QueueDelay = 600;

    /// A's row steps start at this timer of play, after B has joined and taken its view.
    public const int ActAt = 3600;

    // The end check runs this many timers before the end mark.
    private const int EndCheckBefore = 120;

    private static readonly IReadOnlyList<string> Base = ["aFaction", "bFaction", "aMap", "bMap"];

    /// The facts each row reads from its seed.
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Required =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [SeedMaker] = [.. Base, "aLandX", "aLandZ"],
            [Day6Maker] = Base,
            ["dlc-timejump"] = Base,
            ["dlc-bio1"] = [.. Base, "child"],
            ["dlc-bio2"] = [.. Base, "child"],
            ["dlc-ano4"] = Base,
            ["dlc-ano6"] = [.. Base, "aLandX", "aLandZ"],
            ["dlc-mono1"] = [.. Base, "monolith"],
            ["dlc-mono2"] = Base,
            ["dlc-mono3"] = Base,
            ["dlc-mono-end"] = [.. Base, "monolith"],
            ["dlc-ri2"] = Base,
            ["dlc-quest1"] = Base,
            ["dlc-hold2"] = Base,
            ["dlc-hold3"] = Base,
            ["dlc-anim"] = [.. Base, "animal"],
            ["dlc-fish"] = [.. Base, "fishZone"],
            ["dlc-ransom"] = Base,
            [Save1] = [],
            ["dlc-save2"] = Base,
            ["dlc-guard-off"] = [.. Base, "monolith"],
            ["dlc-guard-on"] = [.. Base, "monolith"],
            [UnsafeForged] = [.. Base, "monolith"],
            [UnsafeReload] = [.. Base, "monolith"],
            [IncidentOwnTick] = Base,
            [IncidentHeld] = Base,
        };

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        Day6Maker => 160000,
        "dlc-mono-end" => 60000,
        "dlc-ri2" => 18000,
        "dlc-hold2" => 18000,
        // The offer of ThreatReward_Raid_Joiner lasts 18,000 ticks of B's map, which stands still while B is away.
        "dlc-hold3" => 36000,
        IncidentHeld => 18000,
        Save1 => 9000,
        _ => 12000,
    };

    /// Every DLC row sends a debug command or runs beside one, so each needs the server's debug mode.
    public static bool NeedsDebugMode(string scenario) => Names.Contains(scenario);

    /// The rows that start with the server's allowUnsafeActions (L6): the guard's "on" half, the monolith's end and
    /// dlc-unsafe-reload, whose rig action turns it off during the run. Build writes it into the row's server settings.
    public static bool NeedsUnsafeActions(string scenario) =>
        scenario is "dlc-guard-on" or "dlc-mono-end" or UnsafeReload;

    /// The seed the row runs on; null for dlc-save1, which takes second-colony's (a multifaction seed).
    public static string? SeedOf(string scenario) => scenario switch
    {
        SeedMaker => TradeSeed,
        Day6Maker => DlcSeed,
        "dlc-quest1" => Day6Seed,
        Save1 => null,
        _ => DlcSeed,
    };

    /// A text when the seed cannot carry the row, else null; null for a scenario that is no DLC row.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario) || SeedOf(scenario) is not { } wanted)
            return null;
        if (!seed.Multifaction || !seed.AsyncTime || seed.Colonies is not { Count: >= 2 })
            return $"{scenario} needs a seed with async time, multifaction and two colonies";
        return seed.Name == wanted ? null : $"{scenario} runs on the seed {wanted}, not {seed.Name}";
    }

    /// The first fact the row reads that the facts lack, else null; null for a scenario that is no DLC row.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        if (!Required.TryGetValue(scenario, out var names)) return null;
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    private enum View { None, Map, World }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown DLC scenario '{o.Scenario}'", nameof(o));
        if (o.Scenario == Save1)
            return SaveOne(o);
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

        var plan = StartShift.Apply(o, o.Scenario switch
        {
            SeedMaker => SeedRecipe(o),
            Day6Maker => DaySix(o),
            "dlc-timejump" => TimeJump(o),
            "dlc-bio1" => BioOne(o),
            "dlc-bio2" => BioTwo(o),
            "dlc-ano4" => AnoFour(o),
            "dlc-ano6" => AnoSix(o),
            "dlc-mono1" => MonoOne(o),
            "dlc-mono2" => MonoTwo(o),
            "dlc-mono3" => MonoThree(o),
            "dlc-mono-end" => MonoEnd(o),
            "dlc-ri2" => RiTwo(o),
            "dlc-quest1" => QuestOne(o),
            "dlc-hold2" => HoldTwo(o),
            "dlc-hold3" => HoldThree(o),
            "dlc-anim" => Anim(o),
            "dlc-fish" => Fish(o),
            "dlc-ransom" => Ransom(o),
            "dlc-save2" => SaveTwo(o),
            UnsafeForged => UnsafeForgedRow(o),
            UnsafeReload => UnsafeReloadRow(o),
            IncidentOwnTick => IncidentOwnMapTick(o),
            IncidentHeld => IncidentHeldMap(o),
            _ => Guard(o, o.Scenario == "dlc-guard-on"),
        });
        // L6's server key: true only for the rows that need a guarded action live (I-1).
        return plan with { Settings = plan.Settings with { AllowUnsafeActions = NeedsUnsafeActions(o.Scenario) } };
    }

    // ---- the frame ----

    // A plays the host faction: dev mode, its speeds and the resume-paused watchers (none for heldMap, which B holds at
    // speed 0 on purpose), the view, `mark start`.
    private static List<PlanStep> AFrame(ScenarioOptions o, View view, bool resume = true, int? heldMap = null)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(resume ? ExchangeScenarios.AStart(o, heldMap) : SpeedStepPlaying(o.Speed, o.Seed));
        a.AddRange(ViewSteps(view, "$aMap"));
        a.Add(When(Playing(), "mark", "start"));
        return a;
    }

    // B joins its colony: dev mode, the join, its speeds, the view, `mark start`.
    private static List<PlanStep> BFrame(ScenarioOptions o, View view)
    {
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(ViewSteps(view, "$bMap"));
        b.Add(When(Playing(), "mark", "start"));
        return b;
    }

    private static IEnumerable<PlanStep> ViewSteps(View view, string ownMap) => view switch
    {
        View.Map => [When(Playing(), "world-view", "off"), When(Playing(), "view-map", ownMap)],
        View.World => [When(Playing(), "world-view", "nomap")],
        _ => [],
    };

    // The end: the error check, then the end mark and the quit.
    private static void End(List<PlanStep> steps, int n)
    {
        steps.Add(Timer(n - EndCheckBefore, "expect-no-error"));
        AddEnd(steps, n);
    }

    private static ScenarioPlan Finish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b,
        List<RigAction>? actions = null) =>
        new(o.Scenario, o.Ticks, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), actions ?? []);

    private static PlanStep After(int timers, string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.TimerAfter, timers), verb, args);

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    // The plain row: A runs its steps from ActAt, B keeps its view; both end with the error check.
    private static ScenarioPlan Plain(ScenarioOptions o, View view, IEnumerable<PlanStep> aSteps,
        IEnumerable<PlanStep>? bSteps = null, List<RigAction>? actions = null, bool resume = true)
    {
        var a = AFrame(o, view, resume);
        a.AddRange(aSteps);
        End(a, o.Ticks);
        var b = BFrame(o, view);
        if (bSteps != null)
            b.AddRange(bSteps);
        End(b, o.Ticks);
        return Finish(o, a, b, actions);
    }

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

    // ---- the seeds ----

    // dlc-seed on two-colony-trade: the child, the animal, the fishing zone, the monolith and the level, then `arrived`
    // and a console join point, so the export holds every step.
    private static ScenarioPlan SeedRecipe(ScenarioOptions o)
    {
        var a = AFrame(o, View.Map);
        a.Add(At(ActAt, "devaction", "spawnpawnwithlifestage...", "Colonist", "HumanlikePreTeenager", "at",
            "$aLandX,$aLandZ"));
        a.Add(After(300, "bind-thing", "child", "Human", "$aMap", "newest"));
        a.Add(When(Playing(), "devaction", "spawnpawn...", "Gorilla", "at", "$aLandX,$aLandZ"));
        a.Add(After(300, "bind-thing", "animal", "Gorilla", "$aMap", "newest"));
        a.Add(When(Playing(), "devaction", "tameanimal", "pawn", "$animal"));
        a.Add(After(300, "devaction", "trainanimal", "pawn", "$animal"));
        a.Add(After(300, "expect-read", "forage", "$animal", "true"));
        // two-colony-trade has the Fishing research at 0 for every faction, and fish-zone refuses without it.
        a.Add(When(Playing(), "devaction", "finishallresearch"));
        a.Add(After(300, "fish-zone", "$aMap", "12"));
        a.Add(When(Playing(), "bind-thing", "monolith", "VoidMonolith", "$aMap", "oldest"));
        a.Add(When(Playing(), "devaction", "setanomalylevel...", "Inactive"));
        a.Add(When(Playing(), "wait-read", "anomaly-level", "-", "Inactive", "arrived"));
        a.Add(Event("arrived", "mark", "arrived"));
        End(a, o.Ticks);
        var b = BFrame(o, View.Map);
        End(b, o.Ticks);
        return Finish(o, a, b, [new ConsoleAfterEvent("a", "readmatch", 5, "joinpoint")]);
    }

    // dlc-day6 on dlc-two-colony: both play (--speed 4) until a MechanoidSignal quest exists; then `arrived` and a
    // console join point. On 5707 exactly one colony gets it (OD2-QUEST-1).
    private static ScenarioPlan DaySix(ScenarioOptions o)
    {
        var a = AFrame(o, View.None);
        a.Add(When(Playing(), "wait-read", "quests", "MechanoidSignal", "1", "arrived"));
        a.Add(Event("arrived", "mark", "arrived"));
        // A issues the console join point after `arrived`; its reload logs the known batch Verse.Text error again, so
        // the end check counts from a mark after the join point.
        a.Add(After(6000, "mark", "settled"));
        End(a, o.Ticks);
        var b = BFrame(o, View.None);
        End(b, o.Ticks);
        return Finish(o, a, b, [new ConsoleAfterEvent("a", "readmatch", 5, "joinpoint")]);
    }

    // ---- the rows ----

    // The Q1 spike: one world "Increment time" by A, the world clock read before and after on both roles.
    private static ScenarioPlan TimeJump(ScenarioOptions o) =>
        Plain(o, View.World,
        [
            At(ActAt, "expect-read", "world-ticks", "-", "*"),
            When(Playing(), "devaction", "incrementtime", "1day", "world"),
            After(600, "expect-read", "world-ticks", "-", "*"),
        ],
        [At(ActAt + 1200, "expect-read", "world-ticks", "-", "*")]);

    // R-BIO1: a growth moment for A's child, then the child is kidnapped (it leaves the map, as the design's caravan
    // trip would). The session must end without an error per tick.
    private static ScenarioPlan BioOne(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "forcebirthday", "pawn", "$child"),
            When(Playing(), "wait-read", "growth-session", "$child", "1", "grown"),
            Event("grown", "mark", "kidnap"),
            When(Playing(), "devaction", "kidnapcolonist", "pawn", "$child"),
            After(2500, "expect-read", "growth-session", "$child", "0"),
            When(Playing(), "expect-read", "map-held", "$child", "none"),
        ],
        [
            When(Playing(), "wait-read", "map-held", "$child", "none", "gone"),
            Event("gone", "mark", "kidnap"),
            After(2500, "expect-read", "growth-session", "$child", "0"),
        ]);

    // R-BIO2: B's colonist visits A's map; the growth window opens on A only. A's resume watchers stay off, so the
    // window's pause holds.
    private static ScenarioPlan BioTwo(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "forcebirthday", "pawn", "$child"),
            When(Playing(), "wait-read", "window", GrowthWindow, "1", "shown"),
            After(600, "expect-read", "window", GrowthWindow, "1"),
        ],
        [
            When(Playing(), "visit", "$bFaction", "$aMap", "1"),
            When(Playing(), "wait-read", "growth-session", "$child", "1", "grown"),
            After(600, "expect-read", "window", GrowthWindow, "0"),
        ], resume: false);

    // R-ANO4: an unnatural corpse on A's map; A views it, B its own map. Both write the corpse's cell at the same
    // timers (`*` records the value); the map digests compare the corpse's position.
    private static ScenarioPlan AnoFour(ScenarioOptions o)
    {
        var reads = new List<PlanStep>();
        for (var k = 1; k <= 4; k++)
            reads.Add(At(ActAt + 1200 * k, "expect-read", "thing-cell", "$corpse", "*"));
        var a = new List<PlanStep>
        {
            At(ActAt, "devaction", "doincident", "UnnaturalCorpseArrival"),
            After(600, "bind-thing", "corpse", CorpseDef, "$aMap", "newest"),
            When(Playing(), "view-map", "$aMap"),
        };
        a.AddRange(reads);
        var b = new List<PlanStep> { At(ActAt + 900, "bind-thing", "corpse", CorpseDef, "$aMap", "newest") };
        b.AddRange(reads);
        return Plain(o, View.Map, a, b);
    }

    // R-ANO6 (a spike): level Stirring, a ritual spot, the ritual started with its default roles. The research and the
    // offering stack are the operator's first-run checks.
    private static ScenarioPlan AnoSix(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Stirring"),
            After(300, "devaction", "spawnthing", RitualSpotLabel, "at", "$aLandX,$aLandZ"),
            After(300, "bind-thing", "spot", RitualSpotLabel, "$aMap", "newest"),
            When(Playing(), "psychic-ritual", "$spot", RitualDef),
        ]);

    // R-MONO1: A's colonist investigates the monolith; while the dialog waits a console join point comes and B rejoins
    // from it; then A answers. Both reach level Stirring.
    private static ScenarioPlan MonoOne(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            When(Playing(), "bind-thing", "colonist", "Human", "$aMap", "oldest"),
            At(ActAt, "order-job", "$colonist", "InvestigateMonolith", "$monolith"),
            When(Playing(), "wait-read", "window", NodeDialog, "1", "asked"),
            At(ActAt + 3600, "dialog-option", NodeDialog, "0"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Stirring", "stirred"),
        ],
        [
            At(ActAt + 2400, "rejoin"),
            After(600, "expect-read", "window", NodeDialog, "1"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Stirring", "stirred"),
        ],
        [new ConsoleAfterEvent("a", "readmatch", 2, "joinpoint")]);

    // R-MONO2: level Stirring, sightstealers on A's map, B on its own map. Both check the letter in the History view.
    private static ScenarioPlan MonoTwo(ScenarioOptions o)
    {
        var check = At(ActAt + 1800, "expect-news", "view", "letter", "def:" + SightstealerLetter, "1");
        return Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Stirring"),
            After(300, "devaction", "doincident", "SightstealerArrival"),
            check,
        ],
        [check]);
    }

    // R-MONO3: level Waking and a pit gate on A's map; B on its own map for 5,000 timers. The digests compare the
    // map's random state.
    private static ScenarioPlan MonoThree(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "doincident", "PitGate"),
        ]);

    // R-MONO-END (windowed, operator-driven, ruling A236 Q2): allowUnsafeActions on; A sets level Waking, discovers the
    // entities, activates the monolith and confirms on A only; the operator plays the metal hell to Disrupt.
    private static ScenarioPlan MonoEnd(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "discoverallentities"),
            After(300, "gizmo-click", "$monolith", "Activate"),
            After(120, "dialog-option", MessageBox, "0"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Disrupted", "disrupted"),
            After(120, "expect-read", "window", Credits, "1"),
        ],
        [
            When(Playing(), "wait-read", "anomaly-level", "-", "Disrupted", "disrupted"),
            After(120, "expect-read", "window", Credits, "0"),
        ]);

    // R-RI2 (after the dlc-timejump spike, ruling A236 Q1): B moves the world clock 60 days in four steps; B's
    // archive gets a festival letter, A's none. The festival letter is a NeutralEvent letter (Precept_Ritual.
    // AddObligation, decompile RimWorld/Precept_Ritual.cs:513), and expect-archive has no def match, so any letter
    // since the seed counts.
    private static ScenarioPlan RiTwo(ScenarioOptions o)
    {
        var b = new List<PlanStep> { At(ActAt, "devaction", "incrementtime", "15days", "world") };
        for (var k = 1; k < 4; k++)
            b.Add(After(600, "devaction", "incrementtime", "15days", "world"));
        var since = o.Seed.StartTick is { } tick ? new[] { "since:" + Num(tick) } : [];
        var checks = new List<PlanStep>
        {
            At(ActAt + 4800, "expect-archive", ["$bFaction", "letter", "any", "1", .. since]),
            When(Playing(), "expect-archive", ["$aFaction", "letter", "any", "0", "0", .. since]),
        };
        b.AddRange(checks);
        return Plain(o, View.World, checks, b);
    }

    // R-QUEST1 on dlc-day6: both play 3,000 timers; each colony has exactly one MechanoidSignal quest. On the control
    // the colony that missed it at day 6 still has none.
    private static ScenarioPlan QuestOne(ScenarioOptions o)
    {
        var checks = new List<PlanStep>
        {
            At(3000, "expect-quest", "MechanoidSignal", "$aFaction", "1", "1"),
            When(Playing(), "expect-quest", "MechanoidSignal", "$bFaction", "1", "1"),
        };
        return Plain(o, View.None, checks, checks);
    }

    // The hold rows run with the solo settings (an offline colony's map is held) and the host faction filled by the
    // console, as offline-hold does.
    private static ScenarioPlan Held(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b, List<PlanStep> b2,
        List<RigAction> actions, IReadOnlyList<HeldHash>? held = null)
    {
        actions.Insert(0, FactionAdd(o));
        actions.Add(new RestartInstanceAfterQuit("b", ExchangeScenarios.MakeFilled("b", o, b2), DelaySeconds: 60));
        return new ScenarioPlan(o.Scenario, o.Ticks, ExchangeScenarios.MakeFilled("a", o, a),
            ExchangeScenarios.MakeFilled("b", o, b), SoloSettings(o, new SoloOptions(), "day", o.DebugMode), actions,
            null, null, "WhenLast", RolesOf(o).OwnMaps, held);
    }

    // B's return after a hold: its colony again, its speeds, the end.
    private static List<PlanStep> Return(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        // The error check counts from this mark, so the load of the returning process stays out.
        b2.Add(When(Playing(), "mark", "start"));
        End(b2, o.Ticks);
        return b2;
    }

    // R-HOLD2: B leaves with a quit save at 6,000; while B's map is held A generates a quest that needs a colony map,
    // from the world view. The quest's map is A's, and A's hashes of B's map at 7,200 and 9,600 are equal.
    private static ScenarioPlan HoldTwo(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = StartSteps(r, "a", o.Speed);
        a.Insert(0, When(Playing(), "devmode", "1"));
        a.AddRange(ViewSteps(View.World, "$aMap"));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(TickStep(7200, "xml"));
        a.Add(At(7500, "devaction", "generatequest...", HoldScript, HoldPoints, "world"));
        a.Add(After(600, "expect-quest", HoldScript, "any", "1", "1", "map:$aMap"));
        a.Add(TickStep(9600, "xml"));
        End(a, o.Ticks);

        var b = StartSteps(r, "b", o.Speed);
        b.Insert(0, When(Playing(), "devmode", "1"));
        b.AddRange(ViewSteps(View.World, "$bMap"));
        b.Add(At(6000, "quit-save"));
        b.Add(When(MenuCondition(), "quit"));
        return Held(o, a, b, Return(o), [], [new HeldHash("a", r.BMap, 7200, 9600)]);
    }

    // R-HOLD3: B generates a quest with an offer on its own map; A watches its clock throughout. B leaves, the server
    // restarts while B is away, B returns. The offer must expire at its acceptanceExpireTick on B's map clock.
    private static ScenarioPlan HoldThree(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = StartSteps(r, "a", o.Speed);
        a.Insert(0, When(Playing(), "devmode", "1"));
        a.AddRange(ViewSteps(View.Map, "$aMap"));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(When(Playing(), "quest-clock", HoldScript, "$bMap", "expired"));
        a.Add(At(ActAt + 2400, "mark", "restart"));
        a.Add(Event("reconnect", "connect", $"127.0.0.1:{Num(o.Port)}"));
        a.AddRange(StartSteps(r, "a", o.Speed));
        End(a, o.Ticks);

        var b = StartSteps(r, "b", o.Speed);
        b.Insert(0, When(Playing(), "devmode", "1"));
        b.AddRange(ViewSteps(View.Map, "$bMap"));
        b.Add(At(ActAt, "devaction", "generatequest...", HoldScript, HoldPoints));
        b.Add(After(600, "mark", "restart"));
        b.Add(When(Playing(), "quit-save"));
        b.Add(When(MenuCondition(), "quit"));
        return Held(o, a, b, Return(o), [new RestartServerAfterMark("restart")]);
    }

    // R-ANIM: A switches the trained animal's Forage off in the Animals tab; both read the setting 120 timers later.
    private static ScenarioPlan Anim(ScenarioOptions o)
    {
        var check = At(ActAt + 120, "expect-read", "forage", "$animal", "false");
        return Plain(o, View.Map, [At(ActAt, "animal-column", "forage", "$animal", "off"), check], [check]);
    }

    // R-FISH: A keeps the fishing tab of the zone open for 120 s; both write the zone's pause fields every 600 timers
    // (`*` records the value; the map digest does not hold them, plan-L4).
    private static ScenarioPlan Fish(ScenarioOptions o)
    {
        var reads = new List<PlanStep>();
        for (var k = 1; k <= 5; k++)
            reads.Add(At(ActAt + 600 * k, "expect-read", "fish-pause", "$fishZone", "*"));
        var a = new List<PlanStep> { At(ActAt, "fish-tab", "$fishZone", "120") };
        a.AddRange(reads);
        return Plain(o, View.Map, a, reads);
    }

    // R-RANSOM: A's oldest colonist is kidnapped, then two ransom demands 600 timers apart. Exactly one demand names
    // the colonist, on both roles; the targets of both demands are written for the comparison.
    private static ScenarioPlan Ransom(ScenarioOptions o)
    {
        var bind = When(Playing(), "bind-thing", "colonist", "Human", "$aMap", "oldest");
        var checks = new List<PlanStep>
        {
            At(ActAt + 2400, "expect-read", "ransom-letters", "$colonist", "1"),
            When(Playing(), "expect-read", "ransom-target", "1", "$colonist"),
            When(Playing(), "expect-read", "ransom-target", "2", "*"),
        };
        var a = new List<PlanStep>
        {
            bind,
            At(ActAt, "devaction", "kidnapcolonist", "pawn", "$colonist"),
            After(600, "devaction", "doincident", "RansomDemand"),
            After(600, "devaction", "doincident", "RansomDemand"),
        };
        a.AddRange(checks);
        var b = new List<PlanStep> { bind };
        b.AddRange(checks);
        return Plain(o, View.Map, a, b);
    }

    // R-SAVE1: second-colony without its two console join points. The creation must make its own join point.
    private static ScenarioPlan SaveOne(ScenarioOptions o)
    {
        var plan = Scenarios.Build(o with { Scenario = "second-colony" });
        return plan with
        {
            Name = o.Scenario,
            Actions = plan.Actions.Where(a => a is not ConsoleAfterEvent { Command: "joinpoint" }).ToList(),
            Output = null,
        };
    }

    // R-SAVE2: a seasonal flood on A's map, the Escape menu's save on A, then a console join point.
    private static ScenarioPlan SaveTwo(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "doincident", "SeasonalFlooding"),
            After(600, "save-menu", "dlc-save2"),
        ],
        actions: [new ConsoleAfterEvent("a", "savemenu", 2, "joinpoint")]);

    // ---- plan U Task 6: forged unsafe actions (S-design section 7) ----

    // The cancel point of each forge and the job it orders: C2(b) for the activation, C1 for the pilot job.
    private const string MonoAwaken = "MONO-AWAKEN", GravPilot = "GRAV-PILOT";

    private static string CancelSignal(string id) => id.ToLowerInvariant() + "-cancelled";

    // A's colonist that receives the forged orders.
    private static PlanStep BindColonist() => When(Playing(), "bind-thing", "colonist", "Human", "$aMap", "oldest");

    // Level Waking, so the activation is void awakening, and every entity discovered, as dlc-guard-off does.
    private static IEnumerable<PlanStep> ToWaking() =>
    [
        At(ActAt, "devaction", "setanomalylevel...", "Waking"),
        After(300, "devaction", "discoverallentities"),
    ];

    // Each role waits for its own cancel line of every forged id. On the signal it checks that the line was logged
    // once, that no pawn holds the job (current or queued) and that no Dialog_MessageBox is open; 600 timers later it
    // checks the job and the line count again; at the end the monolith must still be at Waking. The reads on the signal
    // tell the command-time cancel (C1, C2(b)) from the C6 backstop, which logs the same line: under C6 the job ran, its
    // first toil opened the void awakening confirmation, and the pawn is still in the job's last 360-tick wait when the
    // line comes. The line is a Log.Message, so expect-no-error does not count it.
    private static IEnumerable<PlanStep> CancelChecks(IReadOnlyList<(string Id, string Job)> forged)
    {
        foreach (var (id, _) in forged)
            yield return When(Playing(), "wait-read", "cancels", id, "1", CancelSignal(id));
        foreach (var (id, job) in forged)
        {
            yield return Event(CancelSignal(id), "expect-read", "cancels", id, "1");
            yield return When(Playing(), "expect-read", "job-count", job, "0");
            yield return When(Playing(), "expect-read", "window", MessageBox, "0");
            yield return After(600, "expect-read", "job-count", job, "0");
            yield return When(Playing(), "expect-read", "cancels", id, "1");
        }
        yield return When(Playing(), "expect-read", "anomaly-level", "-", "Waking");
    }

    // R-UNSAFE-OFF-FORGED (row 1): allowUnsafeActions off from the start. At Waking A forges the activation, and the
    // pilot job when the seed's facts name a pilot console; both PCs log each cancel once, no job starts and the
    // monolith stays. dlc-two-colony has no gravship, so its run forges the activation alone; the launch ritual and the
    // landing confirm need a gravship seed and a verb each (docs/harness.md, "DLC rows").
    private static ScenarioPlan UnsafeForgedRow(ScenarioOptions o)
    {
        var forged = new List<(string Id, string Job)> { (MonoAwaken, "ActivateMonolith") };
        var a = new List<PlanStep> { BindColonist() };
        a.AddRange(ToWaking());
        a.Add(After(300, "expect-read", "unsafe-actions", "-", "off"));
        a.Add(When(Playing(), "forge-activate", "$colonist", "$monolith"));
        if (o.Facts?.Has(PilotConsoleFact) == true)
        {
            a.Add(When(Playing(), "forge-pilot", "$colonist", "$" + PilotConsoleFact));
            forged.Add((GravPilot, "PilotConsole"));
        }
        a.AddRange(CancelChecks(forged));
        return Plain(o, View.Map, a, CancelChecks(forged));
    }

    // R-UNSAFE-RELOAD (row 2): allowUnsafeActions on at the start. At the mark unsafe-off (both roles) the rig writes
    // settings.toml with it off and sends `reload`, as the operator would with `mpctl reload`. Each role waits until
    // its own flag reads off; A then sees the Activate gizmo greyed out and forges the activation; both PCs cancel it.
    // A console join point follows, B rejoins from it and reads the flag off, and both still hold one cancel line.
    private static ScenarioPlan UnsafeReloadRow(ScenarioOptions o)
    {
        var forged = new List<(string Id, string Job)> { (MonoAwaken, "ActivateMonolith") };
        var flagOff = When(Playing(), "wait-read", "unsafe-actions", "-", "off", "flag-off");
        var settled = new[]
        {
            When(Playing(), "expect-read", "unsafe-actions", "-", "off"),
            When(Playing(), "expect-read", "cancels", MonoAwaken, "1"),
        };

        var a = new List<PlanStep> { BindColonist() };
        a.AddRange(ToWaking());
        a.Add(After(300, "expect-read", "unsafe-actions", "-", "on"));
        a.Add(At(ActAt + 900, "mark", UnsafeOffMark));
        a.Add(flagOff);
        a.Add(Event("flag-off", "expect-gizmo", "$monolith", "Activate", "disabled"));
        a.Add(When(Playing(), "forge-activate", "$colonist", "$monolith"));
        a.AddRange(CancelChecks(forged));
        // Counts from the mark unsafe-off: the reload, the forge and the cancel, before the join point.
        a.Add(When(Playing(), "expect-no-error"));
        // The end's error check counts from this mark: the join point's reload logs the known batch Verse.Text line.
        a.Add(At(ActAt + 6000, "mark", "settled"));
        a.AddRange(settled);

        var b = new List<PlanStep> { At(ActAt + 900, "mark", UnsafeOffMark), flagOff };
        b.AddRange(CancelChecks(forged));
        b.Add(When(Playing(), "expect-no-error"));
        b.Add(At(ActAt + 5000, "rejoin"));
        b.Add(After(600, "mark", "settled"));
        b.AddRange(settled);
        return Plain(o, View.Map, a, b,
        [
            new ReloadSettingsAfterMark(UnsafeOffMark, AllowUnsafeActions: false),
            new ConsoleAt(ActAt + 4200, "joinpoint"),
        ]);
    }

    // R-GUARD (windowed, ruling A236 Q3): level Waking and every entity discovered; the monolith's Activate is disabled
    // with the setting off and live with it on. The gravship half runs on dlc-gravship only (docs/harness.md).
    private static ScenarioPlan Guard(ScenarioOptions o, bool on) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "discoverallentities"),
            After(600, "expect-gizmo", "$monolith", "Activate", on ? "enabled" : "disabled"),
        ]);

    // ---- R1 lane I's rows: a queued map incident runs in its own map's tick ----

    // HELD's first queue reading is kept under this name and the second must equal it (expect-read `*>name`, then `$name`).
    private const string HeldKept = "waiting";

    // The count of the queued def's entries in B's faction queue: 1 while the entry waits, 0 once it has gone.
    private const string QueueCount = "$bFaction:" + QueuedDef;

    private static PlanStep QueueStep(int timer) =>
        At(timer, "queue-incident", "$bFaction", "$bMap", Num(QueueDelay), QueuedDef);

    // The entry still waits: the count, then the whole queue recorded (`*`) for the comparison of the two roles.
    private static IEnumerable<PlanStep> StillWaits(int timer, string reading = "*") =>
    [
        At(timer, "expect-read", "queue", QueueCount, "1"),
        When(Playing(), "expect-read", "queue", "$bFaction", reading),
    ];

    // The watcher for the fire; once the entry has gone, B's map clock and the queue are recorded. The watcher must
    // start after a check saw the entry, so an entry that is not queued yet cannot match it.
    private static IEnumerable<PlanStep> WaitForTheFire() =>
    [
        When(Playing(), "wait-read", "queue", QueueCount, "0", "fired"),
        Event("fired", "expect-read", "map-ticks", "$bMap", "*"),
        When(Playing(), "expect-read", "queue", "$bFaction", "*"),
    ];

    // R-INCIDENT-OWNTICK: B pauses its own map at ActAt - 1,200, so A's map runs ahead of it. At ActAt A records both
    // clocks and queues the incident for B's map in B's faction queue, a world command: its fire tick lands on B's map
    // clock at B's paused tick + 600. Both roles check that the entry waits 300 timers later and again 3,000 timers
    // later, when A's clock (and the world's) has passed the fire tick; then B resumes its map and the entry must fire
    // in B's map's tick, on its clock. Before the fix it fired in A's map's first tick past the fire tick (the
    // dlc-day6 desync). The digests compare the two PCs throughout.
    private static ScenarioPlan IncidentOwnMapTick(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var later = new List<PlanStep>(StillWaits(ActAt + 3000))
        {
            When(Playing(), "expect-read", "map-ticks", "$aMap", "*"),
            When(Playing(), "expect-read", "map-ticks", "$bMap", "*"),
        };

        var a = AFrame(o, View.None, heldMap: r.BMap);
        a.Add(At(ActAt, "expect-read", "map-ticks", "$aMap", "*"));
        a.Add(When(Playing(), "expect-read", "map-ticks", "$bMap", "*"));
        a.Add(QueueStep(ActAt) with { Condition = Playing() });
        a.AddRange(StillWaits(ActAt + 300));
        a.AddRange(later);
        a.AddRange(WaitForTheFire());
        End(a, o.Ticks);

        var b = BFrame(o, View.None);
        b.Add(At(ActAt - 1200, "speed", "0", "$bMap"));
        b.AddRange(StillWaits(ActAt + 300));
        b.AddRange(later);
        b.Add(At(ActAt + 3300, "speed", Num(o.Speed), "$bMap"));
        b.AddRange(WaitForTheFire());
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // R-INCIDENT-HELD on dlc-hold2's frame: B leaves with a quit save at 6,000 and its map is held. At 7,500 A queues
    // the incident for B's held map. A checks that the entry waits at 7,800 and at 9,300, after the console join point
    // at 8,400, and that the two queue readings are equal (the first is kept under a name and the second must match it),
    // and hashes B's map at 7,200 and 9,600: equal hashes mean nothing fired into the held map. After B's
    // return its map runs again and the entry must fire there; both roles record B's map clock at the fire. The end
    // check of A counts from a mark at the fire, after the join point's reload.
    private static ScenarioPlan IncidentHeldMap(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = StartSteps(r, "a", o.Speed);
        a.Insert(0, When(Playing(), "devmode", "1"));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(TickStep(7200, "xml"));
        a.Add(QueueStep(7500));
        a.AddRange(StillWaits(7800, DlcChecks.BindPrefix + HeldKept));
        a.AddRange(StillWaits(9300, "$" + HeldKept));
        a.Add(TickStep(9600, "xml"));
        a.AddRange(WaitForTheFire());
        a.Add(Event("fired", "mark", "settled"));
        End(a, o.Ticks);

        var b = StartSteps(r, "b", o.Speed);
        b.Insert(0, When(Playing(), "devmode", "1"));
        b.Add(When(Playing(), "mark", "start"));
        b.Add(At(6000, "quit-save"));
        b.Add(When(MenuCondition(), "quit"));

        var b2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.BFaction)) };
        b2.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        b2.Add(When(Playing(), "mark", "start"));
        b2.AddRange(WaitForTheFire());
        End(b2, o.Ticks);

        return Held(o, a, b, b2, [new ConsoleAt(8400, "joinpoint")], [new HeldHash("a", r.BMap, 7200, 9600)]);
    }
}
