using Multiplayer.Common.Multifaction;

namespace Tests;

// The visit link record is saved as five flat int lists (Task 18). These cases pin the round trip, the layout, the
// order and how a damaged record reads.
[TestFixture]
public class VisitLinkStateCodecTest
{
    private static readonly Dictionary<int, byte> NoSpeeds = new();

    private static VisitLinkState Full()
    {
        var s = new VisitLinkState();
        s.Edges[new VisitKey(10, 100)] = new VisitEdge
        {
            HomeMapIds = [1, 2], RunningTicks = 600, EmptyTicks = 60, StartedAtTimer = 3600, Suspended = true,
        };
        s.Edges[new VisitKey(11, 200)] = new VisitEdge
        {
            HomeMapIds = [3], RunningTicks = 120, StartedAtTimer = 4200, EndedBy = 2,
        };
        s.Dismissed[new VisitKey(12, 100)] = 60;
        s.Dismissed[new VisitKey(13, 200)] = 240;
        s.Declined.Add(new VisitKey(14, 100));
        s.HeldMaps.Add(10);
        s.HeldMaps.Add(5);
        s.Requests[3] = new SpeedRequest { Timer = 4260, Lowest = 2 };
        return s;
    }

    private static VisitLinkState RoundTrip(VisitLinkState s)
    {
        var copy = new VisitLinkState();
        VisitLinkStateCodec.Read(copy, VisitLinkStateCodec.Write(s));
        return copy;
    }

    private static void AssertSameRecord(VisitLinkState expected, VisitLinkState actual)
    {
        Assert.That(VisitLinkRules.Describe(actual), Is.EqualTo(VisitLinkRules.Describe(expected)));
        Assert.That(VisitLinkRules.Digest(actual, NoSpeeds), Is.EqualTo(VisitLinkRules.Digest(expected, NoSpeeds)));
    }

    private static VisitLinkSaved Saved(int[]? edges = null, int[]? dismissed = null, int[]? declined = null,
        int[]? held = null, int[]? requests = null) =>
        new(edges ?? [], dismissed ?? [], declined ?? [], held ?? [], requests ?? []);

    [Test]
    public void RoundTrip_FullState_IsEqual()
    {
        var s = Full();
        var copy = RoundTrip(s);
        AssertSameRecord(s, copy);
        Assert.That(copy.Edges[new VisitKey(10, 100)].Suspended, Is.True);
        Assert.That(copy.Edges[new VisitKey(11, 200)].EndedBy, Is.EqualTo(2));
    }

