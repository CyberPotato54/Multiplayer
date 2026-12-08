using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// Stage 3 T1 (v0.1.3 quests for a colony): the per colony form of a rare quest's cooldown. A stamp is the world clock tick at
/// which a quest of the root was generated for the colony; Blocked mirrors the vanilla chooser test on the world clock and
/// Inherit gives an old world's colonies what the shared gate still showed.
/// </summary>
[TestFixture]
public class QuestCooldownRuleTest
{
    private const long Day = 60000;

    [Test]
    public void Blocked_NoStampOrNoDays_IsFalse()
    {
        QuestCooldownRule.Blocked(null, 100, 30f).Should().BeFalse();
        QuestCooldownRule.Blocked(100, 100, 0f).Should().BeFalse();
        QuestCooldownRule.Blocked(100, 100, -5f).Should().BeFalse();
    }

    [Test]
    public void Blocked_FollowsTheVanillaComparison_OnTheEdge()
    {
        QuestCooldownRule.Blocked(100, 100, 30f).Should().BeTrue("elapsed 0 is inside the window");
        QuestCooldownRule.Blocked(0, 30 * Day - 1, 30f).Should().BeTrue();
        QuestCooldownRule.Blocked(0, 30 * Day, 30f).Should().BeFalse("(float)elapsed < 60000 * days is false at the window");
    }

    [Test]
    public void Blocked_AStampFromTheFuture_NeverBlocks()
    {
        QuestCooldownRule.Blocked(5000, 100, 30f).Should().BeFalse();
    }

    [Test]
    public void Blocked_LongValuesDoNotOverflow()
    {
        var big = (long)int.MaxValue + 10;
        QuestCooldownRule.Blocked(big, big + 5, 30f).Should().BeTrue();
        QuestCooldownRule.Blocked(big, big + 30 * Day, 30f).Should().BeFalse();
    }

    [Test]
    public void Inherit_NullRawOrNoDays_IsNull()
    {
        QuestCooldownRule.Inherit(null, 60000, 30f).Should().BeNull();
        QuestCooldownRule.Inherit(1000, 60000, 0f).Should().BeNull();
    }

    [Test]
    public void Inherit_AnExpiredGate_IsNull()
    {
        QuestCooldownRule.Inherit(0, 30 * Day, 30f).Should().BeNull("the old gate no longer blocked");
        QuestCooldownRule.Inherit(0, 30 * Day + 1, 30f).Should().BeNull();
    }

    [Test]
    public void Inherit_AStillRunningGate_KeepsTheRaw_CappedAtNow()
    {
        QuestCooldownRule.Inherit(50_000, 60_000, 30f).Should().Be(50_000);
        QuestCooldownRule.Inherit(90_000, 60_000, 30f).Should().Be(60_000, "a raw ahead of the world is capped at now");
        QuestCooldownRule.Inherit(60_000, 60_000, 30f).Should().Be(60_000);
    }

    [Test]
    public void Keys_HaveTheirPrefix_AndAreCached()
    {
        QuestCooldownKeys.Quest("SanguophageShip").Should().Be("quest:SanguophageShip");
        QuestCooldownKeys.Incident("GiveQuest_DistressCall").Should().Be("incident:GiveQuest_DistressCall");
        ReferenceEquals(QuestCooldownKeys.Quest("SurveySite"), QuestCooldownKeys.Quest("SurveySite")).Should().BeTrue();
        ReferenceEquals(QuestCooldownKeys.Incident("X"), QuestCooldownKeys.Incident("X")).Should().BeTrue();
    }

    [Test]
    public void Keys_StayApartFromTheOtherStampFamilies()
    {
        foreach (var key in new[] { QuestCooldownKeys.Quest("A"), QuestCooldownKeys.Incident("A") })
            key.Should().NotStartWith(ColonyStampKeys.PsychicPrefix).And.NotStartWith("boss:").And.NotStartWith("anomaly:");
        QuestCooldownKeys.QuestPrefix.Should().NotBe(QuestCooldownKeys.IncidentPrefix);
    }
}
