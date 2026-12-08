using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// The ritual obligation rows (`ritual-new-colony`, `ritual-repair`) and their keys: the pure rules (RitualRows), the plans, a model run of
/// each plan against a product that is right and against each wrong product the row names, and the driver's and the docs' wiring.
/// The model answers the reads of one colony set; it checks the plans' logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsRitualTest
{
    private static RitualCoverage C(string ritual, int covered, int should) => new(ritual, covered, should);

    [Test]
    public void TheGapsText_NamesNoGapNoRitualNobodyOrTheCoverage()
    {
        RitualRows.GapsText([]).Should().Be("no-ritual");
        RitualRows.GapsText([C("Scarification", 0, 0), C("Blinding", 0, 0)]).Should().Be("nobody", "a reading with nobody to cover proves nothing");
        RitualRows.GapsText([C("Scarification", 4, 4), C("Blinding", 4, 4)]).Should().Be("none");
        RitualRows.GapsText([C("Scarification", 0, 4), C("Blinding", 0, 4)]).Should().Be("Scarification=0/4,Blinding=0/4");
        RitualRows.GapsText([C("Scarification", 4, 4), C("Blinding", 3, 4)]).Should().Be("Scarification=4/4,Blinding=3/4");
        RitualRows.GapsText([C("Blinding", 2, 2)]).Should().Be("none");
        RitualRows.GapsText([C("Scarification", 0, 0), C("Blinding", 1, 2)]).Should().Be("Scarification=0/0,Blinding=1/2");
    }

    [Test]
    public void TheGapCount_IsTheMissingObligations_AndMinusOneForAReadingThatIsNoCount()
    {
        RitualRows.GapCount([]).Should().Be(-1);
        RitualRows.GapCount([C("Scarification", 0, 0)]).Should().Be(-1);
        RitualRows.GapCount([C("Scarification", 4, 4), C("Blinding", 4, 4)]).Should().Be(0);
        RitualRows.GapCount([C("Scarification", 0, 4), C("Blinding", 1, 4)]).Should().Be(7);
        RitualRows.GapCount([C("Scarification", 5, 4)]).Should().Be(0, "an obligation beyond the colonists that should hold one is no gap");
    }

    [Test]
    public void TheListText_IsTheSortedIdsOrADash_AndThePhaseIsThePositionInTheGameDay()
    {
        RitualRows.ListText([]).Should().Be("-");
        RitualRows.ListText([30, 4, 17]).Should().Be("4+17+30");
        RitualRows.Phase(30000).Should().Be(30000);
        RitualRows.Phase(90001).Should().Be(30001);
        RitualRows.Phase(60000).Should().Be(0);
        RitualRows.PhaseText(-1).Should().Be("gone");
        RitualRows.PhaseText(125000).Should().Be("5000");
        // The repair offset is the product's (RitualRepairRule): the rule is common code the tests project compiles.
        RitualRows.DayTicks.Should().Be(Multiplayer.Common.Multifaction.RitualRepairRule.DayTicks);
        RitualRows.RepairOffset.Should().Be(Multiplayer.Common.Multifaction.RitualRepairRule.RepairOffset);
    }

    [TestCase("ritual-gaps newest none", null)]
    [TestCase("ritual-gaps 16 none", null)]
    [TestCase("ritual-gaps $aFaction none", null)]
    [TestCase("ritual-gaps spectator none", null)]
    [TestCase("ritual-gaps x none", "expect-read: ritual-gaps needs a faction id, spectator or newest, got 'x'")]
    [TestCase("ritual-gap-count newest >=1", null)]
    [TestCase("colony-ticks newest *>t", null)]
    [TestCase("repair-phase $aMap <28000", null)]
    [TestCase("repair-phase newest <28000", "expect-read: repair-phase needs a map id, got 'newest'")]
    public void TheKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheVerb_IsATickVerbWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["ritual-read"].Should().Be((0, 0));
        PlanVerbs.TickVerbs.Should().Contain("ritual-read");
        PlanVerbs.TickOnlyVerbs.Should().NotContain("ritual-read");
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"ritual-read\"] = runner => new RitualReadVerb(runner)");
        File.ReadAllText(Root("Source/HarnessDriver/RitualReads.cs")).Should().Contain("class RitualReadVerb").And.Contain("Reads.Write(");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("| `ritual-read` |");
        var tick = PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen tick == 500 do ritual-read\n");
        tick.Steps.Single().Verb.Should().Be("ritual-read");
    }

    [Test]
    public void TheDriver_ReadsPureState_OfTheColonyNamed_ByTheGamesOwnRule()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/RitualReads.cs"));
        reads.Should().Contain("RitualObligationTrigger_Scarification").And.Contain("RitualObligationTrigger_Blinding")
            .And.Contain("RequiredScars").And.Contain("HediffDefOf.Scarification").And.Contain("BodyPartDefOf.Eye")
            .And.Contain("activeObligations").And.Contain("RitualRows.GapsText(").And.Contain("RitualRows.GapCount(");
        reads.Should().NotContain("Faction.OfPlayer", "the roles of a multifaction game differ in it").And.NotContain("PushFaction")
            .And.NotContain("Rand.").And.NotContain(".Send(").And.NotContain("Notify_GameStarted");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[] { "ritual-gaps", "ritual-gap-count", "colony-ticks", "repair-phase" })
            verbs.Should().Contain($"case \"{key}\":");
    }

    // ---- the model ----

    private enum Wrong { None, NoNewColonyCall, NoRepair, PatchOff, NoRitualPreset, SeedHealed, RepairOnOnePcOnly, LatePhase, ColonyRuns }

    private sealed class Model(Wrong wrong, string role)
    {
        public int GapsOfNewest(int timer) => wrong == Wrong.NoNewColonyCall ? 4 : 0;

        public string Read(int timer, string key, string subject)
        {
            const int createdAt = Start + 4000;
            switch (key)
            {
                case "colonies": return timer >= createdAt ? "2" : "1";
                case "colony-ticks": return wrong == Wrong.ColonyRuns ? (timer * 6).ToString() : "1234";
                case "patch": return wrong == Wrong.PatchOff && subject == "ideo-recache" ? "off:original-gone" : "ok";
                case "ritual-gap-count":
                    if (wrong == Wrong.NoRitualPreset) return "-1";
                    if (subject == "newest") return GapsOfNewest(timer).ToString();
                    return Repaired(timer, subject) ? "0" : "4";
                case "ritual-gaps":
                    if (wrong == Wrong.NoRitualPreset) return "no-ritual";
                    if (subject == "newest") return GapsOfNewest(timer) == 0 ? "none" : "Scarification=0/4,Blinding=0/4";
                    return Repaired(timer, subject) ? "none" : "Scarification=0/4,Blinding=0/4";
                case "repair-phase": return (Phase(timer, subject)).ToString();
                default: return "x";
            }
        }

        private int StartPhase(string map) => wrong == Wrong.LatePhase ? 40000 : map == "0" ? 10000 : 20000;

        private int Phase(int timer, string map) => (StartPhase(map) + Math.Max(0, timer - Start) * 6) % 60000;

        // The first repair tick of a colony's map: the timer at which its phase crosses 30000.
        private bool Repaired(int timer, string faction)
        {
            if (wrong == Wrong.SeedHealed) return true;
            if (wrong == Wrong.NoRepair) return false;
            if (wrong == Wrong.RepairOnOnePcOnly && role == "b") return false;
            var map = faction == "16" ? "0" : "1";
            var days = StartPhase(map) < 30000 ? 0 : 1;
            var crossing = Start + ((30000 - StartPhase(map) + 60000 * days) / 6);
            return timer > crossing;
        }
    }

    private static RowWalker.Walked Walk(Plan plan, string role, Wrong wrong)
    {
        // The tick steps leave the cursor in the runner (SkipTickSteps); the walk takes the cursor's steps only.
        var cursor = plan with { Steps = plan.Steps.Where(s => s.Condition.Kind != ConditionKind.TickEquals).ToList() };
        var model = new Model(wrong, role);
        return RowWalker.Walk(cursor, Start, model.Read);
    }

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    // ---- ritual-new-colony ----

    [Test]
    public void TheNewColonyRow_RunsOnTheMfSeed_AndCreatesTheColonyFromThePreset()
    {
        DlcRowsScenarios.SeedOf("ritual-new-colony").Should().Be("mf");
        var plan = Build("ritual-new-colony");
        var b = Lines(plan.PlanB);
        b.Should().Contain(l => l.EndsWith("select-tile 6 12"));
        b.Should().Contain(l => l.Contains("create-faction HarnessColonyB --ideo Blindness_Cult --structure random"));
        b.Should().NotContain(l => l.Contains(" colony") && l.Contains("speed"), "the new colony's map stays paused: no tick, no member event, no repair");
        var seed = SeedOf("ritual-new-colony");
        Scenarios.Refusal("ritual-new-colony", seed).Should().BeNull();
        var two = new SeedInfo("two", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        Scenarios.Refusal("ritual-new-colony", two).Should().Contain("exactly one colony");
        Scenarios.Refusal("ritual-new-colony", new SeedInfo("plain", false, false, 16, [0], null, Start, 1)).Should().Contain("multifaction");
        Scenarios.Refusal("ritual-new-colony", new SeedInfo("sync", true, false, 16, [0], [new SeedColony(16, 0)], Start, 1)).Should().Contain("async time");
        Scenarios.PlannedMinutes("ritual-new-colony", 12000).Should().Be(Scenarios.PlannedMinutes("pair-run", 12000) + 3);
    }

    [Test]
    public void TheNewColonyRow_ReadsAfterTheCreation_WithLegPreconditions_AndChecksForTheGapsAndThePatches()
    {
        var plan = Build("ritual-new-colony");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(p);
            var t = $"timer >= {Start + DlcRowsScenarios.NewColonyReadAt}";
            lines.Should().Contain($"{t} precondition colonies - 2 colony-made leg");
            lines.Should().Contain($"{t} precondition ritual-gap-count newest !-1 ritual-present leg");
            lines.Should().Contain($"{t} expect-read ritual-gaps newest none");
            lines.Should().Contain($"{t} expect-read ritual-gap-count newest 0");
            lines.Should().Contain($"{t} expect-read patch ideo-recache ok").And.Contain($"{t} expect-read patch ideo-tracker ok");
            lines.Should().Contain($"timer >= {Start + DlcRowsScenarios.NewColonyReadAgain} precondition colony-ticks newest $colonyTicks colony-stood-still leg");
            lines.Should().Contain($"timer >= {Start + DlcRowsScenarios.NewColonyReadAgain} expect-read ritual-gaps newest none");
            // The preconditions are legs (the other legs decide): none is run scope, because each reads what the product made.
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
            p.Steps.Where(s => s.Verb == "ritual-read").Select(s => s.Condition.Number - Start).Should()
                .Equal(DlcRowsScenarios.NewColonyReadAt + 100, DlcRowsScenarios.NewColonyReadAgain + 100);
            p.Steps.Where(s => s.Verb == "ritual-read").Should().OnlyContain(s => s.Condition.Kind == ConditionKind.TickEquals);
        }

        DlcRowsScenarios.NewColonyReadAgain.Should().BeLessThan(DlcRowsScenarios.DefaultTicks("ritual-new-colony") - 1000);
    }

    [Test]
    public void TheNewColonyRow_PassesOnTheProduct_AndFailsOnEachWrongProduct()
    {
        var plan = Build("ritual-new-colony");
        foreach (var (p, role) in new[] { (plan.PlanA, "a"), (plan.PlanB, "b") })
        {
            var good = Walk(p, role, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));
            good.Steps.Count(s => s.Step.Verb == "expect-read").Should().BeGreaterThan(5);

            // The missing call of the new colony: the gap stays on a map that never ticks.
            var none = Walk(p, role, Wrong.NoNewColonyCall);
            none.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("ritual-gaps newest: expected none, read Scarification=0/4,Blinding=0/4"))
                .And.Contain(t => t.Contains("ritual-gap-count newest: expected 0, read 4"));
            none.Failed.Count(f => f.Step.Verb == "expect-read").Should().Be(3, "the gap read at both timers and the count");

            // A patch that failed silently is a check that fails by name.
            Walk(p, role, Wrong.PatchOff).Failed.Select(f => f.Text).Should().ContainSingle(t => t.StartsWith("patch ideo-recache:"));

            // A preset with neither ritual: the checks fail with the reading `no-ritual`, and the leg precondition is unmet.
            var bad = Walk(p, role, Wrong.NoRitualPreset);
            bad.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("read no-ritual"));
            bad.Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("ritual-present:"));

            // A colony whose map ran (a member event or the repair could have made the obligations): the leg precondition is unmet.
            var ran = Walk(p, role, Wrong.ColonyRuns);
            ran.Failed.Should().ContainSingle(f => f.Step.Verb == "precondition" && f.Text.StartsWith("colony-stood-still:"));
        }
    }

    // ---- ritual-repair ----

    [Test]
    public void TheRepairRow_RunsOnTheTwoColonySeed_AndTakesAJoinPointBeforeAndAfterTheRepair()
    {
        var plan = Build("ritual-repair");
        DlcRowsScenarios.SeedOf("ritual-repair").Should().Be("dlc-two-colony");
        DlcRowsScenarios.Required["ritual-repair"].Should().Equal("aFaction", "bFaction", "aMap", "bMap");
        plan.Actions.OfType<ConsoleAfterEvent>().Select(a => (a.Role, a.Event, a.DelaySeconds, a.Command)).Should().Equal(
            ("a", "readmatch", 2, "joinpoint"), ("b", "readmatch", 2, "joinpoint"), ("b", "readmatch", 45, "joinpoint"));

        var a = Lines(plan.PlanA);
        var t = $"timer >= {Start + 300}";
        // The preconditions are seed facts (run scope): both colonies lack obligations, A's repair tick is still ahead.
        a.Should().Contain($"{t} precondition ritual-gap-count 16 >=1 a-colony-has-gaps");
        a.Should().Contain($"{t} precondition ritual-gap-count 18 >=1 b-colony-has-gaps");
        a.Should().Contain($"{t} precondition repair-phase 0 <28000 a-phase-early");
        a.Where(l => l.Contains("precondition")).Should().NotContain(l => l.EndsWith(" leg"));
        // A's first watcher is the near-repair one: the join point of the plan keys on A's first readmatch.
        var watchers = plan.PlanA.Steps.Where(s => s.Verb == "wait-read").Select(s => s.Args[3]).ToList();
        watchers.Should().Equal("near-repair", "healed-a");
        plan.PlanB.Steps.Where(s => s.Verb == "wait-read").Select(s => s.Args[3]).Should().Equal("healed-b");
        a.Should().Contain($"{t} wait-read repair-phase 0 >=28000 near-repair");
        a.Should().Contain($"{t} wait-read ritual-gap-count 16 0 healed-a");
        // The join point leaves 2,000 ticks (about 330 timers at 6 ticks a timer) before the repair tick, which is more than the
        // 2 seconds of the rig's delay plus the snapshot at the pace the rig plays at (about 53 timers a second).
        (RitualRows.RepairOffset - DlcRowsScenarios.RepairNearPhase).Should().BeGreaterThanOrEqualTo(2000);
        DlcRowsScenarios.RepairNearPhase.Should().BeLessThan(RitualRows.RepairOffset);
    }

    [Test]
    public void TheRepairRow_ReadsBothColoniesAtTheEnd_ComparesTheObligationsOfBothPCs_AndLastsADayAndAHalf()
    {
        var plan = Build("ritual-repair");
        var end = Start + DlcRowsScenarios.RepairEndRead;
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(p);
            foreach (var faction in new[] { "16", "18" })
            {
                lines.Should().Contain($"timer >= {end} expect-read ritual-gaps {faction} none");
                lines.Should().Contain($"timer >= {end} expect-read ritual-gap-count {faction} 0");
            }

            lines.Should().Contain($"timer >= {end} expect-read patch ideo-recache ok");
            var reads = p.Steps.Where(s => s.Verb == "ritual-read").Select(s => s.Condition.Number - Start).ToList();
            reads.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
            reads.Count.Should().BeGreaterThanOrEqualTo(8);
            reads.Should().OnlyContain(t => t >= 900 && t <= DlcRowsScenarios.RepairTicks - 120);
        }

        // 60,000 ticks of the map clock a day, 6 ticks a timer at speed 3: the run plays more than a day after its start, so a
        // colony whose map is in the first half of its day and one in the second both pass a repair tick.
        (DlcRowsScenarios.RepairEndRead * 6).Should().BeGreaterThan(RitualRows.DayTicks);
        DlcRowsScenarios.RepairEndRead.Should().BeLessThan(DlcRowsScenarios.RepairTicks - 120);
        Scenarios.PlannedMinutes("ritual-repair", DlcRowsScenarios.RepairTicks).Should().Be(Scenarios.PlannedMinutes("pair-run", DlcRowsScenarios.RepairTicks) + 4);
    }

    [Test]
    public void TheRepairRow_PassesOnTheProduct_FailsWithoutTheRepairOrOnOnePc_AndIsInconclusiveWhenTheSeedHasNoGapOrAPhaseTooLate()
    {
        var plan = Build("ritual-repair");
        foreach (var (p, role) in new[] { (plan.PlanA, "a"), (plan.PlanB, "b") })
        {
            var good = Walk(p, role, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // No repair at all: both colonies still have their gaps at the end.
            var none = Walk(p, role, Wrong.NoRepair);
            none.Failed.Where(f => f.Step.Verb == "expect-read").Select(f => f.Text).Should()
                .Contain(t => t.Contains("ritual-gaps 16: expected none, read Scarification=0/4,Blinding=0/4"))
                .And.Contain(t => t.Contains("ritual-gap-count 18: expected 0, read 4"));
        }

        // One PC that does not repair: its own reads fail (the other role's pass), and the read events differ.
        Walk(plan.PlanB, "b", Wrong.RepairOnOnePcOnly).Failed.Should().Contain(f => f.Step.Verb == "expect-read");
        Walk(plan.PlanA, "a", Wrong.RepairOnOnePcOnly).Passed.Should().BeTrue();

        // A seed whose colonies have no gap at the start (already healed): the run-scope precondition is unmet, never a fail of a check.
        var healed = Walk(plan.PlanA, "a", Wrong.SeedHealed);
        healed.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
        healed.Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("a-colony-has-gaps:"));
        // A phase of A's map past the near mark: the repair tick is a day away.
        var late = Walk(plan.PlanA, "a", Wrong.LatePhase);
        late.Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("a-phase-early:"));
    }

    [Test]
    public void TheDocs_NameTheKeysTheVerbAndTheRows()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "ritual-gaps", "ritual-gap-count", "colony-ticks", "repair-phase" })
            section.Should().Contain($"| `{key}` |", key);
        foreach (var row in new[] { "ritual-new-colony", "ritual-repair" })
        {
            var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains($"`{row}`") && l.Split('|').Length >= 8);
            line.Split('|').Length.Should().Be(8, $"{row}: row, seed, plays, wrong product, control, events");
        }
    }
}
