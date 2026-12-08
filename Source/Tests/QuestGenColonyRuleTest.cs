using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// v0.1.3 quests for the owning colony (C1): which colony a quest is generated for when the faction in force is not a
/// colony. Pure. Real colonies 16 and 18, the spectator 17.
/// </summary>
[TestFixture]
public class QuestGenColonyRuleTest
{
    private static readonly int[] Real = [16, 18];

    [Test]
    public void Pick_ARealColonyInForce_PushesNothing_WhateverTheOtherInputsSay() =>
        QuestGenColonyRule.Pick(16, 18, 18, true, Real).Should().BeNull("a colony in force is already the answer");

    [Test]
    public void Pick_TheSpectatorInForce_TakesTheParentsOwner() =>
        QuestGenColonyRule.Pick(17, 18, null, false, Real).Should().Be(18);

    [Test]
    public void Pick_TheSpectatorInForce_InAMapTick_TakesTheSlateMapsOwner() =>
        QuestGenColonyRule.Pick(17, null, 16, true, Real).Should().Be(16);

    [Test]
    public void Pick_TheSpectatorInForce_OutsideAMapTick_IgnoresTheSlateMap() =>
        QuestGenColonyRule.Pick(17, null, 16, false, Real).Should().BeNull("the world tick without a parent stays on the spectator");

    [Test]
    public void Pick_AParentOwnerThatIsNotARealColony_IsIgnored_ThenTheMapRuleRuns()
    {
        QuestGenColonyRule.Pick(17, 99, 16, true, Real).Should().Be(16);
        QuestGenColonyRule.Pick(17, 99, 16, false, Real).Should().BeNull();
        QuestGenColonyRule.Pick(17, 99, null, true, Real).Should().BeNull();
    }

    [Test]
    public void Pick_TheSlateMapOwnerThatIsNotARealColony_IsIgnored() =>
        QuestGenColonyRule.Pick(17, null, 99, true, Real).Should().BeNull();

    [Test]
    public void Pick_TheParentsOwner_WinsOverTheMapOwner() =>
        QuestGenColonyRule.Pick(17, 18, 16, true, Real).Should().Be(18);

    [Test]
    public void Pick_NoContextFaction_IsTreatedAsNotReal()
    {
        QuestGenColonyRule.Pick(null, 18, 16, true, Real).Should().Be(18);
        QuestGenColonyRule.Pick(null, null, 16, true, Real).Should().Be(16);
        QuestGenColonyRule.Pick(null, null, 16, false, Real).Should().BeNull();
    }

    [Test]
    public void Pick_NoRealColony_IsNull() =>
        QuestGenColonyRule.Pick(17, 18, 16, true, System.Array.Empty<int>()).Should().BeNull();
}
