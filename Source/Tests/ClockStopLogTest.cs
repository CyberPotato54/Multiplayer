using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ClockStopLogTest
{
    private static readonly string[] Alice = ["alice"];

    private static string? Obs(ClockStopLog log, bool advanced, bool playing, string[]? names, bool frozen, bool jp,
        int tick, long ms) => log.Observe(advanced, playing, names ?? [], frozen, jp, tick, ms);

    private static string? Blocked(ClockStopLog log, long ms, string[]? names = null, bool jp = false, int tick = 100) =>
        Obs(log, false, true, names ?? Alice, false, jp, tick, ms);

    [Test]
    public void ShortStop_LogsNothing()
    {
        var log = new ClockStopLog(1000);
        Assert.That(Blocked(log, 0), Is.Null);
        Assert.That(Obs(log, true, true, null, false, false, 101, 900), Is.Null);
    }

    [Test]
    public void LongStop_LogsStoppedAtOneSecond_ThenRanAgainWithTheDuration()
    {
        var log = new ClockStopLog(1000);
        Assert.That(Blocked(log, 0), Is.Null);
        Assert.That(Blocked(log, 999), Is.Null);
        Assert.That(Blocked(log, 1000), Is.EqualTo("Clock stopped at tick 100: waiting for alice."));
        Assert.That(Blocked(log, 1500), Is.Null);
        Assert.That(Obs(log, true, true, null, false, false, 101, 7400),
            Is.EqualTo("Clock ran again at tick 101 after 7400 ms (waited for alice; join point no)."));
    }

    [Test]
    public void NamesAreTheUnionInFirstSeenOrder()
    {
        var log = new ClockStopLog(1000);
        Blocked(log, 0);
        Assert.That(Blocked(log, 1000, ["alice", "bob"]),
            Is.EqualTo("Clock stopped at tick 100: waiting for alice, bob."));
        Blocked(log, 3000, ["bob"]);
        Assert.That(Obs(log, true, true, null, false, false, 101, 4000),
            Does.EndWith("(waited for alice, bob; join point no)."));
    }

    [Test]
    public void JoinPoint_IsNamedInTheStoppedLine_AndAnyJoinPointIsReported()
    {
        var log = new ClockStopLog(1000);
        Blocked(log, 0, jp: false);
        Assert.That(Blocked(log, 1000, jp: true),
            Is.EqualTo("Clock stopped at tick 100: waiting for alice; a join point is in progress."));
        Blocked(log, 2000, jp: false);
        Assert.That(Obs(log, true, true, null, false, false, 101, 3000), Does.EndWith("join point yes)."));
    }

    [TestCase(true, "the server is frozen")]
    [TestCase(false, "no player is within 40 ticks")]
    public void FrozenAndNoPlayerWithin40_AreTheCauses(bool frozen, string cause)
    {
        var log = new ClockStopLog(1000);
        Obs(log, false, true, [], frozen, false, 100, 0);
        Assert.That(Obs(log, false, true, [], frozen, false, 100, 1000),
            Is.EqualTo($"Clock stopped at tick 100: {cause}."));
        Assert.That(Obs(log, true, true, null, false, false, 101, 2000),
            Does.EndWith("(waited for nobody; join point no)."));
    }

    [Test]
    public void LastPlayerLeaves_EndsALoggedStopWithTheSecondForm()
    {
        var log = new ClockStopLog(1000);
        Blocked(log, 0);
        Blocked(log, 1000);
        Assert.That(Obs(log, false, false, [], false, false, 103, 2000),
            Is.EqualTo("Clock stop ended at tick 103 after 2000 ms: no player is playing (waited for alice; join point no)."));
        Assert.That(log.Open, Is.False);
    }

    [Test]
    public void ShortStopEndedByLeaving_LogsNothing()
    {
        var log = new ClockStopLog(1000);
        Blocked(log, 0);
        Assert.That(Obs(log, false, false, [], false, false, 100, 500), Is.Null);
        Assert.That(log.Open, Is.False);
    }

    [Test]
    public void NoPlayingPlayer_NeverOpensAStop()
    {
        var log = new ClockStopLog(1000);
        foreach (var ms in new long[] { 0, 1000, 5000 })
        {
            Assert.That(Obs(log, false, false, Alice, false, false, 100, ms), Is.Null);
            Assert.That(log.Open, Is.False);
        }
        Assert.That(Obs(log, true, false, [], false, false, 101, 6000), Is.Null);
        Assert.That(log.Open, Is.False);
    }

    [Test]
    public void ZeroThreshold_LogsAtTheFirstBlockedAttempt()
    {
        var log = new ClockStopLog(0);
        Assert.That(Blocked(log, 0), Is.EqualTo("Clock stopped at tick 100: waiting for alice."));
    }

    [Test]
    public void SecondStop_StartsFresh()
    {
        var log = new ClockStopLog(1000);
        Blocked(log, 0);
        Blocked(log, 1000);
        Obs(log, true, true, null, false, false, 101, 2000);
        Blocked(log, 3000, ["bob"], tick: 200);
        Assert.That(Blocked(log, 4000, ["bob"], tick: 200), Is.EqualTo("Clock stopped at tick 200: waiting for bob."));
        Assert.That(Obs(log, true, true, null, false, false, 201, 5000), Does.EndWith("(waited for bob; join point no)."));
    }

    [Test]
    public void ManyNames_AreCappedAtSixteen()
    {
        var names = Enumerable.Range(0, 20).Select(i => $"p{i:00}").ToArray();
        var log = new ClockStopLog(1000);
        Blocked(log, 0, names);
        var stopped = Blocked(log, 1000, names)!;
        var ran = Obs(log, true, true, null, false, false, 101, 2000)!;
        foreach (var line in new[] { stopped, ran })
        {
            Assert.That(line, Does.Contain("p15 and 4 more"));
            Assert.That(line, Does.Not.Contain("p16"));
        }
    }
}
