using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class SpeedRequestTest
{
    private static IEnumerable<int[]> Permutations(int n)
    {
        var idx = Enumerable.Range(0, n).ToArray();
        return Permute(idx, 0);
    }

    private static IEnumerable<int[]> Permute(int[] a, int k)
    {
        if (k == a.Length - 1) { yield return (int[])a.Clone(); yield break; }
        for (var i = k; i < a.Length; i++)
        {
            (a[k], a[i]) = (a[i], a[k]);
            foreach (var p in Permute(a, k + 1)) yield return p;
            (a[k], a[i]) = (a[i], a[k]);
        }
    }

    private static byte Apply(VisitLinkState s, int key, int timer, byte[] speeds, int[] order)
    {
        byte last = 0;
        foreach (var i in order) last = VisitLinkRules.Request(s, key, timer, speeds[i]);
        return last;
    }

    [TestCase(new byte[] { 3, 1 })]
    [TestCase(new byte[] { 2, 4, 3 })]
    [TestCase(new byte[] { 0, 3, 2 })]
    public void EveryOrderInOneTimerValue_GivesTheSameSpeed(byte[] speeds)
    {
        var results = new HashSet<byte>();
        var entries = new HashSet<byte>();
        foreach (var order in Permutations(speeds.Length))
        {
            var s = new VisitLinkState();
            results.Add(Apply(s, 1, 600, speeds, order));
            entries.Add(s.Requests[1].Lowest);
        }

        Assert.That(results, Has.Count.EqualTo(1));
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(results.Single(), Is.EqualTo(speeds.Min()));
    }

    [Test]
    public void AnEarlierTimerValue_IsOverwritten()
    {
        var s = new VisitLinkState();
        Assert.That(VisitLinkRules.Request(s, 1, 600, 1), Is.EqualTo(1));
        Assert.That(VisitLinkRules.Request(s, 1, 660, 3), Is.EqualTo(3));
        Assert.That(s.Requests[1], Is.EqualTo(new SpeedRequest { Timer = 660, Lowest = 3 }));
    }

    [Test]
    public void Paused_WinsInsideOneTimerValue()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Request(s, 1, 600, 0);
        Assert.That(VisitLinkRules.Request(s, 1, 600, 4), Is.EqualTo(0));
    }

    [Test]
    public void ACensus_ClearsTheRequests()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Request(s, 1, 600, 1);
        VisitLinkRules.Census(s, new CensusInput(600, true, [1], [], new Dictionary<VisitKey, int>(),
            new Dictionary<int, int[]>(), new List<VisitKey>(), new Dictionary<int, byte>()));
        Assert.That(VisitLinkRules.Request(s, 1, 600, 4), Is.EqualTo(4));
    }

    [Test]
    public void AMapOutsideAGroup_IsUnaffected_ItsKeyIsItsOwn()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Request(s, 1, 600, 0);
        Assert.That(VisitLinkRules.Request(s, 7, 600, 3), Is.EqualTo(3));
    }

    [Test]
    public void TheVoteUnion_WithLinkAndUnlink()
    {
        // A (map 1) votes Paused, B (map 2) votes Normal.
        var votes = new[] { new KeyValuePair<int, byte>(1, 0), new KeyValuePair<int, byte>(2, 1) };
        Assert.That(VisitLinkRules.LowestVote(votes, new[] { 1, 2 }), Is.EqualTo(0), "linked: both maps Paused");
        Assert.That(VisitLinkRules.LowestVote(votes, new[] { 2 }), Is.EqualTo(1), "unlinked: B's map runs");
        Assert.That(VisitLinkRules.LowestVote(votes, new[] { 1 }), Is.EqualTo(0));
    }

    [Test]
    public void TheVoteUnion_DoesNotDependOnTheOrderOfTheVotes()
    {
        var a = new[] { new KeyValuePair<int, byte>(1, 3), new KeyValuePair<int, byte>(2, 2) };
        var b = a.Reverse().ToArray();
        Assert.That(VisitLinkRules.LowestVote(a, new[] { 1, 2 }), Is.EqualTo(VisitLinkRules.LowestVote(b, new[] { 2, 1 })));
    }
}
