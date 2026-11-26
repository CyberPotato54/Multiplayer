using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkStateOrderTest
{
    private static CensusInput Build(IEnumerable<KeyValuePair<VisitKey, int>> visitors, IEnumerable<int> maps,
        IEnumerable<KeyValuePair<int, int[]>> homes, int timer)
    {
        var v = new Dictionary<VisitKey, int>();
        foreach (var p in visitors) v[p.Key] = p.Value;
        var h = new Dictionary<int, int[]>();
        foreach (var p in homes) h[p.Key] = p.Value;
        return new CensusInput(timer, true, maps.ToList(), new[] { 100, 200, 300 }, v, h, new List<VisitKey>(),
            new Dictionary<int, byte>());
    }

    private static readonly KeyValuePair<VisitKey, int>[] Visitors =
    [
        new(new VisitKey(10, 100), 2), new(new VisitKey(11, 200), 1), new(new VisitKey(10, 300), 3),
    ];

    private static readonly KeyValuePair<int, int[]>[] Homes =
    [
        new(100, [1]), new(200, [2, 4]), new(300, [3]),
    ];

    private static (VisitLinkState, int) Run(bool reversed)
    {
        var s = new VisitLinkState();
        var visitors = reversed ? Visitors.Reverse().ToArray() : Visitors;
        var homes = reversed ? Homes.Reverse().ToArray() : Homes;
        var maps = reversed ? new[] { 11, 10, 4, 3, 2, 1 } : new[] { 1, 2, 3, 4, 10, 11 };
        for (var t = 60; t <= 600; t += 60)
            VisitLinkRules.Census(s, Build(visitors, maps, homes, t));
        var speeds = new Dictionary<int, byte> { [1] = 2, [10] = 1 };
        return (s, VisitLinkRules.Digest(s, speeds));
    }

    [Test]
    public void TheSameInput_InTwoInsertionOrders_GivesEqualStateAndDigest()
    {
        var (a, da) = Run(false);
        var (b, db) = Run(true);
        Assert.That(da, Is.EqualTo(db));
        Assert.That(a.Edges.Keys, Is.EqualTo(b.Edges.Keys));
        foreach (var key in a.Edges.Keys)
        {
            Assert.That(a.Edges[key].HomeMapIds, Is.EqualTo(b.Edges[key].HomeMapIds));
            Assert.That(a.Edges[key].RunningTicks, Is.EqualTo(b.Edges[key].RunningTicks));
            Assert.That(a.Edges[key].StartedAtTimer, Is.EqualTo(b.Edges[key].StartedAtTimer));
        }

        Assert.That(a.Edges, Has.Count.EqualTo(3));
    }

    [Test]
    public void TheChangesOfOneCensus_AreInKeyOrder_InAnyInsertionOrder()
    {
        foreach (var reversed in new[] { false, true })
        {
            var s = new VisitLinkState();
            var visitors = reversed ? Visitors.Reverse().ToArray() : Visitors;
            var r = VisitLinkRules.Census(s, Build(visitors, [1, 2, 3, 4, 10, 11], Homes, 60));
            Assert.That(r.Changes.Select(c => c.Key), Is.Ordered);
            Assert.That(r.Changes, Has.Count.EqualTo(3));
        }
    }

    [Test]
    public void TheDigest_IgnoresTheInsertionOrderOfSpeeds()
    {
        var s = new VisitLinkState();
        var a = new Dictionary<int, byte> { [1] = 1, [2] = 2, [3] = 3 };
        var b = new Dictionary<int, byte> { [3] = 3, [2] = 2, [1] = 1 };
        Assert.That(VisitLinkRules.Digest(s, a), Is.EqualTo(VisitLinkRules.Digest(s, b)));
    }
}
