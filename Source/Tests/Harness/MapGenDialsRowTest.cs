using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rig row `mf-mapgen-dials` (v0.1.3, the map generation owner fix) and the three pieces it needs: the `rock` filter of
/// `bind-settle-tile`, the read key `log-warnings` and the driver wiring of both. The plan's shape is checked here, and each
/// role's plan is walked through the plan's own cursor against a small model of the product: right (the map is made under the
/// dials of the colony that owns it, on both clients) and wrong (each client makes it under its own colony's dials, the defect).
/// </summary>
[TestFixture]
public class MapGenDialsRowTest
{
    private const string Row = "mf-mapgen-dials";
    private const string RunDir = "/runs/r";
    private const int Start = 39000;
    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    private static SeedInfo Seed() =>
        new("two-colony-trade", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static SeedFacts Facts() => new(new Dictionary<string, string>
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["caravan"] = "5000",
    });

    private static ScenarioPlan Build(SeedInfo? seed = null, SeedFacts? facts = null) =>
        Scenarios.Build(new ScenarioOptions(Row, seed ?? Seed(), RunDir, Scenarios.DefaultTicks(Row), Facts: facts ?? Facts(),
            DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    private static string Root(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative);
    }

    // ---- registration ----

    [Test]
    public void TheRow_IsRegistered_RunsOnTheTradeSeed_AndNeedsDebugMode()
    {
        MapGenDialsScenarios.Names.Should().Equal(Row);
        Scenarios.AllNames.Should().Contain(Row);
        MapGenDialsScenarios.SeedOf(Row).Should().Be("two-colony-trade");
        MapGenDialsScenarios.SeedOf("cd-change").Should().BeNull();
        Scenarios.DefaultTicks(Row).Should().Be(MapGenDialsScenarios.DefaultTicks(Row));
        // B forms its own caravan with the debug button `form-instant`
        Scenarios.NeedsDebugMode(Row).Should().BeTrue();
        Build().Name.Should().Be(Row);
        Scenarios.TicksRefusal(Row, 1000).Should().Contain(Row);
        Scenarios.TicksRefusal(Row, Scenarios.DefaultTicks(Row)).Should().BeNull();
    }

    [Test]
    public void TheTail_AfterTheLastReads_IsAsLongAsTheQuestCooldownRowsOwn()
    {
        // B's reload must reach the reads after the join point before the run ends (review of row4): dlc-quest-cooldown gives 1,800
        MapGenDialsScenarios.EndAfter.Should().BeGreaterThanOrEqualTo(1800);
        var built = Build();
        var last = built.PlanB.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast && s.Verb == "expect-read")
            .Max(s => s.Condition.Number);
        (Start + built.EndTick - last).Should().BeGreaterThanOrEqualTo(1800);
    }

    [Test]
    public void TheWalkOfTheTwoCaravans_FitsInTheRowsLength()
    {
        // B travels (an instant teleport to the walk's destination, so no walk budget), then A (which binds when B's map exists), then the
        // settle gap, the quiet wait and the generation fit before the first claim
        MapGenDialsScenarios.FirstReadAt.Should().BeGreaterThanOrEqualTo(MapGenDialsScenarios.WalkAt +
            2 * MapGenDialsScenarios.TravelTimers + MapGenDialsScenarios.SettleGap + MapGenDialsScenarios.QuietTimers + 1000);
        MapGenDialsScenarios.DefaultTicks(Row).Should().BeGreaterThan(MapGenDialsScenarios.FirstReadAt);
        // the guard's minutes: the row adds its own
        MapGenDialsScenarios.ExtraMinutes(Row).Should().BeGreaterThan(0);
        Scenarios.PlannedMinutes(Row, MapGenDialsScenarios.DefaultTicks(Row)).Should().Be(
            Guard.PlannedMinutes(MapGenDialsScenarios.DefaultTicks(Row)) + MapGenDialsScenarios.ExtraMinutes(Row));
    }

