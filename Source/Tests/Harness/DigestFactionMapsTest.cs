using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>Ruling A188: the digest's mN.zones and mN.designations must not depend on which faction is current on the
/// PC. The game types cannot be built here, so the combining rule is a pure function and the call sites are pinned.</summary>
[TestFixture]
public class DigestFactionMapsTest
{
    // Per faction: (zone id, cell count, first x, first z) items.
    private static SetHash Combine(params (int faction, int[][] items)[] factions)
    {
        var set = new SetHash();
        foreach (var f in factions)
            foreach (var item in f.items)
                set.Add(FactionScope.ItemHash(f.faction, item));
        return set;
    }

    private static readonly int[][] ZonesOf16 = { new[] { 1, 4, 10, 10 } };
    private static readonly int[][] ZonesOf18 = { new[] { 2, 9, 30, 5 }, new[] { 3, 1, 7, 7 } };

    [Test]
    public void TheValue_IsTheSameWhicheverFactionIsLocal()
    {
        // PC A walks 16 then 18, PC B walks 18 then 16: the walk order, which follows the local faction, is not part
        // of the value.
        var a = Combine((16, ZonesOf16), (18, ZonesOf18));
        var b = Combine((18, ZonesOf18), (16, ZonesOf16));

        b.ToString().Should().Be(a.ToString());
        a.Count.Should().Be(3);
    }

    [Test]
    public void AZoneOnOneSideOnly_ChangesTheValue()
    {
        var both = Combine((16, ZonesOf16), (18, ZonesOf18));
        var withoutOne = Combine((16, ZonesOf16), (18, new[] { ZonesOf18[0] }));

        withoutOne.ToString().Should().NotBe(both.ToString());
    }

    [Test]
    public void TheSameItemOfAnotherFaction_IsAnotherItem()
    {
        var item = new[] { 1, 4, 10, 10 };

        FactionScope.ItemHash(16, item).Should().NotBe(FactionScope.ItemHash(18, item));
    }

    [Test]
    public void WithoutFactionData_TheFallbackHashesTheMapsOwnManagers()
    {
        var fallback = Combine((FactionScope.NoFaction, ZonesOf16));

        fallback.Count.Should().Be(1);
        fallback.ToString().Should().Be(Combine((FactionScope.NoFaction, ZonesOf16)).ToString());
        fallback.ToString().Should().NotBe(Combine((16, ZonesOf16)).ToString());
    }

    [Test]
    public void DigestMapSets_ReadsEveryFactionsManagers_NotTheCurrentOnes()
    {
        var digest = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "Digest.cs"));
        var start = digest.IndexOf("private static void MapSets", StringComparison.Ordinal);
        var end = digest.IndexOf("private static void WorldSets", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var mapSets = digest.Substring(start, end - start);

        mapSets.Should().NotContain("map.zoneManager").And.NotContain("map.designationManager");
        mapSets.Should().Contain("Mp.FactionZones(map)").And.Contain("Mp.FactionDesignations(map)");
        mapSets.Should().Contain("FactionScope.ItemHash(");
        mapSets.Should().Contain("\"zones\"").And.Contain("\"designations\"");
    }

    [Test]
    public void TheMpAccessors_WalkFactionDataWithPlainLoopsAndFallBackToTheMap()
    {
        var mp = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "Mp.cs"));

        foreach (var name in new[] { "FactionZones", "FactionDesignations" })
        {
            var at = mp.IndexOf("> " + name + "(Map map)", StringComparison.Ordinal);
            at.Should().BeGreaterThan(0, name);
            var body = mp.Substring(at, Math.Min(900, mp.Length - at));
            body.Should().Contain("MpComp()").And.Contain("factionData").And.Contain("foreach");
            body.Should().Contain("FactionScope.NoFaction");
        }
        mp.Should().Contain("map.zoneManager").And.Contain("map.designationManager");
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", "Digest.cs")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository root is not above the tests");
    }
}
