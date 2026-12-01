using Multiplayer.Common;
using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ServerNoticeTest
{
    [TestCase("The server goes down in 5 minutes.", 300)]
    [TestCase("The server goes down in 1 minute.", 60)]
    [TestCase("The server goes down in 30 seconds.", 30)]
    [TestCase("The server goes down in 1 second.", 1)]
    [TestCase("[Server] The server goes down in 2 minutes.", 120)]
    public void AnAnnouncement_ReadsItsSeconds(string line, int seconds)
    {
        var n = ServerNotice.ParseShutdown(line);
        Assert.That(n.Kind, Is.EqualTo(ShutdownNoticeKind.Countdown));
        Assert.That(n.Seconds, Is.EqualTo(seconds));
        Assert.That(n.Reason, Is.EqualTo(""));
    }

    [Test]
    public void AnAnnouncementWithAReason_ReturnsTheReason()
    {
        var n = ServerNotice.ParseShutdown("The server goes down in 5 minutes. Reason: an update. Be back soon.");
        Assert.That(n.Kind, Is.EqualTo(ShutdownNoticeKind.Countdown));
        Assert.That(n.Seconds, Is.EqualTo(300));
        Assert.That(n.Reason, Is.EqualTo("an update. Be back soon"));
    }

    [TestCase("The shutdown was cancelled.")]
    [TestCase("The shutdown was cancelled: the last join point could not be saved.")]
    public void ACancel_ReturnsCancelled(string line) =>
        Assert.That(ServerNotice.ParseShutdown(line).Kind, Is.EqualTo(ShutdownNoticeKind.Cancelled));

    [Test]
    public void TheOtherServerLines_AreRead()
    {
        Assert.That(ServerNotice.ParseShutdown("The server is going down now.").Kind, Is.EqualTo(ShutdownNoticeKind.Now));
        Assert.That(ServerNotice.ParseShutdown("The server is about to be stopped from outside.").Kind,
            Is.EqualTo(ShutdownNoticeKind.Due));
    }

    [TestCase("")]
    [TestCase("ann: The server goes down in 5 minutes.")]
    [TestCase("The server goes down in many minutes.")]
    [TestCase("The server goes down in 5 minutes")]
    [TestCase("Hello there")]
    public void OtherLines_AreNone(string line) =>
        Assert.That(ServerNotice.ParseShutdown(line).Kind, Is.EqualTo(ShutdownNoticeKind.None));

    [Test]
    public void EverySecondCountOfTheServersFormat_ParsesBackToTheSameSeconds()
    {
        for (var s = 1; s <= 3600; s++)
        {
            var n = ServerNotice.ParseShutdown($"The server goes down in {ShutdownCountdown.FormatTime(s)}.");
            Assert.That(n.Kind, Is.EqualTo(ShutdownNoticeKind.Countdown), s.ToString());
            Assert.That(n.Seconds, Is.EqualTo(s), s.ToString());
        }
    }

    [Test]
    public void TheBanner_SetsItsDeadline_AndCountsDown()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 5 minutes.", 1000);
        Assert.That(b.Text(1000), Is.EqualTo("Server restarts in 5 minutes. Save and stay, or leave safely."));
        Assert.That(b.Text(1060), Is.EqualTo("Server restarts in 4 minutes. Save and stay, or leave safely."));
        Assert.That(b.Text(1255), Is.EqualTo("Server restarts in 45 seconds. Save and stay, or leave safely."));
        Assert.That(b.Text(1299.5), Is.EqualTo("Server restarts in 1 second. Save and stay, or leave safely."));
    }

    [Test]
    public void TheBanner_NeverGoesNegative()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 30 seconds.", 0);
        Assert.That(b.Text(40), Is.EqualTo("Server restarts in 0 seconds. Save and stay, or leave safely."));
    }

    [Test]
    public void ALaterAnnouncement_CorrectsTheDeadline_UpAndDown()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 5 minutes.", 0);
        b.Update("The server goes down in 4 minutes.", 70);
        Assert.That(b.Text(70), Does.Contain("4 minutes"));
        b.Update("The server goes down in 10 minutes.", 80);
        Assert.That(b.Text(80), Does.Contain("10 minutes"));
        b.Update("Some chat line", 90);
        Assert.That(b.Text(90), Does.Contain("minutes"));
    }

    [Test]
    public void TheBanner_ClearsOnACancel_AndOnClear()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 5 minutes.", 0);
        b.Update("The shutdown was cancelled.", 10);
        Assert.That(b.Text(10), Is.Null);

        b.Update("The server goes down in 5 minutes.", 20);
        b.Clear();
        Assert.That(b.Text(20), Is.Null);
        Assert.That(b.Active, Is.False);
    }

    [Test]
    public void GoingDownNow_ShowsFor30Seconds()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 30 seconds.", 0);
        b.Update("The server is going down now.", 30);
        Assert.That(b.Text(30), Is.EqualTo("The server is going down now."));
        Assert.That(b.Text(59), Is.EqualTo("The server is going down now."));
        Assert.That(b.Text(61), Is.Null);
    }

    [Test]
    public void TheDueLine_ShowsItsOwnText()
    {
        var b = new NoticeBanner();
        b.Update("The server is about to be stopped from outside.", 0);
        Assert.That(b.Text(5), Is.EqualTo("The server will be stopped any moment. Save and leave safely."));
        Assert.That(b.Text(100), Is.EqualTo("The server will be stopped any moment. Save and leave safely."));
        Assert.That(b.Text(1000), Is.Null);
    }

    [Test]
    public void TheExpiredLine_IsRead_AndClearsTheBanner()
    {
        Assert.That(ServerNotice.ParseShutdown("The announced stop did not happen.").Kind, Is.EqualTo(ShutdownNoticeKind.Expired));
        var b = new NoticeBanner();
        b.Update("The server is about to be stopped from outside.", 0);
        b.Update("The announced stop did not happen.", 50);
        Assert.That(b.Text(50), Is.Null);
    }

    [Test]
    public void ACountdown_ExpiresWhenNothingFollowsItsDeadline()
    {
        var b = new NoticeBanner();
        b.Update("The server goes down in 30 seconds.", 0);
        Assert.That(b.Text(31), Does.StartWith("Server restarts in 0 seconds"));
        Assert.That(b.Text(30 + NoticeBanner.ExpireAfterSeconds + 1), Is.Null);
    }

    [Test]
    public void TheParser_BuildsItsPatternsFromTheTextsClass()
    {
        var text = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "Common", "Presence", "ServerNotice.cs"));
        Assert.That(text, Does.Not.Contain("\"The server is going down now.\""));
        Assert.That(text, Does.Not.Contain("\"The shutdown was cancelled"));
        Assert.That(text, Does.Not.Contain("\"The server is about to be stopped"));
    }
}
