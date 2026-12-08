using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>quest-generate (G5 sweep): the shapes of the "Generate quest" debug node and what the verb skips.</summary>
[TestFixture]
public class QuestGenerateArgsTest
{
    [Test]
    public void TheShapesGoFromTheMostSpecificToTheRootAlone()
    {
        var shapes = QuestGenerateArgs.Candidates("Hospitality_Refugee", "500points");

        shapes.Select(s => string.Join(" > ", s)).Should().Equal(
            "Hospitality_Refugee > 500points",
            "Hospitality_Refugee > 500points > *Don't set",
            "Hospitality_Refugee > *Don't set",
            "Hospitality_Refugee");
    }

    [Test]
    public void TheDontSetChildMatchesItsLabelAndAPointsChildMatchesWithItsNotNowSuffix()
    {
        DebugLabels.ChildMatches("*Don't set", QuestGenerateArgs.DontSet).Should().BeTrue();
        DebugLabels.ChildMatches("500 points [not now]", "500points").Should().BeTrue();
        DebugLabels.ChildMatches("500 points", "500points").Should().BeTrue();
        DebugLabels.ChildMatches("1 colony population", QuestGenerateArgs.DontSet).Should().BeFalse();
    }

    [Test]
    public void ANotNowLabelOnThePathIsFound()
    {
        QuestGenerateArgs.NotNow(["BanditCamp", "500 points [not now]"]).Should().BeTrue();
        QuestGenerateArgs.NotNow(["BanditCamp", "500 points"]).Should().BeFalse();
        QuestGenerateArgs.NotNow([]).Should().BeFalse();
    }

    [Test]
    public void TheSkipTextsNameTheRootAndTheReason()
    {
        QuestGenerateArgs.SkipNotNow("ThreatReward_Raid_Joiner", "500 points [not now]")
            .Should().Contain("ThreatReward_Raid_Joiner").And.Contain("[not now]").And.Contain("CanRun");
        QuestGenerateArgs.SkipNoShape("Odd", "no child '500points' under X; children: a, b")
            .Should().Contain("Odd").And.Contain("children: a, b");
    }

    [Test]
    public void TheVerbTriesTheShapesAndSkipsInsteadOfAbortingTheSweep()
    {
        var verbs = File.ReadAllText(Path.Combine(RepoRoot(), "Source", "HarnessDriver", "QuestHandOffVerbs.cs"));

        verbs.Should().Contain("QuestGenerateArgs.Candidates(");
        verbs.Should().Contain("Mp.ResolveQuestChildren(");
        verbs.Should().Contain("QuestGenerateArgs.SkipNotNow(").And.Contain("QuestGenerateArgs.SkipNoShape(");
        verbs.Should().Contain("QuestGenerateArgs.SendWithRetry(").And.Contain("QuestGenerateArgs.GeneratedHolds(")
            .And.Contain("TreeChangeSkips++");
    }

    private const string TreeChangedMessage =
        @"devaction: the path Actions@\Generate quest...@Quests\ThreatReward_SiteThreat_ItemPod@\500 points@ does not resolve as a command";

    [Test]
    public void IsTreeChange_IsTrueOnlyForTheResolveFailureOfARebuiltTree()
    {
        QuestGenerateArgs.IsTreeChange(TreeChangedMessage).Should().BeTrue();
        QuestGenerateArgs.IsTreeChange("devaction: no node generatequest...").Should().BeFalse();
        QuestGenerateArgs.IsTreeChange("").Should().BeFalse();
        QuestGenerateArgs.IsTreeChange(null).Should().BeFalse();
    }

    [Test]
    public void PathOf_TakesThePathFromTheExceptionText_NotTheWholeMessage()
    {
        QuestGenerateArgs.PathOf(TreeChangedMessage)
            .Should().Be(@"Actions@\Generate quest...@Quests\ThreatReward_SiteThreat_ItemPod@\500 points@");
        QuestGenerateArgs.PathOf("devaction: no node").Should().Be("?");
    }

