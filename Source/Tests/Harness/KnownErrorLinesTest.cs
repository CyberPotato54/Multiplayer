using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// `expect-no-error unknown` (the v0.1.1 rows fix): the rig writes the known patterns of an instance's mode beside its
/// plan, and the driver leaves out the errors they cover by the verdict's rule (the first line, never a simulation
/// text).
[TestFixture]
public class KnownErrorLinesTest
{
    // The batch Verse.Text line A logs when it draws the world view after a join point (R-HOLD2, R-HOLD3).
    private const string VerseText = "Root level exception in Update(): System.TypeInitializationException: The type " +
                                     "initializer for 'Verse.Text' threw an exception. ---> System.ArgumentException: " +
                                     "You can only call GUI functions from inside OnGUI.";

    private static KnownErrors Repository() =>
        KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));

    [Test]
    public void TheFile_RoundTripsThePatternsOfAMode()
    {
        var list = KnownErrors.Parse("batch | b | ^onlybatch$\nany | a | ^anyscope\nserver | s | ^onlyserver\n" +
                                     "windowed | w | ^onlywin");
        var batch = KnownErrorLines.Format(list.PatternsFor(ErrorScope.Batch));
        batch.Should().Be("^onlybatch$\n^anyscope\n");
        KnownErrorLines.Parse(batch).Select(r => r.ToString()).Should().Equal("^onlybatch$", "^anyscope");
        list.PatternsFor(ErrorScope.Windowed).Should().Equal("^anyscope", "^onlywin");
        KnownErrorLines.Parse("^a\r\n\r\n^b\n").Select(r => r.ToString()).Should().Equal("^a", "^b");
    }

    [Test]
    public void Covers_MatchesTheFirstLineOnly()
    {
        var patterns = KnownErrorLines.Parse("^known line$\n");
        KnownErrorLines.Covers(patterns, "known line").Should().BeTrue();
        KnownErrorLines.Covers(patterns, "known line\nat some stack").Should().BeTrue();
        KnownErrorLines.Covers(patterns, "another line").Should().BeFalse();
        KnownErrorLines.Covers([], "known line").Should().BeFalse();
    }

    [Test]
    public void Covers_NeverASimulationText()
    {
        var patterns = KnownErrorLines.Parse("Exception\n");
        KnownErrorLines.Covers(patterns, "Exception during ticking (Map 0)").Should().BeFalse();
        KnownErrorLines.Covers(patterns, "Some Exception").Should().BeTrue();
        KnownErrors.SimulationTexts.Should().Equal(KnownErrorLines.SimulationTexts);
    }

    // The repository list: the batch Verse.Text line is known to a batch instance and left out of the unknown count;
    // a windowed instance's file does not hold it, and the monolith quest node line (any) is in both.
    [Test]
    public void TheRepositoryPatterns_CoverTheBatchVerseTextLine_ForABatchInstanceOnly()
    {
        var batch = KnownErrorLines.Parse(KnownErrorLines.Format(Repository().PatternsFor(ErrorScope.Batch)));
        var windowed = KnownErrorLines.Parse(KnownErrorLines.Format(Repository().PatternsFor(ErrorScope.Windowed)));
        KnownErrorLines.Covers(batch, VerseText).Should().BeTrue();
        KnownErrorLines.Covers(windowed, VerseText).Should().BeFalse();
        const string monolith = "Exception running QuestNode_Root_VoidMonolith: System.NullReferenceException: " +
                                "Object reference not set to an instance of an object";
        KnownErrorLines.Covers(batch, monolith).Should().BeTrue();
        KnownErrorLines.Covers(windowed, monolith).Should().BeTrue();
        KnownErrorLines.Covers(batch, "Removing haul destination that isn't registered Sarcophagus12875")
            .Should().BeFalse();
        Repository().PatternsFor(ErrorScope.Batch).Should().NotContain(p => p.Contains("SendRaw"));
    }

    [Test]
    public void TheCheck_TakesNothingOrUnknown()
    {
        DlcChecks.CheckNoError([]).Should().BeNull();
        DlcChecks.CheckNoError(["unknown"]).Should().BeNull();
        DlcChecks.CheckNoError(["known"]).Should().Be("expect-no-error: the argument must be unknown, got 'known'");
    }

    // Since the mark: 5 errors in all, 1 of them unknown, so 4 known ones were left out.
    [Test]
    public void TheUnknownText_NamesTheUnknownCountAndTheKnownLeftOut()
    {
        DlcChecks.NoErrorHolds(2, 2).Should().BeTrue();
        DlcChecks.NoUnknownErrorText(10, 15, 2, 3).Should()
            .Be("1 unknown errors since the mark: 2 at the mark, 3 now; 4 known errors left out");
        DlcChecks.NoUnknownErrorText(10, 12, 2, 2).Should()
            .Be("0 unknown errors since the mark: 2 at the mark, 2 now; 2 known errors left out");
    }

    // The driver: the error watch counts the uncovered errors beside the total and the boot reads the rig's file
    // beside the plan; the verb fails without that file and checks the unknown count against the mark's.
    [Test]
    public void TheDriver_CountsTheUnknownErrors_FromTheRigsFile()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        string Read(string file) =>
            File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", file)).Replace("\r\n", "\n");
        Read("Watches.cs").Should().Contain(
            "Total++;\n                var text = ErrorKey.Normalize(message, dataDir);\n" +
            "                if (KnownPatterns != null && !KnownErrorLines.Covers(KnownPatterns, text))\n" +
            "                    UnknownTotal++;");
        Read("HarnessBoot.cs").Should().Contain("watch.LoadKnownPatterns(").And.Contain("KnownErrorLines.FileName");
        var verbs = Read("DevActionVerbs.cs");
        verbs.Should().Contain("SinceUnknown = watch.UnknownTotal;");
        verbs.Should().Contain("DlcChecks.NoErrorHolds(sinceUnknown, nowUnknown)");
        verbs.Should().Contain("if (args.Count == 1 && watch.KnownPatterns == null)");
    }
}
