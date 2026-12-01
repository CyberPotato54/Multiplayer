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
        verbs.Should().NotContain("catch (InvalidOperationException e) when");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return dir!.FullName;
    }
}
