using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class SocialTextsTest
{
    [TestCase(ColonyReportKind.Raid, "a raid")]
    [TestCase(ColonyReportKind.Siege, "a siege")]
    [TestCase(ColonyReportKind.Manhunters, "a manhunter pack")]
    [TestCase(ColonyReportKind.Mechs, "a mechanoid cluster")]
    [TestCase(ColonyReportKind.Infestation, "an infestation")]
    [TestCase(ColonyReportKind.Other, "a major threat")]
    public void DistressLine_NamesTheKind(ColonyReportKind kind, string word)
    {
        Assert.That(SocialTexts.DistressLine("ben's colony", kind),
            Is.EqualTo($"[Distress] ben's colony is under attack: {word}. Ask in chat if you can help."));
        Assert.That(SocialTexts.DistressEvent("ben's colony", kind),
            Is.EqualTo($"ben's colony is under attack: {word}."));
    }

    [Test]
    public void TheManualLine_AndTheReplies_AreTheExactSentences()
    {
        Assert.That(SocialTexts.DistressManual("ben's colony"), Is.EqualTo("[Distress] ben's colony asks for help."));
        Assert.That(SocialTexts.DistressSent, Is.EqualTo("Your call went out."));
        Assert.That(SocialTexts.DistressLimited, Is.EqualTo("Your colony called a moment ago. The others have it."));
        Assert.That(SocialTexts.DistressNoColony, Is.EqualTo("Distress calls are for colony players."));
    }

    [Test]
    public void TheLines_AreBuiltFromThePrefixConstant()
    {
        Assert.That(SocialTexts.DistressLine("x", ColonyReportKind.Raid), Does.StartWith(Multiplayer.Common.ChatPrefixes.Distress));
        Assert.That(SocialTexts.DistressManual("x"), Does.StartWith(Multiplayer.Common.ChatPrefixes.Distress));
    }

    [Test]
    public void ADeathKind_FallsBackToTheMajorThreatWord()
    {
        Assert.That(SocialTexts.KindWord(ColonyReportKind.Death), Is.EqualTo("a major threat"));
    }
}
