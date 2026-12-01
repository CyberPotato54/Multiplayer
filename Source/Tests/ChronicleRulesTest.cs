using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class ChronicleRulesTest
{
    private static readonly DateTime SunEnd = new(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);

    private static string Label(int id) => id switch { 1 => "ben's colony", 2 => "cid's colony", _ => "colony " + id };

    private static ChronicleWeek Busy()
    {
        var week = new ChronicleWeek
        {
            EndUtc = SunEnd, Players = 4, Joins = 31, SecondsPlayed = 62 * 3600, PlayDates = 3, BoardLines = 6, Rollbacks = 1
        };
        week.Threats[1] = new[] { 2, 1, 0, 0, 0, 0 };
        week.Threats[2] = new[] { 1, 0, 0, 0, 0, 0 };
        week.Fallen[1] = 2;
        return week;
    }

    [Test]
    public void TheExampleWeek_RendersTheFourLinesOfTheDesign_Exactly()
    {
        Assert.That(ChronicleRules.Render(Busy(), Label), Is.EqualTo(new[]
        {
            "[Chronicle] Week ending Sun 29 Nov. 4 players, 31 joins, 62 h played.",
            "[Chronicle] Under attack: ben's colony 3 times (2 raids, 1 siege); cid's colony once.",
            "[Chronicle] Fallen: 2 colonists (ben's colony 2).",
            "[Chronicle] 3 play dates held, 6 board lines, the world was rolled back once."
        }));
    }

    [Test]
    public void ALineWithNothingToSay_IsLeftOut()
    {
        var week = new ChronicleWeek { EndUtc = SunEnd, Players = 2, Joins = 2, SecondsPlayed = 7200 };
        Assert.That(ChronicleRules.Render(week, Label), Is.EqualTo(new[]
            { "[Chronicle] Week ending Sun 29 Nov. 2 players, 2 joins, 2 h played." }));

        week = new ChronicleWeek { EndUtc = SunEnd, Rollbacks = 2 };
        Assert.That(ChronicleRules.Render(week, Label), Is.EqualTo(new[] { "[Chronicle] The world was rolled back 2 times." }));
    }

    [Test]
    public void AWeekWithNothing_IsAQuietWeek()
    {
        var lines = ChronicleRules.Render(new ChronicleWeek { EndUtc = SunEnd }, Label);
        Assert.That(lines, Is.EqualTo(new[] { "[Chronicle] A quiet week: nobody was online." }));
    }

    [Test]
    public void TheSingularForms_AreUsed()
    {
        var week = new ChronicleWeek { EndUtc = SunEnd, Players = 1, Joins = 1, SecondsPlayed = 40 * 60, PlayDates = 1, BoardLines = 1 };
        week.Fallen[1] = 1;
        Assert.That(ChronicleRules.Render(week, Label), Is.EqualTo(new[]
        {
            "[Chronicle] Week ending Sun 29 Nov. 1 player, 1 join, 40 min played.",
            "[Chronicle] Fallen: 1 colonist (ben's colony 1).",
            "[Chronicle] 1 play date held, 1 board line."
        }));
    }

    [Test]
    public void AtMostFourColoniesPerLine_ThenAndNMore_AndEveryLineIsAtMost150()
    {
        var week = new ChronicleWeek { EndUtc = SunEnd, Players = 1 };
        for (var id = 1; id <= 6; id++)
        {
            week.Threats[id] = new[] { 7 - id, 0, 0, 0, 0, 0 };
            week.Fallen[id] = 7 - id;
        }

        var lines = ChronicleRules.Render(week, id => "c" + id);

        Assert.That(lines.Count, Is.EqualTo(3));
        Assert.That(lines[1], Does.EndWith("; c4 3 times (3 raids) and 2 more."));
        Assert.That(lines[2], Does.Contain("c1 6, c2 5, c3 4, c4 3 and 2 more)."));
        foreach (var line in lines) Assert.That(line.Length, Is.LessThanOrEqualTo(ChronicleRules.MaxLineLength), line);
    }

    [Test]
    public void ALongList_IsCutOnAColonyBoundary_NotMidName()
    {
        var week = new ChronicleWeek { EndUtc = SunEnd, Players = 1 };
        for (var id = 1; id <= 4; id++) week.Threats[id] = new[] { 3, 0, 0, 0, 0, 0 };
        var lines = ChronicleRules.Render(week, id => "a colony with a rather long name number " + id);
        var line = lines.Single(l => l.Contains("Under attack"));
        Assert.That(line.Length, Is.LessThanOrEqualTo(ChronicleRules.MaxLineLength));
        Assert.That(line, Does.EndWith("."));
        Assert.That(line, Does.Contain(" more."));
        Assert.That(line, Does.Contain("number 1 3 times (3 raids)"), "the first colony is whole");
    }

    [Test]
    public void TheThreatKinds_HaveTheirWords()
    {
        var week = new ChronicleWeek { EndUtc = SunEnd };
        week.Threats[1] = new[] { 1, 1, 1, 1, 1, 1 };
        var line = ChronicleRules.Render(week, Label).Single();
        Assert.That(line, Does.StartWith("[Chronicle] Under attack: ben's colony 6 times (1 raid, 1 siege, 1 manhunter pack, "));
        Assert.That(line.Length, Is.LessThanOrEqualTo(ChronicleRules.MaxLineLength));
    }

    [Test]
    public void TheLines_AreBuiltFromThePrefixConstant()
    {
        foreach (var line in ChronicleRules.Render(Busy(), Label)) Assert.That(line, Does.StartWith(ChatPrefixes.Chronicle));
    }

    [Test]
    public void TheCounters_HaveNoFieldForAPawnOrPlayerText()
    {
        var types = typeof(ChronicleWeek).GetProperties().Select(p => p.PropertyType).ToList();
        Assert.That(types, Has.None.EqualTo(typeof(string)), "counts and dates only");
    }

    // ---- the schedule ----

    [TestCase("2026-11-29 18:00", "2026-11-29 18:00")]
    [TestCase("2026-11-29 17:59", "2026-11-22 18:00")]
    [TestCase("2026-11-29 23:00", "2026-11-29 18:00")]
    [TestCase("2026-12-02 03:00", "2026-11-29 18:00")]
    [TestCase("2026-12-06 18:00", "2026-12-06 18:00")]
    public void LatestDue_IsTheLastSundayAt18(string now, string expected)
    {
        var parsed = DateTime.SpecifyKind(DateTime.Parse(now), DateTimeKind.Utc);
        Assert.That(ChronicleRules.LatestDue(parsed, DayOfWeek.Sunday, 18).ToString("yyyy-MM-dd HH:mm"), Is.EqualTo(expected));
    }

    [Test]
    public void LatestDue_FollowsTheConfiguredDayAndHour()
    {
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc); // a Wednesday
        Assert.That(ChronicleRules.LatestDue(now, DayOfWeek.Wednesday, 9), Is.EqualTo(new DateTime(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc)));
        Assert.That(ChronicleRules.LatestDue(now, DayOfWeek.Wednesday, 13), Is.EqualTo(new DateTime(2026, 11, 11, 13, 0, 0, DateTimeKind.Utc)));
        Assert.That(ChronicleRules.LatestDue(now, DayOfWeek.Friday, 0), Is.EqualTo(new DateTime(2026, 11, 13, 0, 0, 0, DateTimeKind.Utc)));
    }

    // ---- pages and size ----

    [Test]
    public void Wrap_CutsOnWords_AtTheWidth()
    {
        var rows = ChronicleRules.Wrap("one two three four five six seven eight nine ten", 20);
        Assert.That(rows, Is.EqualTo(new[] { "one two three four", "five six seven eight", "nine ten" }));
        foreach (var row in ChronicleRules.Wrap(new string('x', 300), 110)) Assert.That(row.Length, Is.LessThanOrEqualTo(110));
        Assert.That(ChronicleRules.Wrap(""), Is.Empty);
    }

    [Test]
    public void Fit_KeepsTheLinesThatTakeAtMost1200Bytes()
    {
        var lines = Enumerable.Range(0, 20).Select(_ => new string('x', 100)).ToList();
        var kept = ChronicleRules.Fit(lines);
        Assert.That(kept.Count, Is.EqualTo(11));
        Assert.That(kept.Sum(l => l.Length + 1), Is.LessThanOrEqualTo(ChronicleRules.MaxChronicleBytes));
    }

    [Test]
    public void TheEmptyText_NamesTheDayAndTheHour()
    {
        Assert.That(ChronicleTexts.Empty(DayOfWeek.Sunday, 18), Is.EqualTo("No chronicle yet. The first one comes on Sun at 18:00 UTC."));
        Assert.That(ChronicleTexts.Empty(DayOfWeek.Friday, 7), Is.EqualTo("No chronicle yet. The first one comes on Fri at 7:00 UTC."));
    }

    [Test]
    public void TheEventText_HasNoPrefix()
    {
        var text = ChronicleTexts.WeeklyEvent(ChronicleRules.Render(Busy(), Label));
        Assert.That(text, Does.StartWith("Week ending Sun 29 Nov.").And.Not.Contain("[Chronicle]"));
    }

    [Test]
    public void Wrap_NeverMakesARowOver120Bytes_EvenForMultibyteText()
    {
        var text = string.Join(" ", Enumerable.Repeat("\u00e4\u00f6\u00fc\u4e2d\u6587", 60));
        foreach (var row in ChronicleRules.Wrap(text)) Assert.That(System.Text.Encoding.UTF8.GetByteCount(row), Is.LessThanOrEqualTo(120));
        foreach (var row in ChronicleRules.Wrap(new string('\u4e2d', 200))) Assert.That(System.Text.Encoding.UTF8.GetByteCount(row), Is.LessThanOrEqualTo(120));
        var pairs = new string('x', 109) + string.Concat(Enumerable.Repeat("\U0001F600", 30));
        foreach (var row in ChronicleRules.Wrap(pairs))
        {
            Assert.That(System.Text.Encoding.UTF8.GetByteCount(row), Is.LessThanOrEqualTo(120));
            Assert.That(row.Length == 0 || !char.IsLowSurrogate(row[0]), Is.True, "a pair is not split");
            Assert.That(row.Length == 0 || !char.IsHighSurrogate(row[^1]), Is.True, "a pair is not split");
        }

        Assert.That(string.Concat(ChronicleRules.Wrap(new string('\u4e2d', 200))).Length, Is.EqualTo(200), "nothing is lost");
    }
}
