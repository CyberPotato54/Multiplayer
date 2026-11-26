using Multiplayer.Common.Exchange;

namespace Tests.Exchange;

[TestFixture]
public class StockGroupingTest
{
    private static StockItem Item(int id, string def, string? stuff = null, int q = -1, int hp = 0, int max = 0,
        int count = 1, bool minified = false, bool forbidden = false, string? label = null) =>
        new(id, def, stuff, label ?? def.ToLowerInvariant(), q, hp, max, count, minified, forbidden);

    [Test]
    public void Empty_GivesNoGroupsAndNoKept()
    {
        var s = StockGrouping.Group(new List<StockItem>());
        Assert.That(s.Groups, Is.Empty);
        Assert.That(s.KeptStacks, Is.EqualTo(0));
    }

    [Test]
    public void SameDefStuffAndQuality_FormOneGroup_WithSummedCount()
    {
        var s = StockGrouping.Group(new[] { Item(1, "Steel", count: 75), Item(2, "Steel", count: 75) });
        Assert.That(s.Groups, Has.Count.EqualTo(1));
        Assert.That(s.Groups[0].Count, Is.EqualTo(150));
        Assert.That(s.Groups[0].Label, Is.EqualTo("steel"));
    }

    [Test]
    public void DifferentQuality_FormsTwoGroups_BestFirst()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "Gun_AssaultRifle", q: 2, label: "assault rifle"),
            Item(2, "Gun_AssaultRifle", q: 4, label: "assault rifle"),
        });
        Assert.That(s.Groups.Select(g => g.Quality), Is.EqualTo(new[] { 4, 2 }));
    }

    [Test]
    public void DifferentStuff_FormsTwoGroups_OrderedByLabel()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "MeleeWeapon_LongSword", "Steel", label: "steel longsword"),
            Item(2, "MeleeWeapon_LongSword", "Plasteel", label: "plasteel longsword"),
        });
        Assert.That(s.Groups.Select(g => g.StuffDefName), Is.EqualTo(new[] { "Plasteel", "Steel" }));
    }

    [Test]
    public void Forbidden_IsCountedOnTheKeptLineOnly()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "Steel", count: 75),
            Item(2, "Steel", count: 50, forbidden: true),
            Item(3, "Gun_BoltActionRifle", forbidden: true),
        });
        Assert.That(s.Groups, Has.Count.EqualTo(1));
        Assert.That(s.Groups[0].Count, Is.EqualTo(75));
        Assert.That(s.KeptStacks, Is.EqualTo(2));
    }

    [Test]
    public void HitPointRange_IsLowestAndHighestShare()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "Gun_AssaultRifle", q: 2, hp: 62, max: 100),
            Item(2, "Gun_AssaultRifle", q: 2, hp: 100, max: 100),
        });
        Assert.That(s.Groups, Has.Count.EqualTo(1));
        Assert.That(s.Groups[0].HasHitPoints, Is.True);
        Assert.That(s.Groups[0].MinHitPointShare, Is.EqualTo(62));
        Assert.That(s.Groups[0].MaxHitPointShare, Is.EqualTo(100));
    }

    [Test]
    public void ItemsWithoutMaximum_HaveNoRange()
    {
        var s = StockGrouping.Group(new[] { Item(1, "Steel", hp: 0, max: 0) });
        Assert.That(s.Groups[0].HasHitPoints, Is.False);
        Assert.That(s.Groups[0].MinHitPointShare, Is.EqualTo(0));
        Assert.That(s.Groups[0].MaxHitPointShare, Is.EqualTo(0));
    }

    [Test]
    public void Minified_FormsItsOwnGroup_AfterTheUnminified()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "Table", "WoodLog", minified: true, label: "table"),
            Item(2, "Table", "WoodLog", label: "table"),
        });
        Assert.That(s.Groups.Select(g => g.Minified), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void DuplicateThingIds_AreCountedOnce()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(7, "Steel", count: 10), Item(7, "Steel", count: 10),
            Item(8, "Silver", count: 5, forbidden: true), Item(8, "Silver", count: 5, forbidden: true),
        });
        Assert.That(s.Groups, Has.Count.EqualTo(1));
        Assert.That(s.Groups[0].Count, Is.EqualTo(10));
        Assert.That(s.KeptStacks, Is.EqualTo(1));
    }

    [Test]
    public void Order_IsLabelThenDefThenStuffThenQuality()
    {
        var s = StockGrouping.Group(new[]
        {
            Item(1, "Table", "WoodLog", q: 2, minified: true, label: "table"),
            Item(2, "ZebraLeather", label: "Zebra leather"),
            Item(3, "Table", "WoodLog", q: 4, label: "table"),
            Item(4, "Stool", "WoodLog", q: 2, label: "table"),
            Item(5, "Table", "WoodLog", q: 2, label: "table"),
            Item(6, "Table", q: 2, label: "table"),
        });
        var keys = s.Groups.Select(g => (g.DefName, g.StuffDefName, g.Quality, g.Minified)).ToList();
        Assert.That(keys, Is.EqualTo(new (string, string?, int, bool)[]
        {
            ("Stool", "WoodLog", 2, false),
            ("Table", null, 2, false),
            ("Table", "WoodLog", 4, false),
            ("Table", "WoodLog", 2, false),
            ("Table", "WoodLog", 2, true),
            ("ZebraLeather", null, -1, false),
        }));
    }

    [Test]
    public void Readout_DropsZeroCounts_AndSortsByPriorityThenLabel()
    {
        var rows = StockGrouping.Readout(new[]
        {
            new ReadoutRow("Steel", "Steel", 3, 300),
            new ReadoutRow("Silver", "Silver", 3, 0),
            new ReadoutRow("ComponentIndustrial", "Component", 3, 12),
            new ReadoutRow("Cloth", "cloth", 3, 40),
            new ReadoutRow("MealSimple", "Simple meal", 2, 9),
        });
        Assert.That(rows.Select(r => r.Label), Is.EqualTo(new[] { "cloth", "Component", "Steel", "Simple meal" }));
    }

    [Test]
    public void Tally_SumsPiecesByDefName()
    {
        var rows = StockGrouping.Tally(new[]
        {
            new ReadoutRow("Steel", "Steel", 3, 75),
            new ReadoutRow("Cloth", "cloth", 3, 40),
            new ReadoutRow("Steel", "Steel", 3, 120),
        });
        Assert.That(rows.Select(r => (r.DefName, r.Count)), Is.EqualTo(new[] { ("Cloth", 40), ("Steel", 195) }));
    }

    [Test]
    public void Tally_DropsDefsWhoseTotalIsNotAboveZero()
    {
        var rows = StockGrouping.Tally(new[]
        {
            new ReadoutRow("Silver", "Silver", 3, 0),
            new ReadoutRow("Steel", "Steel", 3, 5),
            new ReadoutRow("Steel", "Steel", 3, -5),
        });
        Assert.That(rows, Is.Empty);
    }

    [Test]
    public void Tally_KeepsReadoutsOrder_PriorityThenLabelThenDefName()
    {
        var rows = StockGrouping.Tally(new[]
        {
            new ReadoutRow("Steel", "Steel", 3, 300),
            new ReadoutRow("MealSimple", "Simple meal", 2, 9),
            new ReadoutRow("Cloth", "cloth", 3, 40),
            new ReadoutRow("Steel", "Steel", 3, 1),
        });
        Assert.That(rows.Select(r => r.DefName), Is.EqualTo(new[] { "Cloth", "Steel", "MealSimple" }));
        Assert.That(rows[1].Count, Is.EqualTo(301));
    }

    [Test]
    public void Tally_OfNothing_IsEmpty()
    {
        Assert.That(StockGrouping.Tally(new List<ReadoutRow>()), Is.Empty);
    }
}
