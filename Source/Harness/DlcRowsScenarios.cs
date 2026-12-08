using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rig rows of the DLC small fixes (v0.1.3, protocol 5712): the transpilers and pairs that can fail silently, the ritual
/// obligations of a new colony and of a colony from an older game, the funeral clock, the orbital scanner's signal, the Archonexus
/// block, the orbit block, The Gravship scenario at colony creation, pocket maps and the growth vat. The product's tasks
/// are K2, K3, N1, N2, A1, A2, O1, O2, S1, M1 of plan-dlc-small and the fix rounds after it; each row's text in
/// docs/harness.md names the wrong product it catches, the read that sees it, the control build and the preconditions.
///
/// Frame of every row on the two-colony seed `dlc-two-colony` (async time, multifaction, two colonies, Odyssey and the other
/// DLC loaded): A plays the host faction, B joins $bFaction; both switch on dev mode and take the view their row's devactions
/// need; then `mark start`. A's row steps start at ActAt, after B has joined (B plays about 2,000 timers after the seed's
/// start). Each plan ends with `expect-no-error` just before its end. The digests and the rig's verdict apply to every row with
/// no extra step.
///
/// How a row decides. Every reading that must be equal on both roles is checked against a constant both roles share or a
/// reading the role kept itself (`*>name`), and the state that must be equal between the two PCs is also compared by the
/// verdict's own read comparison (a `read` event at one tick: the verb `ritual-read`). No step waits for a watcher's signal
/// (the plan cursor rule, Source/HarnessShared/PlanCursor.cs): a watcher's signal is pre-bound or only read at the end.
public static class DlcRowsScenarios
{
    public const string PatchesRow = "dlc-patches", RitualNewColonyRow = "ritual-new-colony", RitualRepairRow = "ritual-repair",
        FuneralRow = "ritual-funeral", ScannerRow = "dlc-scanner",
        ArchonRow = "dlc-archon-block", OrbitRow = "dlc-orbit-block",
        GravshipRow = "dlc-gravship-block", PocketRow = "dlc-pocket",
        VatRow = "dlc-bio-vat", QctxTwoRow = "dlc-qctx2", QctxThreeRow = "dlc-qctx3", RoyIntroRow = "dlc-roy-intro",
        QcdOneRow = "dlc-qcd1", QcdJoinRow = "dlc-qcd2", QcdOldRow = "dlc-qcd3", QcdEpicRow = "dlc-qcd4",
        DebugTargetRow = "dlc-debug-target", DebugTargetWorldRow = "dlc-debug-target-world", DebugGlobalRow = "dlc-debug-global",
        PortalStampRow = "portal-stamp", UpgradeRow = "upgrade-012";

    public static readonly IReadOnlyList<string> Names =
        [PatchesRow, RitualNewColonyRow, RitualRepairRow, FuneralRow, ScannerRow, ArchonRow, OrbitRow, GravshipRow, PocketRow, VatRow, QctxTwoRow, QctxThreeRow, RoyIntroRow, QcdOneRow, QcdJoinRow, QcdOldRow, QcdEpicRow, DebugTargetRow, DebugTargetWorldRow, DebugGlobalRow, PortalStampRow, UpgradeRow];

    /// The seeds: the two-colony seed of the DLC rows for the rows that need two colonies with their own maps, and `mf`
    /// (multifaction, async time, one colony, a spectator B who makes the second) for the row that creates a colony.
    public const string DlcSeed = "dlc-two-colony", MfSeed = "mf", TradeSeed = "two-colony-trade";

    /// A's row steps start at this timer of play, after B has joined.
    public const int ActAt = 3600;

    // The end check runs this many timers before the end mark.
    private const int EndCheckBefore = 120;

    private static readonly IReadOnlyList<string> Base = ["aFaction", "bFaction", "aMap", "bMap"];

