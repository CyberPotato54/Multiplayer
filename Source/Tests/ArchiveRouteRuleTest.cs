using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ArchiveRouteRuleTest
{
    // Real player factions 16 and 18. 17 is the spectator, 30 a faction that is no player.
    private static readonly int[] Real = [16, 18];

    private static readonly RouteFacts None = new(null, false, null, null, [], null, null, null);

    private static TargetFacts Pawn(int? faction) => new(TargetKind.Pawn, faction);
    private static TargetFacts WO(int? faction) => new(TargetKind.WorldObject, faction);
    private static QuestFacts Quest(int id, int? owner) => new(id, null, owner, null, []);

    private static ArchiveRoute Route(RouteFacts facts) => ArchiveRouteRule.Route(facts, _ => null, Real);

    [Test]
    public void Rule1_ARealContextWins() =>
        Assert.That(Route(None with
        {
            ContextFactionId = 16, ItemQuest = Quest(1, 18), CurrentQuest = Quest(2, 18), ItemTargets = [Pawn(18)],
        }), Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule1_TheSpectatorContextFallsToRule2() =>
        Assert.That(Route(None with { ContextFactionId = 17, ItemTargets = [Pawn(18)] }),
            Is.EqualTo(ArchiveRoute.Colony(18)));

    [Test]
    public void Rule1_ANonPlayerContextFallsToRule2()
    {
        Assert.That(Route(None with { ContextFactionId = 30, ItemTargets = [Pawn(18)] }),
            Is.EqualTo(ArchiveRoute.Colony(18)));
        Assert.That(Route(None with { ContextFactionId = 30 }), Is.EqualTo(ArchiveRoute.WorldWide));
    }

    [Test]
    public void Rule2_TheItemsQuestComesFirst() =>
        Assert.That(Route(None with
        {
            ItemQuest = Quest(1, 16), CurrentQuest = Quest(2, 18), ItemTargets = [Pawn(18)], RelatedFactionId = 18,
            CurrentWorldObject = WO(18), TickingMapOwnerId = 18,
        }), Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule2_AnItemQuestWithNoColony_FallsToTheCurrentQuest() =>
        Assert.That(Route(None with { ItemQuest = Quest(1, 30), CurrentQuest = Quest(2, 18) }),
            Is.EqualTo(ArchiveRoute.Colony(18)));

    [Test]
    public void Rule2_TheItemsQuestReadsItsParents()
    {
        var parent = Quest(2, 18);
        var child = new QuestFacts(1, 2, null, null, []);
        Assert.That(ArchiveRouteRule.Route(None with { ItemQuest = child }, id => id == 2 ? parent : null, Real),
            Is.EqualTo(ArchiveRoute.Colony(18)));
    }

    [Test]
    public void Rule2_TheCurrentQuestBeforeTheTargets() =>
        Assert.That(Route(None with
        {
            CurrentQuest = Quest(2, 16), ItemTargets = [Pawn(18)], RelatedFactionId = 18, CurrentWorldObject = WO(18),
            TickingMapOwnerId = 18,
        }), Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule2_TheTargetsBeforeTheRelatedFaction() =>
        Assert.That(Route(None with
        {
            ItemTargets = [Pawn(16)], RelatedFactionId = 18, CurrentWorldObject = WO(18), TickingMapOwnerId = 18,
        }), Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule2_TheFirstTargetWithAColony() =>
        Assert.That(Route(None with { ItemTargets = [Pawn(30), Pawn(17), Pawn(18), Pawn(16)] }),
            Is.EqualTo(ArchiveRoute.Colony(18)));

    [Test]
    public void Rule2_TheRelatedFactionBeforeTheWorldObject() =>
        Assert.That(Route(None with { RelatedFactionId = 16, CurrentWorldObject = WO(18), TickingMapOwnerId = 18 }),
            Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule2_ANonPlayerRelatedFactionIsSkipped()
    {
        Assert.That(Route(None with { RelatedFactionId = 30, CurrentWorldObject = WO(18) }),
            Is.EqualTo(ArchiveRoute.Colony(18)));
        Assert.That(Route(None with { RelatedFactionId = 17, CurrentWorldObject = WO(18) }),
            Is.EqualTo(ArchiveRoute.Colony(18)));
    }

    [Test]
    public void Rule2_TheWorldObjectBeforeTheTickingMap() =>
        Assert.That(Route(None with { CurrentWorldObject = WO(16), TickingMapOwnerId = 18 }),
            Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void Rule2_TheTickingMapsOwnerLast() =>
        Assert.That(Route(None with { CurrentWorldObject = WO(30), TickingMapOwnerId = 18 }),
            Is.EqualTo(ArchiveRoute.Colony(18)));

    [Test]
    public void Rule2_NothingIsWorldWide()
    {
        Assert.That(Route(None), Is.EqualTo(ArchiveRoute.WorldWide));
        Assert.That(Route(None with
        {
            ContextFactionId = 17, ItemQuest = Quest(1, 30), CurrentQuest = Quest(2, 17), ItemTargets = [Pawn(30)],
            RelatedFactionId = 30, CurrentWorldObject = WO(17), TickingMapOwnerId = 17,
        }), Is.EqualTo(ArchiveRoute.WorldWide));
    }

    [Test]
    public void SpectatorRelationChange_IsSpectatorOnly() =>
        Assert.That(Route(None with
        {
            ContextFactionId = 17, SpectatorRelationChange = true, ItemQuest = Quest(1, 18), CurrentQuest = Quest(2, 18),
            ItemTargets = [Pawn(16)], TickingMapOwnerId = 18,
        }), Is.EqualTo(ArchiveRoute.SpectatorOnly));

    [Test]
    public void Rule1_BeatsTheSpectatorRelationMark() =>
        Assert.That(Route(None with { ContextFactionId = 16, SpectatorRelationChange = true }),
            Is.EqualTo(ArchiveRoute.Colony(16)));

    [Test]
    public void TheRouteValues()
    {
        Assert.That(ArchiveRoute.Colony(18), Is.EqualTo(new ArchiveRoute(RouteKind.Colony, 18)));
        Assert.That(ArchiveRoute.WorldWide, Is.EqualTo(new ArchiveRoute(RouteKind.WorldWide, -1)));
        Assert.That(ArchiveRoute.SpectatorOnly, Is.EqualTo(new ArchiveRoute(RouteKind.SpectatorOnly, -1)));
    }
}
