using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `ritual-funeral` (IDEO-3, K2: a funeral and a corpse obligation are stamped on the world clock whatever map made them) and the
/// keys `ritual-age`, `ritual-corpse-age` and `clock-gap`: the pure rules, the plan, a model run against a product that stamps the world
/// clock and against one that stamps the map clock, and the wiring.
/// </summary>
[TestFixture]
public class DlcRowsFuneralTest
{
    [Test]
    public void TheAgeText_IsTheWorldClockMinusTheNewestStamp_OrNoRitualOrNone()
    {
        RitualRows.AgeText(false, [], 5000).Should().Be("no-ritual");
        RitualRows.AgeText(true, [], 5000).Should().Be("none");
        RitualRows.AgeText(true, [4200], 5000).Should().Be("800");
        RitualRows.AgeText(true, [100, 4200, 3000], 5000).Should().Be("800", "the newest obligation");
        RitualRows.AgeText(true, [905000], 5000).Should().Be("-900000", "a stamp on the clock of a map that is ahead");
        RitualRows.AgeText(true, [-895000], 5000).Should().Be("900000", "a stamp on the clock of a map that is behind");
        RitualRows.ObligationLastsTicks.Should().Be(540000).And.Be(9 * 60000);
        // The game's own length: RitualObligation.StageDays ends at nine days (the tests project compiles no game code, so the number is checked in the doc).
    }

    [Test]
    public void TheStampsText_AndTheGapText_AreStableAndSortedAndSaySoWhenThereIsNoMap()
    {
        RitualRows.SkewText("none").Should().Be("0");
        RitualRows.SkewText("no-ritual").Should().Be("0");
        RitualRows.SkewText("-900000").Should().Be("-900000");
        RitualRows.SkewText("800").Should().Be("800");
        RitualRows.StampsText([]).Should().Be("-");
        RitualRows.StampsText([new(30, 1000), new(4, 2000), new(4, 500)]).Should().Be("4@500+4@2000+30@1000");
        RitualRows.GapText(905000, 5000).Should().Be("900000");
        RitualRows.GapText(5000, 905000).Should().Be("-900000");
        RitualRows.GapText(-1, 5000).Should().Be("gone");
    }

