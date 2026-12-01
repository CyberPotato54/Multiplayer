using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class GlanceSchedulerTest
{
    [Test]
    public void TypingAWholeAddress_StartsOneProbe_ForTheFinishedAddress()
    {
        var scheduler = new GlanceScheduler();
        const string address = "play.example.net:30502";
        var started = new List<string>();
        long now = 0;

        // One key every 100 ms; the field is drawn every 16 ms, as the game does.
        for (var length = 1; length <= address.Length; length++)
        {
            var text = address.Substring(0, length);
            for (var frame = 0; frame < 6; frame++)
            {
                if (scheduler.ShouldProbe(text, now, null, false)) started.Add(text);
                now += 16;
            }
        }

        Assert.That(started, Is.Empty, "nothing while the keys keep coming");

        for (var frame = 0; frame < 100; frame++)
        {
            if (scheduler.ShouldProbe(address, now, null, started.Count > 0)) started.Add(address);
            now += 16;
        }

        Assert.That(started, Is.EqualTo(new[] { address }));
    }

    [Test]
    public void ASettledTextWaitsOneSecond_ThenProbes()
    {
        var scheduler = new GlanceScheduler();
        Assert.That(scheduler.ShouldProbe("a", 5000, null, false), Is.False);
        Assert.That(scheduler.ShouldProbe("a", 5999, null, false), Is.False);
        Assert.That(scheduler.ShouldProbe("a", 6000, null, false), Is.True);
    }

    [Test]
    public void ARunningProbe_BlocksAnotherOne()
    {
        var scheduler = new GlanceScheduler();
        scheduler.ShouldProbe("a", 0, null, false);
        Assert.That(scheduler.ShouldProbe("a", 5000, null, true), Is.False);
    }

    [Test]
    public void AnAnswer_IsAskedAgainAfterThirtySeconds_NotBefore()
    {
        var scheduler = new GlanceScheduler();
        long? firstTrue = null;
        for (long now = 0; now <= 40_000; now += 100)
            if (scheduler.ShouldProbe("a", now, 9_000, false) && firstTrue == null && now >= 9_000) firstTrue = now;
        Assert.That(firstTrue, Is.EqualTo(39_000));
    }

    [Test]
    public void ChangingTheTextAgain_RestartsTheWait()
    {
        var scheduler = new GlanceScheduler();
        scheduler.ShouldProbe("a", 0, null, false);
        Assert.That(scheduler.ShouldProbe("a", 1500, null, false), Is.True);
        Assert.That(scheduler.ShouldProbe("ab", 1600, null, false), Is.False);
        Assert.That(scheduler.ShouldProbe("ab", 2599, null, false), Is.False);
        Assert.That(scheduler.ShouldProbe("ab", 2600, null, false), Is.True);
    }

    [Test]
    public void TwoLinesDrawnInTheSameFrames_EachSettleAndProbeOnce_WhenEachHasItsOwnScheduler()
    {
        var menu = new GlanceScheduler();
        var direct = new GlanceScheduler();
        var started = new List<string>();

        for (long now = 0; now < 3000; now += 16)
        {
            if (menu.ShouldProbe("rejoin.example:30502", now, null, started.Contains("menu"))) started.Add("menu");
            if (direct.ShouldProbe("friend.example:30502", now, null, started.Contains("direct"))) started.Add("direct");
        }

        Assert.That(started, Is.EquivalentTo(new[] { "menu", "direct" }));
    }

    [Test]
    public void TheSameTwoLines_ThroughOneSharedScheduler_NeverSettle_WhichIsWhyThereIsOnePerLine()
    {
        var shared = new GlanceScheduler();
        var any = false;
        for (long now = 0; now < 5000; now += 16)
        {
            any |= shared.ShouldProbe("rejoin.example:30502", now, null, false);
            any |= shared.ShouldProbe("friend.example:30502", now, null, false);
        }

        Assert.That(any, Is.False);
    }

    [Test]
    public void ATextNotDrawnForAWhile_StartsItsWaitAgain()
    {
        var scheduler = new GlanceScheduler();
        scheduler.ShouldProbe("a", 0, null, false);
        Assert.That(scheduler.ShouldProbe("a", 3500, null, false), Is.False, "after a gap the wait starts again");
        Assert.That(scheduler.ShouldProbe("a", 4500, null, false), Is.True);
    }
}
