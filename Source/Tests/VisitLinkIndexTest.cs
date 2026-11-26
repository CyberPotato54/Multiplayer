using Multiplayer.Common.Multifaction;

namespace Tests;

// The group cache (Task 18) rebuilds from the record's Revision alone, so no call site has to invalidate it, and it is
// valid on first use after a load (determinism rule 5).
[TestFixture]
public class VisitLinkIndexTest
{
    private const int HostMap = 10, HomeA = 1, FacA = 100;
    private static readonly VisitKey Key = new(HostMap, FacA);

    private static VisitLinkState Linked()
    {
        var s = new VisitLinkState();
        s.Edges[Key] = new VisitEdge { HomeMapIds = [HomeA] };
        return s;
    }

    private static CensusInput VisitorOnHost(int timer) =>
        new(timer, true, [HomeA, HostMap], [FacA], new Dictionary<VisitKey, int> { [Key] = 1 },
            new Dictionary<int, int[]> { [FacA] = [HomeA] }, new List<VisitKey>(), new Dictionary<int, byte>());

    [Test]
    public void GroupOf_UnknownMap_IsTheMapAlone()
    {
        var index = new VisitLinkIndex(new VisitLinkState());
        Assert.That(index.GroupOf(7), Is.EqualTo(new[] { 7 }));
        Assert.That(index.IsLinked(7), Is.False);
        Assert.That(index.Groups, Is.Empty);
    }

    [Test]
    public void State_IsTheStateItWasBuiltOn()
    {
        var s = new VisitLinkState();
        Assert.That(new VisitLinkIndex(s).State, Is.SameAs(s));
    }

    [Test]
    public void GroupOf_AfterACensusThatStartsAnEdge_IsRebuilt()
    {
        var s = new VisitLinkState();
        var index = new VisitLinkIndex(s);
        Assert.That(index.GroupOf(HostMap), Is.EqualTo(new[] { HostMap }));

        VisitLinkRules.Census(s, VisitorOnHost(60));

        Assert.That(index.GroupOf(HostMap), Is.EqualTo(new[] { HomeA, HostMap }));
        Assert.That(index.GroupOf(HomeA), Is.EqualTo(new[] { HomeA, HostMap }));
        Assert.That(index.IsLinked(HostMap), Is.True);
    }

    [Test]
    public void GroupOf_AfterNoteServerPause_DropsTheSuspendedEdge()
    {
        var s = Linked();
        var index = new VisitLinkIndex(s);
        Assert.That(index.GroupOf(HostMap), Is.EqualTo(new[] { HomeA, HostMap }));

        VisitLinkRules.NoteServerPause(s, HostMap);

        Assert.That(index.GroupOf(HostMap), Is.EqualTo(new[] { HostMap }));
        Assert.That(index.GroupOf(HomeA), Is.EqualTo(new[] { HomeA }));
        Assert.That(index.Groups, Is.Empty);
    }

    [Test]
    public void GroupOf_OnAStateBuiltByTheCodec_IsValidWithoutACensus()
    {
        var saved = VisitLinkStateCodec.Write(Linked());

        // The comp builds its index before the load reads the record into the state.
        var loaded = new VisitLinkState();
        var early = new VisitLinkIndex(loaded);
        Assert.That(early.GroupOf(HostMap), Is.EqualTo(new[] { HostMap }));
        VisitLinkStateCodec.Read(loaded, saved);
        Assert.That(early.GroupOf(HostMap), Is.EqualTo(new[] { HomeA, HostMap }));

        // An index made after the load reads the group at once too.
        var fresh = new VisitLinkState();
        VisitLinkStateCodec.Read(fresh, saved);
        Assert.That(new VisitLinkIndex(fresh).GroupOf(HomeA), Is.EqualTo(new[] { HomeA, HostMap }));
    }

    [Test]
    public void GroupOf_SameBuild_ReturnsTheSameArray()
    {
        var s = Linked();
        var index = new VisitLinkIndex(s);
        var group = index.GroupOf(HostMap);
        Assert.That(index.GroupOf(HostMap), Is.SameAs(group));
        Assert.That(index.GroupOf(HomeA), Is.SameAs(group), "one array per group");
        var alone = index.GroupOf(7);
        Assert.That(index.GroupOf(7), Is.SameAs(alone), "a map alone is cached for the build");

        // An intent writer changes no group and no Revision: the build stays.
        VisitLinkRules.Keep(s, Key);
        Assert.That(index.GroupOf(HostMap), Is.SameAs(group));
    }

    [Test]
    public void GroupOf_SameBuild_AllocatesNothing()
    {
        var index = new VisitLinkIndex(Linked());
        for (var i = 0; i < 100; i++)
        {
            index.GroupOf(HostMap);
            index.GroupOf(7);
            index.IsLinked(HomeA);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            index.GroupOf(HostMap);
            index.GroupOf(7);
            index.IsLinked(HomeA);
        }

        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void Groups_MatchesTheRulesForAChain()
    {
        // 10 hosts faction 100 (home 1), 1 hosts faction 200 (home 2), 2 hosts faction 300 (home 3): one group of four.
        var s = new VisitLinkState();
        s.Edges[new VisitKey(10, 100)] = new VisitEdge { HomeMapIds = [1] };
        s.Edges[new VisitKey(1, 200)] = new VisitEdge { HomeMapIds = [2] };
        s.Edges[new VisitKey(2, 300)] = new VisitEdge { HomeMapIds = [3] };
        var index = new VisitLinkIndex(s);

        Assert.That(index.Groups, Is.EqualTo(VisitLinkRules.Groups(s)));
        Assert.That(index.Groups, Has.Count.EqualTo(1));
        Assert.That(index.Groups[0], Is.EqualTo(new[] { 1, 2, 3, 10 }));
        foreach (var m in new[] { 1, 2, 3, 10 })
            Assert.That(index.GroupOf(m), Is.SameAs(index.Groups[0]), $"map {m}");
    }

    [Test]
    public void IsLinked_IsTrueOnlyInAGroup()
    {
        var index = new VisitLinkIndex(Linked());
        Assert.That(index.IsLinked(HostMap), Is.True);
        Assert.That(index.IsLinked(HomeA), Is.True);
        Assert.That(index.IsLinked(7), Is.False);
    }
}