    [TestCase("ritual-age $aFaction ~20000/20000", null)]
    [TestCase("ritual-age newest !none", null)]
    [TestCase("ritual-corpse-age 16 !none", null)]
    [TestCase("ritual-age x none", "expect-read: ritual-age needs a faction id, spectator or newest, got 'x'")]
    [TestCase("ritual-corpse-skew $aFaction ~20000/20000", null)]
    [TestCase("clock-gap $bMap <=-540001", null)]
    [TestCase("clock-gap spectator 0", "expect-read: clock-gap needs a map id, got 'spectator'")]
    public void TheKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheAgeWindow_IsFarBelowTheNineDaysAndTheJump_AndTheGapIsMoreThanTheNineDays()
    {
        PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do expect-read ritual-age 16 " + DlcRowsScenarios.FuneralAgeWindow + "\n")
            .Steps.Should().HaveCount(1);
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "800").Should().BeTrue();
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "0").Should().BeTrue();
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "20000").Should().BeTrue();
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "-900000").Should().BeFalse("a stamp on a map clock that is ahead");
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "900000").Should().BeFalse("a stamp on a map clock that is behind");
        DlcChecks.ReadHolds(DlcRowsScenarios.FuneralAgeWindow, "-1").Should().BeFalse();
        DlcRowsScenarios.FuneralMinGap.Should().BeGreaterThan(RitualRows.ObligationLastsTicks);
        // The seed's own gaps (derive-clock-gap-seed.ps1 on dlc-two-colony: world 267,233 + 700,000, maps 313,546 + 1,300,000 and 314,863)
        // are more than the gap asked for, with a margin for the maps' drift over the row.
        (313546 + 1300000 - (267233 + 700000)).Should().BeGreaterThan(DlcRowsScenarios.FuneralMinGap + 100000);
        ((267233 + 700000) - 314863).Should().BeGreaterThan(DlcRowsScenarios.FuneralMinGap + 100000);
        DlcRowsScenarios.SeedOf("ritual-funeral").Should().Be("dlc-two-colony-gap");
    }

    [Test]
    public void ThePlan_KillsOnTheMapAheadAndOnTheMapBehind_OfASeedThatHoldsTheGap_AndJumpsNothing()
    {
        var plan = Build("ritual-funeral");
        DlcRowsScenarios.NeedsDebugMode("ritual-funeral").Should().BeTrue();
        Scenarios.NeedsDebugMode("ritual-funeral").Should().BeTrue();
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        string T(int t) => $"timer >= {Start + t}";
        // The seed facts, before any action (run scope): no funeral yet, and the two gaps the seed must hold (a plain seed ends inconclusive).
        a.Should().Contain($"{T(DlcRowsScenarios.ActAt - 100)} precondition ritual-age 16 none a-no-funeral");
        a.Should().Contain($"{T(DlcRowsScenarios.ActAt - 100)} precondition ritual-age 18 none b-no-funeral");
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt - 100)} precondition clock-gap 0 >=540001 a-map-ahead");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt - 100)} precondition clock-gap 1 <=-540001 b-map-behind");
            // `incrementtime` only writes the TickManager's scratch value under async time (rig round 6): no step jumps a clock
            lines.Should().NotContain(l => l.Contains("incrementtime") || l.Contains("world-view nomap"));
        }

        a.Where(l => l.Contains(" precondition ") && (l.Contains("no-funeral") || l.Contains("map-"))).Should().NotContain(l => l.EndsWith(" leg"));
        // A's map is ahead: the kill with the pawn tool (pinned) and the destroyed corpse.
        a.Should().Contain($"{T(DlcRowsScenarios.FuneralKillA)} devaction damagetodeath pawn $aPawn");
        a.Should().Contain($"{T(DlcRowsScenarios.FuneralCellA)} expect-read thing-cell $aPawn *>deathCell");
        a.Should().Contain($"{T(DlcRowsScenarios.FuneralDestroyA)} devaction destroy at $deathCell");
        a.Should().NotContain(l => l.Contains("damagetodeath pawn $bPawn"));
        // B kills on its own map, which is 15 days behind the world on the seed.
        b.Should().Contain($"{T(DlcRowsScenarios.FuneralKillB)} devaction damagetodeath pawn $bPawn");
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralReadA)} precondition ritual-age 16 !none a-funeral-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralReadA)} expect-read ritual-age 16 {DlcRowsScenarios.FuneralAgeWindow}");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralCorpseRead)} precondition ritual-corpse-age 16 !none a-corpse-obligation-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralCorpseRead)} expect-read ritual-corpse-skew 16 {DlcRowsScenarios.FuneralAgeWindow}");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralReadB)} precondition ritual-age 18 !none b-funeral-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralReadB)} expect-read ritual-age 18 {DlcRowsScenarios.FuneralAgeWindow}");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralStillThere)} expect-read ritual-age 18 !none");
            lines.Should().Contain($"{T(DlcRowsScenarios.FuneralStillThere)} expect-read patch ritual-clock ok");
            // Every precondition that reads what the row did is a leg; the seed's are run scope.
            lines.Where(l => l.Contains(" precondition ") && !l.Contains("no-funeral") && !l.Contains("map-")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        // The order of the row's own actions: bind, kill, destroy, kill B; the late read comes 900 timers after B's read.
        new[]
        {
            DlcRowsScenarios.FuneralBindAt, DlcRowsScenarios.FuneralKillA, DlcRowsScenarios.FuneralReadA,
            DlcRowsScenarios.FuneralDestroyA, DlcRowsScenarios.FuneralCorpseRead,
            DlcRowsScenarios.FuneralKillB, DlcRowsScenarios.FuneralReadB, DlcRowsScenarios.FuneralStillThere,
        }.Should().BeInAscendingOrder();
        (DlcRowsScenarios.FuneralStillThere - DlcRowsScenarios.FuneralReadB).Should().BeGreaterThanOrEqualTo(900);
        plan.PlanA.Steps.Where(s => s.Verb == "ritual-read").Select(s => s.Condition.Number - Start).Should().Equal(
            DlcRowsScenarios.FuneralReadA + 100, DlcRowsScenarios.FuneralCorpseRead + 100, DlcRowsScenarios.FuneralReadB + 100,
            DlcRowsScenarios.FuneralStillThere + 100);
        DlcRowsScenarios.FuneralStillThere.Should().BeLessThan(DlcRowsScenarios.FuneralTicks - 1000);
    }

    private enum Wrong { None, StampOnMapClock, NoGap, NoObligation, NoCorpseObligation }

    // A model of the colony set on the gap seed: A's map 646,313 ahead of the world, B's 652,370 behind; the kill of A's pawn at KillA + 100,
    // the destruction of its corpse at DestroyA + 100, the kill of B's at KillB + 100, and a funeral obligation of B stamped on the map
    // clock that is behind, which the world's ideo tick removes at once.
    private sealed class Model(Wrong wrong)
    {
        private static int At(int t) => Start + t + 100;

        public string Read(int timer, string key, string subject)
        {
            switch (key)
            {
                case "patch": return "ok";
                case "thing-cell": return "10,20";
                case "clock-gap":
                    if (subject == "0") return wrong == Wrong.NoGap ? "120" : "646313";
                    return wrong == Wrong.NoGap ? "-300" : "-652370";
                case "ritual-age":
                    if (subject == "16")
                    {
                        if (timer < At(DlcRowsScenarios.FuneralKillA) || wrong == Wrong.NoObligation) return "none";
                        return wrong == Wrong.StampOnMapClock ? "-646313" : "800";
                    }

                    if (timer < At(DlcRowsScenarios.FuneralKillB) || wrong == Wrong.NoObligation) return "none";
                    if (wrong == Wrong.StampOnMapClock)
                        return timer < At(DlcRowsScenarios.FuneralReadB + 200) ? "652370" : "none";
                    return "800";
                case "ritual-corpse-age":
                    if (timer < At(DlcRowsScenarios.FuneralDestroyA) || wrong is Wrong.NoObligation or Wrong.NoCorpseObligation) return "none";
                    return wrong == Wrong.StampOnMapClock ? "-646313" : "700";
                case "ritual-corpse-skew": return RitualRows.SkewText(Read(timer, "ritual-corpse-age", subject));
                default: return "none";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong)
    {
        var cursor = plan with { Steps = plan.Steps.Where(s => s.Condition.Kind != ConditionKind.TickEquals).ToList() };
        return RowWalker.Walk(cursor, Start, new Model(wrong).Read);
    }

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesOnTheProduct_AndFailsWhenTheStampIsOnAMapClock_AndIsInconclusiveWhenTheGapOrTheObligationDidNotComeAbout()
    {
        var plan = Build("ritual-funeral");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // The wrong clock: the map ahead reads a negative age, the map behind reads more than nine days and then the funeral is gone.
            var bad = Walk(p, Wrong.StampOnMapClock);
            bad.Failed.Where(f => f.Step.Verb == "expect-read").Select(f => f.Text).Should()
                .Contain(t => t.StartsWith("ritual-age 16: expected ~20000/20000, read -646313"))
                .And.Contain(t => t.StartsWith("ritual-corpse-skew 16: expected ~20000/20000, read -646313"))
                .And.Contain(t => t.StartsWith("ritual-age 18: expected ~20000/20000, read 652370"))
                .And.Contain(t => t.StartsWith("ritual-age 18: expected !none, read none"));
            bad.Failed.Where(f => f.Step.Verb == "precondition").Should().BeEmpty("the gaps and the obligations came about");

            // A plain seed (no gap): the checks read a small age, which proves nothing, and the seed's preconditions say so; no check fails.
            var noGap = Walk(p, Wrong.NoGap);
            noGap.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
            noGap.Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("a-map-ahead:")).And.Contain(t => t.StartsWith("b-map-behind:"));

            // No obligation at all (the kill did not reach the ideoligion): the legs are unmet and the late read of the behind leg fails
            // too, which is a fail of a check: a product that makes no funeral at all is a product that fails.
            var none = Walk(p, Wrong.NoObligation);
            none.Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("a-funeral-made:")).And.Contain(t => t.StartsWith("b-funeral-made:"));

            // A funeral but no corpse obligation: only the corpse leg is unmet.
            var noCorpse = Walk(p, Wrong.NoCorpseObligation);
            noCorpse.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
            noCorpse.Failed.Select(f => f.Text).Should().ContainSingle(t => t.StartsWith("a-corpse-obligation-made:"));
        }
    }

    [Test]
    public void TheDriver_ReadsTheWorldClockBetweenTicks_AndTheDocsNameTheKeysAndTheRow()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/RitualReads.cs"));
        reads.Should().Contain("\"triggeredTick\"").And.Contain("WorldTicks()").And.Contain("RitualObligationTrigger_MemberDied")
            .And.Contain("RitualObligationTrigger_MemberCorpseDestroyed").And.Contain("RitualRows.AgeText(").And.Contain("RitualRows.GapText(");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[] { "ritual-age", "ritual-corpse-age", "clock-gap", "ritual-corpse-skew" })
            verbs.Should().Contain($"case \"{key}\":");
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "ritual-age", "ritual-corpse-age", "clock-gap", "ritual-corpse-skew" })
            section.Should().Contain($"| `{key}` |", key);
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`ritual-funeral`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
    }
}
