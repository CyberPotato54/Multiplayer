using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class BuildCheckTest
{
    [TestCase("0.11.5+abc1234", "0.11.5+abc1234", true)]
    [TestCase("0.11.5+abc1234", "0.11.5+def5678", true)]
    [TestCase("0.11.5+abc1234", "0.11.5+def5678", false)]
    [TestCase(null, "0.11.5+def5678", true)]
    public void NotStandalone_IsSame(string? server, string client, bool enforce) =>
        Assert.That(BuildCheck.Compare(false, server, client, enforce), Is.EqualTo(BuildVerdict.Same));

    [TestCase(true)]
    [TestCase(false)]
    public void Standalone_EqualIsSame(bool enforce) =>
        Assert.That(BuildCheck.Compare(true, "0.11.5+abc1234", "0.11.5+abc1234", enforce), Is.EqualTo(BuildVerdict.Same));

    [TestCase("0.11.5+abc1234", "0.11.5+def5678")]
    [TestCase("0.11.6+abc1234", "0.11.5+abc1234")]
    [TestCase("0.11.5+ABC1234", "0.11.5+abc1234")]
    [TestCase(null, "0.11.5+abc1234")]
    [TestCase("", "0.11.5+abc1234")]
    public void Standalone_Different(string? server, string client)
    {
        Assert.That(BuildCheck.Compare(true, server, client, true), Is.EqualTo(BuildVerdict.Blocked));
        Assert.That(BuildCheck.Compare(true, server, client, false), Is.EqualTo(BuildVerdict.Differs));
    }

    [Test]
    public void BlockedText_HoldsBothStrings()
    {
        Assert.That(BuildCheck.BlockedText("0.11.5+abc1234", "0.11.5+def5678"), Is.EqualTo(
            "This server runs Multiplayer 0.11.5+abc1234. This game has 0.11.5+def5678. " +
            "Install the server's build and join again. The server owner has the file."));
        Assert.That(BuildCheck.BlockedText(null, "0.11.5+def5678"), Does.StartWith("This server runs an unnamed build of Multiplayer."));
    }

    [Test]
    public void BlockedText_CleansTheServerVersion()
    {
        Assert.That(BuildCheck.BlockedText("<b>0.11.5{x}\u0007+abc", "1"), Does.StartWith("This server runs Multiplayer b0.11.5x+abc. "));
        var text = BuildCheck.BlockedText(new string('a', 200), "1");
        Assert.That(text, Does.StartWith("This server runs Multiplayer " + new string('a', 64) + ". "));
        Assert.That(BuildCheck.Compare(true, "<b>0.11.5", "b0.11.5", true), Is.EqualTo(BuildVerdict.Blocked));
    }
}
