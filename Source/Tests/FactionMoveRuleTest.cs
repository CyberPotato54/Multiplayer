using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class FactionMoveRuleTest
{
    [TestCase(true, true, true, true)]
    [TestCase(false, true, true, false)]
    [TestCase(true, false, true, false)]
    [TestCase(true, true, false, false)]
    public void ALiveGameInstallsOnlyAKnownPlayerFactionWithItsWorldData(bool found, bool player, bool data, bool installs) =>
        Assert.That(FactionMoveRule.CanInstall(found, player, data), Is.EqualTo(installs));

    [TestCase(true, true, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public void ALoadingGameStartsInAKnownPlayerFaction_ElseTheSpectatorFallbackApplies(bool found, bool player, bool starts) =>
        Assert.That(FactionMoveRule.CanStartIn(found, player), Is.EqualTo(starts));
}
