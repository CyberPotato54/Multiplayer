using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The tiles select-tile skips because their maps have no room for a yard (A141).
[TestFixture]
public class YardTileTest
{
    [TestCase("Flat")]
    [TestCase("SmallHills")]
    [TestCase("LargeHills")]
    public void OpenHilliness_Suits(string hilliness)
    {
        YardTile.Suits(hilliness, []).Should().BeTrue();
        YardTile.Suits(hilliness, ["MixedBiome"]).Should().BeTrue();
    }

    [TestCase("Mountainous")]
    [TestCase("Impassable")]
    public void RockyHilliness_IsSkipped(string hilliness) =>
        YardTile.Suits(hilliness, []).Should().BeFalse();

    [Test]
    public void TheMountainMutator_IsSkippedOnAnyHilliness()
    {
        YardTile.Suits("LargeHills", ["MixedBiome", "Mountain"]).Should().BeFalse();
        YardTile.Suits("Flat", ["Mountain"]).Should().BeFalse();
    }

    // Tile 373 of Night 1's rig B econ seed (A141).
    [Test]
    public void TheTileThatEndedEconSeedB_IsSkipped() =>
        YardTile.Suits("Mountainous", ["Mountain", "MixedBiome"]).Should().BeFalse();

    [Test]
    public void AMutatorNameThatOnlyContainsMountain_Suits() =>
        YardTile.Suits("Flat", ["MountainPass"]).Should().BeTrue();
}
