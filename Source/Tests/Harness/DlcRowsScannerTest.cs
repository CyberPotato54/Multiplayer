using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-scanner` (ODY-9, K3: the orbital scanner's signal is stamped on the scanner's map clock) and the key `scanner-signal`: the
/// pure rule, the plan, a model run against a product whose stamp stays on the map clock and against products whose stamp does not,
/// and the wiring. The model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsScannerTest
{
    [Test]
    public void TheSignalText_IsTheRemainingTimeOnTheMapClock_OrIdleUnpoweredOrNone()
    {
        ScannerRows.SignalText(false, true, 100, 50).Should().Be("none");
        ScannerRows.SignalText(true, false, 500050, 50).Should().Be("unpowered", "a scanner without power gets no signal");
        ScannerRows.SignalText(true, true, -1, 5000).Should().Be("idle");
        ScannerRows.SignalText(true, true, 0, 5000).Should().Be("idle");
        ScannerRows.SignalText(true, true, 500050, 50).Should().Be("500000");
        ScannerRows.SignalText(true, true, 1000, 5000).Should().Be("-4000", "a stamp behind the map clock: the signal is due");
        ScannerRows.SignalMinTicks.Should().Be(480000);
        ScannerRows.SignalMaxTicks.Should().Be(600000);
    }

    [Test]
    public void TheWindow_HoldsTheGamesRangeLessTheTimeSinceTheFind_AndNotAStampShiftedByTheGap()
    {
        var window = DlcRowsScenarios.ScannerRemainingWindow;
        DlcChecks.ReadHolds(window, "600000").Should().BeTrue();
        DlcChecks.ReadHolds(window, "540000").Should().BeTrue();
        DlcChecks.ReadHolds(window, "480000").Should().BeTrue();
        DlcChecks.ReadHolds(window, "470000").Should().BeTrue();
        DlcChecks.ReadHolds(window, "469999").Should().BeFalse();
        DlcChecks.ReadHolds(window, "600001").Should().BeFalse();
        // The gap of the seed (646,313) moves a remaining time of the game's range far outside the window, whichever way.
        DlcChecks.ReadHolds(window, (ScannerRows.SignalMinTicks - 646313).ToString()).Should().BeFalse();
        DlcChecks.ReadHolds(window, (ScannerRows.SignalMaxTicks + 900000).ToString()).Should().BeFalse();
        DlcChecks.ReadHolds(window, "idle").Should().BeFalse();
        DlcChecks.ReadHolds(window, "unpowered").Should().BeFalse();
    }

    [TestCase("scanner-signal $scanner idle", null)]
    [TestCase("scanner-signal 901 ~600000/130000", null)]
    [TestCase("scanner-signal x idle", "expect-read: scanner-signal needs a thing id, got 'x'")]
    public void TheKey_TakesAThing(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void ThePlan_BuildsAScanner_OnASeedWithAMapAheadOfTheWorld_AndFindsASignalInAMapCommand()
    {
        var plan = Build("dlc-scanner");
        DlcRowsScenarios.NeedsDebugMode("dlc-scanner").Should().BeTrue();
        DlcRowsScenarios.SeedOf("dlc-scanner").Should().Be("dlc-two-colony-gap");
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.ScannerResearchAt)} devaction finishallresearch");
        a.Should().Contain($"{T(DlcRowsScenarios.ScannerResearchAt)} god-mode on");
        a.Should().Contain($"{T(DlcRowsScenarios.ScannerBuildAt)} build-free 0 OrbitalScanner -");
        a.Should().Contain($"{T(DlcRowsScenarios.ScannerFindAt)} gizmo-click $scanner find");
        // `incrementtime` only writes the TickManager's scratch value under async time (rig round 6): no step jumps a clock
        foreach (var lines in new[] { a, b })
            lines.Should().NotContain(l => l.Contains("incrementtime") || l.Contains("world-view nomap"));
        b.Should().NotContain(l => l.Contains("devaction") || l.Contains("gizmo-click") || l.Contains("build-free"));
        foreach (var lines in new[] { a, b })
        {
            // the seed's fact, before any action (run scope: a plain seed ends the row inconclusive)
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt - 100)} precondition clock-gap 0 >=540001 a-map-ahead");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerBindAt)} bind-thing scanner OrbitalScanner 0 newest");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerBuiltRead)} precondition scanner-signal $scanner !none scanner-built leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerBuiltRead)} precondition scanner-signal $scanner !unpowered scanner-powered leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerBuiltRead)} precondition scanner-signal $scanner idle scanner-idle leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerSignalRead)} expect-read scanner-signal $scanner {DlcRowsScenarios.ScannerRemainingWindow}");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerSignalRead)} expect-read clock-gap 0 >=540001");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerLateRead)} expect-read scanner-signal $scanner {DlcRowsScenarios.ScannerRemainingWindow}");
            lines.Should().Contain($"{T(DlcRowsScenarios.ScannerLateRead)} expect-read patch scanner-clock ok");
            lines.Where(l => l.Contains(" precondition ") && !l.Contains("a-map-ahead")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        new[]
        {
            DlcRowsScenarios.ScannerResearchAt, DlcRowsScenarios.ScannerBuildAt, DlcRowsScenarios.ScannerBindAt, DlcRowsScenarios.ScannerBuiltRead,
            DlcRowsScenarios.ScannerFindAt, DlcRowsScenarios.ScannerSignalRead, DlcRowsScenarios.ScannerLateRead,
        }.Should().BeInAscendingOrder();
        DlcRowsScenarios.ScannerLateRead.Should().BeLessThan(DlcRowsScenarios.ScannerTicks - 1000);
        // The window is read soon after the find: 300 timers at up to 6 ticks a timer is far inside the window's slack, and so is the late read.
        (DlcRowsScenarios.ScannerSignalRead - DlcRowsScenarios.ScannerFindAt).Should().BeLessThan(1000);
        (DlcRowsScenarios.ScannerLateRead - DlcRowsScenarios.ScannerFindAt).Should().BeLessThan(2000);
        // A stamp rebased from the world clock shifts the remaining time by the seed's gap (646,313): outside the window
        DlcChecks.ReadHolds(DlcRowsScenarios.ScannerRemainingWindow, (ScannerRows.SignalMaxTicks - 646313).ToString()).Should().BeFalse();
    }

    [Test]
    public void TheRow_NeedsAWindowedA_AsTheOtherGizmoRowsDo()
    {
        DlcRowsScenarios.ModeRefusal("dlc-scanner", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--mixed").And.Contain("textures");
        DlcRowsScenarios.ModeRefusal("dlc-scanner", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
        DlcRowsScenarios.ModeRefusal("dlc-patches", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
        File.ReadAllText(Root("Source/Harness/RunCommand.cs")).Should().Contain("DlcRowsScenarios.ModeRefusal(scenario, launchA, launchB)");
    }

    private enum Wrong { None, StampShiftedByTheGap, StampTooFar, Unpowered, NoGap, PatchOff, NoScanner }

    private sealed class Model(Wrong wrong)
    {
        private static int At(int t) => Start + t + 50;

        public string Read(int timer, string key, string subject)
        {
            switch (key)
            {
                case "patch": return wrong == Wrong.PatchOff ? "off:registered" : "ok";
                case "clock-gap": return wrong == Wrong.NoGap ? "250" : "646313";
                case "scanner-signal":
                    if (wrong == Wrong.NoScanner) return "none";
                    if (wrong == Wrong.Unpowered) return "unpowered";
                    if (timer < At(DlcRowsScenarios.ScannerFindAt)) return "idle";
                    return wrong == Wrong.StampShiftedByTheGap ? "-166313" : wrong == Wrong.StampTooFar ? "1440000" : "540000";
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesOnTheProduct_FailsOnAStampOffTheMapClockOrAnUnappliedPatch_AndIsInconclusiveWithoutPowerOrAGap()
    {
        var plan = Build("dlc-scanner");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            var shifted = Walk(p, Wrong.StampShiftedByTheGap);
            shifted.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("read -166313"));
            shifted.Failed.Should().OnlyContain(f => f.Step.Verb == "expect-read");

            var far = Walk(p, Wrong.StampTooFar);
            far.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("read 1440000"));

            Walk(p, Wrong.PatchOff).Failed.Select(f => f.Text).Should().ContainSingle(t => t.StartsWith("patch scanner-clock:"));

            // No power: the legs are unmet; the checks fail too (a scanner that never gets power proves nothing, the legs say why).
            Walk(p, Wrong.Unpowered).Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("scanner-powered:"));

            // A plain seed with no gap: the seed's precondition and the gap check fail; the stamp reads as it should, which proves nothing.
            var noGap = Walk(p, Wrong.NoGap);
            noGap.Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("a-map-ahead:"));
            noGap.Failed.Where(f => f.Step.Verb == "expect-read").Select(f => f.Text).Should().ContainSingle().Which.Should().StartWith("clock-gap 0:");

            // No scanner: the first leg is unmet.
            Walk(p, Wrong.NoScanner).Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("scanner-built:"));
        }
    }

    [Test]
    public void TheDriverAndTheDocs_NameTheKeyAndTheRow()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/ScannerReads.cs"));
        reads.Should().Contain("\"locateSignalTick\"").And.Contain("CompOrbitalScanner").And.Contain("ScannerRows.SignalText(")
            .And.Contain("PowerOn").And.NotContain("Rand.").And.NotContain(".Send(");
        File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs")).Should().Contain("case \"scanner-signal\":");
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        section.Should().Contain("| `scanner-signal` |");
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-scanner`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
    }
}
