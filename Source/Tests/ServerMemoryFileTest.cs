using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ServerMemoryFileTest
{
    private static ServerMemory Sample() => new()
    {
        LastLeaveUnix = 1_700_000_000,
        LastJoinSeconds = 41,
        View = new ViewMemory("map", 2, 120.5f, 88.25f, 17.5f, 4711, 1_700_000_001),
        Colonies =
        {
            new ColonySnapshot(1, "Ann Hold", 5, 2, 52, false, 4),
            new ColonySnapshot(2, "Ben", 3, 0, 40, true, 0),
            new ColonySnapshot(3, "Cid", 1, 1, 7, false, 9),
        }
    };

    [Test]
    public void AMemory_WritesAndParsesBackEqual()
    {
        var back = ServerMemoryFile.Parse(ServerMemoryFile.Write(Sample()));
        Assert.That(back.LastLeaveUnix, Is.EqualTo(1_700_000_000));
        Assert.That(back.LastJoinSeconds, Is.EqualTo(41));
        Assert.That(back.View, Is.EqualTo(Sample().View));
        Assert.That(back.Colonies, Is.EqualTo(Sample().Colonies));
    }

    [Test]
    public void AName_IsCleaned()
    {
        var m = new ServerMemory();
        m.Colonies.Add(new ColonySnapshot(1, "a|b\nc\r" + new string('x', 100), 1, 0, 1, false, 0));
        var back = ServerMemoryFile.Parse(ServerMemoryFile.Write(m));
        Assert.That(back.Colonies, Has.Count.EqualTo(1));
        Assert.That(back.Colonies[0].Name, Does.Not.Contain("|").And.Not.Contain("\n"));
        Assert.That(back.Colonies[0].Name.Length, Is.EqualTo(40));
        Assert.That(back.Colonies[0].Name, Does.StartWith("abcxxx"));
    }

    [Test]
    public void AnUnknownLine_AndABadNumber_AreSkipped_AndTheRestParse()
    {
        var text = "v=1\nleave=100\nmystery=5\njoin=abc\ncolony=1|Ann|x|0|1|0|0\ncolony=2|Ben|3|0|4|1|2\nview=map,1,2\n";
        var m = ServerMemoryFile.Parse(text);
        Assert.That(m.LastLeaveUnix, Is.EqualTo(100));
        Assert.That(m.LastJoinSeconds, Is.EqualTo(0));
        Assert.That(m.View, Is.Null);
        Assert.That(m.Colonies, Is.EqualTo(new[] { new ColonySnapshot(2, "Ben", 3, 0, 4, true, 2) }));
    }

    [Test]
    public void AFileOver8KiB_ParsesOnlyTheFirst8KiB()
    {
        var text = "v=1\nleave=5\n" + new string('#', 9000) + "\njoin=77\n";
        var m = ServerMemoryFile.Parse(text);
        Assert.That(m.LastLeaveUnix, Is.EqualTo(5));
        Assert.That(m.LastJoinSeconds, Is.EqualTo(0));
    }

    [Test]
    public void MoreThan64Colonies_Keep64()
    {
        var m = new ServerMemory();
        for (var i = 0; i < 100; i++) m.Colonies.Add(new ColonySnapshot(i, "c" + i, 1, 0, 1, false, 0));
        Assert.That(ServerMemoryFile.Parse(ServerMemoryFile.Write(m)).Colonies, Has.Count.EqualTo(64));

        var lines = "v=1\n" + string.Concat(Enumerable.Range(0, 100).Select(i => $"colony={i}|c|1|0|1|0|0\n"));
        Assert.That(ServerMemoryFile.Parse(lines).Colonies, Has.Count.EqualTo(64));
    }

    [TestCase("")]
    [TestCase("v=2\nleave=5\n")]
    [TestCase("leave=5\n")]
    public void AnEmptyOrOtherVersionFile_GivesAnEmptyMemory(string text)
    {
        var m = ServerMemoryFile.Parse(text);
        Assert.That(m.LastLeaveUnix, Is.EqualTo(0));
        Assert.That(m.View, Is.Null);
        Assert.That(m.Colonies, Is.Empty);
    }

    [Test]
    public void TheKey_Is12LowercaseHex_Stable_AndHidesItsInputs()
    {
        var key = ServerMemoryKey.Of("host:1234", "ann");
        Assert.That(key, Does.Match("^[0-9a-f]{12}$"));
        Assert.That(ServerMemoryKey.Of("host:1234", "ann"), Is.EqualTo(key));
        Assert.That(ServerMemoryKey.Of("host:1234", "ben"), Is.Not.EqualTo(key));
        Assert.That(ServerMemoryKey.Of("other:1234", "ann"), Is.Not.EqualTo(key));
        Assert.That(key, Does.Not.Contain("ann").And.Not.Contain("host"));
    }

    [Test]
    public void AnIPv6Connect_HasOneKeyInBothForms()
    {
        Assert.That(ServerMemoryKey.Of("lnl:2001:db8::1:5100", "ben"), Is.EqualTo(ServerMemoryKey.Of("lnl:[2001:db8::1]:5100", "ben")));
    }

    [Test]
    public void AnIPv4Connect_KeepsItsExistingKey() =>
        Assert.That(ServerMemoryKey.Of("lnl:play.example.net:30502", "ann"), Is.EqualTo("ca3b32fecc77"));

    [TestCase(30, "a moment ago")]
    [TestCase(12 * 60, "12 minutes ago")]
    [TestCase(60, "1 minute ago")]
    [TestCase(3600, "1 hour ago")]
    [TestCase(3 * 3600, "3 hours ago")]
    [TestCase(24 * 3600, "1 day ago")]
    [TestCase(4 * 86400, "4 days ago")]
    public void Ago_ReadsPlainly(int seconds, string expected) =>
        Assert.That(PresenceTexts.Ago(TimeSpan.FromSeconds(seconds)), Is.EqualTo(expected));
}
