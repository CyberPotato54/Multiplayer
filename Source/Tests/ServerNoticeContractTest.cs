using Multiplayer.Common;
using Multiplayer.Common.Presence;

namespace Tests;

/// <summary>The banner's parser against the lines the real ShutdownCountdown announces, so a reworded server text fails here.</summary>
[TestFixture]
public class ServerNoticeContractTest
{
    private TempDataDir dir = null!;
    private List<string> announced = null!;
    private MultiplayerServer server = null!;
    private ShutdownCountdown countdown = null!;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        announced = [];
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        server = TestServers.Standalone(dir.Path);
        server.running = true;
        server.UtcNow = () => now;
        countdown = new ShutdownCountdown(server, () => 0, announced.Add);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++)
        {
            now = now.AddSeconds(1);
            countdown.Tick();
        }
    }

    [Test]
    public void TheRealAnnouncements_AreRead_WithTheirSecondsAndReason()
    {
        countdown.Start(300, ShutdownMode.Exit, "an update", "console");
        Seconds(300);

        var kinds = announced.Select(l => ServerNotice.ParseShutdown("[Server] " + l)).ToList();
        Assert.That(kinds.Select(k => k.Kind), Is.EqualTo(new[]
        {
            ShutdownNoticeKind.Countdown, ShutdownNoticeKind.Countdown, ShutdownNoticeKind.Countdown,
            ShutdownNoticeKind.Countdown, ShutdownNoticeKind.Countdown, ShutdownNoticeKind.Now
        }));
        Assert.That(kinds.Take(5).Select(k => k.Seconds), Is.EqualTo(new[] { 300, 120, 60, 30, 10 }));
        Assert.That(kinds.Take(5).Select(k => k.Reason), Has.All.EqualTo("an update"));
    }

    [Test]
    public void TheRealCancel_IsRead()
    {
        countdown.Start(300, ShutdownMode.Exit, "", "console");
        Assert.That(countdown.Cancel("console"), Is.True);
        Assert.That(ServerNotice.ParseShutdown(announced.Last()).Kind, Is.EqualTo(ShutdownNoticeKind.Cancelled));
    }

    [Test]
    public void TheRealWarnEnd_IsDue_ThenExpired()
    {
        countdown.Start(60, ShutdownMode.Warn, "", "control");
        Seconds(60);
        Assert.That(ServerNotice.ParseShutdown(announced.Last()).Kind, Is.EqualTo(ShutdownNoticeKind.Due));
        Seconds(ShutdownCountdown.DueLifetimeSeconds);
        Assert.That(ServerNotice.ParseShutdown(announced.Last()).Kind, Is.EqualTo(ShutdownNoticeKind.Expired));
    }

    [Test]
    public void TheJoinPointFailureCancel_IsRead()
    {
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        File.WriteAllText(Path.Combine(dir.Path, "Saved"), "x");
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);

        countdown.Start(10, ShutdownMode.Exit, "", "console");
        Seconds(10);
        Assert.That(ServerNotice.ParseShutdown(announced.Last()).Kind, Is.EqualTo(ShutdownNoticeKind.Cancelled));
    }

    [Test]
    public void TheBanner_ShowsTheRealWaitOfTheDueLine()
    {
        Assert.That(NoticeBanner.DueShownSeconds, Is.EqualTo(ShutdownCountdown.DueLifetimeSeconds));
        var b = new NoticeBanner();
        b.Update("The server is about to be stopped from outside.", 0);
        Assert.That(b.Text(ShutdownCountdown.DueLifetimeSeconds - 1), Is.EqualTo(NoticeTexts.Due));
        Assert.That(b.Text(ShutdownCountdown.DueLifetimeSeconds + 5), Is.Null);
    }
}
