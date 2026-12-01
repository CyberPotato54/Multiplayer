using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>G5: the saved table of handed quests, in the shape of the quest owner table.</summary>
[TestFixture]
public class QuestHandOffTableTest
{
    [Test]
    public void SetGetContainsRemove()
    {
        var table = new QuestHandOffTable();
        table.Set(9, 16);
        table.Set(9, 18);
        table.Set(3, 16);

        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.GiverOf(9), Is.EqualTo(18));
        Assert.That(table.GiverOf(4), Is.Null);
        Assert.That(table.Contains(3), Is.True);
        Assert.That(table.Contains(4), Is.False);
        Assert.That(table.Remove(9), Is.True);
        Assert.That(table.Remove(9), Is.False);
        Assert.That(table.Count, Is.EqualTo(1));
    }

    [Test]
    public void SavesPairsInQuestIdOrderAndRoundTrips()
    {
        var table = new QuestHandOffTable();
        table.Set(9, 16);
        table.Set(3, 18);

        Assert.That(table.ToSaved(), Is.EqualTo(new[] { 3, 18, 9, 16 }));

        var loaded = QuestHandOffTable.FromSaved(table.ToSaved());
        Assert.That(loaded.Count, Is.EqualTo(2));
        Assert.That(loaded.GiverOf(3), Is.EqualTo(18));
        Assert.That(loaded.GiverOf(9), Is.EqualTo(16));
        Assert.That(loaded.ToSaved(), Is.EqualTo(table.ToSaved()));
    }

    [Test]
    public void ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(QuestHandOffTable.FromSaved(null).Count, Is.EqualTo(0));
        Assert.That(QuestHandOffTable.FromSaved(new List<int>()).Count, Is.EqualTo(0));
    }

    [Test]
    public void AnOddTailIsIgnored()
    {
        var table = QuestHandOffTable.FromSaved(new List<int> { 3, 18, 9 });

        Assert.That(table.Count, Is.EqualTo(1));
        Assert.That(table.GiverOf(3), Is.EqualTo(18));
        Assert.That(table.Contains(9), Is.False);
    }

    [Test]
    public void DropWhereRemovesTheMatches()
    {
        var table = new QuestHandOffTable();
        table.Set(1, 16);
        table.Set(2, 18);
        table.Set(3, 16);

        table.DropWhere(id => id != 2);

        Assert.That(table.ToSaved(), Is.EqualTo(new[] { 2, 18 }));
    }

    [Test]
    public void OpenForCountsOpenQuestsOfTheRecipient()
    {
        var table = new QuestHandOffTable();
        table.Set(1, 16);
        table.Set(2, 16);
        table.Set(3, 16);
        table.Set(4, 20);

        var owners = new Dictionary<int, int?> { [1] = 18, [2] = 18, [3] = 22, [4] = 18 };
        var openIds = new HashSet<int> { 1, 3, 4 };

        Assert.That(table.OpenFor(18, id => owners[id], openIds.Contains), Is.EqualTo(2));
        Assert.That(table.OpenFor(22, id => owners[id], openIds.Contains), Is.EqualTo(1));
        Assert.That(table.OpenFor(16, id => owners[id], openIds.Contains), Is.EqualTo(0));
    }

    [Test]
    public void OpenForIgnoresAnEntryWithNoOwner()
    {
        var table = new QuestHandOffTable();
        table.Set(1, 16);

        Assert.That(table.OpenFor(18, _ => null, _ => true), Is.EqualTo(0));
    }
}
