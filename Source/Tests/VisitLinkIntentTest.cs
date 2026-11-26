using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkIntentTest
{
    private const int HostMap = 10, HomeA = 1, FacA = 100;
    private static readonly VisitKey Key = new(HostMap, FacA);

    private static CensusInput Input(bool visitors = true) => new(60, true, [1, 10], [FacA],
        visitors ? new Dictionary<VisitKey, int> { [Key] = 1 } : new Dictionary<VisitKey, int>(),
        new Dictionary<int, int[]> { [FacA] = [HomeA] }, new List<VisitKey>(), new Dictionary<int, byte>());

    private static VisitLinkState Linked()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Census(s, Input());
        return s;
    }

    [Test]
    public void RequestEnd_ByVisitor_SetsOne()
    {
        var s = Linked();
        Assert.That(VisitLinkRules.RequestEnd(s, Key, 1), Is.True);
        Assert.That(s.Edges[Key].EndedBy, Is.EqualTo(1));
    }

    [Test]
    public void RequestEnd_ByHost_SetsTwo()
    {
        var s = Linked();
        Assert.That(VisitLinkRules.RequestEnd(s, Key, 2), Is.True);
        Assert.That(s.Edges[Key].EndedBy, Is.EqualTo(2));
    }

    [Test]
    public void RequestEnd_HostThenVisitor_AndVisitorThenHost_BothLeaveTwo()
    {
        var a = Linked();
        VisitLinkRules.RequestEnd(a, Key, 2);
        VisitLinkRules.RequestEnd(a, Key, 1);
        var b = Linked();
        VisitLinkRules.RequestEnd(b, Key, 1);
        VisitLinkRules.RequestEnd(b, Key, 2);
        Assert.That(a.Edges[Key].EndedBy, Is.EqualTo(2));
        Assert.That(b.Edges[Key].EndedBy, Is.EqualTo(2));
    }

    [Test]
    public void RequestEnd_ByRefused_DoesNothing()
    {
        var s = Linked();
        Assert.That(VisitLinkRules.RequestEnd(s, Key, 0), Is.False);
        Assert.That(s.Edges[Key].EndedBy, Is.EqualTo(0));
    }

    [Test]
    public void RequestEnd_NoEdge_ReturnsFalse()
    {
        var s = new VisitLinkState();
        Assert.That(VisitLinkRules.RequestEnd(s, Key, 2), Is.False);
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo("-"));
    }

    [Test]
    public void Keep_ResetsRunningTicks()
    {
        var s = Linked();
        s.Edges[Key].RunningTicks = 7200;
        Assert.That(VisitLinkRules.Keep(s, Key), Is.True);
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(0));
    }

    [Test]
    public void Keep_NoEdge_DoesNothing() => Assert.That(VisitLinkRules.Keep(new VisitLinkState(), Key), Is.False);

    [TestCase(true)]
    [TestCase(false)]
    public void KeepAndEnd_InEitherOrder_EndTheEdgeAtTheCensus(bool keepFirst)
    {
        var s = Linked();
        if (keepFirst)
        {
            VisitLinkRules.Keep(s, Key);
            VisitLinkRules.RequestEnd(s, Key, 2);
        }
        else
        {
            VisitLinkRules.RequestEnd(s, Key, 2);
            VisitLinkRules.Keep(s, Key);
        }

        var r = VisitLinkRules.Census(s, Input());
        Assert.That(s.Edges, Is.Empty);
        Assert.That(r.Changes.Select(c => c.Reason), Does.Contain(VisitLinkRules.ReasonEndedByHost));
        Assert.That(s.Declined, Is.EqualTo(new[] { Key }));
    }

    [Test]
    public void LinkAgain_RemovesTheDecline()
    {
        var s = new VisitLinkState();
        s.Declined.Add(Key);
        Assert.That(VisitLinkRules.LinkAgain(s, Key), Is.True);
        Assert.That(s.Declined, Is.Empty);
    }

    [Test]
    public void LinkAgain_NotDeclined_DoesNothing() =>
        Assert.That(VisitLinkRules.LinkAgain(new VisitLinkState(), Key), Is.False);

    [Test]
    public void HostEnd_ThenVisit_ThenLinkAgain_LinksAtTheNextCensus()
    {
        var s = Linked();
        VisitLinkRules.RequestEnd(s, Key, 2);
        VisitLinkRules.Census(s, Input());
        VisitLinkRules.Census(s, Input());
        Assert.That(s.Edges, Is.Empty);
        VisitLinkRules.LinkAgain(s, Key);
        VisitLinkRules.Census(s, Input());
        Assert.That(s.Edges.ContainsKey(Key), Is.True);
    }

    [Test]
    public void VisitorEnd_DismissesUntilThreeHundredEmptyTicks()
    {
        var s = Linked();
        VisitLinkRules.RequestEnd(s, Key, 1);
        // The census that carries the End out counts one empty interval (no visitors in this input).
        VisitLinkRules.Census(s, Input(visitors: false));
        Assert.That(s.Dismissed[Key], Is.EqualTo(VisitLinkRules.CensusInterval));
        for (var i = 0; i < 3; i++) VisitLinkRules.Census(s, Input(visitors: false));
        Assert.That(s.Dismissed.ContainsKey(Key), Is.True);
        VisitLinkRules.Census(s, Input(visitors: false));
        Assert.That(s.Dismissed.ContainsKey(Key), Is.False);
    }

    [Test]
    public void IntentWriters_AddNoRevision()
    {
        var s = Linked();
        s.Declined.Add(new VisitKey(11, FacA));
        var rev = s.Revision;
        VisitLinkRules.RequestEnd(s, Key, 1);
        VisitLinkRules.Keep(s, Key);
        VisitLinkRules.LinkAgain(s, new VisitKey(11, FacA));
        Assert.That(s.Revision, Is.EqualTo(rev));
    }
}
