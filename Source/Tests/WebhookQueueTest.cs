using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class WebhookQueueTest
{
    private static WebhookMessage M(string text, string kind = "desync.reported") =>
        WebhookMessage.From(new ServerEvent { Kind = kind, Utc = DateTime.UtcNow, Text = text }, "s");

    private static WebhookMessage P(string text) => M(text, "player.joined");

    private static List<string> Drain(WebhookQueue q)
    {
        var list = new List<string>();
        while (q.TryTake(out var m)) list.Add(m.Text);
        return list;
    }

    [Test]
    public void The17thPresenceMessage_ReplacesTheOldestPresence()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < 16; i++) q.Add(P("p" + i));
        q.Add(P("p16"));
        Assert.That(q.Count, Is.EqualTo(16));
        Assert.That(q.Dropped, Is.EqualTo(1));
        var all = Drain(q);
        Assert.That(all[0], Is.EqualTo("p1"));
        Assert.That(all[^1], Is.EqualTo("p16"));
    }

    [Test]
    public void FullQueueWithPresence_OrdinaryReplacesTheOldestPresence()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < 63; i++) q.Add(M("o" + i));
        q.Add(P("pres"));
        q.Add(M("new"));
        Assert.That(q.Count, Is.EqualTo(64));
        Assert.That(q.Dropped, Is.EqualTo(1));
        var all = Drain(q);
        Assert.That(all, Does.Not.Contain("pres"));
        Assert.That(all[^1], Is.EqualTo("new"));
        Assert.That(all[0], Is.EqualTo("o0"));
    }

    [Test]
    public void FullOrdinaryQueue_OrdinaryReplacesTheOldest_PresenceIsDropped()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < 64; i++) q.Add(M("o" + i));
        q.Add(P("pres"));
        Assert.That(q.Count, Is.EqualTo(64));
        Assert.That(q.Dropped, Is.EqualTo(1));
        q.Add(M("new"));
        Assert.That(q.Count, Is.EqualTo(64));
        Assert.That(q.Dropped, Is.EqualTo(2));
        var all = Drain(q);
        Assert.That(all[0], Is.EqualTo("o1"));
        Assert.That(all[^1], Is.EqualTo("new"));
        Assert.That(all, Does.Not.Contain("pres"));
    }

    [Test]
    public void TakeAllForStop_NewestServerStoppingFirst()
    {
        var q = new WebhookQueue();
        q.Add(M("a"));
        q.Add(M("stop", "server.stopping"));
        q.Add(M("b"));
        Assert.That(q.TakeAllForStop().Select(m => m.Text), Is.EqualTo(new[] { "stop", "a", "b" }));
    }

    [Test]
    public void TryTake_IsOldestFirst()
    {
        var q = new WebhookQueue();
        q.Add(M("a"));
        q.Add(M("b"));
        Assert.That(Drain(q), Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void DropAll_CountsEachMessage()
    {
        var q = new WebhookQueue();
        q.Add(M("a"));
        q.Add(M("b"));
        Assert.That(q.DropAll(), Is.EqualTo(2));
        Assert.That(q.Count, Is.EqualTo(0));
        Assert.That(q.Dropped, Is.EqualTo(2));
    }

    [Test]
    public void TryTake_LeavesServerStopping()
    {
        var q = new WebhookQueue();
        q.Add(M("a"));
        q.Add(M("stop", "server.stopping"));
        q.Add(M("b"));
        Assert.That(Drain(q), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(q.Count, Is.EqualTo(1));
        Assert.That(q.TakeAllForStop().Select(m => m.Text), Is.EqualTo(new[] { "stop" }));
    }

    [Test]
    public void WaitForMessage_IgnoresServerStopping()
    {
        var q = new WebhookQueue();
        q.Add(M("stop", "server.stopping"));
        // The timeout is the behaviour under test.
        Assert.That(q.WaitForMessage(TimeSpan.FromMilliseconds(50), CancellationToken.None), Is.False);
        q.Add(M("a"));
        Assert.That(q.WaitForMessage(TimeSpan.FromSeconds(5), CancellationToken.None), Is.True);
    }

    [Test]
    public void WaitForMessage_FalseWhenStopFires()
    {
        var q = new WebhookQueue();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.That(q.WaitForMessage(TimeSpan.FromSeconds(5), cts.Token), Is.False);
    }

    [Test]
    public void PutBack_GoesToTheHead_WithoutADrop()
    {
        var q = new WebhookQueue();
        q.Add(M("b"));
        q.Add(M("c"));
        q.PutBack(M("a"));
        Assert.That(Drain(q), Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(q.Dropped, Is.EqualTo(0));
    }

    [Test]
    public void PutBack_AfterTakeAllForStop_IsCountedAsDropped_AndStaysOut()
    {
        var q = new WebhookQueue();
        q.Add(M("a"));
        q.TakeAllForStop();
        q.PutBack(M("held"));
        Assert.That(q.Count, Is.EqualTo(0));
        Assert.That(q.Dropped, Is.EqualTo(1));
    }

    [Test]
    public void PutBack_ToAFullQueue_IsCountedAsDropped_AndTheQueueStaysAtCapacity()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < WebhookQueue.Capacity; i++) q.Add(M("o" + i));
        q.PutBack(M("held"));
        Assert.That(q.Count, Is.EqualTo(WebhookQueue.Capacity));
        Assert.That(q.Dropped, Is.EqualTo(1));
        Assert.That(Drain(q), Does.Not.Contain("held"));
    }

    // M3 of the track B round 2 review. The queue filled with ordinary messages and one presence message while the
    // sender held an ordinary message back. PutBack used to drop the held message although Add drops presence messages
    // first; it now replaces the oldest presence message, as Add does for an ordinary message into a full queue.
    [Test]
    public void PutBack_OfAnOrdinaryMessage_ToAFullQueueWithPresence_ReplacesTheOldestPresence()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < WebhookQueue.Capacity - 2; i++) q.Add(M("o" + i));
        q.Add(P("pres1"));
        q.Add(P("pres2"));
        q.PutBack(M("held"));
        Assert.That(q.Count, Is.EqualTo(WebhookQueue.Capacity));
        Assert.That(q.Dropped, Is.EqualTo(1));
        var all = Drain(q);
        Assert.That(all[0], Is.EqualTo("held"), "the held message stays the oldest");
        Assert.That(all, Does.Not.Contain("pres1"), "the oldest presence message is the one dropped");
        Assert.That(all, Does.Contain("pres2"));
    }

    // A held presence message is the oldest presence message, so in a full queue it is the one dropped, as Add drops
    // the oldest presence message.
    [Test]
    public void PutBack_OfPresence_ToAFullQueueWithPresence_DropsTheHeldOne()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < WebhookQueue.Capacity - 1; i++) q.Add(M("o" + i));
        q.Add(P("pres"));
        q.PutBack(P("held"));
        Assert.That(q.Count, Is.EqualTo(WebhookQueue.Capacity));
        Assert.That(q.Dropped, Is.EqualTo(1));
        var all = Drain(q);
        Assert.That(all, Does.Not.Contain("held"));
        Assert.That(all, Does.Contain("pres"));
    }

    [Test]
    public void PutBack_OfPresence_WithTheLimitReached_IsCountedAsDropped()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < WebhookQueue.MaxPresence; i++) q.Add(P("p" + i));
        q.PutBack(P("held"));
        Assert.That(q.Count, Is.EqualTo(WebhookQueue.MaxPresence));
        Assert.That(q.Dropped, Is.EqualTo(1));
        Assert.That(Drain(q), Does.Not.Contain("held"));
    }

    [Test]
    public void PutBack_AfterATake_FitsAgain()
    {
        var q = new WebhookQueue();
        for (var i = 0; i < WebhookQueue.Capacity; i++) q.Add(M("o" + i));
        Assert.That(q.TryTake(out var held), Is.True);
        q.PutBack(held);
        Assert.That(q.Count, Is.EqualTo(WebhookQueue.Capacity));
        Assert.That(q.Dropped, Is.EqualTo(0));
    }

    [Test]
    public void PutBack_AfterClose_IsCountedAsDropped()
    {
        var q = new WebhookQueue();
        q.Close();
        q.PutBack(M("held"));
        Assert.That(q.Count, Is.EqualTo(0));
        Assert.That(q.Dropped, Is.EqualTo(1));
    }
}
