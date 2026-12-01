using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// G5: after a hand-off the recipient's cache list is put back in quest manager order, so a live client and a client
/// that joined from a save tick the same quests in the same order.
/// </summary>
[TestFixture]
public class QuestCacheOrderTest
{
    [Test]
    public void TheResultIsTheCachedIdsInManagerOrder() =>
        Assert.That(QuestCacheOrder.Sorted(new[] { 5, 2, 9 }, new[] { 1, 2, 5, 9 }), Is.EqualTo(new[] { 2, 5, 9 }));

    [Test]
    public void AHandOffAppendedLastMovesBeforeAnOlderQuestOfTheManager()
    {
        // Quest 12 is older than quest 40 in the manager. The recipient accepted 40 earlier, so the list holds 40 and
        // 12 is handed over now and appended last. A client that loads caches by manager order: 12 then 40.
        var live = new[] { 40, 12 };
        var manager = new[] { 3, 12, 25, 40 };

        Assert.That(QuestCacheOrder.Sorted(live, manager), Is.EqualTo(new[] { 12, 40 }));
    }

    [Test]
    public void ALoadedOrderIsUnchanged()
    {
        var manager = new[] { 3, 12, 25, 40 };
        Assert.That(QuestCacheOrder.Sorted(new[] { 3, 25, 40 }, manager), Is.EqualTo(new[] { 3, 25, 40 }));
    }

    [Test]
    public void IdsTheManagerDoesNotHoldKeepTheirRelativeOrderAtTheEnd() =>
        Assert.That(QuestCacheOrder.Sorted(new[] { 99, 7, 3, 98 }, new[] { 3, 7 }), Is.EqualTo(new[] { 3, 7, 99, 98 }));

    [Test]
    public void ADuplicateKeepsOnePlace() =>
        Assert.That(QuestCacheOrder.Sorted(new[] { 5, 2, 5, 2 }, new[] { 2, 5 }), Is.EqualTo(new[] { 2, 5 }));

    [Test]
    public void EmptyInputsGiveAnEmptyList()
    {
        Assert.That(QuestCacheOrder.Sorted(new int[0], new[] { 1 }), Is.Empty);
        Assert.That(QuestCacheOrder.Sorted(new[] { 4, 3 }, new int[0]), Is.EqualTo(new[] { 4, 3 }));
    }

    [Test]
    public void ManagerListsThatDifferOnlyInUnrelatedIdsGiveTheSameOrder()
    {
        var a = QuestCacheOrder.Sorted(new[] { 8, 4, 6 }, new[] { 4, 6, 8, 100 });
        var b = QuestCacheOrder.Sorted(new[] { 8, 4, 6 }, new[] { 4, 77, 6, 8 });
        Assert.That(a, Is.EqualTo(b));
    }
}
