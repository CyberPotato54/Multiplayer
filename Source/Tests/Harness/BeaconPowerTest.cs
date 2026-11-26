using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The power of the economy seed's trade beacon and the refusal of a seed whose beacon is dark (ledger ruling A93 b).
[TestFixture]
public class BeaconPowerTest
{
    // The shape of a saved map: the beacon and the console are Things of the map's list; a powered trader leaves out
    // powerOn (its default is true), an unpowered one writes False.
    private static string Map(string beaconPower = "", string consolePower = "<powerOn>False</powerOn>") =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><savegame><game><maps><li><things>" +
        "<thing Class=\"Building_CommsConsole\"><def>CommsConsole</def><id>CommsConsole7004</id><map>0</map>" +
        "<parentThing>null</parentThing>" + consolePower + "</thing>" +
        "<thing Class=\"Building_OrbitalTradeBeacon\"><def>OrbitalTradeBeacon</def><id>OrbitalTradeBeacon7002</id>" +
        "<map>0</map><pos>(60, 0, 60)</pos><parentThing>Thing_VanometricPowerCell7003</parentThing>" + beaconPower +
        "</thing></things></li></maps></game></savegame>";

    [Test]
    public void TheBeaconsSavedPowerOn_IsTrueWhenTheFieldIsLeftOut()
    {
        BeaconPower.PowerOn(Map(), "7002").Should().BeTrue();
        BeaconPower.PowerOn(Map("<powerOn>True</powerOn>"), "7002").Should().BeTrue();
    }

    [Test]
    public void TheBeaconsSavedPowerOn_IsFalseWhenTheFieldSaysFalse()
    {
        BeaconPower.PowerOn(Map("<powerOn>False</powerOn>"), "7002").Should().BeFalse();
    }

    [Test]
    public void ThePowerOfAnotherThing_IsNotTheBeaconsPower()
    {
        // The console on the same map is dark in every one of these maps.
        BeaconPower.PowerOn(Map(), "7004").Should().BeNull("CommsConsole7004 is no beacon");
        BeaconPower.PowerOn(Map(consolePower: ""), "7002").Should().BeTrue();
    }

    [Test]
    public void ABeaconThatTheMapLacks_HasNoPowerOn()
    {
        BeaconPower.PowerOn(Map(), "9999").Should().BeNull();
    }

    [Test]
    public void AnUnreadableMap_IsInvalidData()
    {
        var act = () => BeaconPower.PowerOn("<savegame><thing>", "7002");

        act.Should().Throw<InvalidDataException>();
    }

    [Test]
    public void ABeaconNamed_IsItsDefAndItsNumber()
    {
        BeaconPower.BeaconName("7002").Should().Be("OrbitalTradeBeacon7002");
    }

    [Test]
    public void ADarkBeacon_IsRefusedWithItsNameAndItsMap()
    {
        var text = BeaconPower.Refusal("two-colony-trade", "false", "7002", "0");

        text.Should().NotBeNull();
        text.Should().Contain("OrbitalTradeBeacon7002").And.Contain("map 0").And.Contain("two-colony-trade");
    }

    [Test]
    public void AMissingBeaconPower_IsRefusedToo()
    {
        BeaconPower.Refusal("two-colony-trade", null, "7002", "0").Should().Contain("OrbitalTradeBeacon7002");
        BeaconPower.Refusal("two-colony-trade", null, null, null).Should().NotBeNull();
        BeaconPower.Refusal("two-colony-trade", "maybe", "7002", "0").Should().NotBeNull();
    }

    [Test]
    public void ALitBeacon_IsAccepted()
    {
        BeaconPower.Refusal("two-colony-trade", "true", "7002", "0").Should().BeNull();
    }

    // The seed builder's choice of power.

    [Test]
    public void TheSeedsPower_IsAVanometricPowerCell()
    {
        BeaconPower.PowerDefName.Should().Be("VanometricPowerCell");
    }

    [Test]
    public void TheCellIsPlacedWithinTheBeaconsConnectionReach_WithAMargin()
    {
        // PowerConnectionMaker.ConnectMaxDist is 6 cells from the connector's position; the cell's nearest footprint
        // cell lies within the reach and the margin is at least two cells.
        BeaconPower.ConnectMaxDist.Should().Be(6);
        BeaconPower.PowerCellReach.Should().BeGreaterThan(0f);
        BeaconPower.PowerCellReach.Should().BeLessThanOrEqualTo(BeaconPower.ConnectMaxDist - 2);
    }

    [Test]
    public void TheSeedBuilder_UsesThatDefAndNoFueledGenerator()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "EconSeed.cs"));

        source.Should().Contain("BeaconPower.PowerDefName").And.Contain("BeaconPower.PowerCellReach");
        source.Should().NotContain("WoodFiredGenerator");
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", "EconSeed.cs")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository root is not above the tests");
    }
}
