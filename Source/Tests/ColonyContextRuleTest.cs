using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// F3 (v0.1.3 DLC clocks): the colony a piece of simulation code acts for, and the colony's view of the quest list. The rule
/// is pure and tested here with the cases the report names; the client wrapper is read from the source.
/// </summary>
[TestFixture]
public class ColonyContextRuleTest
{
    private const string File = "Factions/ColonyContext.cs";
    private static readonly int[] Real = [3, 5];

    private static string Squash(object node) => string.Concat(node.ToString()!.Where(c => !char.IsWhiteSpace(c)));

    // ---- Pick ----

    [Test]
    public void Pick_TheMapsOwner_WinsWhenItIsReal() =>
        ColonyContextRule.Pick(3, 5, Real).Should().Be(3);

    [Test]
    public void Pick_AMapWithNoOwner_TakesTheContextFaction_WhenItIsReal() =>
        ColonyContextRule.Pick(null, 5, Real).Should().Be(5, "a command by colony 5 on a map nobody owns acts for colony 5");

    [Test]
    public void Pick_AMapWithNoOwner_InTheSpectatorsContext_IsNobody() =>
        ColonyContextRule.Pick(null, 99, Real).Should().BeNull("the spectator ticks an unowned map: no colony");

    [Test]
    public void Pick_TheWorldTick_HasNoMapAndTheSpectatorsContext_SoNobody() =>
        ColonyContextRule.Pick(null, 99, Real).Should().BeNull();

    [Test]
    public void Pick_ACaravanInACommand_FollowsTheCommandsFaction() =>
        ColonyContextRule.Pick(null, 3, Real).Should().Be(3);

    [Test]
    public void Pick_APocketMap_FollowsItsSourcesOwner_BecauseTheRoutingOwnerAlreadyDoes() =>
        ColonyContextRule.Pick(5, 99, Real).Should().Be(5);

    [Test]
    public void Pick_AColonyThatIsGone_IsNobody_EvenAsTheMapsOwnerOrTheContext()
    {
        ColonyContextRule.Pick(7, 3, Real).Should().Be(3, "a map owner that is no real colony falls through to the context");
        ColonyContextRule.Pick(7, 8, Real).Should().BeNull();
        ColonyContextRule.Pick(null, 7, Real).Should().BeNull();
    }

    [Test]
    public void Pick_NothingAtAll_IsNobody() =>
        ColonyContextRule.Pick(null, null, Real).Should().BeNull();

    // ---- Owned ----

    [Test]
    public void Owned_KeepsTheQuestsOfTheColonyInOrder_AndAnUnattributedQuestCountsForNobody()
    {
        int?[] colonies = [3, null, 5, 3, null];

        ColonyContextRule.Owned(3, colonies).Should().Equal(0, 3);
        ColonyContextRule.Owned(5, colonies).Should().Equal(2);
        ColonyContextRule.Owned(9, colonies).Should().BeEmpty();
    }

    // ---- the scope of the context faction ----

    [TestCase(true, false, false, true)]
    [TestCase(false, true, false, true)]
    [TestCase(false, false, true, true)]
    [TestCase(false, false, false, false)]
    public void Simulating_IsANoClientGameATickOrACommand(bool noClient, bool ticking, bool command, bool expected) =>
        ColonyContextRule.Simulating(noClient, ticking, command).Should().Be(expected);

    [TestCase(true, false, true)]
    [TestCase(false, true, true)]
    [TestCase(false, false, false)]
    public void TheContextFaction_IsReadInSimulationAndInTheInterfaceOnly(bool simulating, bool inInterface, bool expected) =>
        ColonyContextRule.MayReadContextFaction(simulating, inInterface).Should().Be(expected);

    // ---- the client wrapper ----

    [Test]
    public void Current_ReadsTheMapContextsOwnerThenTheContextFaction_AndNeverTheRealPlayerFaction()
    {
        var current = Squash(ClientSource.Method(File, "ColonyContext", "Current"));
        current.Should().Contain("MapRouting.OwnerOf(Multiplayer.MapContext)");
        current.Should().Contain("Faction.OfPlayer");
        current.Should().Contain("ColonyContextRule.Pick(");

        Squash(ClientSource.Root(File)).Should().NotContain("RealPlayerFaction").And.NotContain("Find.CurrentMap")
            .And.NotContain("Find.Selector").And.NotContain("Current.Game.CurrentMap");
    }

    [Test]
    public void OfMap_IsTheRoutingOwner() =>
        Squash(ClientSource.Method(File, "ColonyContext", "OfMap")).Should().Contain("MapRouting.OwnerOf(map)");

    [Test]
    public void IdOrNone_IsMinusOneForNobody() =>
        Squash(ClientSource.Method(File, "ColonyContext", "IdOrNone")).Should().Contain("Current()").And.Contain("-1");

    [Test]
    public void QuestsOfColony_ReturnsTheManagersOwnListOutsideMultifaction_AndTheColonysQuestsInside()
    {
        var quests = Squash(ClientSource.Method(File, "ColonyContext", "QuestsOfColony"));
        quests.Should().Contain("Multiplayer.game?.gameComp");
        quests.Should().Contain("multifaction");
        quests.Should().Contain("manager.QuestsListForReading");
        quests.Should().Contain("QuestOwners.ColonyOf(");
        quests.Should().Contain("ColonyContextRule.Owned(");
        quests.Should().Contain("Multiplayer.Client==null", "no client: the game's own list");
    }
}
