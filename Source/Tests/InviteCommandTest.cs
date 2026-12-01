using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class InviteCommandTest
{
    private const string FakePassword = "not-a-real-password-91827";
    private const string FakeVerifier = "not-a-real-verifier-55731";

    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;
    private List<string> info = null!;
    private List<string> error = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        console = new PrivateRecordingChatSource();
        server = TestServers.Standalone();
        server.settings.password = FakePassword;
        server.settings.passwordVerifier = FakeVerifier;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Configure(string toml) => server.standaloneSettings = SettingsFile.Read(toml).Tables;

    private static string Expected(string address, int port) =>
        InviteTexts.ChatPrefix + InviteLine.Encode(new InviteData(address, port, MpVersion.Version, ForkIds.WorkshopItemId));

    [Test]
    public void Invite_RepliesWithTheLineAndTheHelp()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org\"");

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages, Is.EqualTo(new[] { Expected("play.example.org", 30502), InviteTexts.SendHelp }));
        var line = console.Messages[0].Substring(InviteTexts.ChatPrefix.Length);
        Assert.That(InviteLine.TryDecode(line, out var data, out _), Is.True);
        Assert.That(data, Is.EqualTo(new InviteData("play.example.org", 30502, MpVersion.Version, ForkIds.WorkshopItemId)));
        Assert.That(console.Failures, Is.Empty);
    }

    [Test]
    public void Invite_UsesThePortOfThePublicAddress()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org:30503\"");

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages[0], Is.EqualTo(Expected("play.example.org", 30503)));
    }

    [Test]
    public void Invite_AnIPv6PublicAddress_IsEncodedWithoutBrackets()
    {
        Configure("[onboarding]\npublicAddress = \"[2001:db8::1]:30504\"");

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages[0], Is.EqualTo(Expected("2001:db8::1", 30504)));
    }

    [Test]
    public void Invite_UsesThePortOfDirectAddress_WhenThePublicAddressHasNone()
    {
        Configure("[onboarding]\npublicAddress = \"203.0.113.10\"");
        server.settings.directAddress = "0.0.0.0:30777";

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages[0], Is.EqualTo(Expected("203.0.113.10", 30777)));
    }

    [Test]
    public void Invite_UsesThePortOfTheFirstDirectAddress()
    {
        Configure("[onboarding]\npublicAddress = \"203.0.113.10\"");
        server.settings.directAddress = "0.0.0.0:30888&[::]:30999";

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages[0], Is.EqualTo(Expected("203.0.113.10", 30888)));
    }

    [Test]
    public void Invite_WithNoPublicAddress_FailsWithTheText()
    {
        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages, Is.EqualTo(new[] { InviteTexts.NoPublicAddress }));
        Assert.That(console.Failures, Is.EqualTo(new[] { InviteTexts.NoPublicAddress }));
        Assert.That(console.Messages, Has.None.StartsWith(InviteTexts.ChatPrefix));
    }

    [Test]
    public void Invite_WithAnEmptyPublicAddress_FailsWithTheText()
    {
        Configure("[onboarding]\npublicAddress = \"\"");

        server.HandleChatCommand(console, "invite");

        Assert.That(console.Failures, Is.EqualTo(new[] { InviteTexts.NoPublicAddress }));
    }

    [Test]
    public void Invite_InAHostedGame_IsNotAvailable()
    {
        var hosted = TestServers.Hosted("Host");
        var command = new InviteCommand();

        Assert.That(command.CanUse(console), Is.False);
        hosted.HandleChatCommand(console, "invite");

        Assert.That(console.Messages, Has.None.StartsWith(InviteTexts.ChatPrefix));
        Assert.That(console.Messages, Has.Count.EqualTo(1));
    }

    [Test]
    public void Invite_IsOpenToAPlayer_AndRepliesOnlyToThem()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org\"");
        var asker = AccountTestPlayers.AddPlaying(server, "Alice", admin: false);
        var other = AccountTestPlayers.AddPlaying(server, "Bobby", admin: false);

        server.HandleChatCommand(asker, "invite");

        var said = AccountTestPlayers.Conn(asker).ChatMessages;
        Assert.That(said, Is.EqualTo(new[] { Expected("play.example.org", 30502), InviteTexts.SendHelp }));
        Assert.That(AccountTestPlayers.Conn(other).ChatMessages, Is.Empty);
    }

    [Test]
    public void Invite_RaisesNoRunEvent_ForAPlayer()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org\"");
        var events = new EventRecorder(server);
        var asker = AccountTestPlayers.AddPlaying(server, "Alice", admin: false);

        server.HandleChatCommand(asker, "invite");

        Assert.That(events.Events.Any(e => e.Kind == "command.run"), Is.False);
    }

    [Test]
    public void TheReplyHoldsNoSecret()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org\"");

        server.HandleChatCommand(console, "invite");

        var all = string.Join("\n", console.Messages.Concat(info).Concat(error));
        Assert.That(all, Does.Not.Contain(FakePassword));
        Assert.That(all, Does.Not.Contain(FakeVerifier));
        Assert.That(all.ToLowerInvariant(), Does.Not.Contain("password"));
    }

    [Test]
    public void AReload_ChangesThePublicAddress()
    {
        Configure("[onboarding]\npublicAddress = \"play.example.org\"");
        server.HandleChatCommand(console, "invite");
        Assert.That(console.Messages[0], Is.EqualTo(Expected("play.example.org", 30502)));

        OpsToml.Apply(server, "[onboarding]\npublicAddress = \"203.0.113.10:30600\"\n");
        console.Messages.Clear();
        server.HandleChatCommand(console, "invite");

        Assert.That(console.Messages[0], Is.EqualTo(Expected("203.0.113.10", 30600)));
    }

    [Test]
    public void TheCommand_NeverDetectsTheMachinesAddress()
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "About", "About.xml")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        var text = File.ReadAllText(Path.Combine(dir, "Source", "Common", "ChatCommands", "BuiltIn", "InviteCommand.cs"));

        Assert.That(text, Does.Not.Contain("GetLocalIpAddress").And.Not.Contain("LocalEndPoint")
            .And.Not.Contain("WebClient").And.Not.Contain("HttpClient").And.Not.Contain("Dns."));
    }

    [Test]
    public void ARealReload_WithABadPublicAddress_IsRefused_AndKeepsThePreviousLine()
    {
        var oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        using var dir = new TempDataDir();
        try
        {
            var settingsPath = dir.File("settings.toml");
            File.WriteAllText(settingsPath, "lan = false\n[onboarding]\npublicAddress = \"play.example.org\"\n");
            server = TestServers.Standalone(dir.Path);
            server.loginSecret = LoginSecret.CreateRandom();
            var read = SettingsFile.Read(File.ReadAllText(settingsPath));
            Assert.That(read.Problem, Is.Null);
            server.settings = read.Flat;
            server.standaloneSettings = read.Tables;
            server.settingsReloader = new SettingsReloader(server, dir.Path, TestLogin.Hasher);

            File.WriteAllText(settingsPath, "lan = false\n[onboarding]\npublicAddress = \"bad value\"\n");
            server.HandleChatCommand(console, "reload");
            Assert.That(string.Join("\n", console.Messages), Does.Contain("onboarding.publicAddress").And.Contain("value not allowed"));
            Assert.That(string.Join("\n", console.Messages), Does.Not.Contain("bad value"));
            console.Messages.Clear();
            server.HandleChatCommand(console, "invite");
            Assert.That(console.Messages[0], Is.EqualTo(Expected("play.example.org", 30502)));

            File.WriteAllText(settingsPath, "lan = false\n[onboarding]\npublicAddress = \"203.0.113.10:30600\"\n");
            console.Messages.Clear();
            server.HandleChatCommand(console, "reload");
            console.Messages.Clear();
            server.HandleChatCommand(console, "invite");
            Assert.That(console.Messages[0], Is.EqualTo(Expected("203.0.113.10", 30600)));
        }
        finally
        {
            AtomicFile.RestrictToOwner = oldRestrict;
        }
    }
}
