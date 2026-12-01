using System.Globalization;
using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class JoinProgressTest
{
    [Test]
    public void WaitingText_GrowsWithTheSecondsWaited()
    {
        Assert.That(JoinProgress.WaitingText(0), Is.EqualTo("Waiting for the server to prepare the world."));
        Assert.That(JoinProgress.WaitingText(4), Is.EqualTo("Waiting for the server to prepare the world."));
        Assert.That(JoinProgress.WaitingText(12), Is.EqualTo("Waiting for the server to prepare the world (12 s)."));
        Assert.That(JoinProgress.WaitingText(29), Does.Not.Contain("This is taking"));
        Assert.That(JoinProgress.WaitingText(30),
            Is.EqualTo("Waiting for the server to prepare the world (30 s).\n" +
                       "This is taking a while. A big world can take a minute or more."));
        Assert.That(JoinProgress.WaitingText(119), Does.Contain("This is taking a while"));
        Assert.That(JoinProgress.WaitingText(120),
            Is.EqualTo("Waiting for the server to prepare the world (120 s).\n" +
                       "Still waiting. Cancel and try again, or tell the owner (Make a report is in the Escape menu)."));
    }

    [Test]
    public void DownloadText_ShowsMegabytesPercentAndTimeLeft()
    {
        Assert.That(JoinProgress.DownloadText(18_200_000, 31_000_000, 1_000_000),
            Is.EqualTo("Downloading the world: 18.2 of 31.0 MB (58%), about 12 s left."));
    }

    [Test]
    public void DownloadText_WithoutASpeed_HasNoTimeLeft() =>
        Assert.That(JoinProgress.DownloadText(18_200_000, 31_000_000, 0),
            Is.EqualTo("Downloading the world: 18.2 of 31.0 MB (58%)."));

    [Test]
    public void DownloadText_WithoutATotal_IsTheSoFarForm()
    {
        Assert.That(JoinProgress.DownloadText(4_100_000, 0, 500_000), Is.EqualTo("Downloading the world: 4.1 MB so far."));
        Assert.That(JoinProgress.DownloadText(0, 0, 0), Is.EqualTo("Downloading the world: 0.0 MB so far."));
    }

    [Test]
    public void DownloadText_ClampsThePercent()
    {
        Assert.That(JoinProgress.DownloadText(50, 10, 1), Does.Contain("(100%)"));
        Assert.That(JoinProgress.DownloadText(0, 10, 0), Does.Contain("(0%)"));
    }

    [Test]
    public void CatchUpText_ClampsDoneAndTotal()
    {
        Assert.That(JoinProgress.CatchUpText(50, 200), Is.EqualTo("Catching up with the server: 50 of 200 ticks (25%)."));
        Assert.That(JoinProgress.CatchUpText(300, 200), Is.EqualTo("Catching up with the server: 200 of 200 ticks (100%)."));
        Assert.That(JoinProgress.CatchUpText(-5, 0), Is.EqualTo("Catching up with the server: 0 of 1 ticks (0%)."));
    }

    [TestCase("en-US")]
    [TestCase("de-DE")]
    public void Megabytes_UseOneDecimalInAnyCulture(string culture)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            Assert.That(JoinProgress.Megabytes(1_500_000), Is.EqualTo("1.5"));
            Assert.That(JoinTexts.Megabytes(31_000_000), Is.EqualTo("31.0"));
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }

    [Test]
    public void TheLastJoinLine_ReadsPlainly() =>
        Assert.That(JoinTexts.LastJoin(41), Is.EqualTo("Your last join to this server took 41 s."));

    [Test]
    public void TheSlowLines_NameNoCauseTheClientDoesNotKnow()
    {
        foreach (var text in new[] { JoinProgress.WaitingText(40), JoinProgress.WaitingText(200) })
            Assert.That(text.ToLowerInvariant(), Does.Not.Contain("saving"));
    }
}
