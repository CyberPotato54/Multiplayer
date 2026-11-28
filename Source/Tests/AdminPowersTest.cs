using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class AdminPowersTest
{
    private const int DebugOnlyCmd = 7;
    private const int HostOnlyCmd = 5;

    private TempDataDir? dir;

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir?.Dispose();
        dir = null;
    }

    private AccountRegistry RegistryWith(MultiplayerServer server, bool dylanAdmin)
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
            [new Account("dylan", "Dylan", PasswordHash.Create("dylan-password-0000", 50000), "2026-11-01",
                Admin: dylanAdmin)]));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        return registry;
    }

    [Test]
    public void GrantWhileOnline_AppliesToTheNextCommand_AndSendsNoCommand()
    {
        var server = Prepare(TestServers.Standalone());
        var registry = RegistryWith(server, dylanAdmin: false);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: false);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(0));

        var sentBefore = server.commands.SentCmds;
        Assert.That(registry.SetAdmin("dylan", true, "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(server.commands.SentCmds, Is.EqualTo(sentBefore));
        Assert.That(p.Identity!.Admin, Is.True);

        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(sentBefore + 1));
    }

    [Test]
    public void RevokeWhileOnline_AppliesAtOnce()
    {
        var server = Prepare(TestServers.Standalone());
        var registry = RegistryWith(server, dylanAdmin: true);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: true);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(1));

        Assert.That(registry.SetAdmin("dylan", false, "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(p.IsAdmin, Is.False);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
    }

    private static MultiplayerServer Prepare(MultiplayerServer server, bool debugHostOnly = false)
    {
        server.StartInitData().SetResult(new ServerInitData([], false, "1.6", [DebugOnlyCmd], [HostOnlyCmd],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), []));
        if (debugHostOnly)
        {
            server.settings.debugMode = true;
            server.settings.devModeScope = DevModeScope.HostOnly;
        }
        return server;
    }

    private static void SendSync(MultiplayerServer server, ServerPlayer player, int id) =>
        server.commands.Send(CommandType.Sync, 0, ScheduledCommand.Global, BitConverter.GetBytes(id),
            sourcePlayer: player);

    [Test]
    public void Admin_HostOnlySyncCommand_IsSent()
    {
        var server = Prepare(TestServers.Standalone());
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: true);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
    }

    [Test]
    public void Player_HostOnlySyncCommand_IsDropped()
    {
        var server = Prepare(TestServers.Standalone());
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: false);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
    }

    [Test]
    public void UnverifiedAdminFlag_GivesNothing()
    {
        var server = Prepare(TestServers.Standalone(), true);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: false, admin: true);
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(server.commands.CanUseDevMode(p), Is.False);
        Assert.That(PlayerCommandUtility.GetRole(p), Is.EqualTo("player"));
    }

    [Test]
    public void Admin_CanUseDevMode_UnderHostOnly()
    {
        var server = Prepare(TestServers.Standalone(), true);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: true);
        Assert.That(server.commands.CanUseDevMode(p), Is.True);
    }

    [Test]
    public void Player_CannotUseDevMode_UnderHostOnly()
    {
        var server = Prepare(TestServers.Standalone(), true);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: false);
        Assert.That(server.commands.CanUseDevMode(p), Is.False);
    }

    [Test]
    public void Admin_DebugOnlySyncCommand_IsSent()
    {
        var server = Prepare(TestServers.Standalone(), true);
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: true);
        SendSync(server, p, DebugOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
    }

    [TestCase(true, "admin")]
    [TestCase(false, "player")]
    public void RoleText(bool admin, string role)
    {
        var server = Prepare(TestServers.Standalone());
        var p = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: admin);
        Assert.That(PlayerCommandUtility.GetRole(p), Is.EqualTo(role));
    }

    [Test]
    public void Hosted_HostPassesAllThreeSites()
    {
        var server = Prepare(TestServers.Hosted("host"), true);
        var p = TestServers.AddPlayingPlayer(server, "host");
        SendSync(server, p, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
        Assert.That(server.commands.CanUseDevMode(p), Is.True);
        Assert.That(PlayerCommandUtility.GetRole(p), Is.EqualTo("host"));
    }

    [Test]
    public void Hosted_GuestPassesNone()
    {
        var server = Prepare(TestServers.Hosted("host"), true);
        TestServers.AddPlayingPlayer(server, "host");
        var g = TestServers.AddPlayingPlayer(server, "guest");
        SendSync(server, g, HostOnlyCmd);
        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(server.commands.CanUseDevMode(g), Is.False);
        Assert.That(PlayerCommandUtility.GetRole(g), Is.EqualTo("player"));
    }
}
