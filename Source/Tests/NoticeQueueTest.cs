using Multiplayer.Common.Multifaction;

namespace Tests;

// The notice queue's rules (addendum 3.7): nothing is queued while simulating or loading, the queue holds at most Max
// notices and drops the oldest, and a drain empties it.
[TestFixture]
public class NoticeQueueTest
{
    [Test]
    public void Offer_WhileSimulating_IsDropped()
    {
        var queue = new NoticeQueue<int>();
        Assert.That(queue.Offer(1, simulating: true, loading: false), Is.False);
        Assert.That(queue.Drain(), Is.Empty);
    }

    [Test]
    public void Offer_WhileLoading_IsDropped()
    {
        var queue = new NoticeQueue<int>();
        Assert.That(queue.Offer(1, simulating: false, loading: true), Is.False);
        Assert.That(queue.Offer(2, simulating: true, loading: true), Is.False);
        Assert.That(queue.Drain(), Is.Empty);
    }

    [Test]
    public void Offer_AtMax_DropsTheOldest()
    {
        Assert.That(NoticeQueue<int>.Max, Is.EqualTo(32));
        var queue = new NoticeQueue<int>();
        for (var i = 0; i < 33; i++)
            Assert.That(queue.Offer(i, simulating: false, loading: false), Is.True, $"offer {i}");

        var drained = queue.Drain();
        Assert.That(drained, Has.Count.EqualTo(32));
        Assert.That(drained, Is.EqualTo(Enumerable.Range(1, 32)), "the first one is gone, the rest keep their order");
    }

    [Test]
    public void Drain_Empties()
    {
        var queue = new NoticeQueue<string>();
        queue.Offer("a", false, false);
        queue.Offer("b", false, false);
        Assert.That(queue.Drain(), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(queue.Drain(), Is.Empty);
    }

    [Test]
    public void Clear_Empties()
    {
        var queue = new NoticeQueue<string>();
        queue.Offer("a", false, false);
        queue.Clear();
        Assert.That(queue.Drain(), Is.Empty);
    }

    // A drained list is a copy: a later offer does not change it.
    [Test]
    public void Drain_ReturnsACopy()
    {
        var queue = new NoticeQueue<int>();
        queue.Offer(1, false, false);
        var drained = queue.Drain();
        queue.Offer(2, false, false);
        Assert.That(drained, Is.EqualTo(new[] { 1 }));
        Assert.That(queue.Drain(), Is.EqualTo(new[] { 2 }));
    }
}
