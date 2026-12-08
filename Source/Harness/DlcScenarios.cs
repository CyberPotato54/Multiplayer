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
        SeedMaker, Day6Maker, "dlc-timejump", "dlc-bio1", BioOneReturnRow, "dlc-bio2", "dlc-ano4", "dlc-ano6", "dlc-mono1", "dlc-mono2",
        "dlc-mono3", "dlc-mono-end", "dlc-ri2", "dlc-quest1", "dlc-hold2", "dlc-hold3", "dlc-anim", "dlc-fish",
        "dlc-ransom", Save1, "dlc-save2", "dlc-guard-off", "dlc-guard-on", UnsafeForged, UnsafeReload,
        IncidentOwnTick, IncidentHeld, IncidentRoute, TradeRowName, BabyRowName, QctxOne,
    ];

    /// R-QCTX1 (v0.1.3 quests for the owning colony, plan-quest-owner Step 0): an observation on dlc-day6. Both roles play
    /// until the end and read what the recorder noted about every quest generated in a tick: none may have been made in a
    /// storyteller turn of the world tick under the spectator. A run in which no storyteller turn of the world tick made a
    /// quest is inconclusive (the `precondition` verb), never a pass.
    public const string QctxOne = "dlc-qctx1";

    /// How many timers before the end of the run R-QCTX1 reads (the error check is 120 timers before the end).
    public const int QctxReadBefore = 400;

    /// BABY, backlog D1 (v0.1.2, plan-harness-ext Task 10): a baby whose naming deadline passes gets the same real name on
    /// both PCs, applied by the simulation (BabyNamingDeadline).
    public const string BabyRowName = "dlc-baby";

    /// R-TRADE (v0.1.2, plan-harness-ext Task 9): a trader's quest is given when the trade is cancelled (TRADE-1).
    public const string TradeRowName = "dlc-trade";

    /// R-BIO1's return half (v0.1.2, plan-harness-ext Task 8): the child leaves on a caravan and comes back.
    public const string BioOneReturnRow = "dlc-bio1-return";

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

    /// R-RI2's seed: dlc-two-colony with the world clock 360,000 ticks on and the ideo's festival on day 21, made by
    /// tools/harness/derive-ri2-seed.ps1 (docs/harness.md, "v0.1.1 rows").
    public const string RiTwoSeed = "dlc-two-colony-ri2";

    // The hold rows' quest (checked against the 1.6.4871 defs). The q5708 rig run labelled every points child of
    // ThreatReward_Raid_Joiner "[not now]" on both rows (A's world view in R-HOLD2, B's own map in R-HOLD3), so no
    // quest was generated. The cause lies in the def and holds for every view: the dlc-two-colony seed descends from
    // two-colony-trade, which the economy seeds make on difficulty Peaceful (EconSeedRules.DifficultyDefName), and
    // Peaceful sets allowViolentQuests false. The script's root runs QuestNode_Raid (through Util_Raid), whose
    // TestRunInt returns false when allowViolentQuests is false (decompile RimWorld.QuestGen/QuestNode_Raid.cs), so
    // QuestScriptDef.CanRun is false for every points child and for every map (DebugActionsQuests.SelectPoints appends
    // " [not now]" for it). All points children of the script fail the same way, so path (a) has no candidate. Path
    // (b) takes another root script that picks its map with QuestNode_GetMap and lists a map part from generation.
    // Of the scripts of Core, Royalty, Odyssey and the other DLCs that call QuestNode_GetMap, the ones with an
    // expireDaysRange and no violence gate are ThreatReward_GameCondition_Joiner and ThreatReward_Infestation_Joiner
    // (Royalty). ThreatReward_Manhunters_Joiner reads allowViolentQuests too (QuestNode_ManhunterPack.TestRunInt) and
    // TradeRequest has no listed map part. ThreatReward_GameCondition_Joiner (Royalty Scripts_JoinerThreat.xml) has
    // rootMinPoints 0 and expireDaysRange 1~2, so its offer lasts 60,000 to 120,000 ticks of the map's clock. It picks
    // its map with QuestNode_GetMap, the picker HELD-b filters (R-HOLD2), and from generation it holds a
    // QuestPart_PawnsArrive (Util_JoinerThreat_Joiner, then Util_JoinerWalkIn), a listed map part, so HELD-a caches it
    // to the colony's map. Its game condition node needs no violence and no faction. The "Generate quest" child for
    // 500 points reads "500 points". The path is unproven until a rig run: the rig run shows whether CanRun holds and
    // the quest appears.
    public const string HoldScript = "ThreatReward_GameCondition_Joiner", HoldPoints = "500points";

    /// The longest collapse of a pit gate (PitGate.CollapseDurationTicks 25,000 to 27,500 ticks).
    public const int PitCollapseMaxTicks = 27500;

    /// The timers after ActAt plus PitEmergeMaxTicks by which dlc-mono3's A has sent pit-collapse: the incident at 300,
    /// then the emergence signal, the bind and the send in the next frames, inside the gate's 450-tick cooldown
    /// (PitGate.IsCoolingDown), with room for the frames before the send.
    public const int PitCollapseBeginBy = 1200;

    /// The timers after which a role stops waiting for the gate to emerge (the latest emergence in ticks, which a map plays at least once a
    /// timer, plus the frames before the bind) and after which it stops waiting for stage 2 (the latest collapse, plus the same).
    public const int PitEmergeBound = 21200, PitStageBound = 28700;

    /// The latest emergence of the pit gate after the PitGate incident: the incident spawns a PitGateSpawner whose
    /// gate comes groundSpawnerSpawnDelay (5,000 to 20,000 ticks) later. Ticks count as timers here (a map plays at
    /// least one tick per timer while it runs).
    public const int PitEmergeMaxTicks = 20000;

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

    // R-INCIDENT-ROUTE (v0.1.1 Task 3, N5): A queues harbinger checks into the spectator's queue, where 0.1.0 left the
    // world's Anomaly incidents, and both roles read that they wait in the colonies' queues. queue-incident names the
    // map, so the row proves the routing by the map's owner; the harbinger picker, which chooses the map of the world's
    // own checks, is proven by the client tests. The delays count in map ticks: at speed 3 a map runs 6 ticks a timer,
    // so every entry still waits at the ActAt + 600 read (3,600 ticks) and has fired long before the end.
    public const string IncidentRoute = "incident-route";
    public const string RoutedDef = "HarbingerTreeSpawn";
    public static readonly IReadOnlyList<int> RoutedDelays = [6000, 9000, 12000, 15000];

    // The picker's in-game proof: A forces the world's harbinger check twice (harbinger-check), 300 timers apart, from
    // this timer on. The last queued entry (15,000 ticks, 2,500 timers at speed 3) has fired by then, so the checks'
    // entries meet no queued one.
    public const int ForcedCheckAt = ActAt + 4200;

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
            [BioOneReturnRow] = [.. Base, "child"],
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
            [IncidentRoute] = Base,
            [TradeRowName] = Base,
            [BabyRowName] = Base,
            [QctxOne] = Base,
        };

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        Day6Maker => 160000,
        // The natural quests of 160,000 timers on the day 6 seed, as dlc-day6 made it.
        QctxOne => 160000,
        "dlc-mono-end" => 60000,
        "dlc-ri2" => 18000,
        // The reveal comes some time after the incident; the row waits for it, then checks 600 timers later.
        "dlc-mono2" => 36000,
        // Past the growth letter's timeout and the window check (BioTwoCheckAt), with room for the end check.
        "dlc-bio2" => BioTwoCheckAt + 1800,
        "dlc-hold2" => 18000,
        // The offer of ThreatReward_GameCondition_Joiner lasts 1 to 2 days (60,000 to 120,000 ticks) of B's map, which
        // stands still while B is away. 150,000 leaves 30,000 timers over the longest offer for B's absence.
        "dlc-hold3" => 150000,
        // The gate emerges up to 20,000 ticks after the incident, the collapse ends 25,000 to 27,500 ticks after
        // pit-collapse and its stage 2 holds the last 3,600, so the run passes the latest collapse tick with 1,800
        // timers over for the digests (ticks counted as timers: the run is long enough at speed 1).
        "dlc-mono3" => ActAt + PitCollapseBeginBy + PitEmergeMaxTicks + PitCollapseMaxTicks + 1800,
        IncidentHeld => 18000,
        IncidentRoute => 24000,
        // The trip: the session, the form and the enter (about 4,000 timers), then the return reads.
        BioOneReturnRow => ActAt + 9000,
        // The trader arrives, walks in and meets the negotiator, the trade opens and is cancelled 300 timers later.
        TradeRowName => ActAt + 9000,
        // The deadline is 60,000 map ticks after the birth (PawnGenerator.GenerateRandomAge); the check reads 1,200 timers
        // past it, and the row runs 4,800 more, so the second read and the end check fit.
        BabyRowName => ActAt + BabyDeadlineTicks + 6000,
        Save1 => 9000,
        _ => 12000,
    };

    /// Every DLC row sends a debug command or runs beside one, so each needs the server's debug mode.
    public static bool NeedsDebugMode(string scenario) => Names.Contains(scenario);

    /// The rows that start with the server's allowUnsafeActions (L6): the guard's "on" half, the monolith's end and
    /// dlc-unsafe-reload, whose rig action turns it off during the run. Build writes it into the row's server settings.
    public static bool NeedsUnsafeActions(string scenario) =>
        scenario is "dlc-guard-on" or "dlc-mono-end" or UnsafeReload;

    /// A text when the launch modes cannot carry the row, else null: dlc-ano4's control reads A's camera, and a batch
    /// camera's view rect holds no cell (the batch display is 0x0), so A is windowed (`--mixed`, or `--windowed`). The
    /// four monolith gizmo rows (dlc-guard-off, dlc-guard-on, dlc-mono-end, dlc-unsafe-reload) read or click the
    /// Activate command, and vanilla's gizmo code needs textures a batch instance lacks (the batch tries ended
    /// `error plan` on a null terrain texture). dlc-bio1-return's caravan-enter builds the map parent's float menu
    /// options, which need the game's GUI text, so a batch A threw in rig round 1 (A8) and the row is windowed-only. `run`
    /// refuses the other modes; the builder does not read the mode. dlc-anim's animal-column draws the Animals tab's table,
    /// which a batch A cannot (rig sweep 1205, P77: Verse.Text threw), so it is windowed-A only too.
    public static string? ModeRefusal(string scenario, LaunchMode a, LaunchMode b) => scenario switch
    {
        "dlc-ano4" when a != LaunchMode.Windowed =>
            "dlc-ano4 needs a windowed A (a batch camera's view rect holds no cell): run it with --mixed",
        "dlc-bio1-return" when a != LaunchMode.Windowed =>
            "dlc-bio1-return clicks the caravan's Enter option, which builds float menu options, and a batch instance " +
            "has no GUI text (Verse.Text throws: only call GUI functions from inside OnGUI): run it with --mixed or --windowed",
        "dlc-guard-off" or "dlc-guard-on" or "dlc-mono-end" or UnsafeReload when a != LaunchMode.Windowed =>
            scenario + " reads or clicks the monolith's Activate command, and vanilla's gizmo code needs textures that " +
            "a batch instance lacks: run it with --mixed or --windowed",
        "dlc-anim" when a != LaunchMode.Windowed =>
            "dlc-anim opens the Animals tab and draws its table (animal-column), and a batch instance has no GUI text " +
            "(Verse.Text throws: only call GUI functions from inside OnGUI): run it with --mixed or --windowed",
        _ => null,
    };

    /// The seed the row runs on; null for dlc-save1, which takes second-colony's (a multifaction seed).
    public static string? SeedOf(string scenario) => scenario switch
    {
        SeedMaker => TradeSeed,
        Day6Maker => DlcSeed,
        "dlc-quest1" or QctxOne => Day6Seed,
        "dlc-ri2" => RiTwoSeed,
        Save1 => null,
        _ => DlcSeed,
    };

    /// The seed a DLC row takes when the command gives none: the row's own seed. Null for a scenario that is no DLC row and
    /// for dlc-save1, which takes second-colony's seed. A row refused after one second in rig round 1 (A4, dlc-quest1) had
    /// been started with the seed of the other rows, dlc-two-colony, while it runs on dlc-day6.
    public static string? DefaultSeed(string scenario) => Names.Contains(scenario) ? SeedOf(scenario) : null;

    /// A text when the seed cannot carry the row, else null; null for a scenario that is no DLC row.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario) || SeedOf(scenario) is not { } wanted)
            return null;
        if (!seed.Multifaction || !seed.AsyncTime || seed.Colonies is not { Count: >= 2 })
            return $"{scenario} needs a seed with async time, multifaction and two colonies";
        return seed.Name == wanted
            ? null
            : $"{scenario} runs on the seed {wanted}, not {seed.Name}: leave out --seed (the row takes its own) or pass --seed {wanted}";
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
            BioOneReturnRow => BioOneReturn(o),
            "dlc-bio2" => BioTwo(o),
            "dlc-ano4" => AnoFour(o),
            "dlc-ano6" => AnoSix(o),
            "dlc-mono1" => MonoOne(o),
            "dlc-mono2" => MonoTwo(o),
            "dlc-mono3" => MonoThree(o),
            "dlc-mono-end" => MonoEnd(o),
            "dlc-ri2" => RiTwo(o),
            "dlc-quest1" => QuestOne(o),
            QctxOne => QuestContextOne(o),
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
            IncidentRoute => IncidentRouteRow(o),
            TradeRowName => TradeRow(o),
            BabyRowName => BabyRow(o),
            _ => Guard(o, o.Scenario == "dlc-guard-on"),
        });
        // L6's server key: true only for the rows that need a guarded action live (I-1).
        return plan with { Settings = plan.Settings with { AllowUnsafeActions = NeedsUnsafeActions(o.Scenario) } };
    }

    // ---- the frame ----

    // A plays the host faction: dev mode, its speeds and the resume-paused watchers (none for heldMap, which B holds at
    // speed 0 on purpose), the view, `mark start`.
    private static List<PlanStep> AFrame(ScenarioOptions o, View view, int? heldMap = null)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(ExchangeScenarios.AStart(o, heldMap));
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

    // The end: the error check, then the end mark and the quit. With unknownOnly the check leaves out the errors the
    // rig's known-errors.txt covers for the instance's mode (`expect-no-error unknown`): the hold rows' join point
    // reloads log the known batch Verse.Text line on A when it draws the world view again.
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

    private static PlanStep After(int timers, string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.TimerAfter, timers), verb, args);

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    // The plain row: A runs its steps from ActAt, B keeps its view; both end with the error check. A row that sets the
    // anomaly level to Waking ends with `expect-no-error unknown`: the level set logs the known `6da804d6` error after
    // the start mark (known-errors.txt).
    private static ScenarioPlan Plain(ScenarioOptions o, View view, IEnumerable<PlanStep> aSteps,
        IEnumerable<PlanStep>? bSteps = null, List<RigAction>? actions = null, bool unknownOnly = false)
    {
        var a = AFrame(o, view);
        a.AddRange(aSteps);
        End(a, o.Ticks, unknownOnly);
        var b = BFrame(o, view);
        if (bSteps != null)
            b.AddRange(bSteps);
        End(b, o.Ticks, unknownOnly);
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

    // R-BIO1, the return half (v0.1.2): the child of A leaves on a caravan, as the design's trip does, and enters the map
    // again. GrowthMomentSession is active only while the child's MapHeld is the session's map; Tick drops an inactive
    // session, GetSessionFor skips a child that left, and nothing starts a session when the child returns (TryAddSession
    // runs from the letter's receipt only). So both roles read no session while the child is away and none after the
    // return, and the end check (the counting form: no level is set here, so no known error) holds from the `away` mark.
    // The child is the only pawn with a count, so the forming session sends it alone (DebugTryFormCaravanInstantly needs a
    // colonist: the first run shows whether a child counts as one). The count is a buffered synced field that goes out 200
    // ms after the last change, so the instant form waits BioReturnFormDelay timers behind it. The row needs the server's
    // debug mode (DebugTryFormCaravanInstantly is debug-only) and the dev mode the frame turns on.
    public const int BioReturnFormDelay = 600, BioReturnAwayRead = 2500, BioReturnEnterDelay = 300;
    public const int BioReturnBackBy = ActAt + 6000;

    private static ScenarioPlan BioOneReturn(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "forcebirthday", "pawn", "$child"),
            When(Playing(), "wait-read", "growth-session", "$child", "1", "grown"),
            Event("grown", "mark", "away"),
            When(Playing(), "form-open", "$aMap"),
            When(Playing(), "transfer-count", "$child", "1"),
            When(Playing(), "wait-read", "transfer-count", "$child", "1", "counted"),
            Event("counted", "expect-read", "transfer-count", "$child", "1"),
            After(BioReturnFormDelay, "form-instant", "$aMap"),
            When(Playing(), "wait-read", "map-held", "$child", "none", "gone"),
            After(BioReturnAwayRead, "expect-read", "growth-session", "$child", "0"),
            When(Playing(), "expect-read", "caravan-of", "$child", DlcChecks.BindPrefix + "trip"),
            When(Playing(), "expect-read", "map-held", "$child", "none"),
            After(BioReturnEnterDelay, "caravan-enter", "$trip", "$aMap"),
            When(Playing(), "wait-read", "map-held", "$child", "$aMap", "back"),
            At(BioReturnBackBy, "expect-read", "map-held", "$child", "$aMap"),
            Event("back", "expect-read", "growth-session", "$child", "0"),
            Event("back", "expect-read", "caravan-of", "$child", "none"),
        ],
        [
            When(Playing(), "wait-read", "map-held", "$child", "none", "gone"),
            Event("gone", "mark", "away"),
            After(BioReturnAwayRead, "expect-read", "growth-session", "$child", "0"),
            When(Playing(), "wait-read", "map-held", "$child", "$aMap", "back"),
            At(BioReturnBackBy, "expect-read", "map-held", "$child", "$aMap"),
            Event("back", "expect-read", "growth-session", "$child", "0"),
            Event("back", "expect-read", "caravan-of", "$child", "none"),
        ]);

    // R-TRADE (v0.1.2): vanilla's Dialog_Trade.Close gives a quest-carrying trader's quest, and the fork's dialog never
    // closes that way, so the synced commands that end the session give it (MpTradeSession.GiveTraderQuest from
    // TradingWindow.CancelTradeSession and TryExecute). A trade caravan arrives (Do incident TraderCaravanArrival) and
    // both roles bind its trader. Nothing but the game's random chance sets Pawn.mindState.hasQuest, so both roles write
    // it with the TEST-ONLY verb set-has-quest, on the signal, before the trade starts; each write is a testwrite event.
    // The verb refuses without the server's debug mode, without Odyssey (ReceiveQuestFromTrader returns at once without
    // it, so the flag would stay 1 and read as a product failure) and for a pawn that is no trader. A's colonist trades
    // with the trader (TradeWithPawn). Both roles check that the trade is open at TradeOpenCheck, a known timer, so a
    // trade that never opens ends the row with a failed check that says so (the steps before it are timer steps, none
    // waits for a signal). A cancels at TradeCancelAt, and both roles read hasQuest 0 at TradeCheckBy:
    // TradeUtility.ReceiveQuestFromTrader clears the flag after it generated the quest. A product that gave the quest on
    // the clicking PC only (the vanilla Close) leaves B at 1 and moves the random streams apart, which the digests show.
    // The end check is the unknown-error form: the quest generation may log known errors.
    public const int TradeOpenCheck = ActAt + 4900, TradeCancelAt = ActAt + 5000, TradeCheckBy = TradeCancelAt + 600;

    private static ScenarioPlan TradeRow(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "doincident", "TraderCaravanArrival"),
            When(Playing(), "wait-read", "traders", "$aMap", "1", "arrived"),
            Event("arrived", "bind-trader", "trader", "$aMap"),
            When(Playing(), "bind-thing", "colonist", "Human", "$aMap", "oldest"),
            When(Playing(), "set-has-quest", "$trader", "1"),
            When(Playing(), "expect-read", "has-quest", "$trader", "1"),
            When(Playing(), "order-job", "$colonist", "TradeWithPawn", "$trader"),
            At(TradeOpenCheck, "expect-read", "trade-sessions", "-", "1"),
            At(TradeCancelAt, "trade-cancel"),
            When(Playing(), "wait-read", "trade-sessions", "-", "0", "cancelled"),
            At(TradeCheckBy, "expect-read", "has-quest", "$trader", "0"),
            When(Playing(), "expect-read", "trade-sessions", "-", "0"),
        ],
        [
            When(Playing(), "wait-read", "traders", "$aMap", "1", "arrived"),
            Event("arrived", "bind-trader", "trader", "$aMap"),
            When(Playing(), "set-has-quest", "$trader", "1"),
            At(TradeOpenCheck, "expect-read", "trade-sessions", "-", "1"),
            When(Playing(), "wait-read", "trade-sessions", "-", "0", "cancelled"),
            At(TradeCheckBy, "expect-read", "has-quest", "$trader", "0"),
            When(Playing(), "expect-read", "trade-sessions", "-", "0"),
        ], unknownOnly: true);

    // BABY / D1 (v0.1.2): a baby that nobody named gets the generated default name when its naming deadline passes, from
    // the simulation (BabyNamingDeadline, Pawn.TickRare). A's mother is the colony's oldest colonist and the debug tool
    // "T: Give birth" (Hediff_Pregnant.DoBirthSpawn) generates the newborn: its name is the placeholder triple
    // ("Baby", last) and its babyNamingDeadline is 60,000 map ticks away (PawnGenerator.GenerateRandomAge, a newborn).
    // The tool sends no birth letter, and the product's rule reads no letter (it reads the pawn's name, its deadline and
    // the map clock), so the row judges the real code path: nothing in the plan names the baby, answers a letter or
    // sets a field.
    //
    // Binding. Both roles wait for the read key newborns (the spawned pawns of A's map that still await a name) to read 1
    // and bind that pawn with bind-newborn, so they bind the same pawn whatever else spawns; the first pawn-read writes
    // its id with its name, and the verdict compares the two texts, so a different id on the two roles shows as a read
    // difference.
    //
    // Reads. The name is due on the first TickRare after the deadline on the baby's map clock, and a map plays at least
    // one tick per timer but can play several (12 on a fast map), so a read placed at a fixed timer cannot say how near
    // the deadline it is. The read key naming-near gives it from the map clock: far, near (600 ticks or fewer left),
    // due, cleared (the product cleared the deadline when it named the baby), none. The row reads the name state
    // `placeholder` at ActAt + 1,200 and again when naming-near first reads near, so a product that names the baby early
    // fails; at ActAt + 4,000 timers (at most 48,000 ticks even at 12 ticks a timer) it first checks that naming-near
    // still reads far and the name is still the placeholder, which fails a product that names the baby early. A product
    // that names it between that read and near makes the deadline read cleared before it ever reads near, so the plan
    // stays at the near step and the run ends inconclusive (too slow); the `named` readmatch event then shows when it
    // happened. The row reads `named` at ActAt + 60,600 timers, which is past the deadline at any speed with room for the 250
    // ticks of the rare tick, and writes the name again at the tick step ActAt + 61,500. A baby that died reads `dead`
    // (DlcChecks.NameState), so the check text says so; such a run proves nothing about the product and is run again.
    // The end check is the unknown-error form: the generation of a newborn may log known errors.
    public const int BabyDeadlineTicks = 60000, BabyBornBy = ActAt + 1200, BabyBornNameTick = ActAt + 1500;
    public const int BabyEarlyRead = ActAt + 4000;
    public const int BabyNamedRead = ActAt + BabyDeadlineTicks + 600, BabyNamedNameTick = ActAt + BabyDeadlineTicks + 900;

    private static PlanStep PawnReadAt(int tick) =>
        new(new PlanCondition(ConditionKind.TickEquals, tick), "pawn-read", ["$baby"]);

    private static List<PlanStep> BabyTail() =>
    [
        At(BabyEarlyRead, "expect-read", "naming-near", "$baby", "far"),
        When(Playing(), "expect-read", "name-state", "$baby", "placeholder"),
        When(Playing(), "wait-read", "naming-near", "$baby", "cleared", "named"),
        When(Playing(), "wait-read", "naming-near", "$baby", "near", "near"),
        Event("near", "expect-read", "name-state", "$baby", "placeholder"),
        At(BabyNamedRead, "expect-read", "name-state", "$baby", "named"),
        PawnReadAt(BabyNamedNameTick),
    ];

    private static ScenarioPlan BabyRow(ScenarioOptions o)
    {
        var a = new List<PlanStep>
        {
            When(Playing(), "bind-thing", "mother", "Human", "$aMap", "oldest"),
            At(ActAt, "devaction", "givebirth", "pawn", "$mother"),
            When(Playing(), "wait-read", "newborns", "$aMap", "1", "born"),
            At(BabyBornBy, "expect-read", "newborns", "$aMap", "1"),
            Event("born", "bind-newborn", "baby", "$aMap"),
            When(Playing(), "expect-read", "name-state", "$baby", "placeholder"),
            PawnReadAt(BabyBornNameTick),
        };
        a.AddRange(BabyTail());
        var b = new List<PlanStep>
        {
            When(Playing(), "wait-read", "newborns", "$aMap", "1", "born"),
            At(BabyBornBy, "expect-read", "newborns", "$aMap", "1"),
            Event("born", "bind-newborn", "baby", "$aMap"),
            When(Playing(), "expect-read", "name-state", "$baby", "placeholder"),
            PawnReadAt(BabyBornNameTick),
        };
        b.AddRange(BabyTail());
        return Plain(o, View.Map, a, b, unknownOnly: true);
    }

    // R-BIO2: B's colonist visits A's map; the growth window is for A only. The machine check comes once the session
    // exists (`grown`): `growth-option $child`, the colonist bar's option to open the window
    // (GrowthMomentSession.GetBlockingWindowOptions), reads 1 on A and 0 on B, at the signal and 600 timers later;
    // BIO-2 is that option's gate, so ctl-a reads 1 on B. The window itself opens only at the growth letter's timeout
    // (GrowthMomentSession.AtTimeout, 120,000 map ticks after the birthday, plan-L1) and only for the child's own
    // players on both builds, so both roles read it a margin past the timeout, and the row runs long enough for that
    // (DefaultTicks). A's resume watchers are on: the v0.1.1 run turned them off, and a pause nothing resumed stopped
    // every clock before the timeout. They read the speeds only, so the session's pause at the timeout holds.
    public const int GrowthLetterTimeout = 120000;
    public const int BioTwoCheckAt = ActAt + GrowthLetterTimeout + 1800;

    private static ScenarioPlan BioTwo(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "forcebirthday", "pawn", "$child"),
            When(Playing(), "wait-read", "window", GrowthWindow, "1", "shown"),
            When(Playing(), "wait-read", "growth-session", "$child", "1", "grown"),
            Event("grown", "expect-read", "growth-option", "$child", "1"),
            After(600, "expect-read", "growth-option", "$child", "1"),
            At(BioTwoCheckAt, "expect-read", "window", GrowthWindow, "1"),
        ],
        [
            When(Playing(), "visit", "$bFaction", "$aMap", "1"),
            When(Playing(), "wait-read", "growth-session", "$child", "1", "grown"),
            Event("grown", "expect-read", "growth-option", "$child", "0"),
            After(600, "expect-read", "growth-option", "$child", "0"),
            At(BioTwoCheckAt, "expect-read", "window", GrowthWindow, "0"),
        ]);

    // R-ANO4: an unnatural corpse on A's map. A keeps the corpse's cell, views that cell, and the debug teleport of the
    // corpse's gizmos moves it at ActAt + 1,500. Both roles write the corpse's cell at ActAt + 1,200 x k (k = 1 to 4;
    // `*` records the value). The machine check is A's second read at k = 2 (ActAt + 2,400), the first one after the
    // click: `!$corpseCell` holds only when the corpse moved off the kept cell, so a click that did nothing fails the
    // row. That both roles' cells at k = 2 to 4 are equal is read by the operator from the two check texts (first-run
    // check 12); the digests judge the same positions. B binds the corpse on A's map at ActAt + 900 and stays on its
    // own map. The control is the dlc-ctl build, where the teleport runs on the viewing PC only: the roles' cells and
    // digests then differ. The control is not run by the harness itself. The setup before the click is the q5708 run
    // (the corpse stood at the same cell on both roles). The v0.1.1 run found only Allow among the corpse's commands:
    // the Teleport command needs god mode, so A turns it on for the click and off after it. A runs windowed
    // (ModeRefusal): ctl-a's IsOutsideView reads A's camera, and a batch camera's view rect holds no cell, so a batch A
    // moves the corpse like B and the control cannot fail.
    private static ScenarioPlan AnoFour(ScenarioOptions o)
    {
        PlanStep Read(int k) => At(ActAt + 1200 * k, "expect-read", "thing-cell", "$corpse", "*");
        var a = new List<PlanStep>
        {
            At(ActAt, "devaction", "doincident", "UnnaturalCorpseArrival"),
            After(600, "bind-thing", "corpse", CorpseDef, "$aMap", "newest"),
            When(Playing(), "expect-read", "thing-cell", "$corpse", DlcChecks.BindPrefix + "corpseCell"),
            When(Playing(), "view-map", "$aMap", "$corpseCell"),
            Read(1),
            // The corpse offers "DEV: Teleport" only while DebugSettings.ShowDevGizmos holds (dev mode and god mode).
            // god-mode sets A's own flag and sends the synced, debug-only SetGodMode; it goes off after the click.
            At(ActAt + 1500, "god-mode", "on"),
            When(Playing(), "gizmo-click", "$corpse", "Teleport"),
            When(Playing(), "god-mode", "off"),
        };
        var b = new List<PlanStep> { At(ActAt + 900, "bind-thing", "corpse", CorpseDef, "$aMap", "newest"), Read(1) };
        for (var k = 2; k <= 4; k++)
        {
            a.Add(Read(k));
            // The machine check: the first read after the click must differ from the cell kept before it.
            if (k == 2)
                a.Add(At(ActAt + 1200 * k, "expect-read", "thing-cell", "$corpse", DlcChecks.DiffersPrefix + "$corpseCell"));
            b.Add(Read(k));
        }
        return Plain(o, View.Map, a, b);
    }

    // R-ANO6 (a spike; an owner check, q5708 prep 4.2: not automatable as built, no sweep runs it): level Stirring, a
    // ritual spot, the ritual started with its default roles. The spot is spawned through "Spawn thing with wipe mode":
    // the plain "Spawn thing" lists only IsDebugSpawnable defs, which leaves out player-buildable buildings such as the
    // spot ("no child 'PsychicRitualSpot' under Actions@\Spawn thing...@Spawning"). The research and the offering stack
    // are the operator's first-run checks. The end check leaves out the known errors: the Stirring set logs the known
    // `6da804d6` QuestNode_Root_VoidMonolith error.
    private static ScenarioPlan AnoSix(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Stirring"),
            After(300, "devaction", "spawnthingwithwipemode", "Vanish", RitualSpotLabel, "at", "$aLandX,$aLandZ"),
            After(300, "bind-thing", "spot", RitualSpotLabel, "$aMap", "newest"),
            When(Playing(), "psychic-ritual", "$spot", RitualDef),
        ], unknownOnly: true);

    // R-MONO1: A's colonist investigates the monolith; while the dialog waits a console join point comes and B rejoins
    // from it; then A answers. Both reach level Stirring. Three harness defects the first runs hit (q5708, sweep P69):
    // the monolith dialog is drawn only on the view of its own map (ForceShowDialogs), so B reads the window count while
    // it views A's map and goes back to its own; A answers 4,800 timers after ActAt, so B's read (600 timers after it
    // plays again) cannot race the answer; the rejoin's reload logs the known errors a second time, so the end check
    // counts unknown errors only. B rejoins only once the join point completed (JoinPointBeforeRejoin).
    private static ScenarioPlan MonoOne(ScenarioOptions o)
    {
        var b = new List<PlanStep> { Event(JoinOrderCheck.DoneSignal, "rejoin") };
        // As dlc-qctx3 does: the rejoined process sets its speed again.
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(
        [
            When(Playing(), "view-map", "$aMap"),
            After(600, "expect-read", "window", NodeDialog, "1"),
            When(Playing(), "view-map", "$bMap"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Stirring", "stirred"),
        ]);
        return Plain(o, View.Map,
        [
            When(Playing(), "bind-thing", "colonist", "Human", "$aMap", "oldest"),
            At(ActAt, "order-job", "$colonist", "InvestigateMonolith", "$monolith"),
            When(Playing(), "wait-read", "window", NodeDialog, "1", "asked"),
            At(ActAt + MonoAnswerAt, "dialog-option", NodeDialog, "0"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Stirring", "stirred"),
        ],
        b,
        [new ConsoleAfterEvent("a", "readmatch", 2, "joinpoint")], unknownOnly: true) with { JoinPointBeforeRejoin = true };
    }

    /// R-MONO1: when A answers the monolith dialog, in timers after ActAt (B's window read comes about 600 timers after
    /// it plays again from the join point).
    public const int MonoAnswerAt = 4800;

    // R-MONO2: level Stirring, sightstealers on A's map, B on its own map. The revealed letter (the ThreatBig letter
    // of the sightstealers' reveal) goes to A's archive, which B's History view never lists (WorldNewsView: B's own
    // archive and the spectator's entries routed to B; the v0.1.1 run's B waited to the slow limit). So both roles wait
    // for the letter in A's archive as each PC holds it (`archive-letters <aFaction>:ThreatBig 1`), and 600 timers
    // after `revealed` both check A's archive holds it and record the count for the comparison of the two roles. A
    // also checks its own History view lists it and records that count. If nothing is revealed the role blocks at
    // `revealed` and the run fails, which reads as "no reveal".
    private static ScenarioPlan MonoTwo(ScenarioOptions o)
    {
        const string inA = "$aFaction:" + SightstealerLetter;
        List<PlanStep> Checks(bool viewer)
        {
            var steps = new List<PlanStep>
            {
                When(Playing(), "wait-read", "archive-letters", inA, "1", "revealed"),
                Event("revealed", "mark", "revealed"),
                After(600, "expect-archive", "$aFaction", "letter", "any", "1", "def:" + SightstealerLetter),
                When(Playing(), "expect-read", "archive-letters", inA, "*"),
            };
            if (viewer)
            {
                steps.Add(When(Playing(), "expect-news", "view", "letter", "def:" + SightstealerLetter, "1"));
                steps.Add(When(Playing(), "expect-read", "history-letters", SightstealerLetter, "*"));
            }
            return steps;
        }
        var a = new List<PlanStep>
        {
            At(ActAt, "devaction", "setanomalylevel...", "Stirring"),
            After(300, "devaction", "doincident", "SightstealerArrival"),
        };
        a.AddRange(Checks(viewer: true));
        return Plain(o, View.Map, a, Checks(viewer: false));
    }

    // R-MONO3: level Waking and a pit gate on A's map; A binds it and begins its collapse with pit-collapse (the
    // synced, debug-only PitGate.BeginCollapsing). A stays on its own map view through the collapse, so stage 2 (the
    // last 3,600 ticks before collapseTick, which come 25,000 to 27,500 ticks after the begin) runs with A viewing the
    // gate's map and B on its own. The digests compare the map's random state. The control is the build without the
    // camera shake draw patch (PitGateShakeDraw): the map Rand differs, which the digest verdict shows; the pass read
    // below holds on that build too, and the control is not run by the harness itself. The row is unproven until a rig run.
    //
    // The incident spawns a PitGateSpawner and the gate emerges 5,000 to 20,000 ticks later. Each role watches for a gate
    // (`thing-count <aMap>:PitGate >=1`, not exactly 1: a second gate may stand) and binds the OLDEST on the `emerged`
    // signal; A sends pit-collapse right after its bind, inside the gate's cooldown. The machine check is the pass read:
    // each role starts a watcher for `pit-stage` 2 (wait-read does not block, so the mark on its signal gates the next
    // steps), reads 2 again on the same signal (a read 300 timers later raced the collapse, rig round 2, row A1: stage 2 on
    // the signal, `gone` five seconds later).
    //
    // What the plan guarantees, and what it does not. Binding the oldest gate makes B bind the gate A collapses only when
    // B plays before that gate is gone. A late B (rig round 9: A's gate 35748 was gone when B joined at timer 79,660, and
    // B's only gate was the later 36821, which stays idle) can never see stage 2. The plan does not pretend otherwise: every
    // wait ends on the same signal by a second way. `signal-after` raises `emerged` after PitEmergeBound timers (B then
    // binds softly: no gate binds the id int.MaxValue, which no thing has and reads `gone`) and `stage2` after PitStageBound timers, and a second
    // watcher raises `stage2` when the bound gate is gone. The first step on `stage2` is the run precondition
    // `stage2-reached` (`pit-stage $pitgate 2`): when the signal came from a timer or from the gate's disappearance, it reads
    // `idle` or `gone`, and the run ends `inconclusive precondition` within minutes instead of waiting for hours. So: a pass
    // needs B to play before the first gate collapses; a late B is `inconclusive`.
    private static ScenarioPlan MonoThree(ScenarioOptions o)
    {
        List<PlanStep> Emerged(bool soft)
        {
            var steps = new List<PlanStep>
            {
                When(Playing(), "wait-read", "thing-count", "$aMap:PitGate", ">=1", "emerged"),
                // A's timer starts after its own incident step. B starts earlier than the incident (it joins about 2,000 timers
                // after the seed's start), so its timer waits for the incident's time: the bound then lies past the latest emergence.
                soft ? At(ActAt + 300, "signal-after", Num(PitEmergeBound), "emerged")
                     : When(Playing(), "signal-after", Num(PitEmergeBound), "emerged"),
            };
            steps.Add(soft
                ? Event("emerged", "bind-thing", "pitgate", "PitGate", "$aMap", "oldest", "soft")
                : Event("emerged", "bind-thing", "pitgate", "PitGate", "$aMap", "oldest"));
            steps.Add(Event("emerged", "cancel-read", "emerged"));
            return steps;
        }
        List<PlanStep> StageChecks() =>
        [
            When(Playing(), "wait-read", "pit-stage", "$pitgate", "2", "stage2"),
            // The same signal when the gate is gone first (a gate that A did not collapse, or a collapse that ended unseen), or
            // after the bound (a gate that stays and never collapses): the precondition then reads `gone` or `idle`.
            When(Playing(), "wait-read", "pit-stage", "$pitgate", "gone", "stage2"),
            When(Playing(), "signal-after", Num(PitStageBound), "stage2"),
            Event("stage2", "precondition", "pit-stage", "$pitgate", "2", "stage2-reached"),
            Event("stage2", "mark", "stage2"),
            Event("stage2", "expect-read", "pit-stage", "$pitgate", "2"),
            Event("stage2", "cancel-read", "stage2"),
        ];
        var a = new List<PlanStep>
        {
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "doincident", "PitGate"),
        };
        a.AddRange(Emerged(soft: false));
        a.Insert(a.Count - 1, When(Playing(), "pit-collapse", "$pitgate"));
        a.AddRange(StageChecks());
        var b = Emerged(soft: true);
        b.AddRange(StageChecks());
        return Plain(o, View.Map, a, b, unknownOnly: true);
    }

    // R-MONO-END (windowed, operator-driven, ruling A236 Q2): allowUnsafeActions on; A sets level Waking, discovers the
    // entities, activates the monolith (its Activate command named by its icon, @targeter, as in R-GUARD) and confirms
    // on A only; the operator plays the metal hell to Disrupt.
    private static ScenarioPlan MonoEnd(ScenarioOptions o) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "discoverallentities"),
            After(300, "gizmo-click", "$monolith", DlcChecks.TargeterWord),
            After(120, "dialog-option", MessageBox, "0"),
            When(Playing(), "wait-read", "anomaly-level", "-", "Disrupted", "disrupted"),
            Event("disrupted", "mark", "disrupted"),
            After(120, "expect-read", "window", Credits, "1"),
        ],
        [
            When(Playing(), "wait-read", "anomaly-level", "-", "Disrupted", "disrupted"),
            Event("disrupted", "mark", "disrupted"),
            After(120, "expect-read", "window", Credits, "0"),
        ], unknownOnly: true);

    // R-RI2 on dlc-two-colony-ri2, which tools/harness/derive-ri2-seed.ps1 derives from dlc-two-colony: the
    // colonies' shared ideo (Ideo_8) has its festival "Dutiful Immolation" on day 21 (isAnytime False), and the world
    // clock starts at 627,233, day 20.7, so the trigger fires at world tick 645,000 with no time jump. The festival
    // letter needs the world's game tick at or above 600,000 (Festival's skipOpportunityLettersBeforeDay is 10), which
    // dlc-two-colony's 267,233 is not. The ideo ticks in the world tick and the fix pushes its first real follower, A
    // (IdeoTick_FollowerContext), so A's archive gets the letter and B's none; without the fix the spectator, which
    // follows the same ideo, raises it under its own archive and A's stays empty. The letter is a NeutralEvent letter
    // labelled "Dutiful Immolation opportunity" (Precept_Ritual.AddObligation, RitualObligation.LetterLabel, key
    // RitualOpportunity "{0} opportunity"). The other NeutralEvent letter of AddObligation, the one for an inactive
    // required role, is labelled by LetterObligationRoleInactive and has no "opportunity"; the ritual's one required
    // ideo role, the moralist, is active in the seed. Festival allows optional obligations, so ObligationsActive does
    // not stop it. Both checks count letters of that def whose label holds "opportunity" since the seed's world tick,
    // at RiTwoCheckAt, past the trigger's tick with room for a slow world. The old expectation (B 1 or more, A none)
    // was wrong for a shared ideo, whose festival goes to its first real follower.
    public const string FestivalLetterDef = "NeutralEvent", FestivalLabelWord = "opportunity";

    /// The timer of R-RI2's checks. The trigger fires 17,767 world ticks after the seed's start; the v0.1.1 runs moved
    /// the world clock about 6 ticks per timer, so about 3,000 timers in.
    public const int RiTwoCheckAt = 12000;

    private static ScenarioPlan RiTwo(ScenarioOptions o)
    {
        var since = o.Seed.StartTick is { } tick ? new[] { "since:" + Num(tick) } : [];
        var checks = new List<PlanStep>
        {
            At(RiTwoCheckAt, "expect-archive", ["$aFaction", "letter", "any", "1", "def:" + FestivalLetterDef, "label:" + FestivalLabelWord, .. since]),
            When(Playing(), "expect-archive", ["$bFaction", "letter", "any", "0", "0", "def:" + FestivalLetterDef, "label:" + FestivalLabelWord, .. since]),
        };
        return Plain(o, View.World, checks, checks);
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

    // R-QCTX1 on dlc-day6: both roles read, shortly before the end, what the recorder noted. The precondition (a run-scope `precondition`) comes first: a
    // run in which no storyteller turn of the world tick generated a quest looked at nothing and ends inconclusive. Then the
    // premise: no quest was generated in such a turn under the spectator (0). The count of every tick generation under the
    // spectator is kept raw: sub-quests and site-map quests (routes E and I of the plan) and the monolith (route J) are
    // generated under it by design, and the `quest-gen` events name them.
    private static ScenarioPlan QuestContextOne(ScenarioOptions o)
    {
        var at = Math.Max(ActAt + 600, o.Ticks - QctxReadBefore);
        var checks = new List<PlanStep>
        {
            At(at, "precondition", "quest-gen-story", "-", ">=1", "storyteller-made-a-quest"),
            When(Playing(), "expect-read", "quest-gen-story-spectator", "-", "0"),
            When(Playing(), "expect-read", "quest-gen-spectator", "-", "*"),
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
        End(b2, o.Ticks, unknownOnly: true);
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
        End(a, o.Ticks, unknownOnly: true);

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
        End(a, o.Ticks, unknownOnly: true);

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
        // The level set to Waking logs the known 6da804d6 error after the start mark, so the end counts unknown errors only.
        return Plain(o, View.Map, a, CancelChecks(forged), unknownOnly: true);
    }

    // R-UNSAFE-RELOAD (row 2): allowUnsafeActions on at the start. At the mark unsafe-off (both roles) the rig writes
    // settings.toml with it off and sends `reload`, as the operator would with `mpctl reload`. Each role waits until
    // its own flag reads off; A then sees the Activate gizmo greyed out by the MONO-AWAKEN guard (`guarded`: disabled
    // with the guard's tooltip, which no vanilla reason gives) and forges the activation; both PCs cancel it. The
    // gizmo is named by its icon (@targeter), as the guard finds it. Its label is the level's activateGizmoText, and
    // the label word "Activate" matched no command at Waking on any rig try (R1Q 3.1, q5708 R-GUARD).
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
        a.Add(Event("flag-off", "expect-gizmo", "$monolith", DlcChecks.TargeterWord, "guarded"));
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

    // R-GUARD (windowed, ruling A236 Q3): level Waking and every entity discovered; the monolith's Activate is greyed
    // out by the guard with the setting off and live with it on. It is named by its icon (@targeter), as in
    // R-UNSAFE-RELOAD. The gravship half runs on dlc-gravship only (docs/harness.md).
    private static ScenarioPlan Guard(ScenarioOptions o, bool on) =>
        Plain(o, View.Map,
        [
            At(ActAt, "devaction", "setanomalylevel...", "Waking"),
            After(300, "devaction", "discoverallentities"),
            After(600, "expect-gizmo", "$monolith", DlcChecks.TargeterWord, on ? "enabled" : "guarded"),
        ], unknownOnly: true);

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
        a.Add(When(Playing(), "expect-read", "queue-fire", QueueCount, "*>fireAt"));   // F, on both roles
        a.AddRange(later);
        a.Add(When(Playing(), "expect-read", "map-ticks", "$aMap", ">$fireAt"));   // A's clock is past F: the row tests the skip
        a.AddRange(WaitForTheFire());
        End(a, o.Ticks);

        var b = BFrame(o, View.None);
        b.Add(At(ActAt - 1200, "speed", "0", "$bMap"));
        b.AddRange(StillWaits(ActAt + 300));
        b.Add(When(Playing(), "expect-read", "queue-fire", QueueCount, "*>fireAt"));
        b.AddRange(later);
        b.Add(When(Playing(), "expect-read", "map-ticks", "$bMap", "<$fireAt"));   // B's clock is paused below F
        b.Add(At(ActAt + 3300, "speed", Num(o.Speed), "$bMap"));
        b.AddRange(WaitForTheFire());
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // R-INCIDENT-HELD on dlc-hold2's frame: B leaves with a quit save at 6,000 and its map is held. At 7,500 A queues
    // the incident for B's held map. A checks that the entry waits at 7,800 and at 9,300, after the console join point
    // at 8,400, and that the two queue readings are equal (the first is kept under a name and the second must match it),
    // and hashes B's map at 7,200 and 9,000: equal hashes mean nothing fired into the held map. After B's
    // return its map runs again and the entry must fire there; both roles record B's map clock at the fire. The end
    // check of A counts from a mark at the fire, after the join points' reloads.
    // A second console join point at 6,600, after B's leave pause and before the first hash, is offline-hold's frame:
    // a reload sets pawn fields that only a map tick clears again (lifeStageChange, recentMemory.lastLightTick), so a
    // held map hashes equal only between two reloaded states. With it both hashes follow a reload and the 8,400 one
    // lies between them, so the verdict's H4 compares every map 1 element of the pair instead of skipping it (R1Q 3.1:
    // with 8,400 alone the pair spanned the first reload and differed in maps/1/things by those fields only).
    private static ScenarioPlan IncidentHeldMap(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = StartSteps(r, "a", o.Speed);
        a.Insert(0, When(Playing(), "devmode", "1"));
        a.Add(When(Playing(), "mark", "start"));
        a.Add(TickStep(7200, "xml"));
        a.Add(QueueStep(7500));
        a.AddRange(StillWaits(7800, DlcChecks.BindPrefix + HeldKept));
        a.Add(TickStep(HeldHashB, "xml"));
        a.AddRange(StillWaits(9300, "$" + HeldKept));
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

        // Required: a pair H4 cannot judge because a join point came late or B came back before the second hash
        // makes the run inconclusive (hold-missing) instead of passing without the proof. A missing or late pause
        // stays H1's `fail hold`.
        return Held(o, a, b, b2, [new ConsoleAt(6600, "joinpoint"), new ConsoleAt(8400, "joinpoint")],
            [new HeldHash("a", r.BMap, 7200, HeldHashB, Required: true)]);
    }

    // R-INCIDENT-ROUTE: both roles record the spectator's queue at ActAt. A seed made before 0.1.1 holds harbinger
    // checks there; the candidate drops those for a colony map at load. A then binds the spectator faction and queues
    // four forced harbinger checks into its queue, two for A's map and two for B's, as world commands. 600 timers
    // later both roles read the spectator's count (0) and each colony's (2): the Add prefix handed every entry to the
    // queue of its map's owner. Near the end the spectator's count is still 0 and both colonies' queues are recorded,
    // so the digests and the two roles' readings compare. On a control without the routing the spectator holds them.
    // The picker: at ForcedCheckAt both roles record route-cursor and A forces the world's harbinger check; 300 timers
    // later both keep the cursor (`*>pick1`) and A forces the second check; 300 timers after that the cursor must differ
    // from the kept one (`!$pick1`). The cursor after a pick is the picked colony's place in the roster plus 1, so two
    // different readings mean the two checks went to two different colonies. The spectator's count stays 0 after each.
    // A transpiler that finds unknown IL at patch time logs an error; the run's verdict reports it as an unknown error,
    // so the row needs no error check from the process start (expect-no-error counts known errors too).
    private static ScenarioPlan IncidentRouteRow(ScenarioOptions o)
    {
        const string spectatorCount = DlcChecks.SpectatorQueue + ":" + RoutedDef;

        List<PlanStep> Reads(bool sender)
        {
            var steps = new List<PlanStep> { At(ActAt, "expect-read", "queue", DlcChecks.SpectatorQueue, "*") };
            if (sender)
            {
                steps.Add(When(Playing(), "bind-spectators"));
                for (var i = 0; i < RoutedDelays.Count; i++)
                    steps.Add(When(Playing(), "queue-incident", "$spectators", i < 2 ? "$aMap" : "$bMap",
                        Num(RoutedDelays[i]), RoutedDef));
            }
            steps.AddRange(
            [
                At(ActAt + 600, "expect-read", "queue", spectatorCount, "0"),
                When(Playing(), "expect-read", "queue", "$aFaction:" + RoutedDef, "2"),
                When(Playing(), "expect-read", "queue", "$bFaction:" + RoutedDef, "2"),
                At(ForcedCheckAt, "expect-read", "route-cursor", "-", "*"),
            ]);
            if (sender)
                steps.Add(When(Playing(), "harbinger-check"));
            steps.AddRange(
            [
                At(ForcedCheckAt + 300, "expect-read", "route-cursor", "-", DlcChecks.BindPrefix + "pick1"),
                When(Playing(), "expect-read", "queue", spectatorCount, "0"),
            ]);
            if (sender)
                steps.Add(When(Playing(), "harbinger-check"));
            steps.AddRange(
            [
                At(ForcedCheckAt + 600, "expect-read", "route-cursor", "-", "!$pick1"),
                When(Playing(), "expect-read", "queue", spectatorCount, "0"),
                At(o.Ticks - EndCheckBefore, "expect-read", "queue", spectatorCount, "0"),
                When(Playing(), "expect-read", "queue", "$aFaction", "*"),
                When(Playing(), "expect-read", "queue", "$bFaction", "*"),
            ]);
            return steps;
        }

        var a = AFrame(o, View.None);
        a.AddRange(Reads(sender: true));
        End(a, o.Ticks);

        var b = BFrame(o, View.None);
        b.AddRange(Reads(sender: false));
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // HELD's second hash. B's return is wall-clock driven (a 60 s restart delay plus its load): R1Q's HELD came back at
    // 10,510 and offline-hold at about 10,430, about 900 timers after dlc-hold2's 9,600. At 9,000 the pair still spans
    // the queue (7,500), the first check (7,800) and the 8,400 join point that carries the entry (R1Q: at 8,509), and
    // B's return has about 1,500 timers of margin.
    private const int HeldHashB = 9000;
}
