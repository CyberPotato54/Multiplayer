#pragma warning disable CS0618
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class CommandAuthorityTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    private sealed class NamedSource : INamedChatSource
    {
        public string SourceName => "control";
        public void SendMsg(string msg) { }
        public void SendRawMsg(string msg) { }
    }

    private class RecordingCommand : ChatCommand
    {
        public int ExecutionCount { get; private set; }
        public override void Execute(ChatCommandContext context) => ExecutionCount++;
    }

    private sealed class LocalCommand : RecordingCommand
    {
        public override CommandAccess Access => CommandAccess.Local;
    }

    private sealed class LegacyCommand : ChatCmdHandler
    {
        public LegacyCommand() { requiresHost = true; }
        public override void Handle(IChatSource source, string[] args) { }
    }

    [Test]
    public void Of_Cases()
    {
        var standalone = TestServers.Standalone();
        var plain = TestServers.AddPlayingPlayer(standalone, "plain");
        var admin = TestServers.AddPlayingPlayer(standalone, "admin", verified: true, admin: true);
        Assert.That(CommandAuthority.Of(new RecordingChatSource()), Is.EqualTo(CommandAccess.Local));
        Assert.That(CommandAuthority.Of(new NamedSource()), Is.EqualTo(CommandAccess.Local));
        Assert.That(CommandAuthority.Of(plain), Is.EqualTo(CommandAccess.Everyone));
        Assert.That(CommandAuthority.Of(admin), Is.EqualTo(CommandAccess.Admin));

        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");
        Assert.That(CommandAuthority.Of(host), Is.EqualTo(CommandAccess.Admin));
        Assert.That(CommandAuthority.Of(guest), Is.EqualTo(CommandAccess.Everyone));
    }

    [Test]
    public void Allows_Matrix()
    {
        var server = TestServers.Standalone();
        var admin = TestServers.AddPlayingPlayer(server, "admin", verified: true, admin: true);
        var plain = TestServers.AddPlayingPlayer(server, "plain");
        var console = new RecordingChatSource();

        foreach (var required in new[] { CommandAccess.Everyone, CommandAccess.Admin, CommandAccess.Local })
            Assert.That(CommandAuthority.Allows(required, console), Is.True, $"console {required}");

        Assert.That(CommandAuthority.Allows(CommandAccess.Everyone, admin), Is.True);
        Assert.That(CommandAuthority.Allows(CommandAccess.Admin, admin), Is.True);
        Assert.That(CommandAuthority.Allows(CommandAccess.Local, admin), Is.False);

        Assert.That(CommandAuthority.Allows(CommandAccess.Everyone, plain), Is.True);
        Assert.That(CommandAuthority.Allows(CommandAccess.Admin, plain), Is.False);
        Assert.That(CommandAuthority.Allows(CommandAccess.Local, plain), Is.False);
    }

    [Test]
    public void SourceName_Cases()
    {
        var server = TestServers.Standalone();
        var alice = TestServers.AddPlayingPlayer(server, "alice");

        Assert.That(CommandAuthority.SourceName(alice), Is.EqualTo("alice"));
        Assert.That(CommandAuthority.SourceName(new RecordingChatSource()), Is.EqualTo("console"));
        Assert.That(CommandAuthority.SourceName(new NamedSource()), Is.EqualTo("control"));
    }

    [Test]
    public void ChatCommand_Access_DefaultsToEveryone_AndToAdminWhenRequiresHost()
    {
        var server = TestServers.Standalone();
        var open = new RecordingCommand();
        var closed = new RecordingCommand();

        server.chatCmdManager.AddCommands(["a"], open, "d", "u", requiresHost: false);
        server.chatCmdManager.AddCommands(["b"], closed, "d", "u", requiresHost: true);

        Assert.That(open.Access, Is.EqualTo(CommandAccess.Everyone));
        Assert.That(closed.Access, Is.EqualTo(CommandAccess.Admin));
    }

    [Test]
    public void ChatCommand_OverridingAccess_Local_IsOnlyForTheConsole()
    {
        var server = TestServers.Standalone();
        var admin = TestServers.AddPlayingPlayer(server, "admin", verified: true, admin: true);
        var command = new LocalCommand();

        Assert.That(command.CanUse(admin), Is.False);
        Assert.That(command.CanUse(new RecordingChatSource()), Is.True);
    }

    [Test]
    public void Hosted_HostOnlyCommand_GivesTheAnswersOfToday()
    {
        var server = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(server, "host");
        var guest = TestServers.AddPlayingPlayer(server, "guest");
        var verifiedGuest = TestServers.AddPlayingPlayer(server, "vguest", verified: true, admin: true);
        var command = new RecordingCommand();
        server.chatCmdManager.AddCommands(["x"], command, "d", "u", requiresHost: true);

        Assert.That(command.CanUse(host), Is.True);
        Assert.That(command.CanUse(new RecordingChatSource()), Is.True);
        Assert.That(command.CanUse(guest), Is.False);
        Assert.That(command.CanUse(verifiedGuest), Is.False);
    }

    [Test]
    public void Standalone_HostOnlyCommand_NeedsAVerifiedAdmin()
    {
        var server = TestServers.Standalone();
        var plain = TestServers.AddPlayingPlayer(server, "plain");
        var unverified = TestServers.AddPlayingPlayer(server, "unv", verified: false, admin: true);
        var admin = TestServers.AddPlayingPlayer(server, "admin", verified: true, admin: true);
        var command = new RecordingCommand();
        server.chatCmdManager.AddCommands(["x"], command, "d", "u", requiresHost: true);

        Assert.That(command.CanUse(plain), Is.False);
        Assert.That(command.CanUse(unverified), Is.False);
        Assert.That(command.CanUse(admin), Is.True);
        Assert.That(command.CanUse(new RecordingChatSource()), Is.True);
    }

    [Test]
    public void LegacyHandler_RequiresHost_UsesTheSameFunction()
    {
        var server = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(server, "host");
        var guest = TestServers.AddPlayingPlayer(server, "guest");
        var verifiedGuest = TestServers.AddPlayingPlayer(server, "vguest", verified: true, admin: true);
        var handler = new LegacyCommand();

        Assert.That(handler.Access, Is.EqualTo(CommandAccess.Admin));
        Assert.That(handler.CanUse(host), Is.True);
        Assert.That(handler.CanUse(new RecordingChatSource()), Is.True);
        Assert.That(handler.CanUse(guest), Is.False);
        Assert.That(handler.CanUse(verifiedGuest), Is.False);
    }

    [Test]
    public void ReplacedNames_RecordsATakeover()
    {
        var server = TestServers.Standalone();
        server.chatCmdManager.AddCommand("x", new RecordingCommand());
        server.chatCmdManager.AddCommand("x", new RecordingCommand());

        Assert.That(server.chatCmdManager.ReplacedNames, Is.EqualTo(new[] { "x" }));
    }

    [Test]
    public void SameCommandUnderTwoNames_IsNoReplacement()
    {
        var server = TestServers.Standalone();
        var command = new RecordingCommand();
        server.chatCmdManager.AddCommand("x", command);
        server.chatCmdManager.AddCommand("y", command);
        server.chatCmdManager.AddCommand("x", command);

        Assert.That(server.chatCmdManager.ReplacedNames, Is.Empty);
    }

    [Test]
    public void EveryBuiltInName_IsRegisteredOnce()
    {
        Assert.That(TestServers.Hosted("h").chatCmdManager.ReplacedNames, Is.Empty);
        Assert.That(TestServers.Standalone().chatCmdManager.ReplacedNames, Is.Empty);
    }
}
