using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ColonyMapRuleTest
{
    private static bool Throws() => throw new InvalidOperationException("the engine was asked");

    [Test]
    public void GravshipLanding_IsAColonyMap()
    {
        var f = new ColonyMapFacts(null, false, false, true);
        Assert.That(ColonyMapRule.IsColonyMap(f, Throws), Is.True);
    }

    [Test]
    public void PlayerParentThatCanBeHome_IsAColonyMap()
    {
        var f = new ColonyMapFacts(4, true, true, false);
        Assert.That(ColonyMapRule.IsColonyMap(f, Throws), Is.True);
    }

    [Test]
    public void PlayerParentThatCannotBeHome_FallsBackToTheEngine()
    {
        var f = new ColonyMapFacts(4, true, false, false);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => true), Is.True);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => false), Is.False);
    }

    [Test]
    public void NonPlayerParent_FallsBackToTheEngine()
    {
        var f = new ColonyMapFacts(4, false, true, false);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => true), Is.True);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => false), Is.False);
    }

    [Test]
    public void NoParent_FallsBackToTheEngine()
    {
        var f = new ColonyMapFacts(null, false, false, false);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => true), Is.True);
        Assert.That(ColonyMapRule.IsColonyMap(f, () => false), Is.False);
    }

    [Test]
    public void HomeOf_RequiresTheParentToBeThatFaction()
    {
        var f = new ColonyMapFacts(4, true, true, false);
        Assert.That(ColonyMapRule.IsHomeOf(f, 4), Is.True);
        Assert.That(ColonyMapRule.IsHomeOf(f, 5), Is.False);
    }

    [Test]
    public void HomeOf_NeedsACanBePlayerHomeParentOrALanding()
    {
        Assert.That(ColonyMapRule.IsHomeOf(new ColonyMapFacts(4, true, false, false), 4), Is.False);
        Assert.That(ColonyMapRule.IsHomeOf(new ColonyMapFacts(4, true, false, true), 4), Is.True);
    }

    [Test]
    public void HomeOf_NoParent_IsFalse()
    {
        var f = new ColonyMapFacts(null, false, true, true);
        foreach (var id in new[] { 0, 4, 5 })
            Assert.That(ColonyMapRule.IsHomeOf(f, id), Is.False);
    }

    [Test]
    public void HomeOf_NeverAsksTheEngine()
    {
        var m = typeof(ColonyMapRule).GetMethod(nameof(ColonyMapRule.IsHomeOf))!;
        Assert.That(m.GetParameters().Select(p => p.ParameterType),
            Is.EqualTo(new[] { typeof(ColonyMapFacts), typeof(int) }));
    }
}
