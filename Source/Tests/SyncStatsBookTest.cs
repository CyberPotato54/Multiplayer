using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SyncStatsBookTest
{
    [Test]
    public void Book_KeepsAtMost64Names_DroppingTheOldestDisconnectedName()
    {
        var book = new SyncStatsBook(name => name != "p1");
        for (var i = 0; i <= 64; i++)
            book.Compared($"p{i}", "ref", 30, null);

        var names = book.Stats(null).Select(s => s.Player).ToList();
        Assert.That(names, Has.Count.EqualTo(64));
        Assert.That(names, Does.Contain("p0").And.Contain("p64").And.Not.Contain("p1"));
    }

    [Test]
    public void Book_WhenEveryNameIsConnected_DropsTheOldestName()
    {
        var book = new SyncStatsBook(_ => true);
        for (var i = 0; i <= 64; i++)
            book.Compared($"p{i}", "ref", 30, null);

        Assert.That(book.Stats(null).Select(s => s.Player), Does.Not.Contain("p0").And.Contain("p64"));
    }

    [Test]
    public void Book_CountsDropsTowardTheOpenSegmentOnly()
    {
        var book = new SyncStatsBook(_ => true);
        book.Expected("bob", "alice", 30);
        book.Dropped("bob", 2);
        book.Close("bob", "forget");
        book.Dropped("bob", 1);

        var bob = book.Stats(null).Single();
        Assert.That(bob.Dropped, Is.EqualTo(3));
        Assert.That(bob.Segments, Is.EqualTo(new[] { new SyncSegment("alice", 30, 30, 1, 0, 2, "forget") }));
    }

    [Test]
    public void Book_AddsAZeroRowForAReferenceWithoutEntries()
    {
        var book = new SyncStatsBook(_ => true);
        book.Close("carol", "forget"); // Close and CloseAll never create an entry

        var row = book.Stats("alice").Single();
        Assert.That((row.Player, row.IsReference, row.Expected, row.Compared, row.Dropped, row.LastComparedTick,
                row.DivergedTick, row.Segments.Count),
            Is.EqualTo(("alice", true, 0, 0, 0, -1, -1, 0)));
    }
}
