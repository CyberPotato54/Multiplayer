using Multiplayer.Common;

namespace Tests;

// Pure functions with explicit line names, so the cases pass on both game lines.
[TestFixture]
public class GameLineTextsTest
{
    [TestCase("1.6.4871 rev1190", "1.6")]
    [TestCase("1.6", "1.6")]
    [TestCase("1.7.5014 rev77", "1.7")]
    [TestCase("01.06.1", "1.6")]
    [TestCase("1.6 beta", "1.6")]
    [TestCase("", null)]
    [TestCase(null, null)]
    [TestCase("abc", null)]
    [TestCase("1", null)]
    [TestCase("1.", null)]
    [TestCase("1.6x", null)]
    [TestCase(" 1.6", null)]
    [TestCase("99999999999.1", null)]
    [TestCase("1.99999999999", null)]
    public void LineOfGameVersion_ReadsMajorAndMinor(string? text, string? line) =>
        Assert.That(GameLineTexts.LineOfGameVersion(text), Is.EqualTo(line));

    [Test]
    public void LineOfGameVersion_NeverThrows_OnALongDigitRun() =>
        Assert.That(GameLineTexts.LineOfGameVersion(new string('9', 300) + ".1"), Is.Null);

    [TestCase("1.6.4871 rev1190", "1.6.4850 rev1")]
    [TestCase("", "1.6.4871")]
    [TestCase(null, "1.6.4871")]
    [TestCase("abc", "1.6.4871")]
    public void Tripwire_StaysQuiet_OnTheSameLineOrAnUnreadableSide(string? server, string local) =>
        Assert.That(GameLineTexts.Tripwire(server, local), Is.Null);

    [Test]
    public void Tripwire_StaysQuiet_OnAServerTextOfDigitsOnly() =>
        Assert.That(GameLineTexts.Tripwire(new string('9', 300), "1.6.4871"), Is.Null);

    [Test]
    public void Tripwire_StaysQuiet_WhenThisGameIsUnreadable() =>
        Assert.That(GameLineTexts.Tripwire("1.6.4871 rev1190", "abc"), Is.Null);

    [Test]
    public void Tripwire_NamesBothVersionsAndTheBranch() =>
        Assert.That(GameLineTexts.Tripwire("1.6.4871 rev1190", "1.7.5014 rev77"), Is.EqualTo(
            "This server runs RimWorld 1.6.4871 rev1190, and your game runs RimWorld 1.7.5014 rev77. " +
            "The two versions cannot play together. To join this server, start RimWorld 1.6. " +
            "Choose RimWorld's 1.6 version in Steam under Properties, Betas."));

    [Test]
    public void Tripwire_NamesTheSeventhLine_ForAServerOfThatLine() =>
        Assert.That(GameLineTexts.Tripwire("1.7.5014 rev77", "1.6.4871 rev1190"), Is.EqualTo(
            "This server runs RimWorld 1.7.5014 rev77, and your game runs RimWorld 1.6.4871 rev1190. " +
            "The two versions cannot play together. To join this server, start RimWorld 1.7. " +
            "Choose RimWorld's 1.7 version in Steam under Properties, Betas."));

    [Test]
    public void Tripwire_ShowsTheServerTextCleaned()
    {
        var text = GameLineTexts.Tripwire("1.6.4871\u0007<b>", "1.7.5014 rev77")!;
        Assert.That(text, Does.StartWith("This server runs RimWorld 1.6.4871b, and your game"));
        Assert.That(text.Any(char.IsControl), Is.False);
        Assert.That(text, Does.Not.Contain("<"));
    }

    [Test]
    public void SteamBranchStep_NamesTheLineAndNoBranchId()
    {
        Assert.That(GameLineTexts.SteamBranchStep("1.6"),
            Is.EqualTo("Choose RimWorld's 1.6 version in Steam under Properties, Betas."));
        Assert.That(GameLineTexts.SteamBranchStep("1.7"),
            Is.EqualTo("Choose RimWorld's 1.7 version in Steam under Properties, Betas."));
    }

    [Test]
    public void TheTitle_IsFixed() => Assert.That(GameLineTexts.TripwireTitle, Is.EqualTo("Another RimWorld version"));

    [Test]
    public void ProtocolAcrossLines_ForAnOlderClientLine() =>
        Assert.That(GameLineTexts.ProtocolAcrossLines("1.7", "1.6", "1.6",
                "0.1.1+abc1234; hint\nThis server runs RimWorld 1.7, and your Multiplayer build is for RimWorld 1.6.",
                175710, "0.1.1+def5678", 5710), Is.EqualTo(
            "This server runs RimWorld 1.7, and your Multiplayer build is for RimWorld 1.6. " +
            "Updating the mod does not change that. To join this server, start RimWorld 1.7. " +
            "Choose RimWorld's 1.7 version in Steam under Properties, Betas.\n" +
            "Server: 0.1.1+abc1234 (protocol 175710) · You: 0.1.1+def5678 (protocol 5710)"));

    [Test]
    public void ProtocolAcrossLines_ForANewerClientLine() =>
        Assert.That(GameLineTexts.ProtocolAcrossLines("1.6", "1.7", "1.7", "0.1.1+abc1234", 5710, "0.1.1+def5678",
                175710), Is.EqualTo(
            "This server runs RimWorld 1.6, and your Multiplayer build is for RimWorld 1.7. " +
            "Updating the mod does not change that. To join this server, start RimWorld 1.6. " +
            "Choose RimWorld's 1.6 version in Steam under Properties, Betas.\n" +
            "Server: 0.1.1+abc1234 (protocol 5710) · You: 0.1.1+def5678 (protocol 175710)"));

    [Test]
    public void ProtocolAcrossLines_WhenTheGameAlreadyRunsTheServersLine() =>
        Assert.That(GameLineTexts.ProtocolAcrossLines("1.7", "1.6", "1.7", "0.1.1+abc1234", 175710, "0.1.1+def5678",
                5710), Is.EqualTo(
            "This server runs RimWorld 1.7. Your game runs RimWorld 1.7 too, and it loaded the Multiplayer build " +
            "for RimWorld 1.6. Close RimWorld, let Steam finish updating the mod, and start RimWorld again.\n" +
            "Server: 0.1.1+abc1234 (protocol 175710) · You: 0.1.1+def5678 (protocol 5710)"));

    [Test]
    public void ProtocolAcrossLines_IsNull_WhenThisBuildKnowsNoLine() =>
        Assert.That(GameLineTexts.ProtocolAcrossLines("1.7", "", "1.6", "0.1.1+abc1234", 175710, "0.1.1+def5678",
            5710), Is.Null);
}
