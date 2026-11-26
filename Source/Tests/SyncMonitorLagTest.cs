using Multiplayer.Common;
using static Tests.SyncOpinions;

namespace Tests;

// Plan 4 Task 4: a player the clock no longer waits for is no desync reference.
[TestFixture]
public class SyncMonitorLagTest
{
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void SyncMonitor_IsEligible_FalseWhenSkipped()
    {
        var lag = LagFixtures.Attach(server);
        var senders = new[] { alice.id, bob.id };
        Assert.That(StandaloneSyncMonitor.IsEligible(alice, senders), Is.True);

        lag.Skip(alice, "anna", true);
        Assert.That(StandaloneSyncMonitor.IsEligible(alice, senders), Is.False);

        lag.WaitFor(alice, "anna");
        Assert.That(StandaloneSyncMonitor.IsEligible(alice, senders), Is.True);
    }

    [Test]
    public void SyncMonitor_ReferenceChanges_WhenTheReferenceIsSkipped()
    {
        var lag = LagFixtures.Attach(server);
        Send(alice, Opinion(30));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(alice.id));

        lag.Skip(alice, "anna", true);
        Send(bob, Opinion(30));

        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(bob.id));
    }

    [Test]
    public void SyncMonitor_WithoutLagPolicy_AsToday()
    {
        var senders = new[] { alice.id, bob.id };
        Assert.That(server.lagPolicy, Is.Null);
        Assert.That(StandaloneSyncMonitor.IsEligible(alice, senders), Is.True);
    }
}