    /// The facts each row reads from its seed.
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Required =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [PatchesRow] = Base,
            [RitualRepairRow] = Base,
            [FuneralRow] = Base,
            [ScannerRow] = Base,
            [ArchonRow] = Base,
            [OrbitRow] = [.. Base, "pod2"],
            [PocketRow] = Base,
            [VatRow] = [.. Base, "child"],
            [QctxTwoRow] = Base,
            [QctxThreeRow] = Base,
            [RoyIntroRow] = Base,
            [QcdOneRow] = Base,
            [QcdJoinRow] = Base,
            [QcdOldRow] = Base,
            [QcdEpicRow] = Base,
            [DebugTargetRow] = Base,
            [DebugTargetWorldRow] = Base,
            [DebugGlobalRow] = Base,
            [PortalStampRow] = Base,
            [UpgradeRow] = Base,
        };

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario switch
    {
        PatchesRow => 6000,
        RitualRepairRow => RepairTicks,
        FuneralRow => FuneralTicks,
        ScannerRow => ScannerTicks,
        ArchonRow => ArchonTicks,
        OrbitRow => OrbitTicks,
        PocketRow => PocketTicks,
        VatRow => VatTicks,
        QctxTwoRow => QctxTwoTicks,
        QctxThreeRow => QctxThreeTicks,
        RoyIntroRow => RoyIntroTicks,
        QcdOneRow => QcdOneTicks,
        QcdJoinRow => QcdJoinTicks,
        QcdOldRow => QcdOldTicks,
        QcdEpicRow => QcdEpicTicks,
        DebugTargetRow or DebugTargetWorldRow => DebugTargetTicks,
        DebugGlobalRow => DebugGlobalTicks,
        PortalStampRow => PortalStampTicks,
        UpgradeRow => UpgradeTicks,
        _ => 12000,
    };

    /// A new colony's map is made while the clock waits (second-colony and cd-new-colony run 3 more minutes).
    public static int ExtraMinutes(string scenario) => scenario switch
    {
        RitualNewColonyRow or GravshipRow => 3,
        // Four console join points and their reloads.
        RitualRepairRow => 4,
        // One console join point and a rejoin.
        QctxThreeRow or QcdJoinRow or UpgradeRow => 2,
        _ => 0,
    };

    /// The rows that send a debug action (devaction, a quest generation, a forged debug command) need the server's debug mode.
    public static bool NeedsDebugMode(string scenario) => scenario is FuneralRow or ScannerRow or ArchonRow or PocketRow or VatRow or QctxTwoRow or QctxThreeRow or RoyIntroRow or QcdOneRow or QcdJoinRow or QcdEpicRow or DebugTargetRow or DebugTargetWorldRow or DebugGlobalRow or PortalStampRow or UpgradeRow;

    /// A text when the launch modes cannot carry the row, else null. dlc-scanner clicks the scanner's Find Signal gizmo, and
    /// vanilla's gizmo code needs textures that a batch instance lacks (the monolith gizmo rows end `error plan` on a null
    /// texture): run it with --mixed or --windowed.
    public static string? ModeRefusal(string scenario, LaunchMode a, LaunchMode b) =>
        scenario is ScannerRow or VatRow && a != LaunchMode.Windowed
            ? $"{scenario} clicks a building's gizmo ({(scenario == ScannerRow ? "the scanner's Find Signal" : "the growth vat's Advance 1 year")}), " +
              "and vanilla's gizmo code needs textures that a batch instance lacks: run it with --mixed or --windowed"
            : null;

    /// The seed the row runs on, null for a scenario that is no row of this class.
    public static string? SeedOf(string scenario) =>
        scenario is RitualNewColonyRow or GravshipRow ? MfSeed : scenario == QctxThreeRow ? DlcScenarios.Day6Seed : scenario == QcdOldRow ? QcdOldSeed : scenario == UpgradeRow ? UpgradeSeed : scenario == OrbitRow ? TradeSeed
        : scenario is FuneralRow or ScannerRow ? GapSeed : Names.Contains(scenario) ? DlcSeed : null;

    /// A text when the seed cannot carry the row, else null; null for a scenario that is no row of this class.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario))
            return null;
        if (scenario is RitualNewColonyRow or GravshipRow)
            return !seed.Multifaction ? $"{scenario} needs a seed with multifaction"
                : !seed.AsyncTime ? $"{scenario} needs a seed with async time (the mf seed)"
                : seed.Colonies is not { Count: not 1 } ? null // a seed read from a zip always lists its colonies; no list is no claim
                : $"{scenario} needs a seed that holds exactly one colony (the new colony is the second), {seed.Name} holds {seed.Colonies.Count}";
        if (!seed.Multifaction || !seed.AsyncTime || seed.Colonies is not { Count: >= 2 })
            return $"{scenario} needs a seed with async time, multifaction and two colonies";
        if (scenario == QctxThreeRow && seed.Name != DlcScenarios.Day6Seed)
            return $"{scenario} runs on the seed {DlcScenarios.Day6Seed}, not {seed.Name}: leave out --seed (the row takes its own)";
        if (scenario == QcdOldRow && seed.Name != QcdOldSeed && seed.Name != UpgradeQuestSeed)
            return $"{scenario} runs on the seed {QcdOldSeed} or {UpgradeQuestSeed}, worlds saved by a 0.1.2 build with the old quest, not {seed.Name}: leave out --seed (the row takes its own)";
        if (scenario == QcdOldRow && seed.Name == UpgradeQuestSeed && seed.World is { ClockRules: true })
            return $"{scenario} needs a world that a 0.1.2 build saved: the world of the seed {seed.Name} holds the marker colonyClockRules, which a save of this tree's 0.1.3 line writes every time (docs/harness.md, \"The upgrade row\")";
        if (scenario == UpgradeRow)
            return UpgradeRefusal(seed);
        return null;
    }

    // upgrade-012 reads a world that a 0.1.2 build saved and `derive-upgrade-seed` edited. A seed whose world save cannot be read (World null) is
    // not refused: the run's preconditions judge it.
    private static string? UpgradeRefusal(SeedInfo seed)
    {
        if (seed.Name != UpgradeSeed)
            return $"upgrade-012 runs on the seed {UpgradeSeed}, a world saved by a 0.1.2 build, not {seed.Name}: leave out --seed (the row takes its own)";
        if (seed.World is not { } world)
            return null;
        if (world.ClockRules)
            return $"upgrade-012 needs a world that a 0.1.2 build saved: the world of the seed {seed.Name} holds the repair marker (colonyClockRules) that a save of this tree's 0.1.3 line writes every time. " +
                   "Make the seed with the 0.1.2 build (docs/harness.md, \"The upgrade row\")";
        var b = seed.Colonies is { Count: >= 2 } colonies ? colonies[1].FactionId : -1;
        var expected = UpgradeBStoryteller + "/" + UpgradeBDifficulty;
        var aExpected = UpgradeStoryteller + "/" + UpgradeADifficulty;
        if (world.Game is { } game && game != aExpected)
            return $"upgrade-012 reads colony A (the game's own storyteller) on {aExpected}, and the seed {seed.Name} holds {game}: run `derive-upgrade-seed` on the exported zip (docs/harness.md, \"The upgrade row\")";
        return world.Storytellers.TryGetValue(b, out var teller) && teller != expected
            ? $"upgrade-012 reads colony {b} on {expected}, and the seed {seed.Name} holds {teller}: run `derive-upgrade-seed` on the exported zip (docs/harness.md, \"The upgrade row\")"
            : null;
    }

    /// The first fact the row reads that the facts lack, else null; null for a scenario that is no row of this class.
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
            throw new ArgumentException($"unknown DLC small fixes scenario '{o.Scenario}'", nameof(o));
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
            RitualNewColonyRow => RitualNewColony(o),
            RitualRepairRow => RitualRepair(o),
            FuneralRow => Funeral(o),
            ScannerRow => Scanner(o),
            ArchonRow => ArchonBlock(o),
            OrbitRow => OrbitBlock(o),
            GravshipRow => GravshipBlock(o),
            PocketRow => Pocket(o),
            VatRow => Vat(o),
            QctxTwoRow => QctxTwo(o),
            QctxThreeRow => QctxThree(o),
            RoyIntroRow => RoyIntro(o),
            QcdOneRow or QcdJoinRow => QcdGenerate(o),
            QcdOldRow => QcdOld(o),
            QcdEpicRow => QcdEpic(o),
            DebugTargetRow or DebugTargetWorldRow => DebugTarget(o),
            DebugGlobalRow => DebugGlobal(o),
            PortalStampRow => PortalStamp(o),
            UpgradeRow => Upgrade(o),
            _ => Patches(o),
        });
    }

    // ---- the frame ----

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    // A plays the host faction: dev mode, its speeds and the resume-paused watchers, the view of its own map, `mark start`.
    private static List<PlanStep> AFrame(ScenarioOptions o, int? heldMap = null)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(ExchangeScenarios.AStart(o, heldMap));
        a.AddRange(ViewSteps("$aMap"));
        a.Add(When(Playing(), "mark", "start"));
        return a;
    }

    // B joins its own colony: dev mode, the join, its speeds, the view of its own map, `mark start`.
    private static List<PlanStep> BFrame(ScenarioOptions o)
    {
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.AddRange(ViewSteps("$bMap"));
        b.Add(When(Playing(), "mark", "start"));
        return b;
    }

    private static IEnumerable<PlanStep> ViewSteps(string ownMap) =>
        [When(Playing(), "world-view", "off"), When(Playing(), "view-map", ownMap)];

    private static void End(List<PlanStep> steps, int n, bool unknownOnly = false)
    {
        steps.Add(unknownOnly
            ? Timer(n - EndCheckBefore, "expect-no-error", DlcChecks.UnknownOnly)
            : Timer(n - EndCheckBefore, "expect-no-error"));
        AddEnd(steps, n);
    }

    private static ScenarioPlan Finish(ScenarioOptions o, List<PlanStep> a, List<PlanStep> b,
        List<RigAction>? actions = null, RigTimings? timings = null) =>
        new(o.Scenario, o.Ticks, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), actions ?? [], timings);

    // The same read on both roles.
    private static void Both(List<PlanStep> a, List<PlanStep> b, int at, string key, string subject, string expected)
    {
        a.Add(At(at, "expect-read", key, subject, expected));
        b.Add(At(at, "expect-read", key, subject, expected));
    }

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

    // ---- the patches ----

    /// dlc-patches: both roles read that each patch of the DLC small fixes that can fail without a sign is applied. A plain
    /// frame, no action: the row is the read. Its checks are the whole row, so a patch that is off fails it and the check text
    /// says which evidence did not hold (`off:original-gone`, `off:registered+replaced`).
    private static ScenarioPlan Patches(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        foreach (var name in PatchRows.Names)
            Both(a, b, ActAt, "patch", name, PatchRows.Ok);
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }
    // ---- the ritual obligations (IDEO-4) ----

    /// The ideoligion preset of the new colony of ritual-new-colony: its memes (PainIsVirtue and Blindsight, which the ritual
    /// defs list for the Scarification and Blinding ceremonies) make the generator add both precepts. That it does is
    /// unverified; the key's `no-ritual` reading and the leg precondition `ritual-present` say so on the first run, and
    /// another preset (Martyrs, Tree_Worshippers) goes into this constant.
    public const string RitualPreset = "Blindness_Cult";

    /// The timers (of play, relative to the seed's start) of ritual-new-colony: the creation has landed by the first read (a
    /// later one fails `colony-made` with its reading: raise --ticks), and the second read comes 600 timers after it.
    public const int NewColonyReadAt = 9200, NewColonyReadAgain = 9800;

    // The same on both roles at the timers of a tick step: the obligations of every colony compared by the verdict.
    private static void RitualReads(List<PlanStep> a, List<PlanStep> b, IEnumerable<int> timers)
    {
        foreach (var t in timers)
        {
            a.Add(Tick(t, "ritual-read"));
            b.Add(Tick(t, "ritual-read"));
        }
    }

    /// ritual-new-colony: B, a spectator, makes a second colony live from the ideoligion preset RitualPreset, and both roles read
    /// that the new colony holds its Scarification and Blinding obligations. The new colony's map is never sped up, so it stays
    /// paused: no map tick, no member event and no daily repair (RitualRepairRule, map tick 30000 of its own clock) can have
    /// made the obligations, and the check sees what the creation itself made. The wrong product is a creation that never calls
    /// Ideo.Notify_GameStarted for the new colony (the missing N1 call): the obligations stay at zero for ever, because nothing
    /// ticks on that map. A leg precondition per fact the check rests on (the colony exists, the preset gave both rituals and
    /// somebody who should hold them, the colony's map stood still between the two reads) ends the row `inconclusive` when it
    /// did not come about, never a fail. The two `patch` reads are checks: the call is off when either ideo patch is.
    private static ScenarioPlan RitualNewColony(ScenarioOptions o)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        a.Add(When(Playing(), "mark", "start"));
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "select-tile", "6", "12") };
        var create = new CreateFactionArgs(ColonyBName, Ideo: RitualPreset, Structure: CreateFactionArgs.RandomStructure);
        b.Add(When(Playing(), "create-faction", create.ToArgs().ToArray()));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "mark", "start"));

        foreach (var role in new[] { a, b })
        {
            role.Add(At(NewColonyReadAt, "precondition", "colonies", "-", "2", "colony-made", DlcChecks.LegScope));
            role.Add(At(NewColonyReadAt, "precondition", "ritual-gap-count", "newest", "!-1", "ritual-present", DlcChecks.LegScope));
            role.Add(At(NewColonyReadAt, "expect-read", "colony-ticks", "newest", "*>colonyTicks"));
            role.Add(At(NewColonyReadAt, "expect-read", "patch", PatchRows.IdeoRecache, PatchRows.Ok));
            role.Add(At(NewColonyReadAt, "expect-read", "patch", PatchRows.IdeoTracker, PatchRows.Ok));
            role.Add(At(NewColonyReadAt, "expect-read", "ritual-gaps", "newest", RitualRows.NoGaps));
            role.Add(At(NewColonyReadAt, "expect-read", "ritual-gap-count", "newest", "0"));
            role.Add(At(NewColonyReadAgain, "precondition", "colony-ticks", "newest", "$colonyTicks", "colony-stood-still", DlcChecks.LegScope));
            role.Add(At(NewColonyReadAgain, "expect-read", "ritual-gaps", "newest", RitualRows.NoGaps));
        }

        RitualReads(a, b, [NewColonyReadAt + 100, NewColonyReadAgain + 100]);
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b, timings: RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) });
    }

    /// The length of ritual-repair: a game day is 60,000 ticks of a map's own clock, 10,000 timers at speed 3 (6 ticks a timer),
    /// and the repair of each colony comes at the first tick of its map clock that is 30,000 after a day's start, so within
    /// one day of the start of the run. The run plays a day and a half.
    public const int RepairTicks = 13500, RepairEndRead = 12600;

    /// The phase from which A's join point goes out: the repair is at 30,000, the join point is sent 2 seconds after the read
    /// (about 100 timers, 600 ticks of the map) and its snapshot comes within a few seconds more, so 28,000 leaves 2,000 ticks
    /// (about 330 timers, 6 seconds at the rig's pace) before the repair tick.
    public const int RepairNearPhase = 28000;

    /// ritual-repair: colonies that already exist and lack their Scarification and Blinding obligations (a game from before the
    /// new colony called Ideo.Notify_GameStarted) get them back at the daily repair, on both PCs alike, and a join point taken
    /// just before and one just after the repair tick keep every PC equal.
    ///
    /// A's plan: the preconditions (seed facts, run scope: both colonies lack obligations and A's map is in the first part of its
    /// game day, so the repair tick is still ahead and within 30,000 ticks), then two watchers: `near-repair` when A's map clock
    /// is 28,000 into its day (the first readmatch of A: the rig sends a console join point 2 seconds after it, just before
    /// the repair tick) and `healed-a` when A's colony has no gap (A's second readmatch, which nothing keys on). B has one
    /// watcher, `healed-b`, whose readmatch is B's first: the rig sends a join point 2 seconds after it and again after 45
    /// (the server skips one while another is in progress), just after B's colony was repaired. Every client reloads at a
    /// join point, so both PCs repeat the repair schedule from a reloaded state. The end reads (checks) hold both colonies
    /// repaired on both roles; `ritual-read` at fixed timers compares what each PC holds, and the digests are compared the
    /// whole run.
    ///
    /// What the row cannot do: the join points are keyed on the first sighting of a watcher, not on a tick, so how close they fall
    /// to the repair tick depends on the rig's pace; the `ritual-read` events carry each map's phase, so the operator sees where
    /// they fell (docs/harness.md, "What stays a hand check").
    private static ScenarioPlan RitualRepair(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(300, "precondition", "ritual-gap-count", "$aFaction", ">=1", "a-colony-has-gaps"));
        a.Add(At(300, "precondition", "ritual-gap-count", "$bFaction", ">=1", "b-colony-has-gaps"));
        a.Add(At(300, "precondition", "repair-phase", "$aMap", "<" + Num(RepairNearPhase), "a-phase-early"));
        a.Add(At(300, "wait-read", "repair-phase", "$aMap", ">=" + Num(RepairNearPhase), "near-repair"));
        a.Add(At(300, "wait-read", "ritual-gap-count", "$aFaction", "0", "healed-a"));
        b.Add(At(300, "wait-read", "ritual-gap-count", "$bFaction", "0", "healed-b"));

        foreach (var role in new[] { a, b })
        {
            role.Add(At(RepairEndRead, "expect-read", "patch", PatchRows.IdeoRecache, PatchRows.Ok));
            role.Add(At(RepairEndRead, "expect-read", "patch", PatchRows.IdeoTracker, PatchRows.Ok));
            role.Add(At(RepairEndRead, "expect-read", "ritual-gaps", "$aFaction", RitualRows.NoGaps));
            role.Add(At(RepairEndRead, "expect-read", "ritual-gaps", "$bFaction", RitualRows.NoGaps));
            role.Add(At(RepairEndRead, "expect-read", "ritual-gap-count", "$aFaction", "0"));
            role.Add(At(RepairEndRead, "expect-read", "ritual-gap-count", "$bFaction", "0"));
        }

        var reads = new List<int>();
        for (var t = 900; t <= RepairEndRead + 600; t += 1500)
            reads.Add(t);
        RitualReads(a, b, reads);
        End(a, o.Ticks);
        End(b, o.Ticks);
        List<RigAction> actions =
        [
            new ConsoleAfterEvent("a", "readmatch", 2, "joinpoint"),
            new ConsoleAfterEvent("b", "readmatch", 2, "joinpoint"),
            new ConsoleAfterEvent("b", "readmatch", 45, "joinpoint"),
        ];
        return Finish(o, a, b, actions);
    }
    // ---- the funeral clock (IDEO-3) ----

    /// The length of ritual-funeral and the timers (of play, relative to the seed's start) of its steps.
    public const int FuneralTicks = 11000, FuneralBindAt = ActAt, FuneralKillA = ActAt + 600,
        FuneralReadA = ActAt + 1500, FuneralCellA = ActAt + 1800, FuneralDestroyA = ActAt + 1900, FuneralCorpseRead = ActAt + 2800,
        FuneralKillB = ActAt + 3400, FuneralReadB = ActAt + 4300, FuneralStillThere = ActAt + 5200;

    /// The age (world clock minus stamp) a funeral obligation of the row reads soon after it was made: from 0 up to 20,000 ticks of
    /// world time, a bit more than three game hours, which is far more than the timers between the kill and the read (up to
    /// 1,000 timers at up to 6 ticks a timer) and far less than the 640,000 and more of the seed's clock gap and the 540,000 of the nine days.
    public const string FuneralAgeWindow = "~20000/20000";

    /// The least gap between a map clock and the world clock the row asks for: more than the nine days (540,000 ticks) that an
    /// obligation lasts, so a stamp on the wrong clock is a funeral that is gone at once (a map behind) or one that is not yet
    /// made (a map ahead), whatever the small gap the plain seed's maps had.
    public const int FuneralMinGap = RitualRows.ObligationLastsTicks + 1;

    /// The seed of ritual-funeral and dlc-scanner: dlc-two-colony with the clocks moved by tools/harness/derive-clock-gap-seed.ps1 (the
    /// world 700,000 ticks on, A's map 1,300,000), so A's map is 646,313 ticks ahead of the world and B's map 652,370 behind it.
    public const string GapSeed = "dlc-two-colony-gap";

    /// ritual-funeral: a funeral obligation (RitualObligationTrigger_MemberDied) and a corpse obligation (MemberCorpseDestroyed)
    /// are made from Pawn.Kill and from the destruction of a corpse, in a map's tick or a command, and expire nine days later on
    /// the clock the world's ideo tick judges, the world clock (K2: the stamp takes the world clock). The row runs on a seed whose
    /// clocks already hold the gap that shows a stamp on the wrong clock, on both sides (GapSeed). It cannot make the gap itself: the
    /// game's "Increment time" debug action only writes the TickManager's scratch value under async time (a map's tick overwrites it
    /// with `ticksGameInt = mapTicks` and the world's tick counts `worldTicks` on its own), so `incrementtime`, in a map or in the world
    /// view, left `clock-gap` at the seed's own 52,000 in rig round 6.
    ///  - a map far AHEAD of the world (A's): A kills a colonist of its colony (`damagetodeath`, a pawn tool: the pawn is pinned first)
    ///    and destroys the corpse. Both roles read the age of the obligation on the world clock (`ritual-age`, `ritual-corpse-age`): 0 to
    ///    20,000 ticks. A stamp on the map clock would read about -646,000.
    ///  - a map far BEHIND the world (B's): B kills a colonist of its own map. Both roles read the age (0 to 20,000) and, 900 timers
    ///    later, that the obligation is still there. A stamp on the map clock would read about +652,000, more than the nine days, and the
    ///    next ideo tick removes the obligation: the late read is `none`.
    /// Run-scope preconditions (seed facts, before any action): neither colony holds a funeral obligation yet (`none`; `no-ritual`
    /// means the ideoligion has no funeral precept) and the two gaps (A's map more than nine days ahead, B's more than nine days
    /// behind: a plain seed ends the row `inconclusive`, never a pass that proves nothing). Leg preconditions (read what the row's own
    /// actions made): that a funeral and a corpse obligation were made. The checks: the ages, the obligation still there,
    /// `patch ritual-clock ok`. `ritual-read` compares the funeral stamps (`f=`) and the corpse stamps (`c=`) of both PCs at fixed timers.
    private static ScenarioPlan Funeral(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(ActAt - 100, "precondition", "ritual-age", "$aFaction", "none", "a-no-funeral"));
        a.Add(At(ActAt - 100, "precondition", "ritual-age", "$bFaction", "none", "b-no-funeral"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt - 100, "precondition", "clock-gap", "$aMap", ">=" + Num(FuneralMinGap), "a-map-ahead"));
            role.Add(At(ActAt - 100, "precondition", "clock-gap", "$bMap", "<=-" + Num(FuneralMinGap), "b-map-behind"));
        }

        a.Add(At(FuneralBindAt, "bind-thing", "aPawn", "Human", "$aMap", "oldest"));
        b.Add(At(FuneralBindAt, "bind-thing", "bPawn", "Human", "$bMap", "oldest"));
        a.Add(At(FuneralKillA, "devaction", "damagetodeath", "pawn", "$aPawn"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(FuneralReadA, "precondition", "ritual-age", "$aFaction", "!none", "a-funeral-made", DlcChecks.LegScope));
            role.Add(At(FuneralReadA, "expect-read", "ritual-age", "$aFaction", FuneralAgeWindow));
        }

        a.Add(At(FuneralCellA, "expect-read", "thing-cell", "$aPawn", "*>deathCell"));
        a.Add(At(FuneralDestroyA, "devaction", "destroy", "at", "$deathCell"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(FuneralCorpseRead, "precondition", "ritual-corpse-age", "$aFaction", "!none", "a-corpse-obligation-made", DlcChecks.LegScope));
            role.Add(At(FuneralCorpseRead, "expect-read", "ritual-corpse-skew", "$aFaction", FuneralAgeWindow));
        }

        b.Add(At(FuneralKillB, "devaction", "damagetodeath", "pawn", "$bPawn"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(FuneralReadB, "precondition", "ritual-age", "$bFaction", "!none", "b-funeral-made", DlcChecks.LegScope));
            role.Add(At(FuneralReadB, "expect-read", "ritual-age", "$bFaction", FuneralAgeWindow));
            role.Add(At(FuneralStillThere, "expect-read", "ritual-age", "$bFaction", "!none"));
            role.Add(At(FuneralStillThere, "expect-read", "patch", PatchRows.RitualClock, PatchRows.Ok));
        }

        RitualReads(a, b, [FuneralReadA + 100, FuneralCorpseRead + 100, FuneralReadB + 100, FuneralStillThere + 100]);
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }
    // ---- the orbital scanner's signal (ODY-9) ----

    /// The length of dlc-scanner and the timers (of play, relative to the seed's start) of its steps.
    public const int ScannerTicks = 9000, ScannerResearchAt = ActAt, ScannerBuildAt = ActAt + 300, ScannerBindAt = ActAt + 600,
        ScannerBuiltRead = ActAt + 900, ScannerFindAt = ActAt + 1200, ScannerSignalRead = ActAt + 1500, ScannerLateRead = ActAt + 2400;

    /// The window of the signal's remaining time, read soon after the signal was found on the map clock: from the shortest wait the
    /// game draws (480,000) less the ticks that passed since (a few thousand: 300 timers at up to 6 ticks a timer, and more) up to the
    /// longest (600,000).
    public const string ScannerRemainingWindow = "~600000/130000";

    /// dlc-scanner (ODY-9, K3): the orbital scanner's signal is stamped on the scanner's own map clock. The product moves a stamp
    /// that the world's tick made onto the map clock (OrbitalScannerClock, a postfix on CompOrbitalScanner.ReceiveSignal), and
    /// leaves one that a map command made alone, where the two clocks agree.
    ///
    /// What this row can prove, and what it cannot. The world's tick calls ReceiveSignal at random (Rand.MTBEventOccurs) and only for
    /// a powered scanner, so no step can make the case the postfix is for; the debug gizmo "Find Signal" calls it in a map
    /// command (synced, debug only), where both clocks agree and the postfix must leave the stamp alone. The row runs on a seed that
    /// already holds a gap between the clocks (GapSeed: A's map is 646,313 ticks ahead of the world; the game's own `incrementtime`
    /// cannot make one under async time, see ritual-funeral) and checks that the stamp stays on the map clock: the remaining time on the
    /// map clock is 480,000 to 600,000 ticks. A postfix that rebased from the world clock in a map command would shift the stamp by the
    /// gap: the remaining time reads about -166,000, far outside the window. What is left to a hand check: the world tick's own call
    /// (docs/harness.md, "What stays a hand check"), and the arrival of the signal (it comes 8 to 10 days of map time later, and nothing
    /// under async time moves a map clock that far: the earlier plan's `incrementtime` jump of the map was lost like the world's).
    /// `patch scanner-clock` is the check that the postfix is applied at all.
    ///
    /// A builds the scanner (god mode, all research), B reads. A run-scope precondition: A's map is more than nine days ahead of the
    /// world (a plain seed ends the row `inconclusive`). Leg preconditions (what the row's own steps made): the scanner is built,
    /// powered and idle. A scanner that is not powered ends the row `inconclusive`: the signal needs power.
    private static ScenarioPlan Scanner(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
            role.Add(At(ActAt - 100, "precondition", "clock-gap", "$aMap", ">=" + Num(FuneralMinGap), "a-map-ahead"));
        a.Add(At(ScannerResearchAt, "devaction", "finishallresearch"));
        a.Add(At(ScannerResearchAt, "god-mode", "on"));
        a.Add(At(ScannerBuildAt, "build-free", "$aMap", "OrbitalScanner", "-"));
        foreach (var role in new[] { a, b })
            role.Add(At(ScannerBindAt, "bind-thing", "scanner", "OrbitalScanner", "$aMap", "newest"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ScannerBuiltRead, "precondition", "scanner-signal", "$scanner", "!none", "scanner-built", DlcChecks.LegScope));
            role.Add(At(ScannerBuiltRead, "precondition", "scanner-signal", "$scanner", "!unpowered", "scanner-powered", DlcChecks.LegScope));
            role.Add(At(ScannerBuiltRead, "precondition", "scanner-signal", "$scanner", "idle", "scanner-idle", DlcChecks.LegScope));
        }

        a.Add(At(ScannerFindAt, "gizmo-click", "$scanner", "find"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ScannerSignalRead, "expect-read", "scanner-signal", "$scanner", ScannerRemainingWindow));
            role.Add(At(ScannerSignalRead, "expect-read", "clock-gap", "$aMap", ">=" + Num(FuneralMinGap)));
            role.Add(At(ScannerLateRead, "expect-read", "scanner-signal", "$scanner", ScannerRemainingWindow));
            role.Add(At(ScannerLateRead, "expect-read", "patch", PatchRows.ScannerClock, PatchRows.Ok));
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }
    // ---- the Archonexus block (IDEO-2, ARCHON-MOVE) ----

    /// The root of the quest that founds a new colony (QuestNode_Root_ArchonexusVictory_FirstCycle holds a QuestPart_NewColony), the
    /// dialog its accept opens on every PC when it is not refused, and the unsafe action id of the block.
    public const string ArchonRoot = "EndGame_ArchonexusVictory_FirstCycle", ArchonDialog = "Dialog_ChooseThingsForNewColony",
        ArchonId = "ARCHON-MOVE";

    /// The length of dlc-archon-block and the timers (of play, relative to the seed's start) of its steps. The quest is generated
    /// by A's devaction (no points shape: the root is not affected by points), the accept is forged 600 timers later, and the
    /// reads come 600 and 1,200 timers after that.
    public const int ArchonTicks = 8000, ArchonGenerateAt = ActAt, ArchonMadeRead = ActAt + 300, ArchonForgeAt = ActAt + 600,
        ArchonRead = ActAt + 1200, ArchonReadAgain = ActAt + 1800;

    /// dlc-archon-block (IDEO-2, A1 and A2): while unsafe actions are off, the accept of an Archonexus quest that founds a colony is
    /// refused in the command. The plan's row, changed for the product as it is now (the block applies in every multiplayer game,
    /// its guard and cancel are one pair) and for the cursor rule: the reads are written so that a quest that was never made
    /// cannot fail a check (it ends the run `inconclusive`), while a build that lets the accept through fails.
    ///
    /// A generates the quest (`quest-generate`, which skips a root the debug tree lacks and says so in an event: the debug tree
    /// lists a root that is `isRootSpecial` and runs `CanRun` first, whether it passes without the wealth is unverified), both roles
    /// keep how many quests of the root they hold (`*>made`: 1, or 0 when it was not made), A forges the accept with
    /// `forge-quest-accept-soft` (sends nothing and writes a leg precondition when there is no open quest), and each role then
    /// checks that the cancel line was logged as many times as there are quests (`cancels ARCHON-MOVE $made`), that the quest is
    /// not `Ongoing` and that no `Dialog_ChooseThingsForNewColony` window is open, at +600 and +1,200 timers after the forge.
    /// Run-scope precondition: the server does not allow unsafe actions (`unsafe-actions - off`: a fact of the rig's settings for
    /// this row); leg precondition: the quest was made. The check `patch archon-pair ok` says the pair is applied.
    private static ScenarioPlan ArchonBlock(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(ArchonGenerateAt - 100, "precondition", "unsafe-actions", "-", "off", "unsafe-actions-off"));
        a.Add(At(ArchonGenerateAt, "quest-generate", ArchonRoot, "1000"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ArchonMadeRead, "precondition", "quests", ArchonRoot, "1", "quest-made", DlcChecks.LegScope));
            role.Add(At(ArchonMadeRead, "expect-read", "quests", ArchonRoot, "*>made"));
            role.Add(At(ArchonMadeRead, "expect-read", "patch", PatchRows.ArchonPair, PatchRows.Ok));
        }

        a.Add(At(ArchonForgeAt, "forge-quest-accept-soft", ArchonRoot));
        foreach (var role in new[] { a, b })
            foreach (var at in new[] { ArchonRead, ArchonReadAgain })
            {
                role.Add(At(at, "expect-read", "cancels", ArchonId, "$made"));
                role.Add(At(at, "expect-read", "quest-state", ArchonRoot, "!Ongoing"));
                role.Add(At(at, "expect-read", "window", ArchonDialog, "0"));
            }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }
    // ---- the orbit block (ODY-12, ORBIT-TRAVEL) ----

    /// The id of the block, the length of dlc-orbit-block and the timers (of play, relative to the seed's start) of its steps.
    public const string OrbitId = "ORBIT-TRAVEL";

    public const int OrbitTicks = 8000, OrbitReadyAt = ActAt, OrbitForgeAt = ActAt + 100, OrbitRead = ActAt + 700, OrbitReadAgain = ActAt + 1500;

    /// dlc-orbit-block (ODY-12, O1 and O2, with the fix rounds): in a multifaction game, with unsafe actions off, a launch of loaded pods
    /// to a generated location in orbit is refused in the command on every PC: the pod stays on its pad, its fuel stays, no flight
    /// starts. A new row (the plan had none: no verb picked an orbit destination). A forges the launch with the arrival action the menu
    /// offers for an orbit location (`forge-launch-orbit`, the synced TryLaunch without the greyed option). On the seed of the gift
    /// rows (loaded pods on A's map).
    ///
    /// Both roles keep `launch-state` of the pod (`spawned:<fuel>:<flights>`) and `orbit-possible` (1 when a launch can be made: the
    /// pod can launch, a target exists, it is in range of the pod's fuel: the reading is the same on both) before the forge. After it they
    /// check, at +600 and +1,400 timers, that `launch-state` is the one they kept (no fuel used, no pod lost, no flight) and that the
    /// cancel line was logged as often as the launch could be made (`cancels ORBIT-TRAVEL $possible`). Leg preconditions: `launch-possible`
    /// (`orbit-launch ok`: otherwise the row has nothing to refuse: no orbit layer or location in the world, a location out of range, a
    /// pod that cannot launch) and `pod-ready`; a run where the launch could not be made is `inconclusive`, never a pass. The checks
    /// `patch orbit-pair ok` and `patch layer-key ok` say the pair and the layer key are applied.
    ///
    /// What the row does not do: it has no seed with a colony whose home map is in orbit, so the other half of the product's rule (a
    /// landing on a colony's own home map in orbit is allowed) is a hand check (docs/harness.md, "What stays a hand check").
    private static ScenarioPlan OrbitBlock(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
        {
            role.Add(At(OrbitReadyAt, "expect-read", "launch-state", "$pod2", "*>before"));
            role.Add(At(OrbitReadyAt, "expect-read", "orbit-possible", "$pod2", "*>possible"));
            role.Add(At(OrbitReadyAt, "precondition", "launch-state", "$pod2", "!gone", "pod-ready", DlcChecks.LegScope));
            role.Add(At(OrbitReadyAt, "precondition", "orbit-launch", "$pod2", OrbitRows.Ok, "launch-possible", DlcChecks.LegScope));
            role.Add(At(OrbitReadyAt, "expect-read", "patch", PatchRows.OrbitPair, PatchRows.Ok));
            role.Add(At(OrbitReadyAt, "expect-read", "patch", PatchRows.LayerKey, PatchRows.Ok));
        }

        a.Add(At(OrbitForgeAt, "forge-launch-orbit", "$pod2"));
        foreach (var role in new[] { a, b })
            foreach (var at in new[] { OrbitRead, OrbitReadAgain })
            {
                role.Add(At(at, "expect-read", "launch-state", "$pod2", "$before"));
                role.Add(At(at, "expect-read", "cancels", OrbitId, "$possible"));
            }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }
    // ---- The Gravship scenario at colony creation (ODY-10) ----

    /// The timers (of play, relative to the seed's start) of dlc-gravship-block: B forges the creation naming The Gravship, both roles
    /// read the refusal, B then creates a colony as every row does, and both roles read the result at the end (the landing of a creation
    /// is a map generation, which the creation rows' reads wait for as well).
    public const int GravshipForgeAt = 1200, GravshipRefusedRead = 2000, GravshipHonestAt = 2600, GravshipEndRead = 9400;

    /// dlc-gravship-block (ODY-10, S1 with the fix rounds): while the server does not allow unsafe actions, a colony creation command
    /// that names The Gravship is refused on every PC, nothing is made, and the pawns its issuer sent for it are dropped, so they do not
    /// join the next creation. A new row (the plan had none: the rig had no verb that names a scenario in the command, only the
    /// pages, whose sidebar replaces a blocked pick by Crashlanded). B, a spectator on the mf seed, forges the creation
    /// (`forge-create-faction`, the pages' pawns and the synced CreateFaction with `TheGravship` in the command); both roles check
    /// that the refusal line was logged once (`creation-refused TheGravship 1`) and that no colony was made (`colonies - 1`); B then
    /// creates a colony from Crashlanded with the pages (`create-faction`), and at the end both roles check one more colony
    /// (`colonies - 2`: a refused creation makes none, and a build that lets it through makes a Gravship colony and a second) and that the
    /// new colony holds exactly the pawns it was sent (`colony-pawns newest 3`: a build that keeps the refused creation's pawns
    /// gives six). The refusal line is still counted once at the end. Run-scope precondition: the server does not allow unsafe actions
    /// (`unsafe-actions-off`). The Gravship colony of a build without the block would also need the gravship launch, which is
    /// greyed: that is a different row.
    private static ScenarioPlan GravshipBlock(ScenarioOptions o)
    {
        var a = new List<PlanStep> { When(Playing(), "devmode", "1") };
        a.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        a.Add(When(Playing(), "mark", "start"));
        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "select-tile", "6", "12") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "mark", "start"));
        foreach (var role in new[] { a, b })
            role.Add(At(600, "precondition", "unsafe-actions", "-", "off", "unsafe-actions-off"));
        b.Add(At(GravshipForgeAt, "forge-create-faction", ColonyGName, GravshipRows.TheGravship));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(GravshipRefusedRead, "expect-read", "creation-refused", GravshipRows.TheGravship, "1"));
            role.Add(At(GravshipRefusedRead, "expect-read", "colonies", "-", "1"));
        }

        b.Add(At(GravshipHonestAt, "create-faction", ColonyBName));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(GravshipEndRead, "expect-read", "colonies", "-", "2"));
            role.Add(At(GravshipEndRead, "expect-read", "colony-pawns", "newest", Num(GravshipRows.StartingPawns)));
            role.Add(At(GravshipEndRead, "expect-read", "creation-refused", GravshipRows.TheGravship, "1"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b, timings: RigTimings.Default with { Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180) });
    }

    /// The name of the colony the forged creation would make (never made: the creation is refused).
    public const string ColonyGName = "HarnessColonyG";
    // ---- pocket maps (ANO-12) ----

    /// The pocket map generators the row makes (Anomaly's MapGeneratorDefs, children of the debug action "Generate pocket map") and the
    /// label of that action as devaction takes it. The Labyrinth removes itself (its map component deletes a pocket map that has no
    /// abductor obelisk and no colonist, at the first map tick that is a multiple of 300): leg 0 makes it to prove the removal. The Undercave
    /// stays (its map component only does effects): the speed, clock and date legs read it.
    public const string PocketDef = "Labyrinth", PocketStayDef = "Undercave", PocketLabel = "generatepocketmap...";

    /// The labels of the two harness debug actions of portal-stamp (the driver's `Mp.PortalStampLabel` and `PortalMoveLabel`).
    public const string PortalStampLabel = "harnessportalstamp", PortalMoveLabel = "harnessportalmove";

    /// The length of dlc-pocket and the timers (of play, relative to the seed's start) of its steps. Each of the three legs makes a pocket
    /// map by a debug action (it switches the sender's and the others' current map to the new map, so every role looks at its own map again
    /// 300 timers later), and reads 300 timers after that.
    public const int PocketTicks = 9000, PocketIdBefore = ActAt, PocketRemoveAt = ActAt, PocketRemoveAgainAt = ActAt + 7, PocketRemovedRead = ActAt + 400,
        PocketFirstAt = ActAt + 600, PocketViewFirst = ActAt + 900, PocketFirstRead = ActAt + 1200,
        PocketPauseAt = ActAt + 1500, PocketSecondAt = ActAt + 1800, PocketViewSecond = ActAt + 2100, PocketSecondRead = ActAt + 2400,
        PocketResumeAt = ActAt + 2700, PocketThirdAt = ActAt + 3000, PocketViewThird = ActAt + 3300, PocketThirdRead = ActAt + 3600;

    /// dlc-pocket (ANO-12 and its fix rounds, M1): a pocket map starts at its source map's speed, on its clock and with its game start tick,
    /// so a pocket map made while its source runs runs, one made while it is paused is paused, and its hour and season equal the source's.
    /// And (v0.1.3 dead map tick) a pocket map that removes itself inside its own tick is not ticked again that timer.
    /// The plan's row, changed for the product as it is now (the clock and the date, a second and a third leg). Three legs on one seed, each
    /// makes the newest pocket map of the world and reads it. Leg 0 comes first, on the debug Labyrinth:
    ///  0. A's map runs (speed 3) and A makes two Labyrinths, 7 timers apart. Vanilla deletes it at its first map tick that is a multiple of 300 (no abductor
    ///     obelisk, no colonist: about 50 timers at Superfast, 300 at Normal), from inside the map's own tick. `next-map-id` is above the value kept before the action (a map was made) and `pocket-count` reads 0 at +400 timers, and
    ///     the end `expect-no-error` is silent. A build that keeps ticking the disposed map for the rest of the timer logs the
    ///     NullReferenceException of `TempTerrainManager.Tick` (with Odyssey) on 4 to 6 ticks (rig round 6) and fails there. UNPROVEN until a
    ///     rig run; the control is the build before this fix.
    ///  The legs 1 to 3 use the debug Undercave, which does not remove itself, so the reads find the map.
    ///  1. A's map runs (speed 3): `pocket-speed` reads `Superfast/Superfast` (pocket/source) and `pocket-clock` `ticks=same,date=same`
    ///     (the difference stored when the pocket map was made: the clocks drift apart afterwards, an empty pocket map runs at 12 ticks a timer, its source at 6). A
    ///     build that starts the pocket map paused reads `Paused/Superfast`.
    ///  2. A holds its map paused (speed 0, no resume watcher on A's map in this row) and makes another: `Paused/Paused` and the same clock.
    ///     A build that starts every pocket map at one fixed speed reads `Normal/Paused` here and fails.
    ///  3. B's map (its own start tick: a colony made at tick zero) runs and B makes one: `Superfast/Superfast` and the same clock; this is the
    ///     leg that sees the date: A's colony shares the world's start tick, so a pocket map that takes the world's start tick (the labyrinth's
    ///     long event, outside any map bracket) reads the same date on A's map and a different one on B's.
    /// Leg preconditions: the map was made (`pocket-count` 1, 2, 3). Both roles read every leg; the digests are compared the whole run.
    ///
    /// The plan's last claim, a pawn that moves into the pocket map keeps sane stamps, is the row `portal-stamp` (a harness debug action
    /// that despawns and spawns the pawn as `JobDriver_EnterPortal` does).
    private static ScenarioPlan Pocket(ScenarioOptions o)
    {
        var a = AFrame(o, RolesOf(o).AMap);
        var b = BFrame(o);
        var running = PocketRows.SpeedWord(o.Speed) + "/" + PocketRows.SpeedWord(o.Speed);
        // The plan's steps run in the order they are added: the kept read comes before the action at the same timer.
        foreach (var role in new[] { a, b })
            role.Add(At(PocketIdBefore, "expect-read", "next-map-id", "-", "*>idBefore"));
        // Two labyrinths a few timers apart: each removes itself at its own first map tick that is a multiple of 300, so one removal is
        // very likely not on the last tick of its timer's batch, where a build that ticks on would have no further tick to fail on.
        a.Add(At(PocketRemoveAt, "devaction", PocketLabel, PocketDef));
        a.Add(At(PocketRemoveAgainAt, "devaction", PocketLabel, PocketDef));
        foreach (var role in new[] { a, b })
        {
            // The id counter never falls: a map was made even though it is gone again (pocket-count 0 alone cannot tell).
            role.Add(At(PocketRemovedRead, "expect-read", "next-map-id", "-", ">$idBefore"));
            role.Add(At(PocketRemovedRead, "expect-read", "pocket-count", "-", "0"));
        }
        a.Add(At(PocketFirstAt, "devaction", PocketLabel, PocketStayDef));
        foreach (var (role, own) in new[] { (a, "$aMap"), (b, "$bMap") })
        {
            role.Add(At(PocketViewFirst, "view-map", own));
            role.Add(At(PocketFirstRead, "precondition", "pocket-count", "-", "1", "first-pocket-made", DlcChecks.LegScope));
            role.Add(At(PocketFirstRead, "expect-read", "pocket-speed", "-", running));
            role.Add(At(PocketFirstRead, "expect-read", "pocket-clock", "-", PocketRows.Same));
        }

        a.Add(At(PocketPauseAt, "speed", "0", "$aMap"));
        a.Add(At(PocketSecondAt, "devaction", PocketLabel, PocketStayDef));
        foreach (var (role, own) in new[] { (a, "$aMap"), (b, "$bMap") })
        {
            role.Add(At(PocketViewSecond, "view-map", own));
            role.Add(At(PocketSecondRead, "precondition", "pocket-count", "-", "2", "second-pocket-made", DlcChecks.LegScope));
            role.Add(At(PocketSecondRead, "expect-read", "pocket-speed", "-", "Paused/Paused"));
            role.Add(At(PocketSecondRead, "expect-read", "pocket-clock", "-", PocketRows.Same));
        }

        a.Add(At(PocketResumeAt, "speed", Num(o.Speed), "$aMap"));
        b.Add(At(PocketThirdAt, "devaction", PocketLabel, PocketStayDef));
        foreach (var (role, own) in new[] { (a, "$aMap"), (b, "$bMap") })
        {
            role.Add(At(PocketViewThird, "view-map", own));
            role.Add(At(PocketThirdRead, "precondition", "pocket-count", "-", "3", "third-pocket-made", DlcChecks.LegScope));
            role.Add(At(PocketThirdRead, "expect-read", "pocket-speed", "-", running));
            role.Add(At(PocketThirdRead, "expect-read", "pocket-clock", "-", PocketRows.Same));
        }

        // `unknown`: the debug Undercave's cave exit logs vanilla's `Pocket map exit could not find map portal to connect to` once per map
        // (known-errors.txt); every other error, leg 0's TempTerrainManager NullReferenceException among them, still fails the row.
        End(a, o.Ticks, unknownOnly: true);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b);
    }
    // ---- a pawn that moves from one map to another with no world in between (portal-stamp) ----

    /// The length of portal-stamp and the timers (of play, relative to the seed's start) of its steps. The pocket map is made at +0 and
    /// runs apart from A's map (nobody awake in it, so async time runs it at 12 ticks a timer against A's 6: dlc-pocket read 3,534 after
    /// about 590 timers); at +2,400 the gap is read (and must be at least PortalStampRows.MinGap, the leg precondition `clocks-apart`).
    public const int PortalStampTicks = 9000, PortalMakeAt = ActAt, PortalViewAt = ActAt + 300, PortalGapRead = ActAt + 2400,
        PortalStampAt = ActAt + 2500, PortalMoveAt = ActAt + 2800, PortalMoveRead = ActAt + 3100, PortalMoveReadAgain = ActAt + 3700;

    /// portal-stamp (v0.1.3, the stamp rebase of a direct map to map move): with async time every map has its own clock, and a pawn that
    /// leaves a map and spawns on another one with no world in between (a portal: `JobDriver_EnterPortal` despawns and spawns; a skip; the
    /// gravship) must carry its tick stamps over to the new clock, as a pawn that passes through the world does (`TimestampFixer`).
    /// A makes an Undercave pocket map from its colony map (the debug action of dlc-pocket); the pocket map runs apart from A's map. At
    /// +2,400 both roles hold the leg preconditions `pocket-made` (`pocket-count 1`) and `clocks-apart` (`portal-gap $aMap >=2000`: a
    /// gap too small to tell a rebase from none ends the row `inconclusive`). A then sends two harness debug actions, as synced commands
    /// that every PC runs: `harnessportalstamp` sets `canSleepTick` of A's first colonist (the lowest thing id on A's home map) 100,000
    /// ticks ahead of A's map clock, and `harnessportalmove` despawns that pawn and spawns it on the pocket map. Inside the command the
    /// action takes the stamp's distance from the pawn's map clock before the despawn and after the spawn. Both roles read `portal-move`:
    /// `kept` when the two distances are equal (the stamp was rebased to the pocket map's clock) and `off-by=<shift>,gap=<gap>` when
    /// they are not. They read it again 600 timers later (the answer is a stored one, so a later read cannot move it) and record
    /// `portal-raw` with `*`, so the verdict compares the numbers each PC saw. The digests are compared the whole run.
    ///
    /// A build without the rebase on a direct move (int/v0.1.3 without the fix) reads `off-by=-<gap>,gap=<gap>` on both roles: the
    /// stamp stays on A's clock, the pocket map's clock is ahead by the gap, so the stamp sits that far nearer to now. Nothing desyncs
    /// (every PC does the same), so only the check fails, with the gap in its text.
    ///
    /// Preconditions: the pocket map exists, the gap is large enough, the move was made (`pawn-moved`: a missing pawn or pocket map ends
    /// it `inconclusive`; the check reads `none` then and fails too, as in dlc-pocket). The `unknown` end check allows vanilla's line for
    /// the debug Undercave's cave exit (known-errors.txt).
    private static ScenarioPlan PortalStamp(ScenarioOptions o)
    {
        var a = AFrame(o, RolesOf(o).AMap);
        var b = BFrame(o);
        a.Add(At(PortalMakeAt, "devaction", PocketLabel, PocketStayDef));
        foreach (var (role, own) in new[] { (a, "$aMap"), (b, "$bMap") })
            role.Add(At(PortalViewAt, "view-map", own));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(PortalGapRead, "precondition", "pocket-count", "-", "1", "pocket-made", DlcChecks.LegScope));
            role.Add(At(PortalGapRead, "precondition", "portal-gap", "$aMap", ">=" + Num(PortalStampRows.MinGap), "clocks-apart", DlcChecks.LegScope));
        }

        a.Add(At(PortalStampAt, "devaction", PortalStampLabel));
        a.Add(At(PortalMoveAt, "devaction", PortalMoveLabel));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(PortalMoveRead, "precondition", "portal-move", "-", DlcChecks.DiffersPrefix + "none", "pawn-moved", DlcChecks.LegScope));
            role.Add(At(PortalMoveRead, "expect-read", "portal-move", "-", PortalStampRows.Kept));
            role.Add(At(PortalMoveRead, "expect-read", "portal-raw", "-", DlcChecks.AnyValue));
            role.Add(At(PortalMoveReadAgain, "expect-read", "portal-move", "-", PortalStampRows.Kept));
        }

        End(a, o.Ticks, unknownOnly: true);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b);
    }
    // ---- the growth vat (R-BIO-VAT) ----

    /// The length of dlc-bio-vat and the timers (of play, relative to the seed's start) of its steps.
    public const int VatTicks = 9000, VatResearchAt = ActAt, VatBuildAt = ActAt + 300, VatPowerAt = ActAt + 400, VatBindAt = ActAt + 600, VatBuiltRead = ActAt + 900,
        VatEnterAt = ActAt + 1000, VatEnteredRead = ActAt + 1900, VatAdvanceFirst = ActAt + 2000, VatAdvanceSecond = ActAt + 2300,
        VatAdvanceThird = ActAt + 2600, VatSessionRead = ActAt + 3200, VatSessionAgain = ActAt + 3800;

    /// dlc-bio-vat (R-BIO-VAT, plan tasks V1 to V3): a child in a growth vat has no position on the map (its Map is null, its MapHeld is the
    /// map), so the growth moment session must read the pawn's MapHeld (the v0.1.0 fix, `52d6104b`; the unit test pins it by reflection).
    /// The row proves it with a real vat and the seed's child. A (god mode, all research) builds a growth vat and a vanometric power cell
    /// (`build-free` puts both at the first free cells from the map's centre, in reach of each other and of the seed's power net: unverified),
    /// both roles bind the vat, and A has the child enter it (`vat-enter`: the synced `SelectPawn`, the pawn walks in). A clicks the vat's debug
    /// gizmo `DEV: Advance 1 year` three times (`gizmo-click-soft year`, 300 timers apart): three years from a child of nine to twelve cross one
    /// growth birthday (10) and from ten to thirteen cross 13, so a growth moment letter comes whatever the child's age; the plan's one click
    /// may cross none (unverified). Both roles then check `growth-session $child $entered` at +1,200 and +1,800 timers after the last click,
    /// where `$entered` is `vat-occupied` kept once the child was in the vat (1 or 0): a child that never entered expects no session, and
    /// the leg preconditions say why. The plan's reads of `growth-option` (A 1, B 0) are the owner rule of R-BIO2 and not the vat's, and are
    /// left to that row.
    ///
    /// Leg preconditions: the vat was built, powered, empty, the child went in, the click was possible. A vat that cannot take the child
    /// ends the row `inconclusive`. A session that the 52d6104b fix is for reads 0 on a build that reads the pawn's Map.
    private static ScenarioPlan Vat(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(VatResearchAt, "god-mode", "on"));
        a.Add(At(VatResearchAt, "devaction", "finishallresearch"));
        a.Add(At(VatBuildAt, "build-free", "$aMap", "GrowthVat", "-"));
        // A build is a synced command: the cell the first step chose is taken only after that command has run, so the second step waits
        // (rig round 6: both stood at 58,60 in one timer and the power cell's placement wiped the vat)
        a.Add(At(VatPowerAt, "build-free", "$aMap", "VanometricPowerCell", "-"));
        foreach (var role in new[] { a, b })
            role.Add(At(VatBindAt, "bind-thing", "vat", "GrowthVat", "$aMap", "newest"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(VatBuiltRead, "precondition", "vat-state", "$vat", "!none", "vat-built", DlcChecks.LegScope));
            role.Add(At(VatBuiltRead, "precondition", "vat-state", "$vat", "!unpowered", "vat-powered", DlcChecks.LegScope));
            role.Add(At(VatBuiltRead, "precondition", "vat-state", "$vat", "empty", "vat-empty", DlcChecks.LegScope));
        }

        a.Add(At(VatEnterAt, "vat-enter", "$child", "$vat"));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(VatEnteredRead, "expect-read", "vat-occupied", "$vat", "*>entered"));
            role.Add(At(VatEnteredRead, "precondition", "vat-state", "$vat", "occupied:$child", "child-in-vat", DlcChecks.LegScope));
        }

        foreach (var at in new[] { VatAdvanceFirst, VatAdvanceSecond, VatAdvanceThird })
            a.Add(At(at, "gizmo-click-soft", "$vat", "year"));
        foreach (var role in new[] { a, b })
            foreach (var at in new[] { VatSessionRead, VatSessionAgain })
                role.Add(At(at, "expect-read", "growth-session", "$child", "$entered"));
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- the quest generation context (v0.1.3 quests for the owning colony, plan-quest-owner C4) ----

    /// The roots of dlc-qctx2: the parent is the root the hand-off rows use (A makes it on its own map, an open offer that A owns), the child is
    /// a root of the sweep that the debug generator makes with a `points` slate only (it generated in every sweep run).
    public const string QctxParent = "PollutionDump", QctxChild = "TradeRequest", QctxParentPoints = "500points";

    /// The length of dlc-qctx2 and the timers (of play, relative to the seed's start) of its steps: both roles store the roots first (the debug action runs on every PC, and only the PC that sends knows them from its own step; storing needs
    /// no parent), A makes the parent, both read that it exists, A sends, both read.
    public const int QctxTwoTicks = 8000, QctxGenerateAt = ActAt, QctxParentRead = ActAt + 300, QctxStoreAt = ActAt,
        QctxSendAt = ActAt + 500, QctxChildRead = ActAt + 1300, QctxChildReadAgain = ActAt + 2500;

    /// dlc-qctx2 (R-QCTX2, Task C2 of the quest owner plan): a quest that another quest starts, generated while the spectator is the faction in
    /// force, is generated for the parent's colony and owned by it. The debug action `harnessspectatorsubquest` (the verb `quest-subquest`) opens
    /// the spectator's context in the command, sets the parent through the scope helper the part patches use and generates the child with the
    /// debug generator's own entry point; it does not run the part patches (their wiring tests do). Both roles read the owner of the child and
    /// the faction in force at its generation (the recorder), both A's. Leg preconditions: the parent exists, the child exists (a root that the
    /// game refused ends the run `inconclusive`, never a pass). On the control (QuestGenContext off) the generation faction reads the
    /// spectator's id; the owner may still read A when the child names a map of A's, so the faction read is the one that is red.
    private static ScenarioPlan QctxTwo(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        // The plan cursor runs the steps in order, so each role lists them by timer. Both store the roots before A makes the parent.
        a.Add(At(QctxStoreAt, "quest-subquest", QctxParent, QctxChild));
        b.Add(At(QctxStoreAt, "quest-subquest", QctxParent, QctxChild));
        a.Add(At(QctxGenerateAt, "quest-generate", QctxParent, QctxParentPoints));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(QctxParentRead, "precondition", "quests", QctxParent, ">=1", "parent-made", DlcChecks.LegScope));
            if (role == a)
                a.Add(At(QctxSendAt, "quest-subquest", QctxParent, QctxChild, "send"));
            role.Add(At(QctxChildRead, "precondition", "quests", QctxChild, ">=1", "child-made", DlcChecks.LegScope));
            foreach (var at in new[] { QctxChildRead, QctxChildReadAgain })
            {
                role.Add(At(at, "expect-read", "quest-owner", QctxChild, "$aFaction"));
                role.Add(At(at, "expect-read", "quest-gen-faction", QctxChild, "$aFaction"));
                role.Add(At(at, "expect-read", "quest-gen-mode", QctxChild, "cmd"));
            }
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    /// The length of dlc-qctx3 and the timers of play of its join point and its reads (B's rejoin waits for the rig's signal that the join point completed). 160,000 timers on dlc-day6, as dlc-qctx1.
    public const int QctxThreeTicks = 160000, QctxBeforeJoin = 79000, QctxJoinPointAt = 80000, QctxAfterJoin = 84000,
        QctxEndReadBefore = 400;

    /// dlc-qctx3 (the world tick after Tasks C2 and C3, which change the simulation of every colony's storyteller turn): the same run as
    /// dlc-qctx1 on dlc-day6, with a console join point and B's rejoin in the middle. Both roles read before the join, after it and at the
    /// end that no quest of a storyteller turn was made under the spectator; at the end the precondition says the storyteller made a quest
    /// at all (a run in which none did looked at nothing: `inconclusive`). The digests of the whole run are compared as for every row, which
    /// is the check that the CanRun reset of C3 and the context of C2 did not make the PCs diverge. The raw counts are not compared; the end
    /// checks read only 0 and at least 1.
    private static ScenarioPlan QctxThree(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        var end = o.Ticks - QctxEndReadBefore;
        // The plan cursor runs the steps in order, so each role lists them by timer.
        foreach (var role in new[] { a, b })
        {
            role.Add(At(QctxBeforeJoin, "expect-read", "quest-gen-story-spectator", "-", "0"));
            if (role == b)
            {
                // B reloads from the console join point only once the rig saw it complete (rig round 7: the join point went out 145
                // timers late and takes longer than the 100 timers the old step allowed, B was served the old base save and replayed
                // about 90,000 ticks without a beat, which the 60 s hang rule ended). The step sits on the rig's signal; the
                // cursor is sequential, so every later step waits behind it, and a join point that never completes ends the run
                // on a plan timeout, not on a pass.
                b.Add(Event(JoinOrderCheck.DoneSignal, "rejoin"));
                b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
            }

            role.Add(At(QctxAfterJoin, "expect-read", "quest-gen-story-spectator", "-", "0"));
            role.Add(At(end, "expect-read", "quest-gen-story-spectator", "-", "0"));
            role.Add(At(end, "precondition", "quest-gen-story", "-", ">=1", "storyteller-made-a-quest"));
        }

        End(a, o.Ticks, unknownOnly: true);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(QctxJoinPointAt, "joinpoint")]) with { JoinPointBeforeRejoin = true };
    }

    // ---- Royalty's opening quests once per colony (v0.1.3 quest owner plan, Stage 2, task O4) ----

    /// The Royalty opening quests' incident defs and quest roots. The incident def is what the once-only record names; the root is what the
    /// quests read (`expect-quest`).
    public const string RoyWimpIncident = "GiveQuest_Intro_Wimp", RoyDeserterIncident = "GiveQuest_Intro_Deserter",
        RoyWimpRoot = "Intro_Wimp", RoyDeserterRoot = "Intro_Deserter";

    /// The map clocks the row writes, in ticks: day 8.5 (past the noble's day 8), day 25.5 (before the deserter's day 26) and day 26.5.
    public const string RoyDay85 = "510000", RoyDay255 = "1530000", RoyDay265 = "1590000";

    /// The timers (of play, relative to the seed's start) of the row's steps. A storyteller interval is 1,000 ticks, so every wait for a
    /// firing is 2,000 timers or more, and a wait for a non-firing 1,000 or more (it holds an interval too). Both roles store a clock first
    /// (the debug action runs on every PC and takes its value from the PC); each colony sends its own. The deserter's clock of A is written
    /// 3,000 timers before B's, so the two quests are made in different intervals and A's is read alone first.
    public const int RoyStoreWimp = ActAt + 200, RoySendWimp = RoyStoreWimp + 100, RoyReadWimp = RoySendWimp + 2600,
        RoyAddColonist = RoyReadWimp + 200, RoyReadWimpB = RoyAddColonist + 2600,
        RoyStoreNotYet = RoyReadWimpB + 200, RoySendNotYet = RoyStoreNotYet + 100, RoyReadNotYet = RoySendNotYet + 1400,
        RoyStoreDeserter = RoyReadNotYet + 200, RoySendDeserterA = RoyStoreDeserter + 100, RoyReadA = RoySendDeserterA + 2600,
        RoySendDeserterB = RoyReadA + 200, RoyReadB = RoySendDeserterB + 2600, RoyReadLate = RoyReadB + 3200,
        RoyIntroTicks = RoyReadLate + 1800;

    /// dlc-roy-intro (R-ROY-INTRO, task O4): Royalty's two opening quests are offered once to every colony, on that colony's own days.
    /// Seed check (the run is `inconclusive`, never a pass, when it fails): Royalty is loaded (the record reads `0`, not `none`, for the
    /// deserter), A has at least three free colonists and B exactly two. At +3,800 both roles store day 8.5 and at +3,900 both colonies
    /// write it to their home map: A (three colonists) is offered the noble, B (two) is not. B then makes a third colonist (`add-colonist`)
    /// and is offered its own noble within two intervals; A still has exactly one. Both write day 25.5: no deserter anywhere. Both store day
    /// 26.5, A writes it: A has the deserter, made for A (the recorder reads A's id), B has none; then B writes it: each colony owns exactly
    /// one. At the end still one of each. The digests of both PCs are compared as for every row. Unproven until a rig run: the seed check,
    /// the roots `Intro_Wimp` and `Intro_Deserter` (the incident defs' quest scripts, not read from the game here), and that a map clock
    /// jump of 17 days leaves the rest of the row's checks alone.
    private static ScenarioPlan RoyIntro(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        // The plan cursor runs the steps in order, so every role lists them by timer.
        foreach (var role in new[] { a, b })
        {
            var isA = role == a;
            role.Add(At(ActAt, "precondition", "once-fired", "$aFaction:" + RoyDeserterIncident, "0", "royalty-active"));
            role.Add(At(ActAt, "precondition", "free-colonists", "$aFaction", ">=3", "a-has-three"));
            role.Add(At(ActAt, "precondition", "free-colonists", "$bFaction", "2", "b-has-two"));
            // Both comps skip an extreme biome and the quests need the Empire not to be hostile: a seed that fails these is no test.
            role.Add(At(ActAt, "precondition", "home-extreme", "$aFaction", "0", "a-biome-not-extreme"));
            role.Add(At(ActAt, "precondition", "home-extreme", "$bFaction", "0", "b-biome-not-extreme"));
            role.Add(At(ActAt, "precondition", "empire-hostile", "$aFaction", "0", "empire-not-hostile-to-a"));
            role.Add(At(ActAt, "precondition", "empire-hostile", "$bFaction", "0", "empire-not-hostile-to-b"));
            role.Add(At(ActAt, "precondition", "empire-favor", "-", "1", "empire-gives-favor"));
            role.Add(At(ActAt, "precondition", "title-holders", "$aFaction", "0", "a-no-title"));
            role.Add(At(ActAt, "precondition", "title-holders", "$bFaction", "0", "b-no-title"));
            role.Add(At(ActAt, "expect-read", "once-fired", "$aFaction:" + RoyWimpIncident, "0"));
            role.Add(At(ActAt, "expect-read", "once-fired", "$bFaction:" + RoyWimpIncident, "0"));

            // Day 8.5: A has three colonists and is offered the noble, B has two and is not.
            role.Add(At(RoyStoreWimp, "set-map-ticks", RoyDay85));
            role.Add(At(RoySendWimp, "set-map-ticks", RoyDay85, "send"));
            role.Add(At(RoySendWimp + 300, "precondition", "home-age", "$aFaction", ">=" + RoyDay85, "clocks-wimp", DlcChecks.LegScope));
            role.Add(At(RoySendWimp + 300, "precondition", "home-age", "$bFaction", ">=" + RoyDay85, "clocks-wimp-b", DlcChecks.LegScope));
            role.Add(At(RoyReadWimp, "expect-quest", RoyWimpRoot, "$aFaction", "1", "1"));
            role.Add(At(RoyReadWimp, "expect-quest", RoyWimpRoot, "$bFaction", "0", "0"));
            role.Add(At(RoyReadWimp, "expect-read", "once-fired", "$aFaction:" + RoyWimpIncident, "1"));
            role.Add(At(RoyReadWimp, "expect-read", "once-fired", "$bFaction:" + RoyWimpIncident, "0"));

            // B's third colonist: its own noble within two intervals, A still exactly one.
            if (!isA)
                role.Add(At(RoyAddColonist, "add-colonist"));
            role.Add(At(RoyAddColonist + 400, "precondition", "free-colonists", "$bFaction", ">=3", "b-got-third", DlcChecks.LegScope));
            role.Add(At(RoyReadWimpB, "expect-quest", RoyWimpRoot, "$bFaction", "1", "1"));
            role.Add(At(RoyReadWimpB, "expect-quest", RoyWimpRoot, "$aFaction", "1", "1"));
            role.Add(At(RoyReadWimpB, "expect-read", "once-fired", "$bFaction:" + RoyWimpIncident, "1"));

            // Day 25.5: not yet.
            role.Add(At(RoyStoreNotYet, "set-map-ticks", RoyDay255));
            role.Add(At(RoySendNotYet, "set-map-ticks", RoyDay255, "send"));
            role.Add(At(RoySendNotYet + 300, "precondition", "home-age", "$aFaction", ">=" + RoyDay255, "clocks-not-yet", DlcChecks.LegScope));
            role.Add(At(RoySendNotYet + 300, "precondition", "home-age", "$bFaction", ">=" + RoyDay255, "clocks-not-yet-b", DlcChecks.LegScope));
            role.Add(At(RoyReadNotYet, "expect-quest", RoyDeserterRoot, "any", "0", "0"));
            role.Add(At(RoyReadNotYet, "expect-read", "once-fired", "$aFaction:" + RoyDeserterIncident, "0"));
            role.Add(At(RoyReadNotYet, "expect-read", "once-fired", "$bFaction:" + RoyDeserterIncident, "0"));

            // Day 26.5 of A only, then of B.
            role.Add(At(RoyStoreDeserter, "set-map-ticks", RoyDay265));
            if (isA)
                role.Add(At(RoySendDeserterA, "set-map-ticks", RoyDay265, "send"));
            role.Add(At(RoySendDeserterA + 300, "precondition", "home-age", "$aFaction", ">=" + RoyDay265, "clock-a", DlcChecks.LegScope));
            role.Add(At(RoyReadA, "expect-quest", RoyDeserterRoot, "$aFaction", "1", "1"));
            role.Add(At(RoyReadA, "expect-quest", RoyDeserterRoot, "$bFaction", "0", "0"));
            role.Add(At(RoyReadA, "expect-read", "once-fired", "$aFaction:" + RoyDeserterIncident, "1"));
            role.Add(At(RoyReadA, "expect-read", "once-fired", "$bFaction:" + RoyDeserterIncident, "0"));
            role.Add(At(RoyReadA, "expect-read", "quest-gen-faction", RoyDeserterRoot, "$aFaction"));
            role.Add(At(RoyReadA, "expect-read", "quest-gen-mode", RoyDeserterRoot, "story-world"));
            if (!isA)
                role.Add(At(RoySendDeserterB, "set-map-ticks", RoyDay265, "send"));
            role.Add(At(RoySendDeserterB + 300, "precondition", "home-age", "$bFaction", ">=" + RoyDay265, "clock-b", DlcChecks.LegScope));
            role.Add(At(RoyReadB, "expect-quest", RoyDeserterRoot, "$aFaction", "1", "1"));
            role.Add(At(RoyReadB, "expect-quest", RoyDeserterRoot, "$bFaction", "1", "1"));
            role.Add(At(RoyReadB, "expect-read", "once-fired", "$bFaction:" + RoyDeserterIncident, "1"));
            role.Add(At(RoyReadB, "expect-read", "quest-gen-faction", RoyDeserterRoot, "$bFaction"));
            role.Add(At(RoyReadB, "expect-read", "quest-gen-story-spectator", "-", "0"));

            // Later: still one of each, nothing offered twice.
            foreach (var colony in new[] { "$aFaction", "$bFaction" })
            {
                role.Add(At(RoyReadLate, "expect-quest", RoyDeserterRoot, colony, "1", "1"));
                role.Add(At(RoyReadLate, "expect-quest", RoyWimpRoot, colony, "1", "1"));
            }
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- the rare quest cooldowns of a colony (v0.1.3 quests for a colony, Stage 3, task T6) ----

    /// The script the cooldown rows use (Biotech, minRefireDays 200, rootMinPoints 300), its points, the epic script of dlc-qcd4 (Ideology),
    /// and the seed of dlc-qcd3, a world saved by a 0.1.2 release build with a SanguophageShip quest made shortly before the save (the lead
    /// makes it; until it exists the row cannot run and the unit tests of the repair step carry the rule).
    public const string QcdRoot = "SanguophageShip", QcdPoints = "500points", QcdEpicRoot = "RelicHunt", QcdOldSeed = "dlc-two-colony-qcd-old", UpgradeQuestSeed = "two-colony-012q";

    /// The timers (of play, relative to the seed's start) of the cooldown rows: A generates at ActAt and both read 400 timers later; B
    /// generates at +900 and both read at +1,500. dlc-qcd2 makes its console join point at +1,900 and B rejoins on the rig's signal; the reads
    /// after the rejoin are 4,000 timers after the join point. The old world row and the epic row read once, 400 timers in.
    public const int QcdBaselineAt = ActAt - 100, QcdGenerateAt = ActAt, QcdReadA = ActAt + 400, QcdGenerateB = ActAt + 900, QcdReadB = ActAt + 1500,
        QcdJoinPointAt = ActAt + 1900, QcdAfterJoin = QcdJoinPointAt + 4000, QcdOldReadAt = ActAt + 400,
        QcdOneTicks = QcdReadB + 1800, QcdJoinTicks = QcdAfterJoin + 1800,
        QcdOldTicks = QcdOldReadAt + 1800, QcdEpicTicks = QcdOldReadAt + 1800;

    /// dlc-qcd1 (R-QCD1) and dlc-qcd2 (R-QCD2, the same with a join point): A generates a SanguophageShip
    /// quest (`quest-generate`, a debug action of A's colony on A's map). Before it, both roles read B's weight of the script as `positive`
    /// (the run precondition `weight-baseline`): SanguophageShip has no earliest day and needs 300 points (the row asks for 500, a child of the debug node), so a
    /// zero there means some other term of the weight is off on the seed, and the run ends `inconclusive`, not a false fail. The premise
    /// that the shared gate blocked B before the change is carried by the control of R-QCD1 (the tree with T3 reverted), not by a row of
    /// its own (a row that reads `zero` for B cannot build on the head before Stage 3 and fails on the shipped head). R-QCD1 reads A's owner, A's cooldown above zero, B's `0`, A's weight `zero`
    /// and B's `positive`; then B generates its own quest of the root, and both read B's cooldown above zero, A's cooldown unchanged
    /// (within one day of the kept reading) and both weights `zero`. R-QCD2 repeats R-QCD1 and makes a console join point and B's rejoin
    /// from it, then reads the cooldowns and weights again: the stamps ride in the world comp, so the cooldowns survive the join point.
    /// A root that the game refuses to generate on the seed (or a points label the debug node lacks) ends the run `inconclusive` through the run
    /// precondition `root-made`: the quest-generate steps are debug actions, so a quest that is not there is the rig's, not the product's, and
    /// the checks that rest on it must not decide (a `leg` precondition left them to, and round 9 read `fail check`).
    private static ScenarioPlan QcdGenerate(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        var join = o.Scenario == QcdJoinRow;
        // The plan cursor runs the steps in order, so every role lists them by timer.
        foreach (var role in new[] { a, b })
            role.Add(At(QcdBaselineAt, "precondition", "quest-weight", "$bFaction:" + QcdRoot, "positive", "weight-baseline"));
        a.Add(At(QcdGenerateAt, "quest-generate", QcdRoot, QcdPoints));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(QcdReadA, "precondition", "quests", QcdRoot, ">=1", "root-made"));
            role.Add(At(QcdReadA, "expect-read", "quest-owner", QcdRoot, "$aFaction"));
            role.Add(At(QcdReadA, "expect-read", "quest-cooldown", "$aFaction:" + QcdRoot, ">0"));
            role.Add(At(QcdReadA, "expect-read", "quest-cooldown", "$aFaction:" + QcdRoot, "*>aLeft"));
            role.Add(At(QcdReadA, "expect-read", "quest-cooldown", "$bFaction:" + QcdRoot, "0"));
            role.Add(At(QcdReadA, "expect-read", "quest-weight", "$aFaction:" + QcdRoot, "zero"));
            role.Add(At(QcdReadA, "expect-read", "quest-weight", "$bFaction:" + QcdRoot, "positive"));
            if (role == b)
                b.Add(At(QcdGenerateB, "quest-generate", QcdRoot, QcdPoints));
            role.Add(At(QcdReadB, "precondition", "quests", QcdRoot, ">=2", "b-root-made"));
            role.Add(At(QcdReadB, "expect-read", "quest-owner", QcdRoot, "$bFaction"));
            role.Add(At(QcdReadB, "expect-read", "quest-cooldown", "$bFaction:" + QcdRoot, ">0"));
            role.Add(At(QcdReadB, "expect-read", "quest-cooldown", "$aFaction:" + QcdRoot, "~$aLeft/1"));
            role.Add(At(QcdReadB, "expect-read", "quest-weight", "$bFaction:" + QcdRoot, "zero"));
            role.Add(At(QcdReadB, "expect-read", "quest-weight", "$aFaction:" + QcdRoot, "zero"));
            if (!join)
                continue;

            if (role == b)
            {
                // B reloads from the console join point only once the rig saw it complete (as dlc-qctx3 does).
                b.Add(Event(JoinOrderCheck.DoneSignal, "rejoin"));
                b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
            }

            role.Add(At(QcdAfterJoin, "expect-read", "quest-cooldown", "$aFaction:" + QcdRoot, ">0"));
            role.Add(At(QcdAfterJoin, "expect-read", "quest-cooldown", "$bFaction:" + QcdRoot, ">0"));
            role.Add(At(QcdAfterJoin, "expect-read", "quest-cooldown", "$aFaction:" + QcdRoot, "~$aLeft/1"));
            role.Add(At(QcdAfterJoin, "expect-read", "quest-weight", "$aFaction:" + QcdRoot, "zero"));
            role.Add(At(QcdAfterJoin, "expect-read", "quest-weight", "$bFaction:" + QcdRoot, "zero"));
        }

        if (!join)
        {
            End(a, o.Ticks);
            End(b, o.Ticks);
            return Finish(o, a, b);
        }

        End(a, o.Ticks, unknownOnly: true);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(QcdJoinPointAt, "joinpoint")]) with { JoinPointBeforeRejoin = true };
    }

    /// dlc-qcd3 (R-QCD3, the old world): the seed is a world saved by a 0.1.2 release build with a SanguophageShip quest made shortly
    /// before the save, so the load runs step 4 of the old world repair. Both roles read that the old quest exists (a seed without it ends
    /// the run `inconclusive`), that both colonies hold a stamp for it (not `none`), that the two stamps are equal, and that the weight of
    /// the script is `zero` for both: each colony inherited the old shared gate. The row sends nothing.
    private static ScenarioPlan QcdOld(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
        {
            role.Add(At(QcdOldReadAt, "precondition", "quests", QcdRoot, ">=1", "old-quest-present"));
            role.Add(At(QcdOldReadAt, "expect-read", "colony-stamp", "$aFaction:quest:" + QcdRoot, "!none"));
            role.Add(At(QcdOldReadAt, "expect-read", "colony-stamp", "$bFaction:quest:" + QcdRoot, "!none"));
            role.Add(At(QcdOldReadAt, "expect-read", "colony-stamp", "$aFaction:quest:" + QcdRoot, "*>oldStamp"));
            role.Add(At(QcdOldReadAt, "expect-read", "colony-stamp", "$bFaction:quest:" + QcdRoot, "$oldStamp"));
            role.Add(At(QcdOldReadAt, "expect-read", "quest-weight", "$aFaction:" + QcdRoot, "zero"));
            role.Add(At(QcdOldReadAt, "expect-read", "quest-weight", "$bFaction:" + QcdRoot, "zero"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    /// dlc-qcd4 (R-QCD4, the epic gate): A generates a RelicHunt quest (Ideology). Both roles read the colony view of the gate:
    /// `epic-open` is 1 for A and 0 for B. The rig cannot fire the comp (it needs 30 days of settlement and a 40 day cycle), so the row
    /// proves the colony view, not the transpiler; the transpiler is proved by the wiring and stub IL tests of the epic gate.
    private static ScenarioPlan QcdEpic(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(QcdGenerateAt, "quest-generate", QcdEpicRoot, QcdPoints));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(QcdOldReadAt, "precondition", "quests", QcdEpicRoot, ">=1", "relic-made"));
            role.Add(At(QcdOldReadAt, "expect-read", "epic-open", "$aFaction", "1"));
            role.Add(At(QcdOldReadAt, "expect-read", "epic-open", "$bFaction", "0"));
        }

        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- the incident target of a synced debug command (v0.1.3, DebugIncidentTargetPatch) ----

    /// The length of the dlc-debug-target rows, and the timers (of play, relative to the seed's start) of B's view change, A's
    /// command and the reads: B takes its view 600 timers before the command, the reads come 600 timers after it.
    public const int DebugTargetTicks = 6000, DebugTargetViewAt = ActAt - 600, DebugTargetSendAt = ActAt, DebugTargetReadAt = ActAt + 600;

    /// The map incident of dlc-debug-target: it sends a letter and spawns a trade caravan on the map ("traders" reads it), and
    /// the row of the trade session already sends it with the same devaction.
    public const string DebugTargetIncident = "TraderCaravanArrival";

    /// dlc-debug-target (R-DBGT1) and dlc-debug-target-world (R-DBGT2): a synced "Do incident" fires at the target of the command (its
    /// map), not at the target of the PC that runs it. Vanilla's GetTarget reads the executing PC's view, so a PC that was in the world
    /// view, or had no map (a joiner), fired the incident at the world, where it did nothing, and the PCs diverged (R-MONO3 rig B).
    /// A views its own map and sends `devaction doincident TraderCaravanArrival`; B first takes the view that used to fire it at the
    /// world: no current map in the world view (`world-view nomap`, the joiner's view) or the world view over its own map
    /// (`world-view on`). Both roles read one trader on A's map after the command. The wrong product leaves B without the caravan and
    /// the letter: the read fails on B, and the digests differ from the command's timer (map 0's things and random state).
    private static ScenarioPlan DebugTarget(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        b.Add(At(DebugTargetViewAt, "world-view", o.Scenario == DebugTargetRow ? "nomap" : "on"));
        a.Add(At(DebugTargetSendAt, "devaction", "doincident", DebugTargetIncident));
        Both(a, b, DebugTargetReadAt, "traders", "$aMap", "1");
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- the map of a debug action that reads the sender's current map (v0.1.3, DebugCommandScopePolicy) ----

    /// The length of dlc-debug-global, and the timers (of play) of A's view change, A's click and the reads.
    public const int DebugGlobalTicks = 6000, DebugGlobalViewAt = ActAt - 600, DebugGlobalSendAt = ActAt, DebugGlobalReadAt = ActAt + 600;

    /// The map-scoped condition the row adds and the duration child of the debug tree: "Permanent" (normalized `permanent`). A timed
    /// child would end before the read: the 1 hour Aurora is 2,500 map ticks, and rig round 8 read it 600 timers after the click at
    /// 6 map ticks a timer (3,600 ticks; up to 15 a timer at Ultrafast). A permanent condition is the same on both roles and outlasts the run.
    public const string DebugGlobalCondition = "Aurora", DebugGlobalDuration = "permanent";

    /// dlc-debug-global (R-DBGT3): a debug action that reads the sender's current map (here Add Game Condition) runs on the sender's
    /// map on every PC, also when the sender clicks it in the world view. The click used to be a global command, which sets no map
    /// index, so each PC added the condition to the map it viewed itself: B's own map, where the sender's map was meant. A views its
    /// own map in the world view (`world-view on`, which keeps the current map) and clicks `devaction addgamecondition... Aurora permanent
    /// ui` (the node's own Enter, so the mod's wrapper chooses the command); B views its own map. Both roles read the condition on A's
    /// map after the command and none on B's.
    private static ScenarioPlan DebugGlobal(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        a.Add(At(DebugGlobalViewAt, "world-view", "on"));
        a.Add(At(DebugGlobalSendAt, "devaction", "addgamecondition...", DebugGlobalCondition, DebugGlobalDuration, "ui"));
        Both(a, b, DebugGlobalReadAt, "map-condition", "$aMap:" + DebugGlobalCondition, "1");
        Both(a, b, DebugGlobalReadAt, "map-condition", "$bMap:" + DebugGlobalCondition, "0");
        End(a, o.Ticks);
        End(b, o.Ticks);
        return Finish(o, a, b);
    }

    // ---- the upgrade from a world saved by 0.1.2 (v0.1.3, the client side of the upgrade) ----

    /// The seed of upgrade-012 and what its recipe leaves in it (docs/harness.md, "The upgrade row"): a world a 0.1.2 build saved on
    /// two-colony-trade (the base seed of the 0.1.2 row qh-joinpoint), whose world default (the spectator's storyteller) is the economy
    /// seeds' own (Cassandra on Peaceful, classic mortars off). `derive-upgrade-seed` edits the save (UpgradeSeed): colony A, the game's own
    /// storyteller, is Cassandra on a Custom difficulty with five dials of its own and classic mortars on; colony B is Randy on Rough.
    /// The built-in difficulty defs' dials are the values below (Core Difficulties.xml of 1.6.4871).
    public const string UpgradeSeed = "two-colony-012", UpgradeDifficulty = EconSeedRules.DifficultyDefName,
        UpgradeStoryteller = EconSeedRules.StorytellerDefName, UpgradeBStoryteller = Multiplayer.Harness.UpgradeSeed.Storyteller,
        UpgradeBDifficulty = Multiplayer.Harness.UpgradeSeed.Difficulty, UpgradeADifficulty = Multiplayer.Harness.UpgradeSeed.CustomDifficultyDef,
        ChangedDifficulty = "Rough";

    /// Colony A's Custom dials as a reading prints them (DifficultyRig.FormatFloat), in the order of UpgradeSeed.CustomDials.
    public static readonly IReadOnlyList<(string Field, string Value)> UpgradeADials =
        Multiplayer.Harness.UpgradeSeed.CustomDials.Select(d => (d.Field, DifficultyRig.FormatFloat(d.Value))).ToList();

    /// The dials of colony A's Custom node that are Rough's values (the UI starts a Custom difficulty as a copy of Rough), as a reading prints them.
    public static readonly IReadOnlyList<(string Field, string Value)> UpgradeARough =
        Multiplayer.Harness.UpgradeSeed.RoughValues.Select(d => (d.Field, DifficultyRig.FormatFloat(d.Value))).ToList();

    /// The timers (of play, relative to the seed's start) of upgrade-012: the reads after the load, A's change, the reads after it, the console
    /// join point (as dlc-qcd2 makes it), and the reads 4,000 timers after it, when B has reloaded from it.
    public const int UpgradeReadAt = ActAt + 100, UpgradeChangeAt = ActAt + 300, UpgradeChangedAt = ActAt + 700,
        UpgradeJoinPointAt = ActAt + 1900, UpgradeAfterJoin = UpgradeJoinPointAt + 4000, UpgradeTicks = UpgradeAfterJoin + 1800;

    // The dials of Rough that the row reads, as a reading prints a float (the values the cd rows use). Colony A's are UpgradeADials.
    private const string RoughThreat = "1", RoughMood = "0", RoughCrop = "1";

    // Classic mortars of every colony after a load: off, the world default's value. A's saved Custom difficulty has them on.
    private const string MortarsAfterPin = "false";

    /// upgrade-012: a world that a 0.1.2 build saved loads on this build. Both roles read, 100 timers in, what the seed carries (run
    /// preconditions: the world default's difficulty, storyteller and classic mortars) and what the product kept: colony A on Cassandra and
    /// the Custom difficulty with the five dials the seed saved on top of Rough's values (study factor 1), colony B on Randy and Rough with Rough's (each colony keeps
    /// its own, none is reset to the world default), classic mortars of both colonies false (the world default's value: A's saved Custom difficulty
    /// has them on, so this is ColonyDifficulty.PinAfterLoad), no colony on cooldown, the mode free. A then changes its colony's
    /// difficulty (Rough), which must apply at once: a colony of an old world is on no cooldown, so no cooldown refusal. Then a console
    /// join point, B's rejoin from it (as dlc-qcd2: B reloads only once the rig saw the join point complete) and the same reads on both
    /// roles. The digests of the run cover the desync of the upgraded world. The server's faction list line (FactionListCheck, no forged
    /// move) says that a join point upload carried the list that Saved/factions.bin is written from; the file itself is not looked at. The
    /// row reads no quest: dlc-qcd3 reads the old quest's stamps on the seed that holds it.
    private static ScenarioPlan Upgrade(ScenarioOptions o)
    {
        var a = AFrame(o);
        var b = BFrame(o);
        foreach (var role in new[] { a, b })
        {
            // What the seed carries: a failed precondition ends the run inconclusive, whatever else the row read.
            role.Add(At(UpgradeReadAt, "precondition", "difficulty-def", "spectator", UpgradeDifficulty, "world-default-difficulty"));
            role.Add(At(UpgradeReadAt, "precondition", "storyteller-def", "spectator", UpgradeStoryteller, "world-default-storyteller"));
            role.Add(At(UpgradeReadAt, "precondition", "dial", "spectator:classicMortars", "false", "world-classic-off"));
            role.Add(At(UpgradeReadAt, "expect-read", "dial", "spectator:classicMortars", "*>wdMortars"));
            role.Add(At(UpgradeReadAt, "expect-read", "difficulty-mode", "-", "free"));
            UpgradeColonies(role, UpgradeReadAt, aCustom: true);
            foreach (var colony in new[] { "$aFaction", "$bFaction" })
            {
                // The pin of a load: A's saved Custom difficulty has classic mortars on and the world default off. A tree without ColonyDifficulty.PinAfterLoad reads true for A.
                role.Add(At(UpgradeReadAt, "expect-read", "dial", colony + ":classicMortars", MortarsAfterPin));
                role.Add(At(UpgradeReadAt, "expect-read", "dial", colony + ":classicMortars", "$wdMortars"));
                role.Add(At(UpgradeReadAt, "expect-read", "last-change", colony, "none"));
                role.Add(At(UpgradeReadAt, "expect-read", "cooldown-left", colony, "0"));
            }
        }

        a.Add(At(UpgradeChangeAt, "difficulty-set", "$aFaction", ChangedDifficulty));
        foreach (var role in new[] { a, b })
        {
            UpgradeColonies(role, UpgradeChangedAt, aCustom: false, allDials: false);
            foreach (var colony in new[] { "$aFaction", "$bFaction" })
                role.Add(At(UpgradeChangedAt, "expect-read", "dial", colony + ":classicMortars", MortarsAfterPin));
            role.Add(At(UpgradeChangedAt, "expect-read", "last-change", "$aFaction", "!none"));
            role.Add(At(UpgradeChangedAt, "expect-read", "cooldown-left", "$aFaction", ">0"));
            role.Add(At(UpgradeChangedAt, "expect-read", "last-change", "$bFaction", "none"));
            role.Add(At(UpgradeChangedAt, "expect-read", "refusals", "cooldown", "0"));
            role.Add(At(UpgradeChangedAt, "expect-read", "refusals", "any", "0"));

            if (role == b)
            {
                // B reloads from the console join point only once the rig saw it complete (as dlc-qcd2 does).
                b.Add(Event(JoinOrderCheck.DoneSignal, "rejoin"));
                b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
            }

            role.Add(At(UpgradeAfterJoin, "expect-read", "difficulty-mode", "-", "free"));
            UpgradeColonies(role, UpgradeAfterJoin, aCustom: false);
            role.Add(At(UpgradeAfterJoin, "expect-read", "last-change", "$aFaction", "!none"));
            role.Add(At(UpgradeAfterJoin, "expect-read", "last-change", "$bFaction", "none"));
            foreach (var colony in new[] { "$aFaction", "$bFaction" })
            {
                role.Add(At(UpgradeAfterJoin, "expect-read", "dial", colony + ":classicMortars", "$wdMortars"));
                role.Add(At(UpgradeAfterJoin, "expect-read", "dial", colony + ":classicMortars", MortarsAfterPin));
            }
        }

        End(a, o.Ticks, unknownOnly: true);
        End(b, o.Ticks, unknownOnly: true);
        return Finish(o, a, b, [new ConsoleAt(UpgradeJoinPointAt, "joinpoint")]) with
        {
            JoinPointBeforeRejoin = true,
            FactionList = new FactionListExpect(0, 0),
        };
    }

    // Each colony's own storyteller, difficulty def and dials: A on Cassandra with the Custom difficulty the seed saved (its five dials and its study factor), or, after
    // its change, on Rough; B on its edited Randy and Rough.
    private static void UpgradeColonies(List<PlanStep> role, int at, bool aCustom, bool allDials = true)
    {
        role.Add(At(at, "expect-read", "difficulty-def", "$aFaction", aCustom ? UpgradeADifficulty : ChangedDifficulty));
        role.Add(At(at, "expect-read", "storyteller-def", "$aFaction", UpgradeStoryteller));
        if (aCustom)
        {
            foreach (var (field, value) in UpgradeADials)
                role.Add(At(at, "expect-read", "dial", "$aFaction:" + field, value));
            // The rest of A's node is Rough's values, which the storyteller UI copies when Custom is picked (StorytellerUI CopyFrom(DifficultyDefOf.Rough)); the Custom def
            // itself would give 0, 1, 1 and 1 here (UpgradeSeed.RoughValues).
            foreach (var (field, value) in UpgradeARough)
                role.Add(At(at, "expect-read", "dial", "$aFaction:" + field, value));
        }
        else
            role.Add(At(at, "expect-read", "dial", "$aFaction:threatScale", RoughThreat));
        role.Add(At(at, "expect-read", "difficulty-def", "$bFaction", UpgradeBDifficulty));
        role.Add(At(at, "expect-read", "storyteller-def", "$bFaction", UpgradeBStoryteller));
        role.Add(At(at, "expect-read", "dial", "$bFaction:threatScale", RoughThreat));
        if (!allDials)
            return;
        if (!aCustom)
        {
            role.Add(At(at, "expect-read", "dial", "$aFaction:colonistMoodOffset", RoughMood));
            role.Add(At(at, "expect-read", "dial", "$aFaction:cropYieldFactor", RoughCrop));
        }

        role.Add(At(at, "expect-read", "dial", "$bFaction:colonistMoodOffset", RoughMood));
        role.Add(At(at, "expect-read", "dial", "$bFaction:cropYieldFactor", RoughCrop));
    }
}
