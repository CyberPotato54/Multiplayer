using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class LetterTimeoutLabelTest
{
    [Test]
    public void TheHoursMoveToTheLettersClock() =>
        Assert.That(LetterTimeoutLabel.Rewrite("Ransom demand (24h)", 60_000, 30_000, "h"), Is.EqualTo("Ransom demand (12h)"));

    [Test]
    public void EqualHours_ReturnTheLabelAsItIs() =>
        Assert.That(LetterTimeoutLabel.Rewrite("Ransom demand (24h)", 60_000, 60_100, "h"), Is.EqualTo("Ransom demand (24h)"));

    [Test]
    public void ALabelAnotherModChanged_IsLeftAlone() =>
        Assert.That(LetterTimeoutLabel.Rewrite("Ransom demand (about 24h)", 60_000, 30_000, "h"),
            Is.EqualTo("Ransom demand (about 24h)"));

    [Test]
    public void ANegativeTimeLeft_RewritesLikeThePositiveOne() =>
        Assert.That(LetterTimeoutLabel.Rewrite("Letter (-2h)", -5_000, 5_000, "h"), Is.EqualTo("Letter (2h)"));

    [Test]
    public void TheRounding_IsTheGamesOwn_HalvesGoToTheEvenNumber() =>
        Assert.That(LetterTimeoutLabel.Rewrite("Letter (2h)", 6_250, 12_500, "h"), Is.EqualTo("Letter (5h)"));
}
