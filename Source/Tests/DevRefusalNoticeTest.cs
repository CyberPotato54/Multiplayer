using Multiplayer.Common;

namespace Tests;

/// <summary>
/// Upstream #1004: a refused dev-mode command tells the player why, as one chat line per player and reason. The line goes
/// to the refused player only, over the existing chat packet.
/// </summary>
[TestFixture]
public class DevRefusalNoticeTest
{
    private const int DebugOnlyCmd = 7;
    private const int HostOnlyCmd = 5;

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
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

    private static void SendDebugTools(MultiplayerServer server, ServerPlayer player) =>
        server.commands.Send(CommandType.DebugTools, 0, ScheduledCommand.Global, new byte[] { 1 },
            sourcePlayer: player);

    private static IReadOnlyList<string> Chat(ServerPlayer player) => AccountTestPlayers.Conn(player).ChatMessages;

    [Test]
    public void DevModeOff_RefusesADebugToolsCommand_AndSaysSo()
    {
        var server = Prepare(TestServers.Standalone());
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);

        SendDebugTools(server, p);

        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(Chat(p), Is.EqualTo(new[] { LagTexts.DevModeDisabled }));
    }

    [Test]
    public void DevModeOff_RefusesADebugOnlySyncCommand_AndSaysSo()
    {
        var server = Prepare(TestServers.Standalone());
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);

        SendSync(server, p, DebugOnlyCmd);

        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(Chat(p), Is.EqualTo(new[] { LagTexts.DevModeDisabled }));
    }

    [Test]
    public void ASecondRefusal_ForTheSameReason_SaysNothingMore()
    {
        var server = Prepare(TestServers.Standalone());
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);

        SendDebugTools(server, p);
        SendDebugTools(server, p);
        SendSync(server, p, DebugOnlyCmd);

        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(Chat(p), Has.Count.EqualTo(1));
    }

    [Test]
    public void HostOnlyScope_AnOrdinaryPlayer_IsToldOnlyAnAdminMay()
    {
        var server = Prepare(TestServers.Standalone(), debugHostOnly: true);
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);

        SendDebugTools(server, p);

        Assert.That(server.commands.SentCmds, Is.EqualTo(0));
        Assert.That(Chat(p), Is.EqualTo(new[] { LagTexts.DevModeHostOnly }));
    }

    [Test]
    public void HostOnlyScope_AnAdmin_IsSent_AndToldNothing()
    {
        var server = Prepare(TestServers.Standalone(), debugHostOnly: true);
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: true);

        SendDebugTools(server, p);

        Assert.That(server.commands.SentCmds, Is.EqualTo(1));
        Assert.That(Chat(p), Is.Empty);
    }

    [Test]
    public void ChangingTheReason_GivesANewLine()
    {
        var server = Prepare(TestServers.Standalone());
        var p = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);

        SendDebugTools(server, p);
        server.settings.debugMode = true;
        server.settings.devModeScope = DevModeScope.HostOnly;
        SendDebugTools(server, p);
        SendDebugTools(server, p);

        Assert.That(Chat(p), Is.EqualTo(new[] { LagTexts.DevModeDisabled, LagTexts.DevModeHostOnly }));
    }

    [Test]
    public void TheNotice_GoesToTheRefusedPlayerOnly()
    {
        var server = Prepare(TestServers.Standalone());
        var refused = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);
        var other = AccountTestPlayers.AddPlaying(server, "erin", verified: true, admin: false);

        SendDebugTools(server, refused);

        Assert.That(Chat(refused), Has.Count.EqualTo(1));
        Assert.That(Chat(other), Is.Empty);
    }

    [Test]
    public void EachPlayer_IsToldOnce_ForTheirOwnRefusal()
    {
        var server = Prepare(TestServers.Standalone());
        var a = AccountTestPlayers.AddPlaying(server, "dylan", verified: true, admin: false);
        var b = AccountTestPlayers.AddPlaying(server, "erin", verified: true, admin: false);

        SendDebugTools(server, a);
        SendDebugTools(server, b);

        Assert.That(Chat(a), Is.EqualTo(new[] { LagTexts.DevModeDisabled }));
        Assert.That(Chat(b), Is.EqualTo(new[] { LagTexts.DevModeDisabled }));
    }

    [Test]
    public void TheTexts_FollowTheTextStyle()
    {
        foreach (var text in new[] { LagTexts.DevModeDisabled, LagTexts.DevModeHostOnly })
        {
            Assert.That(text, Does.Not.Contain("—"));
            Assert.That(text, Does.Not.Match(@"\bnot\b.*\bbut\b"));
        }
    }
}
