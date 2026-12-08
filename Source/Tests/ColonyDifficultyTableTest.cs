using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ColonyDifficultyTableTest
{
    [Test]
    public void SetAndGetKeepTheLastTick()
    {
        var table = new ColonyDifficultyTable();
        table.Get(3).Should().BeNull();
        table.Set(3, 1000);
        table.Set(3, 2000);
        table.Get(3).Should().Be(2000);
        table.TryGet(3, out var tick).Should().BeTrue();
        tick.Should().Be(2000);
        table.TryGet(4, out _).Should().BeFalse();
        table.Count.Should().Be(1);
    }

    [Test]
    public void ToSavedIsInAscendingFactionOrder()
    {
        var table = new ColonyDifficultyTable();
        table.Set(9, 90);
        table.Set(2, 20);
        table.Set(5, 50);
        var (factions, ticks) = table.ToSaved();
        factions.Should().Equal(2, 5, 9);
        ticks.Should().Equal(20, 50, 90);
    }

    [Test]
    public void ARoundTripKeepsEveryEntry()
    {
        var table = new ColonyDifficultyTable();
        table.Set(9, 90);
        table.Set(2, 20);
        var (factions, ticks) = table.ToSaved();
        var back = ColonyDifficultyTable.FromSaved(factions, ticks);
        back.ToSaved().factions.Should().Equal(2, 9);
        back.ToSaved().ticks.Should().Equal(20, 90);
    }

    [Test]
    public void NullListsGiveAnEmptyTable()
    {
        ColonyDifficultyTable.FromSaved(null, null).Count.Should().Be(0);
        ColonyDifficultyTable.FromSaved(new List<int> { 1 }, null).Count.Should().Be(0);
        ColonyDifficultyTable.FromSaved(null, new List<int> { 1 }).Count.Should().Be(0);
    }

    [Test]
    public void UnequalListsGiveAnEmptyTable()
    {
        ColonyDifficultyTable.FromSaved(new List<int> { 1, 2 }, new List<int> { 10 }).Count.Should().Be(0);
        ColonyDifficultyTable.FromSaved(new List<int> { 1 }, new List<int> { 10, 20 }).Count.Should().Be(0);
    }

    [Test]
    public void ADuplicateFactionKeepsTheLaterEntry()
    {
        var table = ColonyDifficultyTable.FromSaved(new List<int> { 4, 4, 6 }, new List<int> { 100, 300, 50 });
        table.Get(4).Should().Be(300);
        table.Count.Should().Be(2);
    }

    [Test]
    public void DropMissingKeepsOnlyTheFactionsThatAreAlive()
    {
        var table = new ColonyDifficultyTable();
        table.Set(1, 10);
        table.Set(2, 20);
        table.Set(3, 30);
        table.DropMissing(new[] { 1, 3, 77 });
        table.ToSaved().factions.Should().Equal(1, 3);
        table.DropMissing(new int[0]);
        table.Count.Should().Be(0);
    }
}
