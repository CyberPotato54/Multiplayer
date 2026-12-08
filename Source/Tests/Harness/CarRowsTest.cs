using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The held caravan rows (A5): R-CAR1 and R-CAR2 `car-hold` (a held colony's caravan stands still while a control caravan of an
/// unheld colony moves, then moves again when the owner is back), R-CAR3 `car-hold-join` (B reloads from a join point in the middle
/// of the hold: the held set comes from synced state only) and R-CAR4 `car-hold-member` (B joins the away colony: the maps stay held
/// until B starts one) and R-CAR5 `car-pods` (pods in flight when the last player leaves: new, unproven). The plans are walked through the cursor rule against a
/// model of the game; each wrong product the rows must catch is a model, and the walk must fail on it on the role that reads it.
/// A row that passes with the hold inactive proves nothing, so the flag is a check of its own; a precondition that did not come about
/// (no path left, the night rest, a seed without a perishable) ends the run inconclusive and is never a pass or a fail.
/// </summary>
[TestFixture]
public class CarRowsTest
{
    private const int Start = 39000;

    private static readonly SeedInfo Seed = new("two-colony-trade", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static SeedFacts Facts() => new(new Dictionary<string, string>
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200",
        ["caravan"] = "5000", ["pod2"] = "9100", ["pod2Item"] = "9101", ["yardX"] = "30", ["yardZ"] = "31",
    });

    private static ScenarioPlan Build(string row, bool debug = true) =>
        Scenarios.Build(new ScenarioOptions(row, Seed, "/runs/r", Scenarios.DefaultTicks(row), Facts: Facts(), DebugMode: debug));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static int T(int timer) => Start + timer;

    private static RestartInstanceAfterQuit ARestart(ScenarioPlan plan) => plan.Actions.OfType<RestartInstanceAfterQuit>().Single();

    private static readonly string[] Rows = ["car-hold", "car-hold-join", "car-hold-member"];

    // ---- registration ----

    [Test]
    public void TheRows_AreRegistered_AndOnlyTheOnesThatFormACaravanNeedDebugMode_AndCarPodsIsNotARow()
    {
        foreach (var row in Rows)
        {
            Scenarios.AllNames.Should().Contain(row);
            Scenarios.DefaultTicks(row).Should().Be(RowsAScenarios.DefaultTicks(row));
            Scenarios.TicksRefusal(row, RowsAScenarios.MinTicks(row) - 1).Should().NotBeNull();
            Scenarios.TicksRefusal(row, RowsAScenarios.MinTicks(row)).Should().BeNull();
            Build(row).Name.Should().Be(row);
        }

        Scenarios.NeedsDebugMode("car-hold").Should().BeTrue("form-instant is a debug button");
        Scenarios.NeedsDebugMode("car-hold-join").Should().BeTrue("form-instant is a debug button");
        Scenarios.NeedsDebugMode("car-hold-member").Should().BeFalse("no control caravan is formed");

        // R-CAR5 is a row again (a solo one): the first form assumed a hold delay of 1,000 to 2,000 timers that the server code does not
        // have (docs/harness.md, "R-CAR5").
        Scenarios.AllNames.Should().Contain("car-pods");
        Scenarios.NeedsDebugMode("car-pods").Should().BeFalse("it forms no caravan");
        Scenarios.DefaultTicks("car-pods").Should().Be(RowsAScenarios.DefaultTicks("car-pods"));
        Scenarios.TicksRefusal("car-pods", RowsAScenarios.MinTicks("car-pods") - 1).Should().NotBeNull();
    }

    [Test]
    public void TheRows_NeedTheirFacts_AndASeedWithTwoAsyncColonies()
    {
        foreach (var row in Rows)
        {
            RowsAScenarios.MissingFact(row, new SeedFacts(new Dictionary<string, string> { ["aTile"] = "1" })).Should().Be("caravan");
            RowsAScenarios.MissingFact(row, Facts()).Should().BeNull();
            var one = new SeedInfo("mf", true, true, 16, [0], null, 0, 0);
            Scenarios.Refusal(row, one).Should().Contain("async time, multifaction and two colonies");
            var noMf = new SeedInfo("x", false, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], 0, 0);
            Scenarios.Refusal(row, noMf).Should().NotBeNull();
        }
    }

    // ---- the read keys ----

    [TestCase("held-active - 1", null)]
    [TestCase("held-objects - >=1", null)]
    [TestCase("held-maps - !none", null)]
    [TestCase("caravan-pos 5000 *", null)]
    [TestCase("caravan-food $caravan *>hf", null)]
    [TestCase("caravan-health 5000 $hh", null)]
    [TestCase("caravan-rot 5000 !$hr", null)]
    [TestCase("pods-progress - *>p0", null)]
    [TestCase("caravan-path 5000 >=3000", null)]
    [TestCase("caravan-rest $bcar >=3000", null)]
    [TestCase("caravan-rotting 5000 >=1", null)]
    [TestCase("held-active x 1", "expect-read: held-active takes - as its subject, got 'x'")]
    [TestCase("caravan-pos - 1", "expect-read: caravan-pos needs a thing id, got '-'")]
    [TestCase("caravan-path - 1", "expect-read: caravan-path needs a thing id, got '-'")]
    public void TheNewKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheNewKeys_AreAtTheEndOfTheTable_AndReadThroughMpOnly()
    {
        var keys = DlcChecks.ReadKeys.Select(k => k.Key).ToList();
        var first = keys.IndexOf("held-active");
        keys.Skip(first).Take(12).Should().Equal("held-active", "held-objects", "held-maps", "caravan-pos", "caravan-food", "caravan-health",
            "caravan-rot", "pods-progress", "caravan-path", "caravan-rest", "caravan-rotting", "colonists");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[]
                 {
                     "held-active", "held-objects", "held-maps", "caravan-pos", "caravan-food", "caravan-health", "caravan-rot",
                     "pods-progress", "caravan-path", "caravan-rest", "caravan-rotting", "colonists"
                 })
            verbs.Should().Contain($"case \"{key}\":");
        // Pure reads: no command, no send, no write.
        var reads = File.ReadAllText(Root("Source/HarnessDriver/HeldReads.cs"));
        reads.Should().NotContain("SendCommand").And.NotContain(".Send(").And.NotContain("Rand.");
        reads.Should().Contain("HeldCaravans.PawnHoldActive").And.Contain("HeldCaravans.IsHeld(");
        reads.Should().Contain("CaravanNightRestUtility.LeftNonRestTicksAt").And.Contain("Caravan_PathFollower.CostToMove");
    }

    // B's process takes the known startup lines again at its rejoin (rig round 4, car-hold-join: 4 errors at the mark, 6 at the end,
    // the two extra ones the Verse.Text GUI line and the missing UnityEngine.InputLegacyModule line, both known), so the row whose B
    // rejoins ends with the unknown form; the rows where B stays keep the counting form. A's second plan is always the unknown form.
    [TestCase("car-hold-join", "unknown")]
    [TestCase("car-hold", "")]
    [TestCase("car-hold-member", "")]
    public void TheEndErrorCheckOfB_IsTheUnknownForm_OnlyInTheRowWithARejoin(string row, string form)
    {
        var last = Build(row).PlanB.Steps.Last(s => s.Verb == "expect-no-error");
        string.Join(" ", last.Args).Should().Be(form);
        ARestart(Build(row)).Plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().Equal("unknown");
    }

    // ---- the constants hold the physical bounds the preconditions rest on ----

    private const int TicksPerTimer = 6, NightRestTicks = 20000, TicksPerTileAtDifficultyOne = 3300;

    [Test]
    public void TheWindows_FitTheGameConstants()
    {
        // The held window and the movement a precondition asks for: a caravan that would walk CarMoveMinTicks shows it in the window.
        (RowsAScenarios.CarHeldWindow * TicksPerTimer).Should().BeGreaterThan(RowsAScenarios.CarMoveMinTicks);
        // The release window holds a whole night rest (22:00 to 6:00, 20,000 ticks) and a walk after it, whatever hour the release is.
        (RowsAScenarios.CarReleaseWindow * TicksPerTimer).Should().BeGreaterThan(NightRestTicks + 2800);
        // The seed's caravan walks 8.2 tiles (the tile distance of the seed) at 3,300 ticks a tile on terrain of difficulty 1: from its
        // order to the latest hold start (A's exit and the pause take up to 2,000 timers after the quit step) it has walked at most
        // this much; what is left at the baseline must exceed CarMoveMinTicks, or the row ends inconclusive (precondition).
        var total = (int)(8.2 * TicksPerTileAtDifficultyOne);
        var walkedByHold = (RowsAScenarios.CarQuitAt + 2000 - RowsAScenarios.CarGotoAt) * TicksPerTimer;
        (total - walkedByHold).Should().BeGreaterThan(RowsAScenarios.CarMoveMinTicks);
        // The control walks from its order to the baseline only: little of its path is used.
        ((RowsAScenarios.CarHoldFrom - RowsAScenarios.CarControlGoAt) * TicksPerTimer).Should().BeLessThan(total / 4);
        RowsAScenarios.CarControlGoAt.Should().BeGreaterThan(RowsAScenarios.CarIdAt, "the caravan id is read before the order");
        // Rig round 4: the control had 2,100 and 2,116 of path left 400 timers after its order. At the pace of the game (six ticks a timer)
        // its path left at the baseline is that plus the timers the order now lies closer, and its bound has margin under that, and
        // the bound the first form used (CarMoveMinTicks) is above what the rig read, which is why that form could not hold.
        const int ReadAtFourHundredTimers = 2100, TimersOfThatRead = 400;
        var leftAtBaseline = ReadAtFourHundredTimers + (TimersOfThatRead - (RowsAScenarios.CarHoldFrom - RowsAScenarios.CarControlGoAt)) * TicksPerTimer;
        RowsAScenarios.CarControlMinTicks.Should().BeLessThan(leftAtBaseline - 1000, "the bound has a margin of 1,000 ticks or more");
        RowsAScenarios.CarControlMinTicks.Should().BeGreaterThan(0);
        ReadAtFourHundredTimers.Should().BeLessThan(RowsAScenarios.CarMoveMinTicks, "what the rig read was below the first bound");
    }

    [Test]
    public void TheWindows_FitTheReturnOfA_AtTheSlowestAndTheFastestPace()
    {
        foreach (var row in Rows)
        {
            var delay = RowsAScenarios.ReturnDelaySeconds(row);
            var n = RowsAScenarios.DefaultTicks(row);
            // At 30 timers a second (the slowest pace) A's exit plus the delay is after everything B reads while A is away.
            var slowReturn = RowsAScenarios.CarQuitAt + (delay + 10) * 30;
            var lastAwayRead = row switch
            {
                "car-hold" => RowsAScenarios.CarHoldTo,
                "car-hold-join" => RowsAScenarios.CarRejoinAt + 2700 + RowsAScenarios.SettleTimers + 200,
                _ => RowsAScenarios.CarMemberAt + 600 + 300,
            };
            slowReturn.Should().BeGreaterThan(lastAwayRead, row + ": A is back only after B's readings of the hold");
            // At 53 timers a second the whole chain of A after its return fits before the end check.
            var fastReturn = RowsAScenarios.CarQuitAt + 500 + (delay + 90) * 53;
            var chain = 600 + 600 + (row == "car-hold-member" ? 0 : RowsAScenarios.CarReleaseWindow);
            (fastReturn + chain + 500).Should().BeLessThan(n - 120, row + ": the return fits in the run");
        }
    }

    // ---- the plans ----

    [Test]
    public void CarHold_TheShapeOfTheThreePlans()
    {
        var p = Build("car-hold");
        var a1 = p.PlanA.Steps.Select(Line).ToList();
        var b = p.PlanB.Steps.Select(Line).ToList();
        var restart = ARestart(p);
        var a2 = restart.Plan.Steps.Select(Line).ToList();

        // A sends the seed's caravan home just before it leaves with the quit save, and returns after the hold window.
        a1.Should().Contain($"timer >= {T(RowsAScenarios.CarGotoAt)} caravan-goto 5000 100");
        a1.Should().Contain($"timer >= {T(RowsAScenarios.CarQuitAt)} quit-save");
        restart.Role.Should().Be("a");
        restart.DelaySeconds.Should().Be(RowsAScenarios.CarReturnDelaySeconds);
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.Actions.OfType<ConsoleAt>().First().Command.Should().StartWith("faction add HarnessA", "the solo frame puts A into its colony first");
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
        p.JoinPointBeforeRejoin.Should().BeFalse("no row of this plan rejoins B");

        // B has more than one colonist before it forms the control caravan from one of them, and sends it toward A's tile late.
        var order = new[]
        {
            b.FindIndex(l => l.Contains("precondition colonists 1 >=2 b-colonists")),
            b.FindIndex(l => l.Contains("bind-thing bp Human 1 oldest")),
            b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarFormOpenAt)} form-open 1")),
            b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarCountAt)} transfer-count $bp 1")),
            b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarFormAt)} form-instant 1")),
            b.FindIndex(l => l.EndsWith("expect-read caravan-of $bp *>bcar")),
            b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarControlGoAt)} caravan-goto $bcar 100")),
        };
        order.Should().BeInAscendingOrder().And.NotContain(-1);

        // The hold gets its own checks: the flag, the held map set, and the held count.
        foreach (var l in new[] { "expect-read held-active - 1", "expect-read held-maps - !none", "expect-read held-objects - >=1" })
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} {l}");
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldTo)} expect-read held-objects - >=1");

        // Every baseline is a real value before it is compared (a stale fact reads none twice, and none equals none).
        foreach (var (key, subject, name) in new[]
                 {
                     ("caravan-pos", "5000", "held-pos-real"), ("caravan-food", "5000", "held-food-real"),
                     ("caravan-health", "5000", "held-health-real"), ("caravan-rot", "5000", "held-rot-real"),
                     ("caravan-pos", "$bcar", "control-pos-real"), ("caravan-food", "$bcar", "control-food-real"),
                 })
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} precondition {key} {subject} !none {name}");

        // The held caravan's readings must be equal at both timers; the control's must differ.
        foreach (var key in new[] { "caravan-pos", "caravan-food", "caravan-health", "caravan-rot" })
        {
            var name = key switch { "caravan-pos" => "hp", "caravan-food" => "hf", "caravan-health" => "hh", _ => "hr" };
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} expect-read {key} 5000 *>{name}");
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldTo)} expect-read {key} 5000 ${name}");
        }

        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} expect-read caravan-pos $bcar *>cp");
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldTo)} expect-read caravan-food $bcar !$cf");
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} expect-read caravan-food $bcar *>cf");
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldTo)} expect-read world-ticks - !$w0");

        // The position leg rests on the caravans walking in the window: a precondition each, read at the baseline (path left and
        // not in the night rest, from the world's clock) and, for the control, the observed movement at the end.
        foreach (var l in new[]
                 {
                     "precondition caravan-path 5000 >=3000 held-path-left leg", "precondition caravan-rest 5000 >=3000 held-not-resting leg",
                     "precondition caravan-path $bcar >=2400 control-path-left",
                     "precondition caravan-rest $bcar >=3000 control-not-resting",
                 })
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} {l}");
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldTo)} precondition caravan-pos $bcar !$cp control-moved leg");
        // The rot leg is empty on a seed whose caravan carries nothing that rots: that is a leg precondition.
        b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} precondition caravan-rotting 5000 >=1 rot-items leg");

        // The release: B watches for the hold to end and reads the caravan off its held position at the end; A reads the lift
        // and the movement on its own PC in a window that starts when A is back (a relative step, not a fixed timer).
        b.Should().Contain(l => l.Contains("wait-read held-objects - 0 released"));
        b.Should().Contain(l => l.EndsWith("expect-read held-objects - 0"));
        b.Should().Contain(l => l.EndsWith("expect-read caravan-pos 5000 !$hp"));
        a2.Should().Contain("playing join-faction 16");
        var held = a2.FindIndex(l => l.EndsWith("expect-read held-active - 1"));
        var lifted = a2.FindIndex(l => l.EndsWith("expect-read held-objects - 0"));
        var r0 = a2.FindIndex(l => l.EndsWith("expect-read caravan-pos 5000 *>r0"));
        var moved = a2.FindIndex(l => l.EndsWith("expect-read caravan-pos 5000 !$r0"));
        new[] { held, lifted, r0, moved }.Should().BeInAscendingOrder().And.NotContain(-1);
        a2[held].Should().StartWith("timer +=", "relative to A's return, whatever the pace of the rig");
        a2[moved].Should().StartWith($"timer += {RowsAScenarios.CarReleaseWindow}");
        p.Name.Should().Be("car-hold");
    }

    [Test]
    public void CarHoldJoin_BReloadsFromAJoinPointInTheMiddleOfTheHold_AndTheSameReadingsHold()
    {
        var p = Build("car-hold-join");
        var b = p.PlanB.Steps.Select(Line).ToList();
        var a2 = ARestart(p).Plan.Steps.Select(Line).ToList();

        p.JoinPointBeforeRejoin.Should().BeTrue("a rejoin before the join point completed replays the log and proves nothing");
        p.Actions.OfType<ConsoleAt>().Should().Contain(new ConsoleAt(T(RowsAScenarios.CarJoinPointAt), "joinpoint"));
        (RowsAScenarios.CarRejoinAt - RowsAScenarios.CarJoinPointAt).Should().BeGreaterThanOrEqualTo(800);
        RowsAScenarios.CarJoinPointAt.Should().BeGreaterThan(RowsAScenarios.CarHoldFrom, "the join point is taken during the hold");
        ARestart(p).DelaySeconds.Should().Be(RowsAScenarios.CarJoinReturnDelaySeconds);

        // The baseline before the reload, the reload, then the same flag, maps, count and the four held readings equal to the baseline.
        var rejoin = b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarRejoinAt)} rejoin"));
        rejoin.Should().BeGreaterThan(b.FindIndex(l => l.EndsWith("expect-read caravan-rot 5000 *>hr")));
        var after = b.Skip(rejoin).ToList();
        after.Should().Contain(l => l.EndsWith("expect-read world-ticks - *"), "the settle read after B's own view steps");
        foreach (var l in new[]
                 {
                     "expect-read held-active - 1", "expect-read held-maps - !none", "expect-read held-objects - >=1",
                     "expect-read caravan-pos 5000 $hp", "expect-read caravan-food 5000 $hf", "expect-read caravan-health 5000 $hh",
                     "expect-read caravan-rot 5000 $hr",
                 })
            after.Should().Contain(x => x.EndsWith(l), l);
        // B takes its own map's speed after the reload, never A's: pressing speed on the held map would lift the hold.
        after.Where(l => l.Contains(" speed ")).Should().OnlyContain(l => !l.Contains(" speed 3 0"));
        after.Should().Contain(l => l.Contains("view-map 1"));
        // The release as in car-hold.
        after.Should().Contain(l => l.EndsWith("expect-read held-objects - 0"));
        after.Should().Contain(l => l.EndsWith("expect-read caravan-pos 5000 !$hp"));
        a2.Should().Contain(l => l.EndsWith("expect-read caravan-pos 5000 !$r0"));
    }

    [Test]
    public void CarHoldMember_BJoinsTheAwayColony_TheMapsStayHeldUntilBStartsOne()
    {
        var p = Build("car-hold-member");
        var b = p.PlanB.Steps.Select(Line).ToList();
        var a2 = ARestart(p).Plan.Steps.Select(Line).ToList();

        p.JoinPointBeforeRejoin.Should().BeFalse();
        b.Should().NotContain(l => l.Contains("form-instant"), "no control caravan: the colony of B is not the point");
        // At the baseline the hold is on and the caravan is a real, walking one.
        foreach (var l in new[]
                 {
                     "expect-read held-active - 1", "expect-read held-maps - 0", "expect-read held-objects - >=1",
                     "precondition caravan-pos 5000 !none held-pos-real", "precondition caravan-path 5000 >=3000 held-path-left leg",
                 })
            b.Should().Contain($"timer >= {T(RowsAScenarios.CarHoldFrom)} {l}");
        var join = b.FindIndex(l => l.Contains($"{T(RowsAScenarios.CarMemberAt)} join-faction 16"));
        join.Should().BeGreaterThan(-1);
        var view = b.FindIndex(join, l => l.Contains("view-map 0"));
        var still = b.FindIndex(view, l => l.EndsWith("expect-read held-maps - 0"));
        var speed = b.FindIndex(still, l => l.Contains(" speed 3 0"));
        var lifted = b.FindIndex(speed, l => l.EndsWith("expect-read held-maps - none"));
        var count = b.FindIndex(lifted, l => l.EndsWith("expect-read held-objects - 0"));
        var r0 = b.FindIndex(count, l => l.EndsWith("expect-read caravan-pos 5000 *>r0"));
        var moved = b.FindIndex(r0, l => l.EndsWith("expect-read caravan-pos 5000 !$r0"));
        new[] { join, view, still, speed, lifted, count, r0, moved }.Should().BeInAscendingOrder().And.NotContain(-1);
        // A's own reading of the lift has no movement leg: the caravan has arrived by the time A returns.
        a2.Should().Contain(l => l.EndsWith("expect-read held-objects - 0"));
        a2.Should().NotContain(l => l.Contains("caravan-pos"));
    }

    [Test]
    public void TheRows_NoStepWaitsOnASignalThatAnotherStepRaises()
    {
        foreach (var row in Rows)
        {
            var p = Build(row);
            foreach (var plan in new[] { p.PlanA, p.PlanB, ARestart(p).Plan })
                plan.Steps.Where(s => s.Condition.Kind == ConditionKind.Event).Select(s => s.Condition.Name).Should().OnlyContain(n => n == "end",
                    "an Event step before a later timer step blocks the cursor until its signal comes");
        }
    }

    // ---- the model ----

    private sealed record Wrong(bool FlagOff = false, bool NeverHeld = false, bool ObjectTicks = false, bool PawnsTick = false,
        bool NeverReleased = false, bool ControlStill = false, bool NoCaravan = false, bool NoPath = false, bool Resting = false,
        bool NoRot = false, bool OneColonist = false, bool JoinLosesTheHold = false, bool MemberNeverLifts = false, bool Frozen = false);

    private const int ControlId = 6000;

    /// <summary>The game as a model: A's caravan 5000 walks from its order until the hold begins, stands while it lasts and walks again
    /// after the release; B's control caravan 6000 walks from its order on. `holdFrom` and `releaseAt` are relative timers.
    /// `rejoinedAt` is when B's reload completed (join row), `liftAt` when B starts A's map (member row). Every Wrong flag is one
    /// wrong product or one precondition that did not come about.</summary>
    private static RowWalker.Reader Model(Wrong w, int holdFrom, int releaseAt, Func<int?> rejoinedAt, Func<int?> liftAt)
    {
        int Rel(int t) => t - Start;
        return (timer, key, subject) =>
        {
            var rel = Rel(timer);
            var lift = liftAt();
            var rejoined = rejoinedAt();
            var end = lift != null ? lift.Value - Start : releaseAt;
            var lifted = lift != null && timer >= lift && !w.MemberNeverLifts;
            var inHold = rel >= holdFrom && (rel < end || w.NeverReleased || (lift != null && w.MemberNeverLifts)) &&
                         !(w.JoinLosesTheHold && rejoined != null && timer >= rejoined);
            if (lifted)
                inHold = false;

            int Moving(bool wrongTicks)
            {
                if (w.Frozen)
                    return 0;
                // the timers the held object (or its pawns) tick: all of them but the hold's (or all, for the wrong product)
                var held = Math.Max(0, Math.Min(rel, end) - holdFrom);
                if ((w.NeverReleased || (lift != null && w.MemberNeverLifts)) && rel > holdFrom)
                    return holdFrom - RowsAScenarios.CarGotoAt + (wrongTicks ? held : 0);
                return Math.Max(0, (wrongTicks ? rel : rel - held) - RowsAScenarios.CarGotoAt);
            }

            switch (key)
            {
                case "held-active": return w.FlagOff ? "0" : "1";
                case "held-maps": return inHold && !w.NeverHeld ? "0" : "none";
                case "held-objects": return inHold && !w.NeverHeld && !w.FlagOff ? "1" : "0";
                case "world-ticks": return w.Frozen ? "100/600" : $"{rel}/{rel * 6}";
                case "caravan-of": return ControlId.ToString();
                case "colonists": return w.OneColonist ? "1" : "3";
            }

            var id = int.Parse(subject);
            if (w.NoCaravan && id != ControlId)
                return "none";
            var control = id == ControlId;
            var steps = control ? (w.ControlStill || w.Frozen ? 0 : Math.Max(0, rel - RowsAScenarios.CarControlGoAt)) : Moving(w.ObjectTicks);
            var pawnSteps = control ? steps : Moving(w.PawnsTick);
            return key switch
            {
                "caravan-pos" => $"tile=7,next=8,left={1000 - steps * 0.5:F3}",
                "caravan-food" => $"{1 - pawnSteps * 0.0001:F4}/{1 - pawnSteps * 0.00008:F4}",
                "caravan-health" => $"hediffs={(w.PawnsTick && inHold ? 1 : 0)},sev={(w.PawnsTick && inHold ? pawnSteps * 0.001 : 0):F3},hp=1.000",
                "caravan-rot" => $"n={(w.NoRot ? 0 : 3)},rot={pawnSteps * 0.5:F1}",
                "caravan-rotting" => w.NoRot ? "0" : "3",
                "caravan-path" => w.NoPath ? "0" : "15000",
                "caravan-rest" => w.Resting ? "0" : "15000",
                _ => throw new InvalidOperationException(key),
            };
        };
    }

    // The relative timers of the model: the hold starts about 1,200 timers after A's quit step (inside the 3,000 the plan allows)
    // and A's return releases it 8,500 after the quit.
    private const int ModelHold = RowsAScenarios.CarQuitAt + 1200, ModelRelease = RowsAScenarios.CarQuitAt + 8500;

    private static (RowWalker.Walked A1, RowWalker.Walked A2, RowWalker.Walked B) Walk(string row, Wrong w)
    {
        var p = Build(row);
        var release = row == "car-hold-join" ? RowsAScenarios.CarQuitAt + 13000 : ModelRelease;
        // The game's state that a step changes: the timer of B's rejoin (the join row) and of B's speed on A's map (the member row).
        // The walk runs a step per frame, so a step after them reads what the game holds from their timer on.
        int? rejoined = null, lifted = null;
        RowWalker.Reader Reader() => Model(w, ModelHold, release, () => rejoined, () => lifted);
        void OnStep(int timer, PlanStep step)
        {
            if (step.Verb == "rejoin")
                rejoined ??= timer;
            if (step.Verb == "speed" && step.Args.Count == 2 && step.Args[1] == "0" && row == "car-hold-member")
                lifted ??= timer;
        }

        var a1 = RowWalker.Walk(p.PlanA, Start, Reader());
        var a2 = RowWalker.Walk(ARestart(p).Plan, Start + release, Reader(), extra: 400);
        var b = RowWalker.Walk(p.PlanB, Start, Reader(), OnStep);
        return (a1, a2, b);
    }

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    private static IEnumerable<string> Unmet(RowWalker.Walked w) =>
        w.Steps.Where(s => s.Step.Verb == "precondition" && !s.Ok).Select(s => s.Text);

    // ---- the rows against the models ----

    [TestCase("car-hold")]
    [TestCase("car-hold-join")]
    [TestCase("car-hold-member")]
    public void OnACorrectProduct_AllThreePlansPass_AndNoPreconditionIsUnmet(string row)
    {
        var (a1, a2, b) = Walk(row, new Wrong());

        a1.Passed.Should().BeTrue(Why(a1));
        b.Passed.Should().BeTrue(Why(b));
        a2.Passed.Should().BeTrue(Why(a2));
        b.Finished.Should().BeTrue();
        b.Steps.Count(s => s.Step.Verb is "expect-read" or "precondition").Should().BeGreaterThan(10, "the checks were exercised");
        Unmet(b).Should().BeEmpty();
        Unmet(a2).Should().BeEmpty();
    }

    [Test]
    public void CarHold_TheHookNotApplied_FailsOnTheFlag_OnEveryRole()
    {
        var (a1, a2, b) = Walk("car-hold", new Wrong(FlagOff: true));

        a1.Failed.Should().Contain(f => f.Text.StartsWith("held-active -: expected 1, read 0"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("held-active -: expected 1, read 0"));
        a2.Failed.Should().Contain(f => f.Text.StartsWith("held-active -: expected 1, read 0"));
    }

    [Test]
    public void CarHold_AHoldThatNeverStarts_FailsOnTheHeldCountAndMaps()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(NeverHeld: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected >=1"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("held-maps -: expected !none"));
    }

    [Test]
    public void CarHold_ACaravanObjectThatKeepsTicking_FailsOnItsPosition()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(ObjectTicks: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-pos 5000: expected tile=7"));
        b.Failed.Select(f => f.Text).Should().NotContain(t => t.StartsWith("caravan-food"), "the pawns stood: only the object moved");
    }

    [Test]
    public void CarHold_PawnsThatKeepTicking_FailOnFoodHealthAndRot()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(PawnsTick: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-food 5000"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-health 5000"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-rot 5000"));
        b.Failed.Select(f => f.Text).Should().NotContain(t => t.StartsWith("caravan-pos 5000"), "the object stood: only the people ticked");
    }

    [Test]
    public void CarHold_AControlCaravanThatDoesNotMove_IsAnUnmetPrecondition_NotAFailedHoldReading()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(ControlStill: true));

        Unmet(b).Should().Contain(t => t.StartsWith("control-moved: caravan-pos $bcar") || t.StartsWith("control-moved: caravan-pos 6000"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-food 6000"), "the control's food must change too: a frozen world");
    }

    // Re-review I-1: the preconditions that read what the product did are leg preconditions, so a failed hold reading still fails the run
    // (a frozen world, or a hold that drops the path, would otherwise be hidden behind inconclusive).
    [TestCase("car-hold")]
    [TestCase("car-hold-join")]
    [TestCase("car-hold-member")]
    public void ThePreconditionsThatReadTheProduct_AreLegPreconditions_TheOnesOfTheSeedAndTheControlAreNot(string row)
    {
        var steps = Build(row).PlanB.Steps.Where(s => s.Verb == "precondition").ToList();
        foreach (var name in new[] { "held-path-left", "held-not-resting", "control-moved" })
            foreach (var s in steps.Where(s => s.Args[3] == name))
                s.Args.Should().HaveCount(5, name).And.Contain("leg", name);
        foreach (var name in new[] { "b-colonists", "held-pos-real", "control-path-left", "control-not-resting" })
            foreach (var s in steps.Where(s => s.Args[3] == name))
                s.Args.Should().HaveCount(4, name);
    }

    [Test]
    public void CarHold_AFrozenWorld_FailsTheChecks_AndTheControlThatDidNotMoveOnlyAddsALegPrecondition()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(Frozen: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("world-ticks -: expected !"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("caravan-food 6000: expected !"));
        b.Steps.Single(s => s.Step.Verb == "precondition" && s.Step.Args[3] == "control-moved").Step.Args.Should().Contain("leg");
    }

    // Re-review I-2: after the reload the join row proves the world ticks and the control's food falls, as car-hold does.
    [Test]
    public void CarHoldJoin_AWorldThatStandsStillBetweenTheBaselineAndTheReload_CannotPass()
    {
        var (_, _, ok) = Walk("car-hold-join", new Wrong());
        ok.Passed.Should().BeTrue(Why(ok));
        var join = Build("car-hold-join").PlanB.Steps.Select(Line).ToList();
        var settle = join.FindIndex(l => l.EndsWith("expect-read world-ticks - *"));
        join.FindIndex(settle, l => l.EndsWith("expect-read world-ticks - !$w0")).Should().BeGreaterThan(settle);
        join.FindIndex(settle, l => l.EndsWith("expect-read caravan-food $bcar !$cf")).Should().BeGreaterThan(settle);

        var (_, _, frozen) = Walk("car-hold-join", new Wrong(Frozen: true));

        frozen.Failed.Should().Contain(f => f.Text.StartsWith("world-ticks -: expected !"));
        frozen.Failed.Should().Contain(f => f.Text.StartsWith("caravan-food 6000: expected !"));
    }

    [Test]
    public void CarHold_AHoldThatNeverLifts_FailsTheReleaseOnBothRoles()
    {
        var (_, a2, b) = Walk("car-hold", new Wrong(NeverReleased: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected 0"));
        a2.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected 0"));
        a2.Failed.Should().Contain(f => f.Text.StartsWith("caravan-pos 5000: expected !tile=7"));
    }

    // ---- the preconditions: a run where they did not come about is neither pass nor fail ----

    [Test]
    public void CarHold_ACaravanThatDoesNotExist_ReadsNoneTwice_AndIsAnUnmetPrecondition_NotAPass()
    {
        // Before the fix the four equalities passed with none against none.
        var (_, _, b) = Walk("car-hold", new Wrong(NoCaravan: true));

        Unmet(b).Should().Contain(t => t.StartsWith("held-pos-real: caravan-pos 5000: expected !none, read none"));
        Unmet(b).Should().Contain(t => t.StartsWith("held-food-real"));
        Unmet(b).Should().Contain(t => t.StartsWith("held-rot-real"));
    }

    [TestCase("car-hold")]
    [TestCase("car-hold-join")]
    [TestCase("car-hold-member")]
    public void ACaravanWithNoPathLeft_IsAnUnmetPrecondition(string row)
    {
        var (_, _, b) = Walk(row, new Wrong(NoPath: true));

        Unmet(b).Should().Contain(t => t.StartsWith("held-path-left: caravan-path 5000: expected >=3000, read 0"));
    }

    [TestCase("car-hold")]
    [TestCase("car-hold-join")]
    public void ACaravanInTheNightRest_IsAnUnmetPrecondition_SoTheEqualPositionIsNeverVacuous(string row)
    {
        var (_, _, b) = Walk(row, new Wrong(Resting: true));

        Unmet(b).Should().Contain(t => t.StartsWith("held-not-resting: caravan-rest 5000: expected >=3000, read 0"));
        Unmet(b).Should().Contain(t => t.StartsWith("control-not-resting"));
    }

    [Test]
    public void ASeedCaravanThatCarriesNothingThatRots_IsALegPrecondition()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(NoRot: true));

        var rot = b.Steps.Single(s => s.Step.Verb == "precondition" && s.Step.Args[3] == "rot-items");
        rot.Ok.Should().BeFalse();
        rot.Step.Args.Should().HaveCount(5).And.Contain("leg");
        rot.Text.Should().Contain("expected >=1, read 0");
    }

    [Test]
    public void AColonyOfOneColonist_IsAnUnmetPrecondition_BeforeTheControlIsFormed()
    {
        var (_, _, b) = Walk("car-hold", new Wrong(OneColonist: true));

        Unmet(b).Should().Contain(t => t.StartsWith("b-colonists: colonists 1: expected >=2, read 1"));
    }

    // ---- car-hold-join ----

    [Test]
    public void CarHoldJoin_AReloadThatLosesTheHeldSet_FailsTheReadingsAfterTheRejoin()
    {
        var (_, _, b) = Walk("car-hold-join", new Wrong(JoinLosesTheHold: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected >=1"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("held-maps -: expected !none"));
    }

    // ---- car-hold-member ----

    [Test]
    public void CarHoldMember_AMapThatStaysHeldAfterBStartsIt_FailsTheLift()
    {
        var (_, _, b) = Walk("car-hold-member", new Wrong(MemberNeverLifts: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("held-maps -: expected none, read 0"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected 0, read 1"));
    }

    // ---- the docs ----

    [Test]
    public void TheDocs_NameTheRowsTheirControlsAndTheLimits_AndSayR_CAR5IsNewAndUnproven()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("R-CAR1").And.Contain("R-CAR2").And.Contain("R-CAR5").And.Contain("car-hold")
            .And.Contain("held-active").And.Contain("PawnHoldActive").And.Contain("caravan-rot");
        docs.Should().Contain("Held caravans active", "the desync report line, which a desync file shows and no row reads");
        var pods = docs.Substring(docs.IndexOf("**R-CAR5 `car-pods`", StringComparison.Ordinal));
        pods.Should().Contain("new").And.Contain("unproven").And.Contain("BeginLeave").And.Contain("PassOverTicks")
            .And.Contain("pods-in-flight").And.Contain("inconclusive").And.Contain("L425");
        docs.Should().NotContain("The flight takes some thousand timers");
        docs.Should().NotContain("R-CAR5 is BLOCKED");
        docs.Should().Contain("run car-pods --seed two-colony-trade");
    }

    // ---- car-pods (R-CAR5) ----

    [Test]
    public void CarPods_ALaunchesAndQuitsWhenThePodsAreInFlight_AfterBHasLeft()
    {
        var p = Build("car-pods", debug: false);
        var a = p.PlanA.Steps.Select(Line).ToList();
        var b = p.PlanB.Steps.Select(Line).ToList();

        var launch = a.FindIndex(l => l.Contains($"timer >= {T(RowsAScenarios.PodsLaunchAt)} launch-pods 9100 200 1 30,31"));
        launch.Should().BeGreaterThan(-1);
        // The launched pods rise on A's map for 220 ticks before they are in flight (rig round 4: A quit in the pass of the launch, the
        // pause came 9 timers later and B's join point world held no flight). A watches for the flight, writes the state of the
        // transporters and quits on that signal.
        a[launch + 1].Should().Be($"timer >= {T(RowsAScenarios.PodsLaunchAt)} wait-read pods-progress - !none pods-left");
        a[launch + 2].Should().Be("event pods-left expect-read pods-state - *");
        a[launch + 3].Should().Be("event pods-left quit-save");
        b.Should().Contain($"timer >= {T(RowsAScenarios.PodsBQuitAt)} quit-save", "B leaves first so that A is the last player at its quit");
        RowsAScenarios.PodsLaunchAt.Should().BeGreaterThan(RowsAScenarios.PodsBQuitAt + 1000, "B's exit is done when A quits");
        var restarts = p.Actions.OfType<RestartInstanceAfterQuit>().ToList();
        restarts.Select(r => (r.Role, r.AfterExitOf, r.AfterPlayingOf)).Should().Equal(("b", "a", null), ("a", null, "b"));
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
    }

    [Test]
    public void CarPods_BReadsTheHoldAndThePods_BeforeItPressesASpeed_AndTheTimingFactIsARunPrecondition()
    {
        var b2 = Build("car-pods", debug: false).Actions.OfType<RestartInstanceAfterQuit>().First().Plan.Steps.Select(Line).ToList();

        // The transporters of the world B loaded are an event of their own, read before the precondition and again at the end.
        var state = b2.FindIndex(l => l.EndsWith("expect-read pods-state - *"));
        b2.FindIndex(l => l.EndsWith("precondition pods-progress - !none pods-in-flight")).Should().BeGreaterThan(state);
        state.Should().BeGreaterThan(-1);
        b2.Count(l => l.EndsWith("expect-read pods-state - *")).Should().Be(2, "at the start of B's return and at the end");
        var pre = b2.FindIndex(l => l.EndsWith("precondition pods-progress - !none pods-in-flight"));
        var keep = b2.FindIndex(l => l.EndsWith("expect-read pods-progress - *>p0"));
        var speed = b2.FindIndex(l => l.Contains(" speed 3 1"));
        var same = b2.FindIndex(l => l.EndsWith("expect-read pods-progress - $p0"));
        var live = b2.FindIndex(l => l.EndsWith("expect-read world-ticks - !$w0"));
        new[] { pre, keep, speed, live, same }.Should().BeInAscendingOrder().And.NotContain(-1);
        b2[pre].Split(' ').Should().HaveCount(6).And.NotContain("leg", "a run precondition: a fact of the run's timing read before the world ticked");
        b2.Should().Contain(l => l.EndsWith("expect-read held-active - 1"));
        b2.Should().Contain(l => l.EndsWith("expect-read held-maps - !none"));
        b2.Should().Contain(l => l.EndsWith("expect-read held-objects - >=1"));
        b2.Should().Contain(l => l.EndsWith("expect-read held-objects - 0"));
        b2.Should().Contain(l => l.EndsWith("expect-read pods-progress - none"));
        b2.Should().Contain(l => l.EndsWith("expect-read thing-cell 9101 !gone"));
    }

    // The pods model: B plays from `bPlaysAt`; the world ticks only after B pressed the speed on its map; A's colony is held until
    // `releaseAt`. Wrong products: the pods fly while held; the pods landed before the hold began; no hold at all.
    private sealed record PodsWrong(bool Flies = false, bool LandedBeforeHold = false, bool NoHold = false, bool Frozen = false);

    private static (RowWalker.Walked B, RowWalker.Walked A2) WalkPods(PodsWrong w)
    {
        var p = Build("car-pods", debug: false);
        var restarts = p.Actions.OfType<RestartInstanceAfterQuit>().ToList();
        var end = Start + RowsAScenarios.DefaultTicks("car-pods");
        var release = end - 1500; // A is back and its colony released well before the end reads
        int? pressed = null;
        string Read(int timer, string key, string subject)
        {
            var running = pressed != null && timer >= pressed;
            var released = timer >= release;
            var held = !w.NoHold && !released;
            var ticks = w.Frozen ? 100 : running ? timer - pressed!.Value + 100 : 100;
            // the pods' share flown: fixed while held (the world ticks, the object does not), advancing when not held, landed at 1
            var flown = held && !w.Flies ? 0.03 : Math.Min(1.0, 0.03 + (running ? (timer - pressed!.Value) * 0.001 : 0));
            var landed = w.LandedBeforeHold || released && !w.NoHold && timer >= release + 100 || (!held && flown >= 1.0);
            return key switch
            {
                "held-active" => "1",
                "held-maps" => held ? "0" : "none",
                "held-objects" => held && !landed ? "1" : "0",
                "pods-progress" => landed ? "none" : $"n=1,pct={flown:F4}",
                "pods-state" => landed ? "leaving=0,flying=0,ids=-,fac=-,held=0,incoming=0" : "leaving=0,flying=1,ids=7,fac=16,held=1,incoming=0",
                "world-ticks" => $"{ticks}/{ticks * 6}",
                "thing-cell" => landed ? "(10, 0, 10)" : "gone",
                _ => throw new InvalidOperationException(key),
            };
        }

        void OnStep(int timer, PlanStep step)
        {
            if (step.Verb == "speed" && step.Args.Count == 2 && step.Args[1] == "1")
                pressed ??= timer;
        }

        var b = RowWalker.Walk(restarts[0].Plan, Start + 8000, Read, OnStep, extra: 400);
        var a2 = RowWalker.Walk(restarts[1].Plan, release - 100, Read, extra: 400);
        return (b, a2);
    }

    // A's plan: the pods rise on the map first (the world object appears `RisingTimers` after the launch), A quits only after, and the
    // state read before the quit is an event. A model whose pods never leave keeps A from the quit (no cursor to the end).
    private static RowWalker.Walked WalkPodsA(int? risingTimers)
    {
        var p = Build("car-pods", debug: false);
        var launched = long.MaxValue / 4;
        string Read(int timer, string key, string subject) => key switch
        {
            "held-active" => "1",
            "pods-progress" => timer >= launched + (risingTimers ?? int.MaxValue) ? "n=1,pct=0.0000" : "none",
            "pods-state" => timer >= launched + (risingTimers ?? int.MaxValue)
                ? "leaving=0,flying=1,ids=7,fac=16,held=0,incoming=0" : "leaving=1,flying=0,ids=-,fac=-,held=0,incoming=0",
            _ => "1",
        };
        void OnStep(int timer, PlanStep step)
        {
            if (step.Verb == "launch-pods")
                launched = timer;
        }

        return RowWalker.Walk(p.PlanA, Start + RowsAScenarios.PodsLaunchAt, Read, OnStep, extra: 600);
    }

    [Test]
    public void CarPods_AQuitsOnlyAfterThePodsAreInFlight_AndWritesTheirStateFirst()
    {
        var a = WalkPodsA(risingTimers: 37);

        a.Finished.Should().BeTrue();
        var launch = a.Steps.Single(s => s.Step.Verb == "launch-pods").Timer;
        var quit = a.Steps.Single(s => s.Step.Verb == "quit-save").Timer;
        quit.Should().BeGreaterThanOrEqualTo(launch + 37, "A quits when the flight has begun, not in the pass of the launch");
        var state = a.Steps.Single(s => s.Step.Verb == "expect-read" && s.Step.Args[0] == "pods-state");
        state.Text.Should().Contain("flying=1");
        state.Timer.Should().BeLessThanOrEqualTo(quit);
        a.Binds.Should().ContainKey("pods-left");
    }

    [Test]
    public void CarPods_PodsThatNeverLeave_KeepAFromTheQuit_NotAPass()
    {
        var a = WalkPodsA(risingTimers: null);

        a.Finished.Should().BeFalse("no flight, no signal, no quit: the run ends on the rig's limit and names the missing flight");
        a.Reached("quit-save").Should().BeFalse();
    }

    [Test]
    public void CarPods_OnACorrectProduct_BothPlansPass_AndNothingIsUnmet()
    {
        var (b, a2) = WalkPods(new PodsWrong());

        b.Passed.Should().BeTrue(Why(b));
        a2.Passed.Should().BeTrue(Why(a2));
        Unmet(b).Should().BeEmpty();
        b.Steps.Count(s => s.Step.Verb is "expect-read" or "precondition").Should().BeGreaterThan(8);
    }

    [Test]
    public void CarPods_PodsThatFlyWhileHeld_FailTheProgressRead()
    {
        var (b, _) = WalkPods(new PodsWrong(Flies: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("pods-progress -: expected n=1,pct=0.0300"));
        Unmet(b).Should().BeEmpty("the precondition read is before the world ticked: a product that lets the pods fly is a failure, not inconclusive");
    }

    [Test]
    public void CarPods_NoHoldAtAll_FailsTheHeldReads()
    {
        var (b, _) = WalkPods(new PodsWrong(NoHold: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("held-maps -: expected !none"));
        b.Failed.Should().Contain(f => f.Text.StartsWith("held-objects -: expected >=1"));
    }

    [Test]
    public void CarPods_PodsThatLandedBeforeTheHoldBegan_AreAnUnmetPrecondition_NeverAPass()
    {
        var (b, _) = WalkPods(new PodsWrong(LandedBeforeHold: true));

        Unmet(b).Should().ContainSingle().Which.Should().StartWith("pods-in-flight: pods-progress -: expected !none, read none");
    }

    [Test]
    public void CarPods_AFrozenWorld_FailsTheClockRead()
    {
        var (b, _) = WalkPods(new PodsWrong(Frozen: true));

        b.Failed.Should().Contain(f => f.Text.StartsWith("world-ticks -: expected !"));
    }

    [Test]
    public void TheDocs_GiveEachRowItsCommandVerdictControlPreconditionsAndEvents()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("### Held caravans (R-CAR1", StringComparison.Ordinal);
        var next = docs.IndexOf("\n## ", start, StringComparison.Ordinal);
        var section = next < 0 ? docs.Substring(start) : docs.Substring(start, next - start);
        foreach (var row in Rows)
            section.Should().Contain($"run {row} --seed two-colony-trade");
        section.Should().Contain("R-CAR3").And.Contain("R-CAR4").And.Contain("`inconclusive`").And.Contain("precondition")
            .And.Contain("held-path-left").And.Contain("held-not-resting").And.Contain("control-moved").And.Contain("rot-items")
            .And.Contain("b-colonists").And.Contain("night rest");
        section.Should().NotContain("the plan of this task named only the five checks above");
        section.Should().NotContain("no cache fill");
        section.Should().Contain("deterministic caches");
        section.Should().Contain("`car-hold` and `car-hold-join` need `--debugmode` because `form-instant`");
    }

    private static string Root(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative);
    }
}