    [Test]
    public void RoundTrip_RequestWithAServerPause()
    {
        var s = new VisitLinkState();
        s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 0, ServerPause = true };
        s.Requests[2] = new SpeedRequest { Timer = 100, Lowest = 2 };
        var copy = RoundTrip(s);
        AssertSameRecord(s, copy);
        Assert.That(copy.Requests[1].ServerPause, Is.True);
        Assert.That(copy.Requests[2].ServerPause, Is.False);
        Assert.That(VisitLinkRules.Describe(copy), Does.Contain("q=1/100/0/p|2/100/2"));
    }

    // Ruling A132: the Voted mark and the union it wrote are saved, and an entry that holds only the mark keeps
    // NoRequest.
    [Test]
    public void RoundTrip_TheVotedMark()
    {
        var s = new VisitLinkState();
        s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true, VoteUnion = 1 };
        // The rules never build an entry with both flags; it pins the two flags apart.
        s.Requests[2] = new SpeedRequest
        {
            Timer = 100, Lowest = 0, ServerPause = true, Voted = true, VoteUnion = 3,
        };
        s.Requests[3] = new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 2,
        };
        var copy = RoundTrip(s);
        AssertSameRecord(s, copy);
        Assert.That(VisitLinkRules.Describe(copy), Does.EndWith("q=1/100/2/v1|2/100/0/p/v3|3/100/-/v2"));

        var r1 = copy.Requests[1];
        var r2 = copy.Requests[2];
        var r3 = copy.Requests[3];
        Assert.That((r1.Lowest, r1.ServerPause, r1.Voted, r1.VoteUnion), Is.EqualTo(((byte)2, false, true, (byte)1)));
        Assert.That((r2.Lowest, r2.ServerPause, r2.Voted, r2.VoteUnion), Is.EqualTo(((byte)0, true, true, (byte)3)));
        Assert.That((r3.Lowest, r3.ServerPause, r3.Voted, r3.VoteUnion),
            Is.EqualTo((VisitLinkRules.NoRequest, false, true, (byte)2)));
    }

    [Test]
    public void RoundTrip_EmptyState()
    {
        var saved = VisitLinkStateCodec.Write(new VisitLinkState());
        Assert.That(new[] { saved.Edges, saved.Dismissed, saved.Declined, saved.Held, saved.Requests },
            Has.All.Empty);
        var copy = new VisitLinkState();
        VisitLinkStateCodec.Read(copy, saved);
        Assert.That(VisitLinkRules.Describe(copy), Is.EqualTo(VisitLinkRules.Describe(new VisitLinkState())));
    }

    [Test]
    public void Read_NullArrays_IsEmpty()
    {
        var s = new VisitLinkState();
        Assert.DoesNotThrow(() => VisitLinkStateCodec.Read(s, new VisitLinkSaved(null!, null!, null!, null!, null!)));
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo("-"));
    }

    // The layout of each list, as the codec's comment documents it: a save written by one build must read in the
    // next.
    [Test]
    public void Write_LayoutIsTheDocumentedInts()
    {
        var s = Full();
        s.Requests[4] = new SpeedRequest { Timer = 4260, Lowest = 0, ServerPause = true };
        s.Requests[6] = new SpeedRequest
        {
            Timer = 4260, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 2,
        };
        // Not voted: the union is written as 0 whatever the field holds.
        s.Requests[7] = new SpeedRequest { Timer = 4260, Lowest = 1, VoteUnion = 3 };
        var saved = VisitLinkStateCodec.Write(s);

        Assert.That(saved.Edges, Is.EqualTo(new[]
        {
            10, 100, 600, 60, 3600, 1, 0, 2, 1, 2,
            11, 200, 120, 0, 4200, 0, 2, 1, 3,
        }));
        Assert.That(saved.Dismissed, Is.EqualTo(new[] { 12, 100, 60, 13, 200, 240 }));
        Assert.That(saved.Declined, Is.EqualTo(new[] { 14, 100 }));
        Assert.That(saved.Held, Is.EqualTo(new[] { 5, 10 }));
        Assert.That(saved.Requests, Is.EqualTo(new[]
        {
            3, 4260, 2, 0, 0, 0,
            4, 4260, 0, 1, 0, 0,
            6, 4260, 255, 0, 1, 2,
            7, 4260, 1, 0, 0, 0,
        }));
    }

    [Test]
    public void Read_TruncatedEdgeList_KeepsTheWholeEdgesBeforeIt()
    {
        var saved = VisitLinkStateCodec.Write(Full());
        // Cut the second edge inside its home list: its count says 1 and no home follows.
        var cut = saved.Edges[..^1];
        var s = new VisitLinkState();
        VisitLinkStateCodec.Read(s, saved with { Edges = cut });
        Assert.That(s.Edges.Keys, Is.EqualTo(new[] { new VisitKey(10, 100) }));
        Assert.That(s.Edges[new VisitKey(10, 100)].HomeMapIds, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(s.Dismissed, Has.Count.EqualTo(2), "the other lists still load");
        Assert.That(s.Requests, Has.Count.EqualTo(1));

        // A cut inside the fixed fields of an edge drops it as well.
        var s2 = new VisitLinkState();
        VisitLinkStateCodec.Read(s2, saved with { Edges = saved.Edges[..13] });
        Assert.That(s2.Edges.Keys, Is.EqualTo(new[] { new VisitKey(10, 100) }));
    }

    [TestCase(-1)]
    [TestCase(int.MinValue)]
    [TestCase(int.MaxValue)]
    public void Read_NegativeHomeCount_DropsTheRestOfTheList(int count)
    {
        // A whole edge, then an edge whose home count is broken, then a whole edge that is dropped with it.
        int[] edges =
        [
            10, 100, 600, 0, 3600, 0, 0, 1, 1,
            11, 200, 0, 0, 3600, 0, 0, count, 2,
            12, 300, 0, 0, 3600, 0, 0, 1, 3,
        ];
        var s = new VisitLinkState();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.DoesNotThrow(() => VisitLinkStateCodec.Read(s, Saved(edges: edges, held: [4])));
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1 << 20),
            "no allocation by the count");
        Assert.That(s.Edges.Keys, Is.EqualTo(new[] { new VisitKey(10, 100) }));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void Read_TruncatedRecordsOfTheOtherLists_AreDropped()
    {
        var s = new VisitLinkState();
        VisitLinkStateCodec.Read(s, Saved(
            dismissed: [12, 100, 60, 13, 200],
            declined: [14, 100, 15],
            requests: [3, 100, 2, 0, 0, 0, 4, 100, 1, 0, 0]));
        Assert.That(s.Dismissed.Keys, Is.EqualTo(new[] { new VisitKey(12, 100) }));
        Assert.That(s.Declined, Is.EqualTo(new[] { new VisitKey(14, 100) }));
        Assert.That(s.Requests.Keys, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void Write_IsInKeyOrder()
    {
        var a = Full();
        var b = new VisitLinkState();
        b.Requests[3] = new SpeedRequest { Timer = 4260, Lowest = 2 };
        b.HeldMaps.Add(5);
        b.HeldMaps.Add(10);
        b.Declined.Add(new VisitKey(14, 100));
        b.Dismissed[new VisitKey(13, 200)] = 240;
        b.Dismissed[new VisitKey(12, 100)] = 60;
        b.Edges[new VisitKey(11, 200)] = new VisitEdge
        {
            HomeMapIds = [3], RunningTicks = 120, StartedAtTimer = 4200, EndedBy = 2,
        };
        b.Edges[new VisitKey(10, 100)] = new VisitEdge
        {
            HomeMapIds = [1, 2], RunningTicks = 600, EmptyTicks = 60, StartedAtTimer = 3600, Suspended = true,
        };

        var wa = VisitLinkStateCodec.Write(a);
        var wb = VisitLinkStateCodec.Write(b);
        Assert.That(wb.Edges, Is.EqualTo(wa.Edges));
        Assert.That(wb.Dismissed, Is.EqualTo(wa.Dismissed));
        Assert.That(wb.Declined, Is.EqualTo(wa.Declined));
        Assert.That(wb.Held, Is.EqualTo(wa.Held));
        Assert.That(wb.Requests, Is.EqualTo(wa.Requests));
    }

    [Test]
    public void Read_BumpsTheRevisionOnce()
    {
        var saved = VisitLinkStateCodec.Write(Full());
        var s = new VisitLinkState { Revision = 7 };
        VisitLinkStateCodec.Read(s, saved);
        Assert.That(s.Revision, Is.EqualTo(8));

        var empty = new VisitLinkState();
        VisitLinkStateCodec.Read(empty, Saved());
        Assert.That(empty.Revision, Is.EqualTo(1));
    }

    [Test]
    public void Write_LeavesTheRevision()
    {
        var s = Full();
        VisitLinkStateCodec.Write(s);
        Assert.That(s.Revision, Is.EqualTo(0));
    }

    [Test]
    public void Read_ReplacesTheState()
    {
        var s = Full();
        VisitLinkStateCodec.Read(s, Saved());
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo("-"));

        var t = Full();
        VisitLinkStateCodec.Read(t, Saved(held: [6]));
        Assert.That(VisitLinkRules.Describe(t), Is.EqualTo("e=-;h=6;d=-;c=-;q=-"));
    }
}
