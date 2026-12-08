using FluentAssertions;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-pocket` (ANO-12: a pocket map starts at its source map's speed, on its clock and with its date) and the keys `pocket-speed`,
/// `pocket-clock` and `pocket-count`: the pure rules, the plan, a model run against a product that follows the source map and against products
/// that do not, and the wiring. The model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsPocketTest
{
    [Test]
    public void TheSpeedText_IsPocketOverSource_OrNone()
    {
        PocketRows.SpeedText(null, null).Should().Be("none");
        PocketRows.SpeedText("Superfast", "Superfast").Should().Be("Superfast/Superfast");
        PocketRows.SpeedText("Paused", "Superfast").Should().Be("Paused/Superfast");
        PocketRows.SpeedText("Paused", null).Should().Be("Paused/-");
        PocketRows.SpeedWord(0).Should().Be("Paused");
        PocketRows.SpeedWord(1).Should().Be("Normal");
        PocketRows.SpeedWord(3).Should().Be("Superfast");
        PocketRows.SpeedWord(9).Should().Be("Unknown");
        // The product's rule: the start speed of a pocket map with a known source is the source's, else paused (common code the tests compile).
        PocketMapSpeedRule.StartSpeed(true, 3, 0).Should().Be(3);
        PocketMapSpeedRule.StartSpeed(true, null, 0).Should().Be(0);
    }

    [Test]
    public void TheClockText_SaysSameOrTheDeltaOfTheClockAndOfTheDate()
    {
        PocketRows.ClockText(false, 0, 0, 0, 0).Should().Be("none");
        PocketRows.ClockText(true, 5000, 5000, 300000, 300000).Should().Be("ticks=same,date=same").And.Be(PocketRows.Same);
        // A pocket map on the context's clock (0.1.2 and the first fix): the ticks differ, so does the date.
        PocketRows.ClockText(true, 1000, 5000, 300000, 300000).Should().Be("ticks=-4000,date=-4000");
        // The clock of the source with the world's start tick (the fix before the date was read from the source): the ticks agree and the date does not.
        PocketRows.ClockText(true, 5000, 5000, 300000, 0).Should().Be("ticks=same,date=300000");
        // A start tick that differs and a clock that makes up for it is the same date.
        PocketRows.ClockText(true, 4000, 5000, 301000, 300000).Should().Be("ticks=-1000,date=same");
    }

    [TestCase("pocket-speed - Superfast/Superfast", null)]
    [TestCase("pocket-clock - ticks=same,date=same", null)]
    [TestCase("pocket-count - 2", null)]
    [TestCase("pocket-speed 5 x", "expect-read: pocket-speed takes - as its subject, got '5'")]
    public void TheKeys_TakeNoSubject(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void ThePlan_MakesThreePocketMaps_FromARunningAPausedAndBColoniesMap_AndReadsEachOnBothRoles()
    {
        var plan = Build("dlc-pocket");
        DlcRowsScenarios.NeedsDebugMode("dlc-pocket").Should().BeTrue();
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        // Leg 0: the Labyrinth removes itself (vanilla), and every role reads the count back at 0; the legs 1 to 3 use the Undercave.
        a.Should().Contain($"{T(DlcRowsScenarios.PocketRemoveAt)} devaction generatepocketmap... Labyrinth");
        a.Should().Contain($"{T(DlcRowsScenarios.PocketRemoveAgainAt)} devaction generatepocketmap... Labyrinth");
        DlcRowsScenarios.PocketRemoveAgainAt.Should().BeGreaterThan(DlcRowsScenarios.PocketRemoveAt).And.BeLessThan(DlcRowsScenarios.PocketRemoveAt + 20);
        foreach (var lines in new[] { a, b })
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketRemovedRead)} expect-read pocket-count - 0");
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketIdBefore)} expect-read next-map-id - *>idBefore");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketRemovedRead)} expect-read next-map-id - >$idBefore");
        }
        DlcRowsScenarios.PocketIdBefore.Should().BeLessThanOrEqualTo(DlcRowsScenarios.PocketRemoveAt);
        DlcRowsScenarios.PocketRemovedRead.Should().BeGreaterThan(DlcRowsScenarios.PocketRemoveAt + 300, "vanilla removes it within 300 map ticks, 300 timers at Normal")
            .And.BeLessThan(DlcRowsScenarios.PocketFirstAt);
        a.Should().Contain($"{T(DlcRowsScenarios.PocketFirstAt)} devaction generatepocketmap... Undercave");
        a.Should().Contain($"{T(DlcRowsScenarios.PocketPauseAt)} speed 0 0");
        a.Should().Contain($"{T(DlcRowsScenarios.PocketSecondAt)} devaction generatepocketmap... Undercave");
        a.Should().Contain($"{T(DlcRowsScenarios.PocketResumeAt)} speed 3 0");
        a.Where(l => l.Contains("generatepocketmap")).Should().HaveCount(4);
        b.Where(l => l.Contains("generatepocketmap")).Should().ContainSingle().Which.Should().Be($"{T(DlcRowsScenarios.PocketThirdAt)} devaction generatepocketmap... Undercave");
        // The debug action switches every role's current map to the new map: each role looks at its own map again.
        foreach (var (lines, own) in new[] { (a, "0"), (b, "1") })
            foreach (var at in new[] { DlcRowsScenarios.PocketViewFirst, DlcRowsScenarios.PocketViewSecond, DlcRowsScenarios.PocketViewThird })
                lines.Should().Contain($"{T(at)} view-map {own}");
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketFirstRead)} precondition pocket-count - 1 first-pocket-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketFirstRead)} expect-read pocket-speed - Superfast/Superfast");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketSecondRead)} precondition pocket-count - 2 second-pocket-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketSecondRead)} expect-read pocket-speed - Paused/Paused");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketThirdRead)} precondition pocket-count - 3 third-pocket-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PocketThirdRead)} expect-read pocket-speed - Superfast/Superfast");
            foreach (var read in new[] { DlcRowsScenarios.PocketFirstRead, DlcRowsScenarios.PocketSecondRead, DlcRowsScenarios.PocketThirdRead })
                lines.Should().Contain($"{T(read)} expect-read pocket-clock - ticks=same,date=same");
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        // A's map has no resume watcher, so the pause of leg 2 stays until A's own step resumes it.
        plan.PlanA.Steps.Where(s => s.Verb == "resume-paused").Select(s => s.Args[0]).Should().NotContain("0");
        plan.PlanA.Steps.Where(s => s.Verb == "resume-paused").Select(s => s.Args[0]).Should().Contain("1");
        new[]
        {
            DlcRowsScenarios.PocketIdBefore, DlcRowsScenarios.PocketRemoveAt, DlcRowsScenarios.PocketRemoveAgainAt, DlcRowsScenarios.PocketRemovedRead, DlcRowsScenarios.PocketFirstAt, DlcRowsScenarios.PocketViewFirst, DlcRowsScenarios.PocketFirstRead, DlcRowsScenarios.PocketPauseAt,
            DlcRowsScenarios.PocketSecondAt, DlcRowsScenarios.PocketViewSecond, DlcRowsScenarios.PocketSecondRead, DlcRowsScenarios.PocketResumeAt,
            DlcRowsScenarios.PocketThirdAt, DlcRowsScenarios.PocketViewThird, DlcRowsScenarios.PocketThirdRead,
        }.Should().BeInAscendingOrder();
        DlcRowsScenarios.PocketThirdRead.Should().BeLessThan(DlcRowsScenarios.PocketTicks - 1000);
    }

    [Test]
    public void ThePlan_EndsWithTheUnknownErrorCheck_SoVanillasPocketExitLineIsKnown_AndAnyOtherErrorStillFails()
    {
        var plan = Build("dlc-pocket");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var ends = p.Steps.Where(s => s.Verb == "expect-no-error").ToList();
            ends.Should().ContainSingle("the row has one error check, at its end");
            // `unknown`: leg 0's TempTerrainManager NullReferenceException is not a known line, so it still fails the row.
            ends[0].Args.Should().Equal(new[] { "unknown" });
        }
    }

    [Test]
    public void TheClockRead_ReturnsWhatARecorderStoredAtTheMapsCreation_NotALiveComparison()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/PocketReads.cs")).Replace("\r\n", "\n");
        reads.Should().Contain("class PocketClockRecorder").And.Contain("= PocketMapUtility.GeneratePocketMap;")
            .And.Contain("postfix:").And.Contain("pocketClocks[pocket.uniqueID] = PocketRows.ClockText(true,")
            .And.Contain("pocketClocks.TryGetValue(pocket.uniqueID, out var text)");
        // The read does not look at the clocks as they are now: only the recorder's postfix compares them (once, when the map is made).
        var read = reads.Substring(reads.IndexOf("public static string PocketClockText()", StringComparison.Ordinal));
        read = read.Substring(0, read.IndexOf('}', read.IndexOf("TryGetValue", StringComparison.Ordinal)));
        read.Should().NotContain("mapTicks").And.NotContain("AsyncTime()");
        var boot = File.ReadAllText(Root("Source/HarnessDriver/HarnessBoot.cs"));
        boot.Should().Contain("PocketClockRecorder.Wanted(plan)").And.Contain("PocketClockRecorder.Install(events)");
        var root = DriverRulesTest.FindRepositoryRoot();
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Source", dir), "*.cs", SearchOption.AllDirectories))
                if (!file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                    File.ReadAllText(file).Should().NotContain("PocketClockRecorder", file);
    }

    private enum Wrong { None, LabyrinthStays, PocketStartsPaused, FixedNormalSpeed, ContextClock, WorldStartTick, NoPocketMap }

    private sealed class Model(Wrong wrong)
    {
        private static int Leg(int timer)
        {
            if (timer >= Start + DlcRowsScenarios.PocketThirdAt + 100) return 3;
            if (timer >= Start + DlcRowsScenarios.PocketSecondAt + 100) return 2;
            if (timer >= Start + DlcRowsScenarios.PocketFirstAt + 100) return 1;
            return 0;
        }

        public string Read(int timer, string key, string subject)
        {
            var leg = wrong == Wrong.NoPocketMap ? 0 : Leg(timer);
            switch (key)
            {
                case "pocket-count":
                    // A labyrinth that is never removed (or a product whose removal fails) is still there at the leg 0 read.
                    if (wrong == Wrong.LabyrinthStays && leg == 0 && timer >= Start + DlcRowsScenarios.PocketRemoveAt + 100) return "1";
                    return leg.ToString();
                case "pocket-speed":
                    if (leg == 0) return "none";
                    var source = leg == 2 ? "Paused" : "Superfast";
                    var pocket = wrong switch
                    {
                        Wrong.PocketStartsPaused => "Paused",
                        Wrong.FixedNormalSpeed => "Normal",
                        _ => source,
                    };
                    return pocket + "/" + source;
                case "pocket-clock":
                    if (leg == 0) return "none";
                    return wrong switch
                    {
                        Wrong.ContextClock => "ticks=-4000,date=-4000",
                        // The date differs only for the pocket map of B's colony (its start tick is not the world's), which is the third leg.
                        Wrong.WorldStartTick when leg == 3 => "ticks=same,date=250000",
                        _ => PocketRows.Same,
                    };
                case "next-map-id":
                    // The id counter: a map made at leg 0 raises it, and it stays up when the map is removed again.
                    return (wrong != Wrong.NoPocketMap && timer >= Start + DlcRowsScenarios.PocketRemoveAt + 20 ? 11 : 10).ToString();
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesOnAPocketMapThatFollowsItsSource_AndFailsOnEachWrongProduct()
    {
        var plan = Build("dlc-pocket");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // A pocket map that starts paused (0.1.2): the running legs read Paused/Superfast; the paused leg cannot tell it.
            var paused = Walk(p, Wrong.PocketStartsPaused);
            paused.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("expected Superfast/Superfast, read Paused/Superfast"));
            paused.Failed.Count(f => f.Step.Verb == "expect-read").Should().Be(2, "legs 1 and 3; leg 2 reads Paused/Paused on this product too");

            // A pocket map that always starts at one speed: the paused leg sees it, and so do the running legs when that speed is not theirs.
            Walk(p, Wrong.FixedNormalSpeed).Failed.Select(f => f.Text).Should().Contain(t => t.Contains("expected Paused/Paused, read Normal/Paused"));

            // A pocket map on the context's clock: every leg reads a clock and date that differ.
            Walk(p, Wrong.ContextClock).Failed.Count(f => f.Step.Verb == "expect-read").Should().Be(3);

            // A pocket map on the source's clock with the world's start tick: only the leg of B's colony sees the date.
            var date = Walk(p, Wrong.WorldStartTick);
            date.Failed.Select(f => f.Text).Should().ContainSingle().Which.Should().Contain("read ticks=same,date=250000");

            // A labyrinth that is still there at the leg 0 read fails it (the NRE itself is the end expect-no-error, which the model does not see).
            Walk(p, Wrong.LabyrinthStays).Failed.Should().Contain(f => f.Step.Verb == "expect-read" && f.Text.Contains("pocket-count"));

            // A labyrinth that was never made reads count 0 too, and only the id counter tells (the removal read cannot be fooled by it).
            Walk(p, Wrong.NoPocketMap).Failed.Should().Contain(f => f.Step.Verb == "expect-read" && f.Text.Contains("next-map-id"));

            // No pocket map was made (the debug action's label or def name is wrong): the legs are unmet and the reads fail too.
            Walk(p, Wrong.NoPocketMap).Failed.Should().Contain(f => f.Step.Verb == "precondition" && f.Text.StartsWith("first-pocket-made:"));
        }
    }

    [Test]
    public void TheDriverAndTheDocs_NameTheKeysAndTheRow_AndPointTheMovedPawnLegToPortalStamp()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/PocketReads.cs"));
        reads.Should().Contain("IsPocketMap").And.Contain("PocketMapParent").And.Contain("sourceMap").And.Contain("GameStartAbsTickPeek")
            .And.Contain("PocketRows.ClockText(").And.Contain("PocketRows.SpeedText(").And.NotContain("Rand.").And.NotContain(".Send(");
        var keys = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[] { "pocket-speed", "pocket-clock", "pocket-count" })
            keys.Should().Contain($"case \"{key}\":");
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "pocket-speed", "pocket-clock", "pocket-count" })
            section.Should().Contain($"| `{key}` |", key);
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-pocket`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
        line.Should().Contain("portal-stamp").And.NotContain("BLOCKED");
    }
}
