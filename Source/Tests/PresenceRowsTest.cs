using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class PresenceRowsTest
{
    private static ColonyFacts Ann(params PlayerLook[] players) => new(1, "Annville", 0xFF0000, true, players, 0,
        new[] { 0, 3 }, 600000, 2, false, "5th of Aprimay, 5502");

    private static ColonyFacts BenHeld() => new(2, "Benburg", 0x00FF00, false, new PlayerLook[0], 1, new[] { 1 },
        600000 + 3 * 60000, 1, true, "8th of Aprimay, 5502", "last seen 1 hour ago");

    [Test]
    public void TheOwnColonyIsFirst_ThenTheOthers_WithTheTableColumns()
    {
        var facts = new PresenceFacts(45L * 60000 - 10, new[] { BenHeld(), Ann(new PlayerLook("ann", 0)) });
        var rows = PresenceRows.Build(facts);

        Assert.That(rows.Select(r => r.Colony), Is.EqualTo(new[] { "Annville", "Benburg" }));
        var ann = rows[0];
        Assert.That(ann.Online, Is.True);
        Assert.That(ann.PlayersText, Is.EqualTo("ann"));
        Assert.That(ann.Looking, Is.EqualTo(new[] { "your colony" }));
        Assert.That(ann.Speed, Is.EqualTo("fast"));
        Assert.That(ann.Date, Is.EqualTo("5th of Aprimay, 5502"));
        Assert.That(ann.Clock, Is.EqualTo("same day"));

        var ben = rows[1];
        Assert.That(ben.Online, Is.False);
        Assert.That(ben.PlayersText, Is.EqualTo("nobody is on"));
        Assert.That(ben.Looking, Is.Empty);
        Assert.That(ben.Speed, Is.EqualTo("held"));
        Assert.That(ben.Held, Is.True);
        Assert.That(ben.Clock, Is.EqualTo("3 days ahead"));
        Assert.That(ben.Away, Is.EqualTo("last seen 1 hour ago"));
        Assert.That(PresenceRows.WorldClockLine(facts), Is.EqualTo("World clock: day 45"));
    }

    [Test]
    public void ColoniesWithSomeoneOnline_ComeBeforeEmptyOnes()
    {
        var zed = new ColonyFacts(3, "Zedton", 0, false, new[] { new PlayerLook("zed", 255) }, 2, new[] { 2 }, 0, 1,
            false, "d");
        var rows = PresenceRows.Build(new PresenceFacts(0, new[] { BenHeld(), zed, Ann() }));
        Assert.That(rows.Select(r => r.Colony), Is.EqualTo(new[] { "Annville", "Zedton", "Benburg" }));
    }

    [Test]
    public void TwoPlayersOfOneColony_MakeOneRow_WithTwoLookingEntries()
    {
        var rows = PresenceRows.Build(new PresenceFacts(0, new[]
        {
            Ann(new PlayerLook("ann", 0), new PlayerLook("amy", 1)), BenHeld()
        }));
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].Players, Is.EqualTo(new[] { "ann", "amy" }));
        Assert.That(rows[0].Looking, Is.EqualTo(new[] { "your colony", "Benburg" }));
        Assert.That(rows[0].LookingText, Is.EqualTo("your colony, Benburg"));
    }

    [Test]
    public void LookingAt_TheWorldMap_AndAMapNotKnownYet()
    {
        var rows = PresenceRows.Build(new PresenceFacts(0, new[]
        {
            Ann(new PlayerLook("ann", 255), new PlayerLook("amy", -1), new PlayerLook("al", 9))
        }));
        Assert.That(rows[0].Looking, Is.EqualTo(new[] { "the world map", "nothing yet", "nothing yet" }));
    }

    [Test]
    public void AColonyWithNoMap_ReadsDashes()
    {
        var bare = new ColonyFacts(4, "Barebones", 0, false, new PlayerLook[0], -1, new int[0], 0, 0, true, "", null);
        var rows = PresenceRows.Build(new PresenceFacts(0, new[] { Ann(), bare }));
        var row = rows.Single(r => r.Colony == "Barebones");
        Assert.That(row.Speed, Is.EqualTo("-"));
        Assert.That(row.Date, Is.EqualTo("-"));
        Assert.That(row.Clock, Is.EqualTo("-"));
        Assert.That(row.Held, Is.False);
    }

    [Test]
    public void AnOnlineColony_DoesNotShowTheAwayText()
    {
        var c = new ColonyFacts(2, "Benburg", 0, false, new[] { new PlayerLook("ben", 1) }, 1, new[] { 1 }, 0, 1, false,
            "d", "last seen 1 hour ago");
        Assert.That(PresenceRows.Build(new PresenceFacts(0, new[] { Ann(), c })).Single(r => !r.IsOwn).Away, Is.Null);
    }

    [Test]
    public void TheWords_AreAsSpecified()
    {
        Assert.That(PresenceTexts.SpeedWord(0), Is.EqualTo("paused"));
        Assert.That(PresenceTexts.SpeedWord(4), Is.EqualTo("ultrafast"));
        Assert.That(PresenceTexts.RowTip("Annville", "fast", "same day"), Is.EqualTo("Annville: fast, same day"));
        Assert.That(PresenceTexts.LeftAgo("12 minutes ago"), Is.EqualTo("left 12 minutes ago"));
        Assert.That(PresenceTexts.WorldClock(45), Is.EqualTo("World clock: day 45"));
    }

    [Test]
    public void TheDisplayStrings_AreBuiltOncePerRow()
    {
        var row = PresenceRows.Build(new PresenceFacts(0, new[] { Ann(new PlayerLook("ann", 0)) }))[0];
        Assert.That(row.Tip, Is.SameAs(row.Tip));
        Assert.That(row.Line, Is.SameAs(row.Line));
        Assert.That(row.Line, Is.EqualTo("Annville  ann"));
        Assert.That(row.Tip, Is.EqualTo("Annville: fast, same day"));
        var away = PresenceRows.Build(new PresenceFacts(0, new[] { Ann(), BenHeld() })).Single(r => !r.IsOwn);
        Assert.That(away.Line, Is.EqualTo("Benburg  nobody is on (last seen 1 hour ago)"));
    }

    [Test]
    public void TheHomeMapUniqueId_IsCarriedToTheRow()
    {
        var c = new ColonyFacts(1, "A", 0, true, new PlayerLook[0], 0, new[] { 0 }, 0, 1, false, "d", null, 77);
        Assert.That(PresenceRows.Build(new PresenceFacts(0, new[] { c }))[0].HomeMapUniqueId, Is.EqualTo(77));
    }
}
