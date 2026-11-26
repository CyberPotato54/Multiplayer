using Multiplayer.Common;
using static Tests.LimitFixtures;

namespace Tests;

/// Final sweep L-15: in .NET a pattern that ends in $ also matches before a final line feed.
[TestFixture]
[NonParallelizable]
public class UsernamePatternTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [TestCase("alice\n")]
    [TestCase("alice\r\n")]
    [TestCase("\nalice")]
    public void NameWithALineBreak_DoesNotMatch(string name) =>
        Assert.That(MultiplayerServer.UsernamePattern.IsMatch(name), Is.False);

    [Test]
    public void PlainName_Matches() => Assert.That(MultiplayerServer.UsernamePattern.IsMatch("Alice_42"), Is.True);

    [Test]
    public void LoginAsANameWithATrailingLineFeed_IsRefused()
    {
        var server = Started();
        Playing(server, "alice");
        var twin = Login(server, "alice\n");

        Assert.That(Conn(twin).CloseReason, Is.EqualTo(MpDisconnectReason.UsernameChars));
    }
}
