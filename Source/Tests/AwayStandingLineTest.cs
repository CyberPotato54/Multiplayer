using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

// The board line "N lines on the board" comes at every join while the board holds a line of another account. It is an away line
// (the window shows it) but a standing count, not news, so it must never make the While you were away window open.
[TestFixture]
public class AwayStandingLineTest
{
    private static readonly string[] Names = ["ben"];

    [Test]
    public void TheBoardJoinLine_IsAnAwayLine_AndAStandingOne()
    {
        var line = BoardTexts.JoinLine(4);
        Assert.That(ChatLineClassifier.IsAwayLine(line, ChatLineClassifier.Of(line, Names)), Is.True, "shown in the window");
        Assert.That(ChatLineClassifier.IsStandingLine(line), Is.True);
    }

    [Test]
    public void NewsLines_AreNotStanding()
    {
        var start = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
        foreach (var line in new[]
                 {
                     PlanTexts.JoinLine(start, start.AddDays(1), "x", Names, true), "[Back] Last visit 3 days ago.",
                     "[Note, 1 h ago] ben: hi", "[Mail, 1 h ago] ben: hi"
                 })
        {
            Assert.That(ChatLineClassifier.IsStandingLine(line), Is.False, line);
            Assert.That(ChatLineClassifier.IsAwayLine(line, ChatLineClassifier.Of(line, Names)), Is.True, line);
        }

        Assert.That(ChatLineClassifier.IsStandingLine(null), Is.False);
        Assert.That(ChatLineClassifier.IsStandingLine("ben: [Board] 3 lines"), Is.False);
    }

    [Test]
    public void TheCollector_PutsTheStandingLineWithTheExtraLines_SoItNeverCountsAsContent()
    {
        var text = ClientSource.Method("UI/AwayCollector.cs", "AwayCollector", "BuildData").ToString();
        Assert.That(text, Does.Contain("ChatLineClassifier.IsStandingLine(line) ? data.ExtraServerLines : data.ServerLines"));
        Assert.That(text, Does.Not.Contain("data.ServerLines.AddRange(lines)"));
    }

    [Test]
    public void HasContent_IgnoresTheExtraLines_AndCountsTheServerLines()
    {
        var source = File.ReadAllText(ClientSource.File("UI/AwayCollector.cs"));
        Assert.That(source, Does.Contain("public bool HasContent => ServerLines.Count > 0 || OwnHasNews || Cards.Any(c => c.Changed);"));
        Assert.That(source.Contains("ExtraServerLines.Count > 0"), Is.False, "the extra lines never decide");
    }

    [Test]
    public void TheWindow_StillShowsTheExtraLines()
    {
        var text = File.ReadAllText(ClientSource.File("Windows/AwayWindow.cs"));
        Assert.That(text, Does.Contain("serverBlock.AddRange(data.ExtraServerLines)"));
    }
}
