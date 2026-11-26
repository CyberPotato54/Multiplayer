using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class JoinGreetingTest
{
    private const string Toml = "[join]\nmessage = [\"Welcome.\", \"Restart at 05:00.\"]";

    private MultiplayerServer server = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        server = TestServers.Standalone();
        server.standaloneSettings = SettingsFile.Read(Toml).Tables;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static void WorldReady(ServerPlayer p) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleWorldReady(new ByteReader([]));

    private static IReadOnlyList<string> Said(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    [Test]
    public void FirstWorldReady_SendsTheLinesToTheJoinerAlone()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        var bob = AccountTestPlayers.AddPlaying(server, "bob");
        WorldReady(alice);
        Assert.That(Said(alice), Is.EqualTo(new[] { "Welcome.", "Restart at 05:00." }));
        Assert.That(Said(bob), Is.Empty);
    }

    [Test]
    public void SecondWorldReady_SendsNothing()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        WorldReady(alice);
        WorldReady(alice);
        Assert.That(Said(alice), Has.Count.EqualTo(2));
    }

    [Test]
    public void WorldReadyAfterAReload_DoesNotGreetAgain()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        WorldReady(alice);
        alice.UpdateStatus(PlayerStatus.Simulating);
        WorldReady(alice);
        Assert.That(Said(alice), Has.Count.EqualTo(2));
    }

    [Test]
    public void Admin_GetsTheAdminLine()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: true);
        WorldReady(dylan);
        Assert.That(Said(dylan),
            Is.EqualTo(new[] { "Welcome.", "Restart at 05:00.", "You are an admin on this server." }));
    }

    [Test]
    public void NoMessage_Player_GetsNothing()
    {
        server.standaloneSettings = SettingsFile.Read("").Tables;
        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        WorldReady(alice);
        Assert.That(Said(alice), Is.Empty);
    }

    [Test]
    public void ReportedPlayer_IsNotGreeted()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        server.syncMonitor.MarkReported(alice);
        WorldReady(alice);
        Assert.That(Said(alice), Is.Empty);
        Assert.That(alice.greeted, Is.False);
    }

    [Test]
    public void Hosted_SendsNothing()
    {
        var hosted = TestServers.Hosted("host");
        hosted.standaloneSettings = SettingsFile.Read(Toml).Tables;
        var p = AccountTestPlayers.AddPlaying(hosted, "alice");
        WorldReady(p);
        Assert.That(Said(p), Is.Empty);
    }
}
