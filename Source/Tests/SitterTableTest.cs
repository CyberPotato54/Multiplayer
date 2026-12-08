using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class SitterTableTest
{
    private static readonly DateTime Now = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private static SitterGrant Grant(int faction, string sitter = "sam", int hours = 12) => new()
    {
        Faction = faction, Sitter = sitter, SitterName = sitter.ToUpperInvariant(), By = "ann", ByName = "Ann",
        GrantedUtc = Now, UntilUtc = Now.AddHours(hours)
    };

    [Test]
    public void Add_OneGrantPerColonyAndPerSitter()
    {
        var table = new SitterTable();

        Assert.That(table.Add(Grant(17, "sam")), Is.True);
        Assert.That(table.Add(Grant(17, "tom")), Is.False, "the colony has a sitter");
        Assert.That(table.Add(Grant(21, "sam")), Is.False, "the sitter has a colony");
        Assert.That(table.Add(Grant(21, "tom")), Is.True);
        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.ForSitter("tom")!.Faction, Is.EqualTo(21));
        Assert.That(table.ForFaction(17)!.Sitter, Is.EqualTo("sam"));
        Assert.That(table.ForFaction(99), Is.Null);
        Assert.That(table.ForSitter("zed"), Is.Null);
    }

    [Test]
    public void Add_StopsAtSixtyFour()
    {
        var table = new SitterTable();
        for (var i = 0; i < SitterTable.MaxGrants; i++)
            Assert.That(table.Add(Grant(i, "p" + i.ToString("D3"))), Is.True);

        Assert.That(table.Add(Grant(500, "extra")), Is.False);
        Assert.That(table.Count, Is.EqualTo(64));
    }

    [Test]
    public void Grants_AreInFactionOrder()
    {
        var table = new SitterTable();
        table.Add(Grant(30, "cid"));
        table.Add(Grant(4, "ann"));
        table.Add(Grant(17, "ben"));

        Assert.That(table.Grants.Select(g => g.Faction), Is.EqualTo(new[] { 4, 17, 30 }));
    }

    [Test]
    public void Remove_FreesTheColonyAndTheSitter()
    {
        var table = new SitterTable();
        table.Add(Grant(17));

        Assert.That(table.Remove(17), Is.True);
        Assert.That(table.Remove(17), Is.False);
        Assert.That(table.Add(Grant(17)), Is.True);
    }

    [Test]
    public void Take_MarksTheFirstTake_AndKeepsItsTime()
    {
        var table = new SitterTable();
        table.Add(Grant(17));

        var first = table.Take("sam", Now.AddMinutes(5));
        var second = table.Take("sam", Now.AddMinutes(9));

        Assert.That(first, Is.SameAs(second));
        Assert.That(first!.TakenUtc, Is.EqualTo(Now.AddMinutes(5)));
    }

    [Test]
    public void Take_RefusesAnExpiredGrantAndAStranger()
    {
        var table = new SitterTable();
        table.Add(Grant(17, hours: 2));

        Assert.That(table.Take("sam", Now.AddHours(2)), Is.Null);
        Assert.That(table.Take("tom", Now), Is.Null);
        Assert.That(table.ForSitter("sam")!.TakenUtc, Is.Null);
    }

    [Test]
    public void NoteReport_CountsOnlyWhileTheSitIsOn()
    {
        var table = new SitterTable();
        table.Add(Grant(17, hours: 2));

        Assert.That(table.NoteReport(17, ColonyReportKind.Raid, Now), Is.False, "not taken yet");
        table.Take("sam", Now);
        Assert.That(table.NoteReport(17, ColonyReportKind.Raid, Now.AddHours(1)), Is.True);
        Assert.That(table.NoteReport(17, ColonyReportKind.Siege, Now.AddHours(1)), Is.True);
        Assert.That(table.NoteReport(17, ColonyReportKind.Death, Now.AddHours(1)), Is.True);
        Assert.That(table.NoteReport(17, ColonyReportKind.Raid, Now.AddHours(2)), Is.False, "past the end");
        Assert.That(table.NoteReport(99, ColonyReportKind.Raid, Now.AddHours(1)), Is.False, "no grant");

        var g = table.ForFaction(17)!;
        Assert.That((g.Threats, g.Fallen), Is.EqualTo((2, 1)));
    }

    [Test]
    public void AddSeconds_CountsAndIgnoresNonsense()
    {
        var table = new SitterTable();
        table.Add(Grant(17));

        table.AddSeconds(17, 5);
        table.AddSeconds(17, 0);
        table.AddSeconds(17, -4);
        table.AddSeconds(99, 5);

        Assert.That(table.ForFaction(17)!.Seconds, Is.EqualTo(5));
    }

    [Test]
    public void Codec_RoundTrips()
    {
        var table = new SitterTable();
        var a = Grant(17, "sam", 12);
        a.TakenUtc = Now.AddMinutes(30);
        a.Threats = 2;
        a.Fallen = 1;
        a.Seconds = 3720;
        a.SitterName = "Sa\"m\\x";
        table.Add(a);
        table.Add(Grant(4, "tom", 3));

        var back = SitterTable.Parse(table.ToText());

        Assert.That(back.Count, Is.EqualTo(2));
        Assert.That(back.Grants.Select(g => g.Faction), Is.EqualTo(new[] { 4, 17 }));
        var g17 = back.ForFaction(17)!;
        Assert.That(g17.Sitter, Is.EqualTo("sam"));
        Assert.That(g17.SitterName, Is.EqualTo("Sa\"m\\x"));
        Assert.That(g17.By, Is.EqualTo("ann"));
        Assert.That(g17.ByName, Is.EqualTo("Ann"));
        Assert.That(g17.GrantedUtc, Is.EqualTo(Now));
        Assert.That(g17.UntilUtc, Is.EqualTo(Now.AddHours(12)));
        Assert.That(g17.TakenUtc, Is.EqualTo(Now.AddMinutes(30)));
        Assert.That((g17.Threats, g17.Fallen, g17.Seconds), Is.EqualTo((2, 1, 3720L)));
        Assert.That(back.ForFaction(4)!.TakenUtc, Is.Null);
        Assert.That(back.ToText(), Is.EqualTo(table.ToText()));
    }

    [Test]
    public void Codec_EmptyTable()
    {
        var table = SitterTable.Parse(new SitterTable().ToText());

        Assert.That(table.Count, Is.EqualTo(0));
        Assert.That(SitterTable.Parse("").Count, Is.EqualTo(0));
    }

    [Test]
    public void Codec_UsesTheFieldNamesOfThePlan()
    {
        var table = new SitterTable();
        var g = Grant(17);
        g.TakenUtc = Now;
        table.Add(g);

        var text = table.ToText();

        foreach (var name in new[]
                 {
                     "version = 1", "[[sitter]]", "faction = 17", "sitter = ", "sitterName = ", "by = ", "byName = ",
                     "grantedUtc = ", "untilUtc = ", "takenUtc = ", "threats = ", "fallen = ", "seconds = "
                 })
            Assert.That(text, Does.Contain(name));
    }

    private static string Row(string faction = "17", string sitter = "\"sam\"", string until = "1763200800",
        string seconds = "0") =>
        "version = 1\n[[sitter]]\nfaction = " + faction + "\nsitter = " + sitter + "\nsitterName = \"Sam\"\nby = \"ann\"\n" +
        "byName = \"Ann\"\ngrantedUtc = 1763200000\nuntilUtc = " + until + "\nthreats = 0\nfallen = 0\nseconds = " +
        seconds + "\n";

    [Test]
    public void Codec_ReadsAPlainRow() => Assert.That(SitterTable.Parse(Row()).ForFaction(17)!.Sitter, Is.EqualTo("sam"));

    [Test]
    public void Codec_CutsAnUntilTimeBeyondTheCeiling_ToTheGrantTimePlus336Hours()
    {
        const long granted = 1763200000;
        var table = SitterTable.Parse(Row(until: "253402300799"));

        var until = table.ForFaction(17)!.UntilUtc;

        Assert.That(until, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(granted + 336 * 3600L).UtcDateTime));
        Assert.That(SitterTable.Parse(Row(until: (granted + 336 * 3600L).ToString())).ForFaction(17)!.UntilUtc, Is.EqualTo(until),
            "exactly the ceiling stays");
        Assert.That(SitterTable.Parse(Row(until: (granted + 336 * 3600L - 1).ToString())).ForFaction(17)!.UntilUtc,
            Is.EqualTo(until.AddSeconds(-1)), "below it nothing changes");
    }

    [Test]
    public void Codec_RefusesAGrantTimeSoLateThatTheCeilingCannotBeComputed_AsADamagedFile()
    {
        // AddHours(336) on a time at the end of the calendar throws ArgumentOutOfRangeException, not FormatException
        var late = Row(until: "253402300799").Replace("grantedUtc = 1763200000", "grantedUtc = 253402300799");

        Assert.Throws<FormatException>(() => SitterTable.Parse(late));
        Assert.Throws<FormatException>(() => SitterTable.Parse(
            Row(until: "253402300799").Replace("grantedUtc = 1763200000", "grantedUtc = " + (253402300799 - 336 * 3600L + 1))));
    }

    [Test]
    public void Codec_AcceptsTheLatestGrantTimeWhoseCeilingStillFits()
    {
        var granted = 253402300799 - 336 * 3600L;
        var text = Row(until: granted.ToString()).Replace("grantedUtc = 1763200000", "grantedUtc = " + granted);

        Assert.That(SitterTable.Parse(text).Count, Is.EqualTo(1));
    }

    [TestCase("-1", "\"sam\"", "1763200800", "0")]
    [TestCase("17", "\"sam\"", "-5", "0")]
    [TestCase("17", "\"sam\"", "1763199999", "0")]
    [TestCase("17", "\"sam\"", "\"later\"", "0")]
    [TestCase("17", "\"Not A Key\"", "1763200800", "0")]
    [TestCase("17", "3", "1763200800", "0")]
    [TestCase("17", "\"sam\"", "1763200800", "-1")]
    [TestCase("17.5", "\"sam\"", "1763200800", "0")]
    public void Codec_RefusesADamagedValue(string faction, string sitter, string until, string seconds) =>
        Assert.Throws<FormatException>(() => SitterTable.Parse(Row(faction, sitter, until, seconds)));

    [Test]
    public void Codec_RefusesAMissingField()
    {
        var text = Row().Replace("byName = \"Ann\"\n", "");

        Assert.Throws<FormatException>(() => SitterTable.Parse(text));
    }

    [Test]
    public void Codec_RefusesADuplicateColonyOrSitter()
    {
        var rows = Row() + Row("21").Replace("version = 1\n", "");
        var sameColony = Row() + Row(sitter: "\"tom\"").Replace("version = 1\n", "");

        Assert.Throws<FormatException>(() => SitterTable.Parse(rows), "same sitter twice");
        Assert.Throws<FormatException>(() => SitterTable.Parse(sameColony), "same colony twice");
    }

    [Test]
    public void Codec_RefusesSixtyFiveGrants()
    {
        var sb = new System.Text.StringBuilder("version = 1\n");
        for (var i = 0; i < 65; i++)
            sb.Append(Row(i.ToString(), "\"p" + i.ToString("D3") + "\"").Replace("version = 1\n", ""));

        Assert.Throws<FormatException>(() => SitterTable.Parse(sb.ToString()));
    }

    [Test]
    public void Codec_AcceptsExactlySixtyFour()
    {
        var sb = new System.Text.StringBuilder("version = 1\n");
        for (var i = 0; i < 64; i++)
            sb.Append(Row(i.ToString(), "\"p" + i.ToString("D3") + "\"").Replace("version = 1\n", ""));

        Assert.That(SitterTable.Parse(sb.ToString()).Count, Is.EqualTo(64));
    }

    [Test]
    public void Codec_RefusesNotToml_AndAWrongVersion()
    {
        Assert.Throws<FormatException>(() => SitterTable.Parse("[[sitter"));
        Assert.Throws<FormatException>(() => SitterTable.Parse("version = 2\n"));
    }
}
