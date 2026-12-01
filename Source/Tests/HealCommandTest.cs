using Multiplayer.Common;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class HealCommandTest
{
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!, dave = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        server.worldData.savedGame = [1];
        LagFixtures.Attach(server);
        console = new PrivateRecordingChatSource();
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        carol = AccountTestPlayers.AddPlaying(server, "carol");
        dave = AccountTestPlayers.AddPlaying(server, "dave");
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    private void SetDesync(DesyncSettings settings) =>
        server.standaloneSettings = new StandaloneSettings { Desync = settings };

    // Trips the breaker by the census: all three others differ from the reference.
    private void TripBySuspect()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(carol, Opinion(30, world: 3));
        Send(dave, Opinion(30, world: 4));
        Seconds(DriftHealer.SettleSeconds);
    }

    [Test]
    public void Status_WithNoTrip_SaysOn_AndTheCount()
    {
        Run(console, "heal");
        Run(console, "heal status");

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "Desync heal: on.", "Reloads in the last 30 minutes: 0 of 4.",
            "Desync heal: on.", "Reloads in the last 30 minutes: 0 of 4.",
        }));
    }

    [Test]
    public void Status_WithHealOff_SaysOffInSettings()
    {
        SetDesync(new DesyncSettings { Heal = false });

        Run(console, "heal status");

        Assert.That(console.Messages[0], Is.EqualTo("Desync heal: off in settings."));
    }

    [Test]
    public void Status_WithStormHealsZero_SaysTheBreakerIsOff()
    {
        SetDesync(new DesyncSettings { StormHeals = 0 });

        Run(console, "heal status");

        Assert.That(console.Messages[1], Is.EqualTo("Reloads in the last 30 minutes: 0. The breaker is off (stormHeals is 0)."));
    }

    [Test]
    public void Resume_WithNoTrip_SaysSo()
    {
        Run(console, "heal resume");

        Assert.That(console.Messages, Is.EqualTo(new[] { "Desync heal is not stopped." }));
        Assert.That(console.Failures, Is.Empty);
    }

    [Test]
    public void AfterATrip_StatusGivesTheMinutesAndTheReason_AndResumeEndsIt()
    {
        SetDesync(new DesyncSettings { StormHeals = 20 });
        TripBySuspectChecked();

        Run(console, "heal status");
        Assert.That(console.Messages[0], Does.StartWith("Desync heal: stopped for 60 more minutes. Most players differ from reference alice"));

        console.Messages.Clear();
        Run(console, "heal resume");

        Assert.That(console.Messages, Is.EqualTo(new[] { "Desync heal: healing is on again." }));
        Assert.That(logs, Does.Contain("Desync heal: resumed by console."));
        Assert.That(server.driftHealer.StormTripped, Is.False);

        console.Messages.Clear();
        Run(console, "heal resume");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Desync heal is not stopped." }));
    }

    private void TripBySuspectChecked()
    {
        TripBySuspect();
        Assert.That(server.driftHealer.StormTripped, Is.True, string.Join("\n", logs));
    }

    [Test]
    public void Resume_WhenTheCountStands_SaysSo()
    {
        SetDesync(new DesyncSettings { StormHeals = 1 });
        // One reload request trips the breaker: bob alone differs.
        Send(alice, Opinion(30));
        Send(carol, Opinion(30));
        Send(dave, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Seconds(DriftHealer.SettleSeconds);
        server.worldData.EndJoinPointCreation();
        Seconds(1);
        Assert.That(server.driftHealer.StormTripped, Is.True, string.Join("\n", logs));

        Run(console, "heal resume");

        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "Desync heal: healing is on again.",
            "The count of reloads in the window still stands, so a new reload stops healing again. Raise stormHeals or wait.",
        }));
    }

    [Test]
    public void UsageAndAccess()
    {
        Run(console, "heal now");
        Run(console, "heal resume extra");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Usage: heal [status|resume]", "Usage: heal [status|resume]" }));

        var admin = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        var guest = AccountTestPlayers.AddPlaying(server, "gwen", true, false);
        Run(guest, "heal status");
        Assert.That(AccountTestPlayers.Conn(guest).ChatMessages, Is.EqualTo(new[] { "No permission" }));

        Run(admin, "heal status");
        Assert.That(AccountTestPlayers.Conn(admin).ChatMessages, Does.Contain("Desync heal: on."));
    }
}
