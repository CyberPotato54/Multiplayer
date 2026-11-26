using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class TargetColonyRuleTest
{
    // Real player factions 16 and 18. 17 is the spectator, 30 a faction that is no player.
    private static readonly int[] Real = [16, 18];

    private static TargetFacts Pawn(int? faction = null, int? host = null, int? caravan = null, int? mapOwner = null) =>
        new(TargetKind.Pawn, faction, host, caravan, mapOwner);

    private static TargetFacts Thing(int? faction = null, int? host = null, int? mapOwner = null) =>
        new(TargetKind.Thing, faction, HostFactionId: host, MapOwnerId: mapOwner);

    private static TargetFacts WorldObject(int? faction = null, int? mapOwner = null) =>
        new(TargetKind.WorldObject, faction, MapOwnerId: mapOwner);

    private static TargetFacts Cell(int? mapOwner) => new(TargetKind.Cell, MapOwnerId: mapOwner);

    private static TargetFacts Tile(IReadOnlyList<int?>? mapOwners = null, IReadOnlyList<int>? caravans = null) =>
        new(TargetKind.Tile, TileMapOwnerIds: mapOwners, TileCaravanFactionIds: caravans);

    private static int? Colony(TargetFacts target) => ArchiveRouteRule.ColonyOfTarget(target, Real);

    [Test]
    public void Pawn_ReadsItsFactionHostCaravanAndMap()
    {
        Assert.That(Colony(Pawn(16)), Is.EqualTo(16));
        Assert.That(Colony(Pawn(30, host: 18)), Is.EqualTo(18));
        Assert.That(Colony(Pawn(null, caravan: 16)), Is.EqualTo(16));
    }

    [Test]
    public void Pawn_SkipsTheSpectator() => Assert.That(Colony(Pawn(17, mapOwner: 18)), Is.EqualTo(18));

    [Test]
    public void Pawn_WithNoRealCandidate_IsNone() => Assert.That(Colony(Pawn(30, 30, null, null)), Is.Null);

    [Test]
    public void Thing_ReadsNoHostFaction() => Assert.That(Colony(Thing(30, host: 16, mapOwner: 18)), Is.EqualTo(18));

    [Test]
    public void Thing_ReadsItsFactionFirst() => Assert.That(Colony(Thing(16, mapOwner: 18)), Is.EqualTo(16));

    [Test]
    public void WorldObject_ReadsItsFactionThenItsMap()
    {
        Assert.That(Colony(WorldObject(18)), Is.EqualTo(18));
        Assert.That(Colony(WorldObject(30, mapOwner: 16)), Is.EqualTo(16));
        Assert.That(Colony(WorldObject(30)), Is.Null);
    }

    [Test]
    public void Cell_ReadsItsMap()
    {
        Assert.That(Colony(Cell(16)), Is.EqualTo(16));
        Assert.That(Colony(new TargetFacts(TargetKind.Cell, FactionId: 16, HostFactionId: 18)), Is.Null);
    }

    // SettlementDefeatUtility.CheckDefeated stands two map parents on one tile for a moment.
    [Test]
    public void Tile_TakesTheFirstRealMapParentInOrder() => Assert.That(Colony(Tile([null, 18, 16])), Is.EqualTo(18));

    [Test]
    public void Tile_WithoutAMap_TakesTheLowestRealCaravan()
    {
        Assert.That(Colony(Tile([], [18, 16])), Is.EqualTo(16));
        Assert.That(Colony(Tile(caravans: [30, 18])), Is.EqualTo(18));
    }

    [Test]
    public void Tile_WithOnlyTheSpectator_IsNone()
    {
        Assert.That(Colony(Tile(caravans: [17])), Is.Null);
        Assert.That(Colony(Tile([17, 30], [17])), Is.Null);
        Assert.That(Colony(Tile()), Is.Null);
    }

    [Test]
    public void Tile_ReadsNoFactionOrMapOwner() =>
        Assert.That(Colony(new TargetFacts(TargetKind.Tile, FactionId: 16, MapOwnerId: 18)), Is.Null);
}