    [Test]
    public void TheSeeds_ThatCannotCarryTheRow_AreRefused_AndTheFactsItReadsAreNamed()
    {
        var plain = new SeedInfo("plain", false, false, 16, [0], null, Start, 1000);
        var other = new SeedInfo("other", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        var sync = new SeedInfo("two-colony-trade", true, false, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        Scenarios.Refusal(Row, plain).Should().Contain("multifaction");
        Scenarios.Refusal(Row, sync).Should().Contain("async time");
        Scenarios.Refusal(Row, other).Should().Contain("two-colony-trade");
        Scenarios.Refusal(Row, Seed()).Should().BeNull();
        var act = () => Build(other);
        act.Should().Throw<ArgumentException>();

        MapGenDialsScenarios.Required[Row].Should().Equal("aFaction", "bFaction", "aMap", "bMap", "caravan");
        MapGenDialsScenarios.MissingFact(Row, null).Should().Be("aFaction");
        MapGenDialsScenarios.MissingFact(Row, new SeedFacts(new Dictionary<string, string>
            { ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1" })).Should().Be("caravan");
        Scenarios.FactsRefusal(Row, Seed(), null).Should().Contain("aFaction");
        MapGenDialsScenarios.MissingFact(Row, Facts()).Should().BeNull();
    }

    // ---- the plans' shape ----

    [Test]
    public void BothPlans_ParseBack_AndEndWithTheCheckAndTheMark()
    {
        var built = Build();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            PlanParser.Parse(PlanText.Format(plan)).Steps.Count.Should().Be(plan.Steps.Count);
            var lines = Lines(plan);
            lines[^1].Should().Contain("quit");
            lines.Should().Contain(l => l.Contains("expect-no-error"));
        }
    }

    [Test]
    public void OnlyAChangesItsDials_AndItSetsTheTwoTheFixIsAbout()
    {
        var built = Build();
        var a = Lines(built.PlanA);
        a.Should().ContainSingle(l => l.EndsWith("difficulty-set 16 Custom nomadicMineableResourcesFactor=0"));
        // both colonies start on Peaceful (factor 1): each change is a real change (the ore of a settled map scales with it)
        Lines(built.PlanB).Should().ContainSingle(l => l.EndsWith("difficulty-set 18 Custom nomadicMineableResourcesFactor=2"));
        
        // the dials are on both roles before anyone settles, and B's own stay as the seed's
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var l = Lines(plan);
            l.Should().Contain(x => x.EndsWith("expect-read dial 16:nomadicMineableResourcesFactor 0"));
            l.Should().Contain(x => x.EndsWith("expect-read dial 18:nomadicMineableResourcesFactor 2"));
        }
    }

    [Test]
    public void BothColoniesSettleARockTile_BFirst_AndAWaitsForBsMap()
    {
        var built = Build();
        var a = Lines(built.PlanA);
        var b = Lines(built.PlanB);
        // B forms its own caravan, as the held caravan rows do
        var form = b.FindIndex(l => l.EndsWith("form-instant 1"));
        b.Should().Contain(l => l.EndsWith("bind-settle-tile bRock $bcar rock teleport"));
        var id = b.FindIndex(form, l => l.EndsWith("expect-read caravan-of $bp *>bcar"));
        var bind = b.FindIndex(id, l => l.EndsWith("bind-settle-tile bRock $bcar rock teleport"));
        var go = b.FindIndex(bind, l => l.EndsWith("caravan-goto $bcar $bRock"));
        var wait = b.FindIndex(go, l => l.EndsWith("wait-caravan $bcar $bRock onb"));
        var settle = b.FindIndex(wait, l => l.StartsWith("event onb ") && l.EndsWith("sitter-try settle $bcar"));
        new[] { form, id, bind, go, wait, settle }.Should().BeInAscendingOrder().And.NotContain(-1);
        // A walks the seed's caravan, then waits until it sees B's map before it settles
        // F1: A binds its tile only after B's map exists (both caravans start on one tile, so an early bind would pick the tile B settles)
        var bmap = a.FindIndex(l => l.EndsWith("wait-read next-map-id - >$m0 bdone"));
        var gap = a.FindIndex(bmap, l => l.StartsWith("event bdone ") && l.Contains("signal-after"));
        var abind = a.FindIndex(gap, l => l.StartsWith("event aok ") && l.EndsWith("bind-settle-tile aRock 5000 rock teleport"));
        var ago = a.FindIndex(abind, l => l.EndsWith("caravan-goto 5000 $aRock"));
        var await = a.FindIndex(ago, l => l.EndsWith("wait-caravan 5000 $aRock ona"));
        var asettle = a.FindIndex(await, l => l.StartsWith("event ona ") && l.EndsWith("sitter-try settle 5000"));
        new[] { bmap, gap, abind, ago, await, asettle }.Should().BeInAscendingOrder().And.NotContain(-1);
        a.Should().Contain(l => l.EndsWith("expect-read next-map-id - *>m1"));
        b.Should().Contain(l => l.EndsWith("expect-read next-map-id - *>m1"));
        b.Should().NotContain(l => l.Contains("sitter-try settle 5000"));
        a.Should().NotContain(l => l.Contains("form-instant"));
    }

    [Test]
    public void TheEndReads_AreOnTheSameTimerOnBothRoles_ForTheOreAndTheWarningCount()
    {
        var built = Build();
        string[] wanted =
        [
            "expect-read thing-count $m0:MineableSteel !none",
            "expect-read thing-count $m1:MineableSteel 0",
            "expect-read log-warnings faction-context 0",
        ];
        var timers = new List<int>();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
            foreach (var w in wanted)
            {
                var step = plan.Steps.First(s => Line(s).EndsWith(w));
                step.Condition.Kind.Should().Be(ConditionKind.TimerAtLeast);
                timers.Add(step.Condition.Number);
            }

        timers.Distinct().Should().ContainSingle("the roles read at the same timer, so the rig compares the readings");
        timers[0].Should().BeGreaterThan(Start + MapGenDialsScenarios.WalkAt + 2 * MapGenDialsScenarios.TravelTimers);
        // the steel of B's map: a leg precondition, so that a pass is never one where no map had ore
        foreach (var plan in new[] { built.PlanA, built.PlanB })
            Lines(plan).Should().Contain(l => l.EndsWith("precondition thing-count $m0:MineableSteel >=1 b-map-has-steel leg"));
    }

    [Test]
    public void TheWorldDefault_IsKeptAtTheStart_AndReadEqualAfterTheTwoSettles()
    {
        var built = Build();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var l = Lines(plan);
            var keep = l.FindIndex(x => x.EndsWith("expect-read dial spectator:nomadicMineableResourcesFactor *>wdNomad"));
            var same = l.FindLastIndex(x => x.EndsWith("expect-read dial spectator:nomadicMineableResourcesFactor $wdNomad"));
            keep.Should().BeGreaterThan(-1);
            same.Should().BeGreaterThan(keep);
        }
    }

    [Test]
    public void TheMapsStandQuietFor2000Timers_BeforeAnythingElseIsRead()
    {
        var built = Build();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var l = Lines(plan);
            var quiet = l.FindIndex(x => x.StartsWith("event adone ") && x.EndsWith("signal-after 2000 quiet"));
            var gate = l.FindIndex(quiet < 0 ? 0 : quiet, x => x.StartsWith("event quiet ") && x.EndsWith("expect-read next-map-id - >$m1"));
            var read = l.FindIndex(x => x.EndsWith("expect-read thing-count $m1:MineableSteel 0"));
            new[] { quiet, gate, read }.Should().BeInAscendingOrder().And.NotContain(-1);
        }
    }

    [Test]
    public void AJoinPointAndBsGatedRejoinFollowTheMaps_AndTheRolesReadTheOreAgainByTheMapIdsTheSeedImplies()
    {
        var built = Build();
        var join = built.Actions.OfType<ConsoleAt>().Single(a => a.Command == "joinpoint").Tick;
        var firstRead = built.PlanA.Steps.Single(s => Line(s).EndsWith("expect-read thing-count $m1:MineableSteel 0")).Condition.Number;
        // B reloads only when the rig saw the join point complete (rig runs X5 and X6: a rejoin 100 timers after the console join point
        // was served the old seed save and replayed the settles), so the step sits on the rig's signal and the plan says so
        var rejoin = built.PlanB.Steps.Single(s => s.Verb == "rejoin");
        rejoin.Condition.Kind.Should().Be(ConditionKind.Event);
        rejoin.Condition.Name.Should().Be(JoinOrderCheck.DoneSignal);
        built.JoinPointBeforeRejoin.Should().BeTrue();
        built.PlanA.Steps.Should().NotContain(s => s.Verb == "rejoin");
        new[] { firstRead, join }.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        var after = new List<int>();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
            foreach (var w in new[] { "expect-read thing-count 2:MineableSteel !none", "expect-read thing-count 3:MineableSteel 0",
                         "expect-read log-warnings faction-context 0" })
            {
                var step = plan.Steps.Last(s => Line(s).EndsWith(w));
                step.Condition.Number.Should().BeGreaterThan(join);
                after.Add(step.Condition.Number);
            }

        after.Distinct().Should().ContainSingle();
        Lines(built.PlanB).Count(l => l.Contains("expect-no-error " + DlcChecks.UnknownOnly)).Should().Be(1);
        Lines(built.PlanA).Count(l => l.Contains("expect-no-error " + DlcChecks.UnknownOnly)).Should().Be(0);
    }

    [Test]
    public void TheDocs_ListTheLegsThatAreNotBuilt_WithWhatEachNeeds()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("Legs of the final check that are not built");
        foreach (var leg in new[] { "site visit", "pods", "camp", "world default", "arbiter" })
            docs.Should().Contain(leg);
    }