    [Test]
    public void SkipTreeChanged_NamesTheRoot_AndIsAValidReasonAfterTheDriversTokenReplacement()
    {
        var text = QuestGenerateArgs.SkipTreeChanged("ThreatReward_SiteThreat_ItemPod", QuestGenerateArgs.PathOf(TreeChangedMessage));
        text.Should().Contain("ThreatReward_SiteThreat_ItemPod").And.Contain("changed between two builds").And.Contain("[not now]");
        text.Should().NotContain("does not resolve as a command", "the path is named, not the whole message");

        // EventWriter.Sanitize (the driver) turns every whitespace character of a value into an underscore; the same
        // replacement is applied here, because the driver is not built in the test project.
        var token = new string(text.Select(c => char.IsWhiteSpace(c) ? '_' : c).ToArray());
        var line = EventLine.Format(HarnessEvent.Create(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            "quest-generate-skip", ("root", "ThreatReward_SiteThreat_ItemPod"), ("reason", token)));
        EventLine.TryParse(line, out var back).Should().BeTrue();
        back.Get("reason").Should().Be(token);
        back.Get("root").Should().Be("ThreatReward_SiteThreat_ItemPod");
    }

    // ---- the retry of a changed tree (I3) ----

    private static InvalidOperationException TreeChange(string path = "P") =>
        new($"devaction: the path {path} does not resolve as a command");

    [Test]
    public void SendWithRetry_ATreeChangeOnTheFirstTryIsRetriedOnceAndSends()
    {
        var tries = 0;

        var path = QuestGenerateArgs.SendWithRetry(() =>
        {
            if (++tries == 1)
                throw TreeChange();
        });

        path.Should().BeNull("the second try sent");
        tries.Should().Be(2);
    }

    [Test]
    public void SendWithRetry_AChangeOnBothTriesGivesThePathOfTheSecondRefusal_AfterExactlyTwoTries()
    {
        var tries = 0;

        var path = QuestGenerateArgs.SendWithRetry(() => throw TreeChange("P" + ++tries));

        path.Should().Be("P2");
        tries.Should().Be(2, "one retry, no more");
    }

    [Test]
    public void SendWithRetry_ASendThatWorksIsNotRetried_AndAnyOtherErrorStillFails()
    {
        var tries = 0;
        QuestGenerateArgs.SendWithRetry(() => tries++).Should().BeNull();
        tries.Should().Be(1);

        var other = 0;
        var act = () => QuestGenerateArgs.SendWithRetry(() =>
        {
            other++;
            throw new InvalidOperationException("devaction: no node generatequest...");
        });
        act.Should().Throw<InvalidOperationException>().WithMessage("devaction: no node*");
        other.Should().Be(1, "only a tree change is tried again");
        var again = () => QuestGenerateArgs.SendWithRetry(() => throw new ArgumentException("bad"));
        again.Should().Throw<ArgumentException>();
    }

    [TestCase(12, 12, 0, true)]
    [TestCase(12, 12, 2, true)]
    [TestCase(12, 12, 3, false)]
    [TestCase(11, 12, 0, false)]
    [TestCase(0, 1, 0, false)]
    [TestCase(1, 1, 2, true)]
    [TestCase(20, 1, 3, false)]
    public void GeneratedHolds_NeedsTheMinimumAndAtMostTwoTreeSkips(int generated, int min, int treeSkips, bool holds)
    {
        QuestGenerateArgs.GeneratedHolds(generated, min, treeSkips).Should().Be(holds);
    }

    [Test]
    public void TheEndCheckTextNamesTheCountOfTreeSkips()
    {
        QuestGenerateArgs.GeneratedText(12, 12, 3).Should().Contain("generated 12").And.Contain("3 roots skipped for a tree change")
            .And.Contain("at most " + QuestGenerateArgs.MaxTreeChangeSkips);
        QuestGenerateArgs.MaxTreeChangeSkips.Should().Be(2);
    }

    [Test]
    public void SkipTreeChanged_SaysItWasTriedTwice()
    {
        QuestGenerateArgs.SkipTreeChanged("Root", "P").Should().Contain("twice");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return dir!.FullName;
    }
}
