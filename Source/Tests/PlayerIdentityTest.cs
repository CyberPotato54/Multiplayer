using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class PlayerIdentityTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [Test]
    public void Key_IsTheLowerInvariantName()
    {
        var identity = new PlayerIdentity("Alice_1", false, false);

        Assert.That(identity.Key, Is.EqualTo("alice_1"));
        Assert.That(identity.Name, Is.EqualTo("Alice_1"));
    }

    [Test]
    public void Verified_HasNoSetter_AndAdminHasOne()
    {
        Assert.That(typeof(PlayerIdentity).GetProperty(nameof(PlayerIdentity.Verified))!.CanWrite, Is.False);
        Assert.That(typeof(PlayerIdentity).GetProperty(nameof(PlayerIdentity.Admin))!.CanWrite, Is.True);
    }

    [Test]
    public void Greeted_StartsFalse()
    {
        var server = TestServers.Standalone();
        var player = TestServers.AddPlayingPlayer(server, "alice");

        Assert.That(player.greeted, Is.False);
    }

    // kind: s standalone, h hosted. identity: n none, uv unverified admin, vn verified non-admin, va verified admin.
    // who: h the host, g a guest.
    [TestCase("s", "g", "n", false)]
    [TestCase("s", "g", "uv", false)]
    [TestCase("s", "g", "vn", false)]
    [TestCase("s", "g", "va", true)]
    [TestCase("h", "h", "n", true)]
    [TestCase("h", "g", "va", false)]
    [TestCase("h", "g", "n", false)]
    public void IsAdmin_Cases(string kind, string who, string identity, bool expected)
    {
        var server = kind == "s" ? TestServers.Standalone() : TestServers.Hosted("hostuser");
        var name = who == "h" ? "hostuser" : "alice";
        var player = TestServers.AddPlayingPlayer(server, name);
        player.Identity = identity switch
        {
            "n" => null,
            "uv" => new PlayerIdentity(name, false, true),
            "vn" => new PlayerIdentity(name, true, false),
            _ => new PlayerIdentity(name, true, true)
        };

        Assert.That(player.IsAdmin, Is.EqualTo(expected));
    }

    [Test]
    public void IsAdmin_FollowsTheFlagAtOnce()
    {
        var server = TestServers.Standalone();
        var player = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);
        Assert.That(player.IsAdmin, Is.True);

        player.Identity!.Admin = false;

        Assert.That(player.IsAdmin, Is.False);
    }

    [Test]
    public void IsHost_IsUnchanged_OnStandalone_ForAVerifiedAdmin()
    {
        var server = TestServers.Standalone();
        var player = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);

        Assert.That(player.IsHost, Is.False);
    }

    [Test]
    public void AddPlayingPlayer_WithVerifiedAndAdmin_SetsTheIdentity()
    {
        var server = TestServers.Standalone();
        var player = TestServers.AddPlayingPlayer(server, "Alice", verified: true, admin: false);

        Assert.That(player.Identity!.Key, Is.EqualTo("alice"));
        Assert.That(player.Identity.Verified, Is.True);
        Assert.That(player.Identity.Admin, Is.False);
        Assert.That(player.status, Is.EqualTo(PlayerStatus.Playing));
        Assert.That(player.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
    }

    [Test]
    public void MakeHost_GivesTheHostAnUnverifiedIdentity()
    {
        var server = TestServers.Hosted("host");
        var player = server.playerManager.OnConnected(new RecordingConnection("host"));

        server.playerManager.MakeHost(player);

        Assert.That(player.Identity!.Key, Is.EqualTo("host"));
        Assert.That(player.Identity.Verified, Is.False);
        Assert.That(player.IsAdmin, Is.True);
    }
}
