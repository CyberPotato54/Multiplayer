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

    [Test]
    public void ADivergedPlayer_ClearsAfterACleanWindowOfALaterSegment()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, "hash differs");
        book.Close("bob", "forget");
        book.Compared("bob", "alice", 4000, null);

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((false, 3000, (string?)null)));
    }

    [Test]
    public void ACleanWindowInTheSameOpenSegment_DoesNotClear()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, "hash differs");
        book.Compared("bob", "alice", 3500, null);

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((true, 3000, "hash differs")));
    }

    [Test]
    public void ADivergedPlayer_ClearsAfterACleanWindowFollowingACloseAll()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, "hash differs");
        book.CloseAll("reference");
        book.Compared("bob", "carol", 4000, null);

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((false, 3000, (string?)null)));
    }

    [Test]
    public void ASecondDivergence_SetsTheFlagAndTheNewTick()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, "first");
        book.Close("bob", "forget");
        book.Compared("bob", "alice", 4000, null);
        book.Compared("bob", "alice", 9000, "second");

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((true, 9000, "second")));
    }

    [Test]
    public void APlayerThatNeverReturns_StaysDiverged()
    {
        var book = new SyncStatsBook(_ => false);
        book.Compared("bob", "alice", 3000, "hash differs");
        book.Close("bob", "forget");

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick), Is.EqualTo((true, 3000)));
    }

    [Test]
    public void ACleanPlayer_IsNeverTouched()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, null);
        book.Close("bob", "forget");
        book.Compared("bob", "alice", 4000, null);

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((false, -1, (string?)null)));
    }

    [Test]
    public void AMismatchAfterTheOldSegmentClosed_IsANewDivergence()
    {
        var book = new SyncStatsBook(_ => true);
        book.Compared("bob", "alice", 3000, "first");
        book.Close("bob", "forget");
        book.Compared("bob", "alice", 5000, "second");
        book.Compared("bob", "alice", 5100, null);

        var bob = book.Stats(null).Single();
        Assert.That((bob.Diverged, bob.DivergedTick, bob.Mismatch), Is.EqualTo((true, 5000, "second")));
    }
}
