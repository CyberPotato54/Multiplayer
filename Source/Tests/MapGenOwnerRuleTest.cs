using Multiplayer.Common.Multifaction;

namespace Tests;

// The rule that AsyncTimeComp.PreContext uses for a map's ticks, kept in one place for the map generation that runs in a
// queued long event (MapGenFactionPatch): a map whose parent belongs to a real player colony is made under that colony's
// data, every other map (an enemy settlement, a site, no parent) under the spectator's, the world default. An escape ship is the
// visiting colony's once vanilla sets its faction, so it takes the first branch.
[TestFixture]
public class MapGenOwnerRuleTest
{
    private const string Spectator = "spectator";

    [Test]
    public void APlayerParent_GivesThatColony() =>
        Assert.That(MapGenOwnerRule.Pick("colonyB", true, Spectator), Is.EqualTo("colonyB"));

    [Test]
    public void AnNpcParent_GivesTheSpectator() =>
        Assert.That(MapGenOwnerRule.Pick("raiders", false, Spectator), Is.EqualTo(Spectator));

    [Test]
    public void NoParent_GivesTheSpectator()
    {
        Assert.That(MapGenOwnerRule.Pick(null, false, Spectator), Is.EqualTo(Spectator));
        Assert.That(MapGenOwnerRule.Pick(null, true, Spectator), Is.EqualTo(Spectator));
    }

    [Test]
    public void TheSpectatorsOwnParent_GivesTheSpectator() =>
        Assert.That(MapGenOwnerRule.Pick(Spectator, true, Spectator), Is.EqualTo(Spectator));
}
