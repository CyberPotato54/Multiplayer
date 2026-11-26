using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class RoutingOwnerRuleTest
{
    // Real player factions 10, 12 and 14. 9 is the spectator, 30 a faction that is no player.
    private static readonly int[] Real = [10, 12, 14];

    private static MapOwnerFacts Facts(int? parent, params int[] colonists) => new(parent, colonists);

    // chain[0] is the map; each further entry is the source map of the one before it.
    private static int? Owner(params MapOwnerFacts[] chain) => RoutingOwnerRule.OwnerOf(chain, Real);

    [Test] public void ParentFaction_WinsOverVisitors() => Assert.That(Owner(Facts(14, 10, 12)), Is.EqualTo(14));
    [Test] public void SpectatorParent_IsIgnored() => Assert.That(Owner(Facts(9, 12)), Is.EqualTo(12));
    [Test] public void NonPlayerParent_IsIgnored() => Assert.That(Owner(Facts(30, 14)), Is.EqualTo(14));

    [Test]
    public void PocketMap_FollowsItsSource()
    {
        Assert.That(Owner(Facts(null, 10), Facts(14)), Is.EqualTo(14));
        Assert.That(Owner(Facts(null, 10), Facts(null, 12)), Is.EqualTo(12));
    }

    [Test]
    public void PocketMap_WhoseSourceHasNoRealOwner_UsesItsColonists()
    {
        Assert.That(Owner(Facts(null, 12), Facts(null)), Is.EqualTo(12));
        Assert.That(Owner(Facts(null, 12), Facts(9, 9)), Is.EqualTo(12));
    }

    [Test]
    public void PocketChain_IsFollowedToItsEnd() =>
        Assert.That(Owner(Facts(null), Facts(null), Facts(null), Facts(null), Facts(10)), Is.EqualTo(10));

    [Test]
    public void ChainBeyondMaxChainLength_IsNotRead() =>
        Assert.That(Owner(Facts(null), Facts(null), Facts(null), Facts(null), Facts(null), Facts(10)), Is.Null);

    [Test]
    public void LowestRealFactionWithAFreeColonist() => Assert.That(Owner(Facts(null, 14, 30, 12)), Is.EqualTo(12));

    [Test]
    public void NoCandidate_GivesNone()
    {
        Assert.That(Owner(Facts(null)), Is.Null);
        Assert.That(Owner(Facts(9, 9, 30)), Is.Null);
        Assert.That(RoutingOwnerRule.OwnerOf([], Real), Is.Null);
    }

    [Test]
    public void InputOrder_DoesNotMatter() =>
        Assert.That(RoutingOwnerRule.OwnerOf([Facts(null, 14, 12, 10)], [14, 12, 10]),
            Is.EqualTo(Owner(Facts(null, 10, 12, 14))));

    private sealed class Node
    {
        public Node? Source;
    }

    [Test]
    public void SourceChain_ListsTheMapAndItsSources()
    {
        var c = new Node();
        var b = new Node { Source = c };
        var a = new Node { Source = b };
        Assert.That(RoutingOwnerRule.SourceChain(a, n => n.Source), Is.EqualTo(new[] { a, b, c }));
        Assert.That(RoutingOwnerRule.SourceChain(c, n => n.Source), Is.EqualTo(new[] { c }));
    }

    [Test]
    public void SourceChain_StopsBeforeAMapThatIsAlreadyInIt()
    {
        var a = new Node();
        var b = new Node { Source = a };
        a.Source = b;
        Assert.That(RoutingOwnerRule.SourceChain(a, n => n.Source), Is.EqualTo(new[] { a, b }));

        var self = new Node();
        self.Source = self;
        Assert.That(RoutingOwnerRule.SourceChain(self, n => n.Source), Is.EqualTo(new[] { self }));
    }

    [Test]
    public void SourceChain_StopsAtMaxChainLength()
    {
        var nodes = Enumerable.Range(0, 8).Select(_ => new Node()).ToArray();
        for (var i = 0; i < nodes.Length - 1; i++)
            nodes[i].Source = nodes[i + 1];
        Assert.That(RoutingOwnerRule.SourceChain(nodes[0], n => n.Source),
            Is.EqualTo(nodes.Take(RoutingOwnerRule.MaxChainLength)));
    }
}
