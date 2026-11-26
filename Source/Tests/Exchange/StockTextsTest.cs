using Multiplayer.Common.Exchange;

namespace Tests.Exchange;

[TestFixture]
public class StockTextsTest
{
    [Test]
    public void Constants_HaveTheExactCopy()
    {
        Assert.That(StockTexts.OnBeacons, Is.EqualTo("On trade beacons"));
        Assert.That(StockTexts.Updating, Is.EqualTo("updating"));
        Assert.That(StockTexts.NoBeacon, Is.EqualTo("No trade beacon."));
        Assert.That(StockTexts.Footer, Is.EqualTo("Items on all trade beacons of this colony are listed, with or without power."));
        Assert.That(StockTexts.Stockpiles, Is.EqualTo("Stockpiles"));
        Assert.That(StockTexts.NoReadout, Is.EqualTo("Nothing counted in stockpiles."));
        Assert.That(StockTexts.ReadFailed, Is.EqualTo("Could not read this map."));
        Assert.That(StockTexts.NoSettlementMap, Is.EqualTo("This colony has no settlement with a map."));
        Assert.That(StockTexts.Section, Is.EqualTo("Exchange"));
        Assert.That(StockTexts.StockButton, Is.EqualTo("Stock"));
        Assert.That(StockTexts.NoOtherColony, Is.EqualTo("No other colony to show."));
        Assert.That(StockTexts.JoinAColony, Is.EqualTo("Join a colony to see the stock of other colonies."));
    }

    [Test]
    public void Formatters_HaveTheExactCopy()
    {
        Assert.That(StockTexts.Title("Bravo"), Is.EqualTo("Stock of Bravo"));
        Assert.That(StockTexts.Kept(3), Is.EqualTo("kept (forbidden): 3"));
        Assert.That(StockTexts.HitPoints(62, 100), Is.EqualTo("hit points 62 to 100 %"));
        Assert.That(StockTexts.GroupLabel("assault rifle", "good", false), Is.EqualTo("assault rifle (good)"));
        Assert.That(StockTexts.StockTip("Bravo"),
            Is.EqualTo("Show what Bravo has on its trade beacons and in its stockpiles."));
        Assert.That(StockTexts.ReadFailedLog("Outpost"), Is.EqualTo("Stock view: could not read Outpost: "));
    }

    [Test]
    public void UnpoweredLine_HasThreeForms_AndNoneWhenAllBeaconsHavePower()
    {
        Assert.That(StockTexts.UnpoweredLine(1, 1), Is.EqualTo("The trade beacon has no power."));
        Assert.That(StockTexts.UnpoweredLine(2, 1), Is.EqualTo("1 of 2 trade beacons has no power."));
        Assert.That(StockTexts.UnpoweredLine(3, 2), Is.EqualTo("2 of 3 trade beacons have no power."));
        Assert.That(StockTexts.UnpoweredLine(2, 2), Is.EqualTo("2 of 2 trade beacons have no power."));
        Assert.That(StockTexts.UnpoweredLine(2, 0), Is.Null);
        Assert.That(StockTexts.UnpoweredLine(0, 0), Is.Null);
    }

    [Test]
    public void HitPoints_ShowsOneValueWhenEqual()
    {
        Assert.That(StockTexts.HitPoints(100, 100), Is.EqualTo("hit points 100 %"));
    }

    [Test]
    public void GroupLabel_AddsQualityThenMinified()
    {
        Assert.That(StockTexts.GroupLabel("sculpture", "excellent", true), Is.EqualTo("sculpture (excellent) (minified)"));
        Assert.That(StockTexts.GroupLabel("steel", null, false), Is.EqualTo("steel"));
    }

    [Test]
    public void ReadFailed_Text()
    {
        Assert.That(StockTexts.ReadFailed, Is.EqualTo("Could not read this map."));
    }

    [Test]
    public void NoSettlementMap_Text()
    {
        Assert.That(StockTexts.NoSettlementMap, Is.EqualTo("This colony has no settlement with a map."));
    }
}
