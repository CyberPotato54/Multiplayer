using Multiplayer.Common.Exchange;

namespace Tests.Exchange;

[TestFixture]
public class StockRulesTest
{
    [TestCase(62, 100, 62)]
    [TestCase(1, 300, 0)]
    [TestCase(299, 300, 99)]
    [TestCase(300, 300, 100)]
    [TestCase(350, 300, 100)]
    [TestCase(-5, 100, 0)]
    [TestCase(10, 0, null)]
    [TestCase(10, -1, null)]
    public void HitPointShare_IsFlooredClampedAndNullWithoutMaximum(int hp, int max, int? expected)
    {
        Assert.That(StockRules.HitPointShare(hp, max), Is.EqualTo(expected));
    }

    private static StockSummary OneGroup() => new(
        new[] { new StockGroup("Steel", null, "steel", -1, false, 10, false, 0, 0) }, 0);

    private static SettlementStock Prev(int id, StockState state, StockSummary beacons) =>
        new(id, "Old", state, beacons, new List<ReadoutRow>());

    [Test]
    public void GuardHit_KeepsTheLastListAndMarksUpdating()
    {
        var list = OneGroup();
        var readout = new List<ReadoutRow> { new("Steel", "steel", 3, 5) };
        var r = StockRules.OnGuardHit(Prev(301, StockState.Listed, list), 301, "New", readout, 2, 1);
        Assert.That(r.State, Is.EqualTo(StockState.Updating));
        Assert.That(r.Beacons, Is.SameAs(list));
        Assert.That(r.Name, Is.EqualTo("New"));
        Assert.That(r.Readout, Is.SameAs(readout));
        Assert.That(r.SettlementId, Is.EqualTo(301));
    }

    [Test]
    public void GuardHit_TakesTheFreshBeaconCounts_NotThePreviousOnes()
    {
        var previous = Prev(301, StockState.Listed, OneGroup()) with { BeaconCount = 1, UnpoweredBeacons = 0 };
        var r = StockRules.OnGuardHit(previous, 301, "N", new List<ReadoutRow>(), 3, 2);
        Assert.That(r.BeaconCount, Is.EqualTo(3));
        Assert.That(r.UnpoweredBeacons, Is.EqualTo(2));
        Assert.That(r.Beacons, Is.SameAs(previous.Beacons));
    }

    [Test]
    public void GuardHit_WithoutAnEarlierList_StillTakesTheFreshBeaconCounts()
    {
        var r = StockRules.OnGuardHit(null, 301, "N", new List<ReadoutRow>(), 2, 2);
        Assert.That(r.BeaconCount, Is.EqualTo(2));
        Assert.That(r.UnpoweredBeacons, Is.EqualTo(2));
    }

    [Test]
    public void GuardHit_WithoutAnEarlierList_ShowsAnEmptyUpdatingList()
    {
        var list = OneGroup();
        var none = new List<ReadoutRow>();
        SettlementStock?[] previous =
        {
            null,
            Prev(302, StockState.Listed, list),
            Prev(301, StockState.NoBeacon, list),
            Prev(301, StockState.Failed, list),
        };
        foreach (var p in previous)
        {
            var r = StockRules.OnGuardHit(p, 301, "N", none, 0, 0);
            Assert.That(r.State, Is.EqualTo(StockState.Updating));
            Assert.That(r.Beacons, Is.SameAs(StockSummary.Empty));
        }
    }

    [Test]
    public void GuardHit_AfterUpdating_KeepsTheSameList()
    {
        var list = OneGroup();
        var r = StockRules.OnGuardHit(Prev(301, StockState.Updating, list), 301, "N", new List<ReadoutRow>(), 0, 0);
        Assert.That(r.Beacons, Is.SameAs(list));
        Assert.That(r.State, Is.EqualTo(StockState.Updating));
    }

    [Test]
    public void Failed_KeepsNoBeaconList()
    {
        var r = StockRules.OnGuardHit(Prev(301, StockState.Failed, OneGroup()), 301, "N", new List<ReadoutRow>(), 0, 0);
        Assert.That(r.Beacons, Is.SameAs(StockSummary.Empty));
    }

    [Test]
    public void GoneFor_IsGoneWithNoSettlements()
    {
        var s = StockSnapshot.GoneFor(9);
        Assert.That(s.Gone, Is.True);
        Assert.That(s.FactionId, Is.EqualTo(9));
        Assert.That(s.FactionName, Is.EqualTo(""));
        Assert.That(s.Settlements, Is.Empty);
    }

    [Test]
    public void Empty_IsNotGone()
    {
        var s = StockSnapshot.Empty(4);
        Assert.That(s.Gone, Is.False);
        Assert.That(s.FactionId, Is.EqualTo(4));
        Assert.That(s.Settlements, Is.Empty);
    }

    [Test]
    public void Find_ReturnsTheSettlementOrNull()
    {
        var st = Prev(301, StockState.Listed, StockSummary.Empty);
        var s = new StockSnapshot(1, "A", false, new[] { st });
        Assert.That(s.Find(301), Is.SameAs(st));
        Assert.That(s.Find(302), Is.Null);
    }

    [TestCase(false, 10f, null, false)]
    [TestCase(true, 10f, null, true)]
    [TestCase(true, 10.5f, 10f, false)]
    [TestCase(true, 10.999f, 10f, false)]
    [TestCase(true, 11f, 10f, true)]
    [TestCase(false, 20f, 10f, false)]
    public void RefreshDue_OnlyInLayout_FirstAlways_ThenOncePerSecond(bool layout, float now, float? last, bool expected)
    {
        Assert.That(StockRules.RefreshDue(layout, now, last), Is.EqualTo(expected));
    }

    [Test]
    public void SectionRows_KeepsTheExchangeableColoniesInOrder()
    {
        var colonies = new[] { (3, true), (5, false), (7, true) };
        Assert.That(StockRules.SectionRows(true, colonies), Is.EqualTo(new[] { 3, 7 }));
        Assert.That(StockRules.SectionRows(false, colonies), Is.Empty);
        Assert.That(StockRules.SectionRows(true, new (int, bool)[0]), Is.Empty);
    }

    [Test]
    public void SectionNotice_TellsSpectatorsAndLoneColonies()
    {
        Assert.That(StockRules.SectionNotice(false, 0), Is.EqualTo(StockTexts.JoinAColony));
        Assert.That(StockRules.SectionNotice(false, 2), Is.EqualTo(StockTexts.JoinAColony));
        Assert.That(StockRules.SectionNotice(true, 0), Is.EqualTo(StockTexts.NoOtherColony));
        Assert.That(StockRules.SectionNotice(true, 2), Is.Null);
    }
}
