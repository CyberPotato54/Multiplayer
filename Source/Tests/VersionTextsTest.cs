using Multiplayer.Common;

namespace Tests;

// The lines that put the server's build next to the player's own (L8). The server controls its build text, so every
// line shows it cleaned, and an empty one as "an unnamed build".
[TestFixture]
public class VersionTextsTest
{
    [Test]
    public void YourVersion_NamesTheLocalBuild()
    {
        Assert.That(VersionTexts.YourVersion("0.1.0+abc1234"), Is.EqualTo("Your version: 0.1.0+abc1234"));
        // The window passes MpVersion.Version, so the line follows SimpleVersion without a literal anywhere.
        Assert.That(VersionTexts.YourVersion(MpVersion.Version),
            Is.EqualTo("Your version: " + MpVersion.Version).And.StartWith("Your version: " + MpVersion.SimpleVersion));
    }

    [Test]
    public void ServerAndYou_NamesBothBuilds() =>
        Assert.That(VersionTexts.ServerAndYou("0.1.0+abc1234", "0.11.5+def5678"),
            Is.EqualTo("Server: 0.1.0+abc1234 · You: 0.11.5+def5678"));

    [Test]
    public void ServerAndYou_WithProtocols_NamesBothBuildsAndProtocols() =>
        Assert.That(VersionTexts.ServerAndYou("0.1.0+abc1234", 5708, "0.11.5+def5678", 5707),
            Is.EqualTo("Server: 0.1.0+abc1234 (protocol 5708) · You: 0.11.5+def5678 (protocol 5707)"));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("<>{}\u0007")]
    public void AnEmptyServerBuild_IsAnUnnamedBuild(string? server)
    {
        Assert.That(VersionTexts.ShownBuild(server), Is.EqualTo("an unnamed build"));
        Assert.That(VersionTexts.ServerAndYou(server, "1"), Is.EqualTo("Server: an unnamed build · You: 1"));
        Assert.That(VersionTexts.ServerAndYou(server, 5708, "1", 5707),
            Is.EqualTo("Server: an unnamed build (protocol 5708) · You: 1 (protocol 5707)"));
    }

    [Test]
    public void TheServerBuild_IsCleaned()
    {
        Assert.That(VersionTexts.ServerAndYou("<b>0.1.0{x}\u0007+abc\n", "1"), Is.EqualTo("Server: b0.1.0x+abc · You: 1"));
        Assert.That(VersionTexts.ShownBuild(new string('a', 200)), Is.EqualTo(new string('a', 64)));
        Assert.That(VersionTexts.ServerAndYou("<color=red>x</color>", 1, "1", 1), Does.Not.Contain("<").And.Not.Contain(">"));
    }

    [Test]
    public void NoLine_HoldsALineBreak()
    {
        foreach (var line in new[]
                 {
                     VersionTexts.YourVersion(MpVersion.Version),
                     VersionTexts.ServerAndYou("a\r\nb", MpVersion.Version),
                     VersionTexts.ServerAndYou("a\nb", 1, MpVersion.Version, MpVersion.Protocol),
                 })
            Assert.That(line, Does.Not.Contain("\n").And.Not.Contain("\r"));
    }

    // BlockedText keeps its words and takes the same name for an empty build.
    [Test]
    public void BlockedText_UsesTheSameNameForAnEmptyBuild() =>
        Assert.That(BuildCheck.BlockedText("", "1"), Does.StartWith("This server runs " + VersionTexts.UnnamedBuild + " of Multiplayer. "));
}
