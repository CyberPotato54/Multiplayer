using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// The growth vat row (R-BIO-VAT) and its keys and verbs: the pure rules, the verbs' arguments and wiring, the plan, and a model run against a product
/// whose growth moment session reads the pawn's MapHeld and one that reads its Map. The model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsVatTest
{
    [Test]
    public void TheStateText_IsNoneUnpoweredEmptyOrTheOccupant()
    {
        VatRows.StateText(false, true, null).Should().Be("none");
        VatRows.StateText(true, false, 901).Should().Be("unpowered");
        VatRows.StateText(true, true, null).Should().Be("empty");
        VatRows.StateText(true, true, 901).Should().Be("occupied:901");
        VatRows.OccupiedText(true, 901).Should().Be("1");
        VatRows.OccupiedText(true, null).Should().Be("0");
        VatRows.OccupiedText(false, 901).Should().Be("0");
        VatRows.CannotEnter("No power").Should().Be("cannot-enter:no-power");
        VatRows.CannotEnter("").Should().Be("cannot-enter:unknown");
    }

    [TestCase("vat-enter 901 77", null)]
    [TestCase("vat-enter $child $vat", null)]
    [TestCase("vat-enter 901", "vat-enter takes 2 arguments, got 1")]
    [TestCase("vat-enter x 77", "vat-enter: the pawn must be a thing id or a $name, got 'x'")]
    [TestCase("vat-enter 901 y", "vat-enter: the vat must be a thing id or a $name, got 'y'")]
    public void TheEnterVerb_TakesAPawnAndAVat(string args, string? reason)
    {
        VatRows.CheckEnter(args.Split(' ').Skip(1).ToArray()).Should().Be(reason);
        var plan = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do " + args + "\n");
        if (reason == null) plan.Should().NotThrow();
        else plan.Should().Throw<PlanException>();
    }

    [TestCase("gizmo-click-soft $vat year", null)]
    [TestCase("gizmo-click-soft x year", "gizmo-click-soft: the thing must be a thing id or a $name, got 'x'")]
    [TestCase("gizmo-click-soft $vat @icon", "gizmo-click-soft: the gizmo must be a label word or @targeter, got '@icon'")]
    public void TheSoftClick_TakesWhatTheClickTakes(string args, string? reason)
    {
        var parts = args.Split(' ');
        DlcChecks.CheckDrive(parts[0], parts.Skip(1).ToArray()).Should().Be(reason);
        var plan = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do " + args + "\n");
        if (reason == null) plan.Should().NotThrow();
        else plan.Should().Throw<PlanException>();
    }

    [TestCase("vat-state $vat empty", null)]
    [TestCase("vat-state 77 occupied:901", null)]
    [TestCase("vat-occupied $vat *>entered", null)]
    [TestCase("vat-state x empty", "expect-read: vat-state needs a thing id, got 'x'")]
    public void TheKeys_TakeAThing(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheVerbsAndKeys_AreWiredAndTheReadsSendNothing()
    {
        PlanVerbs.ArgCounts["vat-enter"].Should().Be((2, 2));
        PlanVerbs.ArgCounts["gizmo-click-soft"].Should().Be((2, 2));
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs"));
        verbs.Should().Contain("[\"vat-enter\"] = runner => new VatEnterVerb(runner)").And.Contain("[\"gizmo-click-soft\"] = runner => new GizmoClickSoftVerb(runner)");
        var text = File.ReadAllText(Root("Source/HarnessDriver/VatReads.cs"));
        text.Should().Contain("class VatEnterVerb").And.Contain("class GizmoClickSoftVerb").And.Contain("vat.SelectPawn(pawn)")
            .And.Contain("vat.CanAcceptPawn(pawn)").And.Contain("\"vat-enter-possible\"").And.Contain("\"gizmo-present\"").And.Contain("DlcChecks.LegScope");
        var reads = text.Substring(0, text.IndexOf("public static string VatEnter(", StringComparison.Ordinal));
        reads.Should().NotContain("vat.SelectPawn(").And.NotContain("ProcessInput(").And.NotContain("Rand.");
        var keys = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        keys.Should().Contain("case \"vat-state\":").And.Contain("case \"vat-occupied\":");
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        section.Should().Contain("| `vat-enter` |").And.Contain("| `gizmo-click-soft` |").And.Contain("| `vat-state` |").And.Contain("| `vat-occupied` |");
    }
    [Test]
    public void ThePlan_BuildsAVat_PutsTheChildInIt_AdvancesItThreeYears_AndReadsTheSessionOnBothRoles()
    {
        var plan = Build("dlc-bio-vat");
        DlcRowsScenarios.NeedsDebugMode("dlc-bio-vat").Should().BeTrue();
        DlcRowsScenarios.Required["dlc-bio-vat"].Should().Equal("aFaction", "bFaction", "aMap", "bMap", "child");
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.VatResearchAt)} god-mode on");
        a.Should().Contain($"{T(DlcRowsScenarios.VatResearchAt)} devaction finishallresearch");
        a.Should().Contain($"{T(DlcRowsScenarios.VatBuildAt)} build-free 0 GrowthVat -");
        a.Should().Contain($"{T(DlcRowsScenarios.VatPowerAt)} build-free 0 VanometricPowerCell -");
        a.Should().Contain($"{T(DlcRowsScenarios.VatEnterAt)} vat-enter 903 $vat");
        foreach (var at in new[] { DlcRowsScenarios.VatAdvanceFirst, DlcRowsScenarios.VatAdvanceSecond, DlcRowsScenarios.VatAdvanceThird })
            a.Should().Contain($"{T(at)} gizmo-click-soft $vat year");
        b.Should().NotContain(l => l.Contains("vat-enter") || l.Contains("gizmo-click") || l.Contains("build-free") || l.Contains("devaction"));
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.VatBindAt)} bind-thing vat GrowthVat 0 newest");
            lines.Should().Contain($"{T(DlcRowsScenarios.VatBuiltRead)} precondition vat-state $vat !none vat-built leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.VatBuiltRead)} precondition vat-state $vat !unpowered vat-powered leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.VatBuiltRead)} precondition vat-state $vat empty vat-empty leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.VatEnteredRead)} expect-read vat-occupied $vat *>entered");
            lines.Should().Contain($"{T(DlcRowsScenarios.VatEnteredRead)} precondition vat-state $vat occupied:903 child-in-vat leg");
            foreach (var at in new[] { DlcRowsScenarios.VatSessionRead, DlcRowsScenarios.VatSessionAgain })
                lines.Should().Contain($"{T(at)} expect-read growth-session 903 $entered");
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        new[]
        {
            DlcRowsScenarios.VatResearchAt, DlcRowsScenarios.VatBuildAt, DlcRowsScenarios.VatPowerAt, DlcRowsScenarios.VatBindAt, DlcRowsScenarios.VatBuiltRead, DlcRowsScenarios.VatEnterAt,
            DlcRowsScenarios.VatEnteredRead, DlcRowsScenarios.VatAdvanceFirst, DlcRowsScenarios.VatAdvanceSecond, DlcRowsScenarios.VatAdvanceThird,
            DlcRowsScenarios.VatSessionRead, DlcRowsScenarios.VatSessionAgain,
        }.Should().BeInAscendingOrder();
        // The child walks to the vat in the 900 timers between the order and the read; the clicks come after the read.
        (DlcRowsScenarios.VatEnteredRead - DlcRowsScenarios.VatEnterAt).Should().BeGreaterThanOrEqualTo(600);
        DlcRowsScenarios.VatSessionAgain.Should().BeLessThan(DlcRowsScenarios.VatTicks - 1000);
        DlcRowsScenarios.ModeRefusal("dlc-bio-vat", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--mixed");
        DlcRowsScenarios.ModeRefusal("dlc-bio-vat", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
    }

    [Test]
    public void TheVatAndItsPowerCell_AreBuiltOnTwoTimers_AndTheVatIsBoundOnlyAfterBothStand()
    {
        // Rig round 6: both build-free steps ran in the same timer, each picked the first free cell from the centre (58,60: a build is a
        // synced command, so the second step still saw the cell free) and the second placement wiped the first in god mode; bind-thing
        // then found no spawned GrowthVat. A step that picks a cell must come after the command of the step before it has run.
        (DlcRowsScenarios.VatPowerAt - DlcRowsScenarios.VatBuildAt).Should().BeGreaterThanOrEqualTo(100);
        (DlcRowsScenarios.VatBindAt - DlcRowsScenarios.VatPowerAt).Should().BeGreaterThanOrEqualTo(100);
        var a = Lines(Build("dlc-bio-vat").PlanA);
        var builds = a.Where(l => l.Contains(" build-free ")).ToList();
        builds.Should().HaveCount(2);
        builds.Select(l => l.Split(' ')[2]).Distinct().Should().HaveCount(2, "the two build-free steps are on two timers");
        a.FindIndex(l => l.Contains("bind-thing")).Should().BeGreaterThan(a.FindLastIndex(l => l.Contains(" build-free ")));
    }

    private enum Wrong { None, SessionReadsMap, NeverEnters, Unpowered, NoBuild }

    private sealed class Model(Wrong wrong)
    {
        private static bool Entered(int timer) => timer >= Start + DlcRowsScenarios.VatEnterAt + 300;
        private static bool Grown(int timer) => timer >= Start + DlcRowsScenarios.VatAdvanceThird + 100;

        public string Read(int timer, string key, string subject)
        {
            var enters = wrong is not (Wrong.NeverEnters or Wrong.Unpowered or Wrong.NoBuild);
            switch (key)
            {
                case "vat-state":
                    if (wrong == Wrong.NoBuild) return "none";
                    if (wrong == Wrong.Unpowered) return "unpowered";
                    return enters && Entered(timer) ? "occupied:903" : "empty";
                case "vat-occupied": return enters && Entered(timer) ? "1" : "0";
                case "growth-session": return enters && Grown(timer) && wrong != Wrong.SessionReadsMap ? "1" : "0";
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesWhenTheSessionStartsForTheChildInTheVat_FailsWhenItDoesNot_AndIsInconclusiveWhenTheChildNeverEntered()
    {
        var plan = Build("dlc-bio-vat");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // The session reads the pawn's Map (null in a vat): no session after the growth moment, and the child was in the vat.
            var reverted = Walk(p, Wrong.SessionReadsMap);
            reverted.Failed.Select(f => f.Text).Should().OnlyContain(t => t.StartsWith("growth-session 903: expected 1, read 0"));
            reverted.Failed.Count().Should().Be(2, "both reads");

            // A child that never entered (a vat that is unpowered, not built or refuses it): the legs are unmet and no check fails.
            foreach (var wrong in new[] { Wrong.NeverEnters, Wrong.Unpowered, Wrong.NoBuild })
            {
                var none = Walk(p, wrong);
                none.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
            }

            Walk(p, Wrong.Unpowered).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("vat-powered:"));
            Walk(p, Wrong.NoBuild).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("vat-built:"));
            Walk(p, Wrong.NeverEnters).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("child-in-vat:"));
        }
    }

    [Test]
    public void TheDocs_NameTheRow()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-bio-vat`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
        line.Should().Contain("52d6104b").And.Contain("MapHeld");
    }
}
