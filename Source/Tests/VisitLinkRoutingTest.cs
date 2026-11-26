using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Tests;

// Command routing under C15 (addendum 3.8, Task 20). Under mapSpeed = "Owners" the server refuses a speed command for a
// map the sender does not own, so while the viewed map is linked a speed input names the player's own map of the group,
// and the vote display reads the votes of the whole group.
[TestFixture]
public class VisitLinkRoutingTest
{
    private const int Me = 4, Friend = 5, Third = 6;

    // Maps 3 and 9 are faction 4's, 7 is faction 5's, 20 is faction 6's.
    private static int? ParentOf(int mapId) => mapId switch
    {
        3 or 9 => Me,
        7 => Friend,
        20 => Third,
        _ => null,
    };

    [Test]
    public void NotLinked_NamesTheViewedMap()
    {
        Assert.That(VisitLinkRouting.TargetMapId(7, [7], ParentOf, Me), Is.EqualTo(7));
        Assert.That(VisitLinkRouting.TargetMapId(7, [7], ParentOf, Friend), Is.EqualTo(7));
        Assert.That(VisitLinkRouting.TargetMapId(3, [3], ParentOf, Me), Is.EqualTo(3));
    }

    [Test]
    public void Linked_NamesTheOwnMap()
    {
        // Viewing the friend's map 7, linked with my map 3.
        Assert.That(VisitLinkRouting.TargetMapId(7, [3, 7], ParentOf, Me), Is.EqualTo(3));

        // The friend viewing my map names theirs, so the key is per player and not the group's lowest id.
        Assert.That(VisitLinkRouting.TargetMapId(3, [3, 7], ParentOf, Friend), Is.EqualTo(7));
        Assert.That(VisitLinkRouting.TargetMapId(7, [3, 7], ParentOf, Friend), Is.EqualTo(7));

        // Viewing my own map names it.
        Assert.That(VisitLinkRouting.TargetMapId(3, [3, 7], ParentOf, Me), Is.EqualTo(3));
    }

    [Test]
    public void Linked_SeveralOwnMaps_NamesTheLowestId()
    {
        Assert.That(VisitLinkRouting.TargetMapId(9, [3, 7, 9], ParentOf, Me), Is.EqualTo(3));
        Assert.That(VisitLinkRouting.TargetMapId(7, [3, 7, 9], ParentOf, Me), Is.EqualTo(3));

        // The lowest id, also when the list is not sorted.
        Assert.That(VisitLinkRouting.TargetMapId(7, [9, 7, 3], ParentOf, Me), Is.EqualTo(3));
    }

    [Test]
    public void Linked_NoOwnMap_NamesTheViewedMap()
    {
        // An admin of a third faction, or a spectator: the server's rule decides as today.
        Assert.That(VisitLinkRouting.TargetMapId(7, [3, 7], ParentOf, Third), Is.EqualTo(7));
        Assert.That(VisitLinkRouting.TargetMapId(3, [3, 7], ParentOf, Third), Is.EqualTo(3));
        Assert.That(VisitLinkRouting.TargetMapId(9, [3, 7, 9], ParentOf, 99), Is.EqualTo(9));
    }

    [Test]
    public void ViewedMapOutsideTheGroup_NamesTheViewedMap()
    {
        // The lookup returned the viewed map alone.
        Assert.That(VisitLinkRouting.TargetMapId(20, [20], ParentOf, Me), Is.EqualTo(20));

        // A group that does not hold the viewed map is not the viewed map's group.
        Assert.That(VisitLinkRouting.TargetMapId(20, [3, 7], ParentOf, Me), Is.EqualTo(20));
    }

    [Test]
    public void ParentUnknown_IsSkipped()
    {
        // Maps 1 and 11 have no parent faction: they are never chosen, and the lowest own map is.
        Assert.That(VisitLinkRouting.TargetMapId(7, [1, 7, 9], ParentOf, Me), Is.EqualTo(9));
        Assert.That(VisitLinkRouting.TargetMapId(9, [1, 3, 9, 11], ParentOf, Me), Is.EqualTo(3));

        // No map of the group has a known parent: the viewed map.
        Assert.That(VisitLinkRouting.TargetMapId(11, [11, 12], _ => null, Me), Is.EqualTo(11));
    }

    [Test]
    public void VoteIds_AreTheGroupOrTheViewedMap()
    {
        Assert.That(VisitLinkRouting.VoteIds(7, [3, 7]), Is.EqualTo(new[] { 3, 7 }));
        Assert.That(VisitLinkRouting.VoteIds(3, [3, 7, 9]), Is.EqualTo(new[] { 3, 7, 9 }));
        Assert.That(VisitLinkRouting.VoteIds(7, [7]), Is.EqualTo(new[] { 7 }));

        // A group that does not hold the viewed map: the viewed map alone.
        Assert.That(VisitLinkRouting.VoteIds(20, [3, 7]), Is.EqualTo(new[] { 20 }));
    }

    [Test]
    public void PlayerVote_IsTheLowestOverTheIds()
    {
        var votes = new Dictionary<int, TimeVote> { [3] = TimeVote.Fast, [7] = TimeVote.Normal };
        Assert.That(VisitLinkRouting.PlayerVote(votes, [3, 7]), Is.EqualTo(TimeVote.Normal));
        Assert.That(VisitLinkRouting.PlayerVote(votes, [3]), Is.EqualTo(TimeVote.Fast));
        Assert.That(VisitLinkRouting.PlayerVote(votes, [9]), Is.Null);
        Assert.That(VisitLinkRouting.PlayerVote(new Dictionary<int, TimeVote>(), [3, 7]), Is.Null);

        // A vote outside the ids does not count, Paused included.
        votes[9] = TimeVote.Paused;
        Assert.That(VisitLinkRouting.PlayerVote(votes, [3, 7]), Is.EqualTo(TimeVote.Normal));
        Assert.That(VisitLinkRouting.PlayerVote(votes, [3, 7, 9]), Is.EqualTo(TimeVote.Paused));
    }
}
