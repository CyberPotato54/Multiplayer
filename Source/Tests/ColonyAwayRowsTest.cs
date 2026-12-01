using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ColonyAwayRowsTest
{
    private static PageRow World(string rolled = "0", string mods = "0", string build = "") => new("world", rolled, mods, build);

    private static PageRow Colony(string id, string label, bool online, string seen, string joins = "0", string distress = "0|") =>
        new(id, label, online ? "1" : "0", seen, joins, distress);

    [Test]
    public void TheWorldRow_IsFoundByName_FirstOrLast_AndIsNeverAColony()
    {
        var rows = new[] { World("2", "1", "b1234567"), Colony("3", "Ben", false, "3600") };
        var page = ColonyAwayRows.Parse(rows);
        Assert.That(page.World, Is.EqualTo(new WorldAwayRow(2, true, "b1234567")));
        Assert.That(page.Colonies.Keys, Is.EqualTo(new[] { 3 }));

        var last = ColonyAwayRows.Parse(new[] { Colony("3", "Ben", false, "3600"), World("1") });
        Assert.That(last.World, Is.Not.Null);
        Assert.That(last.World!.RolledBack, Is.EqualTo(1));
        Assert.That(last.Colonies.Keys, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void ARowWithABadNumber_IsSkipped_AndTheRestParse()
    {
        var page = ColonyAwayRows.Parse(new[]
        {
            Colony("x", "Bad", false, "10"), Colony("4", "Cid", false, "abc"), Colony("5", "Dee", false, "60")
        });
        Assert.That(page.Colonies.Keys, Is.EqualTo(new[] { 5 }));
    }

    [Test]
    public void MoreThan64Rows_Keep64()
    {
        var rows = new List<PageRow> { World() };
        for (var i = 0; i < 100; i++) rows.Add(Colony((i + 1).ToString(), "c" + i, false, "10"));
        var page = ColonyAwayRows.Parse(rows);
        Assert.That(page.Colonies.Count, Is.EqualTo(63));
        Assert.That(page.World, Is.Not.Null);
    }

    [Test]
    public void TheLabel_GoesThroughTheSharedCleaner()
    {
        const string raw = "Ben\u200bburg\n<b>x</b>";
        var page = ColonyAwayRows.Parse(new[] { Colony("3", raw, false, "10") });
        Assert.That(page.Colonies[3].Label, Is.EqualTo(Multiplayer.Common.Social.PlayerText.Show(raw)));
        Assert.That(page.Colonies[3].Label, Does.Not.Contain("\n"));
    }

    [Test]
    public void AwayText_ReadsTheStoredAge_PlusTheTimeSinceReceipt()
    {
        var page = ColonyAwayRows.Parse(new[] { Colony("3", "Ben", false, "3600"), Colony("4", "Cid", false, "30"),
            Colony("5", "Dee", true, "-1"), Colony("6", "Eve", false, "-1") });
        Assert.That(ColonyAwayRows.AwayText(page, 3, 120), Is.EqualTo("last seen 1 hour ago"));
        Assert.That(ColonyAwayRows.AwayText(page, 4, 0), Is.EqualTo("last seen a moment ago"));
        Assert.That(ColonyAwayRows.AwayText(page, 5, 0), Is.Null);
        Assert.That(ColonyAwayRows.AwayText(page, 6, 0), Is.EqualTo("not seen yet"));
        Assert.That(ColonyAwayRows.AwayText(page, 99, 0), Is.Null);
        Assert.That(ColonyAwayRows.AwayText(null, 3, 0), Is.Null);
    }

    [Test]
    public void TheDistressField_ReadsCountAndKind()
    {
        var page = ColonyAwayRows.Parse(new[] { Colony("3", "Ben", false, "10", "2", "3|raid"), Colony("4", "Cid", false, "10", "x", "bad") });
        Assert.That(page.Colonies[3].JoinsSince, Is.EqualTo(2));
        Assert.That(page.Colonies[3].Distress, Is.EqualTo(3));
        Assert.That(page.Colonies[3].LastDistressKind, Is.EqualTo("raid"));
        Assert.That(page.Colonies[4].JoinsSince, Is.EqualTo(0));
        Assert.That(page.Colonies[4].Distress, Is.EqualTo(0));
    }

    [Test]
    public void TheCardLines_AndTheWorldLines_AreAsSpecified()
    {
        var row = new ColonyAwayRow(3, "Ben", false, 3600, 2, 3, "raid");
        Assert.That(ColonyAwayRows.CardLines(row, 0), Is.EqualTo(new[]
        {
            "Last seen 1 hour ago.", "Joined 2 times since your visit.", "Distress calls: 3 (last: raid)."
        }));
        Assert.That(ColonyAwayRows.Changed(row), Is.True);
        var quiet = new ColonyAwayRow(3, "Ben", true, -1, 0, 0, "");
        Assert.That(ColonyAwayRows.CardLines(quiet, 0), Is.Empty);
        Assert.That(ColonyAwayRows.Changed(quiet), Is.False);

        Assert.That(ColonyAwayRows.WorldLines(new WorldAwayRow(2, true, "b1234567")), Is.EqualTo(new[]
        {
            "The server rolled the world back 2 times since your visit.", "The mod list changed since your visit.",
            "The server moved to build b1234567 since your visit."
        }));
        Assert.That(ColonyAwayRows.WorldLines(new WorldAwayRow(1, false, "")), Is.EqualTo(new[]
            { "The server rolled the world back 1 time since your visit." }));
        Assert.That(ColonyAwayRows.WorldLines(null), Is.Empty);
    }

    [Test]
    public void TheWords_AreAsSpecified()
    {
        Assert.That(PresenceTexts.LastSeen("1 hour ago"), Is.EqualTo("last seen 1 hour ago"));
        Assert.That(PresenceTexts.NotSeenYet, Is.EqualTo("not seen yet"));
    }

    [Test]
    public void OnlyABackLine_HidesTheWorldLines()
    {
        Assert.That(ColonyAwayRows.HasBackLine(new[] { "[Back] Last visit 3 days ago" }), Is.True);
        Assert.That(ColonyAwayRows.HasBackLine(new[] { "[Mail, ben, 1 hour ago] hi", "[Plan] ben planned a raid", "[Board] a request" }), Is.False);
        Assert.That(ColonyAwayRows.HasBackLine(new[] { "[Note, ann, 2 days ago] x", "[Back] Rolled back" }), Is.True);
        Assert.That(ColonyAwayRows.HasBackLine(new string[0]), Is.False);
    }
}

