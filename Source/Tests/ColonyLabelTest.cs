using Multiplayer.Common;

namespace Tests;

// Item 13 step 1: server texts name a colony by its players.
[TestFixture]
public class ColonyLabelTest
{
    [Test]
    public void OnePlayer_ReadsInTheSingular()
    {
        var c = ColonyLabel.Build(17, ["Bob"]);
        Assert.That(c.Colony, Is.EqualTo("Bob's colony"));
        Assert.That(c.Lead, Is.EqualTo("Bob's colony"));
        Assert.That(c.Who, Is.EqualTo("Bob"));
        Assert.That(c.Is, Is.EqualTo("is"));
        Assert.That(c.Plays, Is.EqualTo("plays"));
        Assert.That(c.Leaves, Is.EqualTo("leaves"));
    }

    [Test]
    public void TwoAndThreePlayers_AreJoinedWithAnd_AndReadInThePlural()
    {
        var two = ColonyLabel.Build(17, ["Alice", "Bob"]);
        Assert.That(two.Colony, Is.EqualTo("Alice and Bob's colony"));
        Assert.That(two.Is, Is.EqualTo("are"));
        Assert.That(two.Plays, Is.EqualTo("play"));

        Assert.That(ColonyLabel.Build(17, ["A", "B", "C"]).Who, Is.EqualTo("A, B and C"));
    }

    [Test]
    public void NoMembers_ReadsColonyNumberWithNoMembers()
    {
        var c = ColonyLabel.Build(17, []);
        Assert.That(c.Colony, Is.EqualTo("colony 17 (no members)"));
        Assert.That(c.Lead, Is.EqualTo("Colony 17 (no members)"));
        Assert.That(c.Who, Is.EqualTo("its players"));
        Assert.That(c.Plural, Is.True);
    }

    [TestCase(0, "less than a minute")]
    [TestCase(59, "less than a minute")]
    [TestCase(60, "1 minute")]
    [TestCase(119, "1 minute")]
    [TestCase(120, "2 minutes")]
    [TestCase(3599, "59 minutes")]
    [TestCase(3600, "1 hour")]
    [TestCase(7199, "1 hour")]
    [TestCase(172799, "47 hours")]
    [TestCase(172800, "2 days")]
    [TestCase(259200, "3 days")]
    public void Ago_RoundsDownToWholeUnits(int seconds, string expected) =>
        Assert.That(OfflineTexts.Ago(seconds), Is.EqualTo(expected));

    [Test]
    public void R32b_NamesTheAdmin_AndTheConsoleAsTheServerConsole()
    {
        Assert.That(OfflineTexts.R32b("Alice", 2400),
            Is.EqualTo("Welcome back. Alice released your colony 40 minutes ago, so it ran while you were away."));
        Assert.That(OfflineTexts.R32b("console", 30), Does.StartWith("Welcome back. The server console released"));
        Assert.That(OfflineTexts.R32b("control", 30), Does.StartWith("Welcome back. The server console released"));
    }

    [Test]
    public void AdminTexts_TellHowToRunOrPause_PlayerTextsKeepTheClaimHint()
    {
        var bob = ColonyLabel.Build(17, ["Bob"]);

        Assert.That(OfflineTexts.R20(bob, 17, true), Does.Contain("To run it anyway, type /offline release 17."));
        Assert.That(OfflineTexts.R20(bob, 17, false), Does.Not.Contain("/offline release"));
        Assert.That(OfflineTexts.R20(bob, 17, false), Does.Contain("type /offline claim."));
        Assert.That(OfflineTexts.R21(bob, true), Does.Contain("An admin can pause it with a key."));
        Assert.That(OfflineTexts.R21(bob, true, lowestWins: true), Does.Contain("pause every colony with /pause."));
        Assert.That(OfflineTexts.R21(bob, true, lowestWins: true), Does.Not.Contain("with a key"));
        Assert.That(OfflineTexts.R21(bob, false), Does.Not.Contain("admin"));
        Assert.That(OfflineTexts.R21(bob, false), Does.Contain("type /offline claim."));
    }

    [Test]
    public void ServerLabel_UsesTheMemoryAndTheKeyWhenNoAccountKnowsTheName()
    {
        using var dir = new TempDataDir();
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        var server = TestServers.Standalone(dir.Path);
        var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ben", "ben", 17, "test");
        memory.AddMember("cid", "cid", 17, "test");
        server.factionMemory = memory;

        Assert.That(ColonyLabel.Of(server, 17).Colony, Is.EqualTo("ben and cid's colony"));
        Assert.That(ColonyLabel.Of(server, 3).Colony, Is.EqualTo("colony 3 (no members)"));
        MultiplayerServer.instance = null;
    }
}