    [Test]
    public void EveryTimerStep_StandsInAscendingOrder_AndInsideTheRun()
    {
        var built = Build();
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var timers = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Select(s => s.Condition.Number).ToList();
            timers.Should().BeInAscendingOrder();
            timers.Max().Should().BeLessThanOrEqualTo(Start + built.EndTick);
        }
    }

    // ---- the plans against a model of the product ----

    private enum Wrong { None, OwnDialsOnEachClient, FactionContextWarning }

    private sealed class Model
    {
        public Wrong Wrong;
        public bool IsA;
        public int Timer;
        public int BMapAt = int.MaxValue, AMapAt = int.MaxValue;
        public bool Own;

        public int NextMap => 2 + (Timer >= BMapAt ? 1 : 0) + (Timer >= AMapAt ? 1 : 0);

        public string Read(int timer, string key, string subject)
        {
            Timer = timer;
            switch (key)
            {
                case "next-map-id": return NextMap.ToString();
                case "colonists": return "3";
                case "caravan-of": return "7001";
                case "map-size": return "250x250";
                case "caravan-pos": return Own ? "none" : "tile=1,next=2,left=4.000";
                case "dial":
                    var afterSet = timer >= Start + MapGenDialsScenarios.DialAt + 400;
                    return subject switch
                    {
                        "16:nomadicMineableResourcesFactor" => afterSet ? "0" : "1",
                        "18:nomadicMineableResourcesFactor" => afterSet ? "2" : "1",
                        _ => "none",
                    };
                case "thing-count":
                    // B's map is id 2 and A's id 3; the right product makes B's under B's dials (ore) and A's under A's (none) on
                    // both clients, the defect makes each under the dials of the client's own colony
                    var bMap = subject.StartsWith("2:");
                    if (Wrong == Wrong.OwnDialsOnEachClient)
                        return IsA ? "0" : "6";
                    return bMap ? "6" : "0";
                case "log-warnings": return Wrong == Wrong.FactionContextWarning && IsA ? "1" : "0";
                default: return "none";
            }
        }

        // Both caravans start on one tile, so a bind made before B's map exists gives A the tile B settles, and A's settle is refused.
        public bool BoundBeforeBMap;

        public void Step(int timer, PlanStep step)
        {
            if (IsA && step.Verb == "bind-settle-tile")
                BoundBeforeBMap = timer < BMapAt;
            if (step.Verb != "sitter-try" || step.Args[0] != "settle")
                return;
            if (IsA && BoundBeforeBMap)
                return;
            Own = true;
            if (IsA)
                AMapAt = timer + 5;
        }
    }

    private static RowWalker.Walked Walk(bool a, Wrong wrong, out Model model)
    {
        var plan = a ? Build().PlanA : Build().PlanB;
        var m = model = new Model { Wrong = wrong, IsA = a };
        // B's map appears for A (and for B's own role at B's settle) at BMapAt; for B, A's map appears later at AMapAt
        m.BMapAt = Start + MapGenDialsScenarios.WalkAt + 1000;
        if (!a)
            m.AMapAt = Start + MapGenDialsScenarios.WalkAt + 2500;
        return RowWalker.Walk(plan, Start, m.Read, m.Step, extra: 1500, rigSignals: ["ona", "onb", "aok", "quiet", "btp", "atp", JoinOrderCheck.DoneSignal]);
    }

    private static string Failures(RowWalker.Walked w) =>
        string.Join("; ", w.Failed.Select(f => $"{f.Timer}: {Line(f.Step)} {f.Text}"));

    [TestCase(true)]
    [TestCase(false)]
    public void TheRight_ProductPassesEveryRead_OnBothRoles(bool a)
    {
        var w = Walk(a, Wrong.None, out _);
        w.Finished.Should().BeTrue();
        w.Failed.Should().BeEmpty(Failures(w));
    }

    [Test]
    public void TheDefect_OwnDialsOnEachClient_FailsTheOreReadOfA_AndOfB()
    {
        // client A built B's map without ore (A's factor 0), client B built A's map with ore (B's factor 2)
        var wa = Walk(true, Wrong.OwnDialsOnEachClient, out _);
        wa.Failed.Select(f => f.Step.Verb).Should().Contain("precondition", "A's copy of B's map has no ore: the leg is unmet");
        var wb = Walk(false, Wrong.OwnDialsOnEachClient, out _);
        wb.Failed.Should().Contain(f => Line(f.Step).EndsWith("expect-read thing-count $m1:MineableSteel 0"));
    }

    [Test]
    public void TheWarning_FailsTheRow_OnTheRoleThatLogsIt()
    {
        var w = Walk(true, Wrong.FactionContextWarning, out _);
        w.Failed.Should().Contain(f => Line(f.Step).EndsWith("expect-read log-warnings faction-context 0"));
    }

    // ---- the bind filter `rock` ----

    [TestCase("t $caravan", null)]
    [TestCase("t $caravan rock", null)]
    [TestCase("t 5000 rock", null)]
    [TestCase("t $caravan hills", "bind-settle-tile: the filter must be rock, got 'hills'")]
    [TestCase("t $caravan ROCK", "bind-settle-tile: the filter must be rock, got 'ROCK'")]
    [TestCase("t $caravan caves", "bind-settle-tile: the filter must be rock, got 'caves'")]
    public void BindSettleTile_TakesAnOptionalRockFilter(string args, string? refusal)
    {
        var act = () => PlanParser.Parse(Header + "when playing do bind-settle-tile " + args + "\n");
        if (refusal == null)
            act.Should().NotThrow();
        else
            act.Should().Throw<PlanException>().Where(e => e.Reason == refusal);
    }

    [Test]
    public void BindSettleTile_TakesTwoToFourArguments_AndTheNameAndCaravanAreStillChecked()
    {
        PlanVerbs.ArgCounts["bind-settle-tile"].Should().Be((2, 4));
        PlanVerbs.ArgCounts["caravan-teleport"].Should().Be((1, 1));
        SettleTileFilter.Check(["t", "$c"]).Should().BeNull();
        SettleTileFilter.Check(["t", "$c", "rock"]).Should().BeNull();
        SettleTileFilter.Check(["t", "$c", "rock", "teleport"]).Should().BeNull();
        SettleTileFilter.Check(["t", "$c", "rock", "walk"]).Should().Contain("teleport");
        SettleTileFilter.Check(["t", "$c", "teleport"]).Should().Contain("rock");
        SettleTileFilter.Check(["t", "$c", "x"]).Should().Contain("rock");
        SettleTileFilter.Check(["T", "$c", "rock"]).Should().Contain("bind name");
        SettleTileFilter.Check(["t", "x", "rock"]).Should().Contain("caravan");
        SettleTileFilter.MaxDistance(false).Should().Be(6);
        SettleTileFilter.MaxDistance(true).Should().BeGreaterThan(6);
    }

    [Test]
    public void TheRockFilter_KeepsATileWithRockAndNoOreMutator_AndTheChoiceIsTheNearestOfThem()
    {
        var mp = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        mp.Should().Contain("bool rock").And.Contain("if (rock && !Mp.TileHasPlainRock(tile))");
        // the ore of a map comes from the hilliness for ore generation and Odyssey's mineral mutators: a tile that changes either is out
        mp.Should().Contain("HillinessForElevationGen").And.Contain("hillinessForOreGeneration").And.Contain("\"MineralRich\"");
        // the same ranking as the plain choice, and a tile with a map is skipped: the tile B settled is not A's pick
        mp.Should().Contain("candidates.Take(10)").And.Contain("Current.Game.FindMap(tile) != null");
        mp.Should().Contain("CaravanArrivalTimeEstimator.EstimatedTicksToArrive(from, candidate.Value, caravan)");
        var bind = File.ReadAllText(Root("Source/HarnessDriver/PodVerbs.cs"));
        bind.Should().Contain("SettleTileFilter.Rock").And.Contain("SettleTileFilter.MaxDistance(rock)").And.Contain("(\"tile-kind\"");
        bind.Should().Contain("if (!teleport && eta > SitterRows.SettleWalkTimers)");
        mp.Should().NotContain("HasCaves").And.NotContain("TileGrowsCaveHives");
    }

    // ---- the read key log-warnings ----

    [TestCase("log-warnings faction-context 0", null)]
    [TestCase("log-warnings faction-context >=1", null)]
    [TestCase("log-warnings any 0", "expect-read: log-warnings needs one of faction-context, got 'any'")]
    [TestCase("log-warnings - 0", "expect-read: log-warnings needs one of faction-context, got '-'")]
    public void LogWarnings_IsAReadKey_WithAFixedListOfSubjects(string text, string? refusal)
    {
        DlcChecks.CheckRead("expect-read", text.Split(' ')).Should().Be(refusal);
        DlcChecks.ReadKeys.Select(k => k.Key).Should().Contain("log-warnings");
    }

    [Test]
    public void TheCountedWarning_IsTheProductsOwnLine_AndOnlyThatLineCounts()
    {
        LogWarnings.Keys.Should().Equal("faction-context");
        var product = File.ReadAllText(Root("Source/Client/Factions/FactionContextSetters.cs"));
        product.Should().Contain("$\"" + LogWarnings.FactionContextPrefix + " for map gen at {tile.tileId}");
        LogWarnings.Matches("Couldn't set the faction context for map gen at 5: no world object and no stored faction.").Should().BeTrue();
        LogWarnings.KeysOf("Couldn't set the faction context for map gen at 5: x").Should().Equal("faction-context");
        LogWarnings.Matches("Settle refused: tile 17").Should().BeFalse();
        LogWarnings.Matches(null).Should().BeFalse();
        LogWarnings.Matches("").Should().BeFalse();
    }

    [Test]
    public void TheDriver_CountsTheWarningFromTheLogCallback_AndAnswersTheRead()
    {
        var watch = File.ReadAllText(Root("Source/HarnessDriver/Watches.cs"));
        watch.Should().Contain("type == LogType.Warning && LogWarnings.Matches(condition)")
            .And.Contain("LogWarningCount(string key)")
            .And.Contain("events.Write(\"log-warning\"");
        var reads = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        reads.Should().Contain("case \"log-warnings\":").And.Contain("watch.LogWarningCount(subject)").And.Contain("case \"map-size\":");
    }

    [TestCase("map-size 2 120x120", null)]
    [TestCase("map-size $m0 120x120", null)]
    [TestCase("map-size - 120x120", "expect-read: map-size needs a map id, got '-'")]
    public void MapSize_IsAReadKeyOfAMap(string text, string? refusal)
    {
        DlcChecks.CheckRead("expect-read", text.Split(' ')).Should().Be(refusal);
    }

    // ---- the instant travel (rig run X1: the nearest tiles were 42,339 and 54,163 ticks away, a walk of 30,000 failed) ----

    [Test]
    public void BothCaravansTravelByTheDebugTeleport_AfterTheOrder_WithGodModeOnlyAroundTheClick()
    {
        var built = Build();
        foreach (var (plan, car, tile, signal, go) in new[]
                 { (built.PlanB, "$bcar", "$bRock", "btp", "onb"), (built.PlanA, "5000", "$aRock", "atp", "ona") })
        {
            var l = Lines(plan);
            var order = l.FindIndex(x => x.EndsWith($"caravan-goto {car} {tile}"));
            var watch = l.FindIndex(order, x => x.EndsWith($"wait-caravan {car} {tile} {go}"));
            var after = l.FindIndex(watch, x => x.EndsWith($"signal-after 120 {signal}"));
            var on = l.FindIndex(after, x => x.StartsWith($"event {signal} ") && x.EndsWith("god-mode on"));
            var tp = l.FindIndex(on, x => x.StartsWith($"event {signal} ") && x.EndsWith($"caravan-teleport {car}"));
            var off = l.FindIndex(tp, x => x.StartsWith($"event {signal} ") && x.EndsWith("god-mode off"));
            var settle = l.FindIndex(off, x => x.StartsWith($"event {go} ") && x.EndsWith($"sitter-try settle {car}"));
            new[] { order, watch, after, on, tp, off, settle }.Should().BeInAscendingOrder().And.NotContain(-1);
        }
    }

    [TestCase("5000", null)]
    [TestCase("$bcar", null)]
    [TestCase("x", "caravan-teleport: the caravan must be a caravan id or a $name, got 'x'")]
    public void CaravanTeleport_TakesACaravan(string arg, string? refusal)
    {
        var act = () => PlanParser.Parse(Header + "when playing do caravan-teleport " + arg + "\n");
        if (refusal == null)
            act.Should().NotThrow();
        else
            act.Should().Throw<PlanException>().Where(e => e.Reason == refusal);
    }

    [Test]
    public void TheTeleportVerb_ClicksTheGamesOwnDebugGizmo()
    {
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/PodVerbs.cs"));
        verbs.Should().Contain("class CaravanTeleportVerb").And.Contain("DEV: Teleport to destination")
            .And.Contain("DebugSettings.ShowDevGizmos").And.Contain("caravan.pather.Moving");
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"caravan-teleport\"]");
    }

    // ---- no local write of world state (rig runs X5 and X6) ----

    [Test]
    public void NoVerbWritesTheWorldsMapSize_ALocalWriteThatTheReplayOfAJoinPointDoesNotHave()
    {
        // Law 2: a write that is not in the command log is not in a replay, so B's repeat of the settles made 120 by 120 maps
        PlanVerbs.ArgCounts.Keys.Should().NotContain("world-map-size");
        foreach (var path in new[] { "Source/HarnessDriver/PodVerbs.cs", "Source/HarnessDriver/Verbs.cs", "Source/Harness/MapGenDialsScenarios.cs" })
            File.ReadAllText(Root(path)).Should().NotContain("initialMapSize").And.NotContain("world-map-size");
    }

    // ---- the docs ----

    [Test]
    public void TheDocs_NameTheRow_TheFilterTheRead_TheControl_AndTheLegsNotBuilt()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("`run mf-mapgen-dials --seed two-colony-trade --debugmode`");
        docs.Should().Contain("`bind-settle-tile <name> <caravanId> [rock [teleport]]`");
        docs.Should().Contain("`log-warnings <key>`").And.Contain("`map-size <mapId>`");
        docs.Should().Contain("`caravan-teleport <caravanId>`").And.Contain("nomadicMineableResourcesFactor");
        docs.Should().Contain("X3b").And.Contain("X5").And.Contain("Law 2");
        docs.Should().Contain("925d3127").And.Contain("not run");
        docs.Should().Contain("Legs of the final check that are not built");
        foreach (var leg in new[] { "site visit", "pods", "camp", "world default", "arbiter" })
            docs.Should().Contain(leg);
        docs.Should().NotContain("`world-map-size <n>`");
    }
}
