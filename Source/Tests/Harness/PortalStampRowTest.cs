using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `portal-stamp` (the stamp rebase of a direct map to map move) and its keys `portal-gap`, `portal-move` and `portal-raw`: the pure
/// rules, the plan, a model run against a product that rebases and one that does not, and the wiring of the driver and the docs. The
/// model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class PortalStampRowTest
{
    private const string Row = "portal-stamp";

    [Test]
    public void TheMoveText_IsKept_WhenTheDistanceFromTheClockIsTheSame_AndNamesTheGapWhenNot()
    {
        PortalStampRows.MoveText(false, 0, 0, 0).Should().Be("none");
        PortalStampRows.MoveText(true, 97000, 97000, 9000).Should().Be("kept").And.Be(PortalStampRows.Kept);
        // The stamp stayed on the source clock and the pocket map's clock is ahead by the gap: the distance is short by exactly the gap.
        PortalStampRows.MoveText(true, 97000, 88000, 9000).Should().Be("off-by=-9000,gap=9000");
        // A pocket map that is behind: the stamp is too far ahead.
        PortalStampRows.MoveText(true, 97000, 100000, -3000).Should().Be("off-by=3000,gap=-3000");
    }

    [Test]
    public void TheRawText_AndTheGapText_AreWholeNumbers_OrNoneOrGone()
    {
        PortalStampRows.RawText(false, 1, 2, 3).Should().Be("none");
        PortalStampRows.RawText(true, 97000, 97000, 9000).Should().Be("before=97000,after=97000,gap=9000");
        PortalStampRows.GapText(false, true, 5, 5).Should().Be("none");
        PortalStampRows.GapText(true, false, 5, 5).Should().Be("gone");
        PortalStampRows.GapText(true, true, 12000, 3000).Should().Be("9000");
        PortalStampRows.GapText(true, true, 100, 400).Should().Be("-300");
        PortalStampRows.StampAhead.Should().BeGreaterThan(50000, "far enough ahead that the stamp is still ahead of both clocks after the move");
        PortalStampRows.MinGap.Should().BeGreaterThanOrEqualTo(2000);
    }

    [TestCase("portal-gap 0 >=2000", null)]
    [TestCase("portal-gap $aMap >=2000", null)]
    [TestCase("portal-gap - >=2000", "expect-read: portal-gap needs a map id, got '-'")]
    [TestCase("portal-move - kept", null)]
    [TestCase("portal-move 5 kept", "expect-read: portal-move takes - as its subject, got '5'")]
    [TestCase("portal-raw - *", null)]
    [TestCase("portal-raw 0 *", "expect-read: portal-raw takes - as its subject, got '0'")]
    public void TheKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheRow_IsRegistered_OnTheDlcSeed_WithDebugMode()
    {
        DlcRowsScenarios.Names.Should().Contain(Row);
        Scenarios.AllNames.Should().Contain(Row);
        DlcRowsScenarios.SeedOf(Row).Should().Be("dlc-two-colony");
        DlcRowsScenarios.NeedsDebugMode(Row).Should().BeTrue();
        Scenarios.NeedsDebugMode(Row).Should().BeTrue();
        DlcRowsScenarios.DefaultTicks(Row).Should().Be(DlcRowsScenarios.PortalStampTicks);
        new[]
        {
            DlcRowsScenarios.PortalMakeAt, DlcRowsScenarios.PortalViewAt, DlcRowsScenarios.PortalGapRead, DlcRowsScenarios.PortalStampAt,
            DlcRowsScenarios.PortalMoveAt, DlcRowsScenarios.PortalMoveRead, DlcRowsScenarios.PortalMoveReadAgain,
        }.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        DlcRowsScenarios.PortalMoveReadAgain.Should().BeLessThan(DlcRowsScenarios.PortalStampTicks - 1000);
        // Both commands are 300 timers apart or more: the stamp's command has run on every PC before the move's.
        (DlcRowsScenarios.PortalMoveAt - DlcRowsScenarios.PortalStampAt).Should().BeGreaterThanOrEqualTo(300);
        // The pocket map had time to run apart: 6 more ticks a timer for an empty pocket map (dlc-pocket read 3,534 after about 590 timers).
        ((DlcRowsScenarios.PortalGapRead - DlcRowsScenarios.PortalMakeAt) * 6).Should().BeGreaterThan(PortalStampRows.MinGap * 4);
    }

    [Test]
    public void ThePlan_MakesOnePocketMap_ReadsTheGap_StampsAndMoves_AndReadsTheMoveOnBothRoles()
    {
        var plan = Build(Row);
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.PortalMakeAt)} devaction generatepocketmap... Undercave");
        a.Where(l => l.Contains("generatepocketmap")).Should().ContainSingle();
        b.Where(l => l.Contains(" devaction ")).Should().BeEmpty("only A sends");
        a.Should().Contain($"{T(DlcRowsScenarios.PortalStampAt)} devaction harnessportalstamp");
        a.Should().Contain($"{T(DlcRowsScenarios.PortalMoveAt)} devaction harnessportalmove");
        a.Where(l => l.Contains("harnessportal")).Should().HaveCount(2);
        DlcRowsScenarios.PortalStampLabel.Should().Be("harnessportalstamp");
        DlcRowsScenarios.PortalMoveLabel.Should().Be("harnessportalmove");
        foreach (var (lines, own) in new[] { (a, "0"), (b, "1") })
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalViewAt)} view-map {own}");
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalGapRead)} precondition pocket-count - 1 pocket-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalGapRead)} precondition portal-gap 0 >=2000 clocks-apart leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalMoveRead)} precondition portal-move - !none pawn-moved leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalMoveRead)} expect-read portal-move - kept");
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalMoveRead)} expect-read portal-raw - *");
            lines.Should().Contain($"{T(DlcRowsScenarios.PortalMoveReadAgain)} expect-read portal-move - kept");
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        // The gap is a leg precondition only: a live gap is read at slightly different ticks on the two PCs, so no check compares it.
        foreach (var lines in new[] { a, b })
            lines.Where(l => l.Contains("expect-read portal-gap")).Should().BeEmpty();
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
            p.Steps.Single(s => s.Verb == "expect-no-error").Args.Should().Equal(new[] { "unknown" });
    }

    private enum Wrong { None, NoRebase, NoGap, NoPocketMap, NoPawn }

    private sealed class Model(Wrong wrong)
    {
        private const int Gap = 9000;
        private static bool Made(int timer) => timer >= Start + DlcRowsScenarios.PortalMakeAt + 100;
        private static bool Moved(int timer) => timer >= Start + DlcRowsScenarios.PortalMoveAt + 100;

        public string Read(int timer, string key, string subject)
        {
            switch (key)
            {
                case "pocket-count":
                    return wrong == Wrong.NoPocketMap ? "0" : Made(timer) ? "1" : "0";
                case "portal-gap":
                    if (wrong == Wrong.NoPocketMap || !Made(timer)) return "none";
                    return (wrong == Wrong.NoGap ? 40 : Gap).ToString();
                case "portal-move":
                    if (!Moved(timer) || wrong is Wrong.NoPocketMap or Wrong.NoPawn) return "none";
                    return PortalStampRows.MoveText(true, 97000, wrong == Wrong.NoRebase ? 97000 - Gap : 97000, Gap);
                case "portal-raw":
                    if (!Moved(timer) || wrong is Wrong.NoPocketMap or Wrong.NoPawn) return "none";
                    return PortalStampRows.RawText(true, 97000, wrong == Wrong.NoRebase ? 97000 - Gap : 97000, Gap);
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesOnAProductThatRebases_AndFailsWithTheGapInTheCheckOnOneThatDoesNot()
    {
        var plan = Build(Row);
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // The control: the stamp stays on the source clock. Every check of the move fails and names the gap; no precondition fails.
            var control = Walk(p, Wrong.NoRebase);
            control.Finished.Should().BeTrue();
            control.Failed.Select(f => f.Step.Verb).Should().OnlyContain(v => v == "expect-read");
            control.Failed.Should().HaveCount(2);
            control.Failed.Select(f => f.Text).Should().OnlyContain(t => t.Contains("expected kept, read off-by=-9000,gap=9000"));

            // A pocket map that never ran apart: the row cannot tell a rebase from none, so it is inconclusive (a precondition) and no check fails.
            var tight = Walk(p, Wrong.NoGap);
            tight.Failed.Select(f => f.Step.Verb).Should().OnlyContain(v => v == "precondition");
            tight.Failed.Select(f => f.Text).Should().ContainSingle().Which.Should().StartWith("clocks-apart:");

            // No pocket map, or no pawn to move: the preconditions say so (the check reads `none` and fails as well, as in dlc-pocket).
            Walk(p, Wrong.NoPocketMap).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("pocket-made:"));
            Walk(p, Wrong.NoPawn).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("pawn-moved:"));
        }
    }

    [Test]
    public void TheDriver_MovesThePawnTheWayEnterPortalDoes_ReadsOnlySyncedState_AndNamesItsLabels()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/PortalStampReads.cs")).Replace("\r\n", "\n");
        reads.Should().Contain("DebugAction(\"Multiplayer\", \"harnessportalstamp\"").And.Contain("DebugAction(\"Multiplayer\", \"harnessportalmove\"");
        reads.Should().Contain($"PortalStampLabel = \"{DlcRowsScenarios.PortalStampLabel}\"").And.Contain($"PortalMoveLabel = \"{DlcRowsScenarios.PortalMoveLabel}\"");
        // No Rand (the cell is the first walkable one from the centre), no send (the action runs inside a command), no world pass.
        reads.Should().NotContain("Rand.").And.NotContain(".Send(").And.NotContain("PassToWorld").And.NotContain("WorldPawns");
        var move = reads.Substring(reads.IndexOf("public static void HarnessPortalMove()", StringComparison.Ordinal));
        move = move.Substring(0, move.IndexOf("portalMoved = true;", StringComparison.Ordinal));
        // The two calls of JobDriver_EnterPortal, in order, with the distance taken before the despawn and after the spawn.
        var before = move.IndexOf("var before = ", StringComparison.Ordinal);
        var despawn = move.IndexOf("pawn.DeSpawn();", StringComparison.Ordinal);
        var spawn = move.IndexOf("GenSpawn.Spawn(pawn, cell, target);", StringComparison.Ordinal);
        var after = move.IndexOf("portalAfter = ", StringComparison.Ordinal);
        before.Should().BeGreaterThan(0);
        despawn.Should().BeGreaterThan(before);
        spawn.Should().BeGreaterThan(despawn);
        after.Should().BeGreaterThan(spawn);
        move.Should().Contain("NewestPocketMap()").And.Contain("mindState.canSleepTick");
        reads.Should().Contain("canSleepTick = comp.mapTicks + PortalStampRows.StampAhead");
        var keys = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[] { "portal-gap", "portal-move", "portal-raw" })
            keys.Should().Contain($"case \"{key}\":");
        // Harness only: no file of the client, the common library or the server names the actions or the rules.
        var root = DriverRulesTest.FindRepositoryRoot();
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Source", dir), "*.cs", SearchOption.AllDirectories))
                if (!file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                    File.ReadAllText(file).Should().NotContain("harnessportal", file).And.NotContain("PortalStampRows", file);
    }

    [Test]
    public void TheDocs_NameTheKeys_TheActions_AndTheRowWithItsControl()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "portal-gap", "portal-move", "portal-raw" })
            section.Should().Contain($"| `{key}` |", key);
        section.Should().Contain("`harnessportalstamp`").And.Contain("`harnessportalmove`");
        var line = section.Split('\n').Single(l => l.StartsWith("| v0.1.3 `portal-stamp`", StringComparison.Ordinal));
        line.Split('|').Length.Should().Be(8);
        line.Should().Contain("run portal-stamp --seed dlc-two-colony --debugmode").And.Contain("off-by=-").And.Contain("clocks-apart");
        section.Should().Contain("| `portal-stamp` | `run portal-stamp --seed dlc-two-colony --debugmode` |");
    }
}
