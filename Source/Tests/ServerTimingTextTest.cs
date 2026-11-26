using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ServerTimingTextTest
{
    [Test]
    public void JoinPoint_Text() =>
        Assert.That(ServerTimingText.JoinPoint(150, "command", "alice", 2300, 7340032, 412, "written"),
            Is.EqualTo("Timing: join point at tick 150 (command, issuer alice): upload after 2300 ms, " +
                       "world bytes 7340032, write 412 ms (written)."));

    [Test]
    public void JoinPointRetry_Text()
    {
        Assert.That(ServerTimingText.JoinPointRetry("periodic", 380, true),
            Is.EqualTo("Timing: join point written again (periodic) in 380 ms (written)."));
        Assert.That(ServerTimingText.JoinPointRetry("periodic", 380, false),
            Does.EndWith("(failed)."));
    }

    [Test]
    public void Causes_OfTheTwoRequestReasons()
    {
        Assert.That(JoinPointCauses.Of(JoinPointRequestReason.Save), Is.EqualTo("save request"));
        Assert.That(JoinPointCauses.Of(JoinPointRequestReason.WorldTravel), Is.EqualTo("world view"));
    }

    [Test]
    public void JoinPointAborted_Text() =>
        Assert.That(ServerTimingText.JoinPointAborted(150, "save request", "alice", 905000),
            Is.EqualTo("Timing: join point started at tick 150 (save request, issuer alice) aborted after " +
                       "905000 ms without an upload."));

    [Test]
    public void CommandLog_Text() =>
        Assert.That(ServerTimingText.CommandLog("stop", 12, 0),
            Is.EqualTo("Timing: command log (stop) written in 12 ms, command count 0."));

    [Test]
    public void WorldForJoiner_Text() =>
        Assert.That(ServerTimingText.WorldForJoiner("bob", 640, 26400000),
            Is.EqualTo("Timing: world for bob built in 640 ms, bytes 26400000."));
}
