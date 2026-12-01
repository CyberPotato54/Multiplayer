using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>player invite (Q7): a one-time enrolment code, made from the control channel only.</summary>
[TestFixture]
public class PlayerInviteCommandTest
{
    private const string ServerPassword = "server-password-123";
    private const string AlicePassword = "alice-password-0000";
    private const string NewPassword = "a brand new phrase";

    private static readonly Regex CodeShape = new("^[A-Z2-7]{26}$");
    private static readonly Regex CodeRun = new("[A-Z2-7]{26}");

    // A chat source that is not private: what the container console is (its replies reach docker logs).
    private sealed class OpenSource : IChatSource
    {
        public readonly List<string> Messages = [];
        public void SendMsg(string msg) => Messages.Add(msg);
        public void SendRawMsg(string msg) => Messages.Add(msg);
    }

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private AccountRegistry registry = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
        console = new PrivateRecordingChatSource();
        Build("[identity]\naccounts = true");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Build(string settingsText)
    {
        server = TestServers.Standalone(dir.Path);
        server.standaloneSettings = SettingsFile.Read(settingsText).Tables;
        server.UtcNow = () => new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        events = new EventRecorder(server);
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
        [
            new Account("alice", "Alice", TestLogin.Verifier(AlicePassword).Format(), "2026-11-01", Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
            new Account("dylan", "Dylan", TestLogin.Verifier("dylan-password-0000").Format(), "2026-11-20", Admin: true,
                Created: "2026-11-01"),
            new Account("mallory", "Mallory", Banned: true, BanReason: "griefing", Created: "2026-11-01"),
        ]));
        registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
        info.Clear();
        error.Clear();
    }

    private string InvitesPath => registry.Invites.FilePath;

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private static IReadOnlyList<string> Said(ServerPlayer player) => AccountTestPlayers.Conn(player).ChatMessages;

    private string CodeOf(PrivateRecordingChatSource source) => source.Messages[1];

    // True when the text holds the code or any run of 8 or more of its characters.
    private static bool HoldsPartOf(string text, string code)
    {
        for (var length = 8; length <= code.Length; length++)
            for (var start = 0; start + length <= code.Length; start++)
                if (text.Contains(code.Substring(start, length), StringComparison.Ordinal))
                    return true;
        return false;
    }

    private void AssertNothingMade(string? newName = null)
    {
        Assert.That(File.Exists(InvitesPath), Is.False, "no invites.toml was written");
        Assert.That(registry.Invites.Count, Is.EqualTo(0));
        if (newName != null) Assert.That(registry.Find(newName), Is.Null, "no account was added");
        Assert.That(events.Kinds, Does.Not.Contain("account.invited"));
    }

    [Test]
    public void Invite_FromTheControlChannel_MakesAnInviteAndPrintsTheCodeOnce()
    {
        Run(console, "player invite bob");

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Has.Count.EqualTo(3));
        Assert.That(console.Messages[0], Is.EqualTo("Invite for Bob. It is valid until 2026-11-21 12:00 UTC and works once."));
        var code = CodeOf(console);
        Assert.That(CodeShape.IsMatch(code), Is.True);
        Assert.That(console.Messages[2], Does.StartWith("Send the code to Bob alone."));
        Assert.That(console.Messages.Count(m => m.Contains(code)), Is.EqualTo(1), "the code is in one line only");

        Assert.That(File.ReadAllText(InvitesPath), Does.Not.Contain(code));
        var verifier = registry.Invites.FindLive("bob")!;
        Assert.That(verifier, Is.Not.Null);
        Assert.That(verifier.Matches(TestLogin.Hasher.SaltedPassword(code, verifier.Salt, verifier.Iterations)), Is.True);
    }

    [Test]
    public void Invite_ForANewName_AddsTheAccount_WithoutAPassword()
    {
        Run(console, "player invite zed 2");

        Assert.That(console.Failures, Is.Empty);
        var zed = registry.Find("zed")!;
        Assert.That(zed.Hash, Is.Null);
        Assert.That(zed.Admin, Is.False);
        Assert.That(console.Messages[0], Is.EqualTo("Invite for zed. It is valid until 2026-11-20 14:00 UTC and works once."));
        Assert.That(registry.Invites.FindLive("zed"), Is.Not.Null);
    }

    [Test]
    public void Invite_DefaultHours_Is24()
    {
        Run(console, "player invite bob");
        Assert.That(registry.Invites.ExpiresOf("bob"), Is.EqualTo(new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Invite_168Hours_IsAllowed()
    {
        Run(console, "player invite bob 168");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(registry.Invites.ExpiresOf("bob"), Is.EqualTo(new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc)));
        Run(console, "player invite alice_x 1");
        Assert.That(registry.Invites.ExpiresOf("alice_x"), Is.EqualTo(new DateTime(2026, 11, 20, 13, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Invite_FromTheContainerConsole_IsRefused()
    {
        var open = new OpenSource();

        Run(open, "player invite zed");
        Run(open, "player invite bob 3");

        Assert.That(open.Messages, Is.EqualTo(new[] { PlayerInviteCommand.ControlOnly, PlayerInviteCommand.ControlOnly }));
        Assert.That(open.Messages.Any(m => CodeRun.IsMatch(m)), Is.False);
        AssertNothingMade("zed");
    }

    [Test]
    public void Invite_FromAnAdminInTheGame_IsRefused()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);

        Run(dylan, "player invite zed");
        Run(dylan, "player invite bob");

        Assert.That(Said(dylan), Is.EqualTo(new[] { PlayerInviteCommand.ControlOnly, PlayerInviteCommand.ControlOnly }));
        AssertNothingMade("zed");
    }

    [Test]
    public void Invite_FromAPlayerWhoIsNoAdmin_IsRefusedByTheCommandItself()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");

        Run(alice, "player invite zed");

        Assert.That(Said(alice), Is.EqualTo(new[] { "No permission" }));
        AssertNothingMade("zed");
    }

    [TestCase("b-b")]
    [TestCase("ab")]
    public void Invite_BadName(string name)
    {
        Run(console, "player invite " + name);
        Assert.That(console.Failures, Is.EqualTo(new[] { AccountCommandReplies.BadName }));
        AssertNothingMade();
    }

    [TestCase("0")]
    [TestCase("169")]
    [TestCase("-1")]
    [TestCase("abc")]
    [TestCase("1.5")]
    [TestCase("1e1")]
    [TestCase("+5")]
    [TestCase("0024")]
    [TestCase("99999999999")]
    public void Invite_BadHours(string hours)
    {
        Run(console, "player invite zed " + hours);
        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.BadHours }), hours);
        AssertNothingMade("zed");
    }

    [Test]
    public void Invite_BadHours_EmptyString()
    {
        new PlayerCommand().Execute(new ChatCommandContext(console, "player", new[] { "invite", "zed", "" }));
        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.BadHours }));
        AssertNothingMade("zed");
    }

    [Test]
    public void Invite_ForAnAccountWithAPassword()
    {
        Run(console, "player invite alice");
        Assert.That(console.Failures,
            Is.EqualTo(new[] { "Alice has a password already. Run player reset Alice first, then invite again." }));
        AssertNothingMade();
    }

    [Test]
    public void Invite_ForABannedName()
    {
        Run(console, "player invite mallory");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Mallory is banned. Run unban first." }));
        AssertNothingMade();
    }

    [Test]
    public void Invite_AtTheAccountLimit()
    {
        Build("[identity]\naccounts = true\nmaxAccounts = 1");
        Run(console, "player invite carol");
        Assert.That(console.Failures, Is.EqualTo(new[] { "No free account (1)." }));
        AssertNothingMade("carol");
    }

    [Test]
    public void Invite_WhenTheBookIsFull()
    {
        for (var i = 0; i < 64; i++)
            Assert.That(registry.Invites.Create("user" + i.ToString("D3"), "user", 24, "test", out _, out _),
                Is.EqualTo(InviteStatus.Created));
        var before = File.ReadAllBytes(InvitesPath);

        Run(console, "player invite zed");

        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.InvitesFull }));
        Assert.That(registry.Find("zed"), Is.Null, "no account was added");
        Assert.That(File.ReadAllBytes(InvitesPath), Is.EqualTo(before));
    }

    [Test]
    public void Invite_WithAnInvalidFile()
    {
        File.WriteAllText(InvitesPath, "version = 2\n");
        var before = File.ReadAllBytes(InvitesPath);
        Assert.That(registry.Invites.LoadAtStart(), Is.Not.Null);

        Run(console, "player invite zed");
        Run(console, "player invite bob");

        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.FileInvalid, PlayerInviteCommand.FileInvalid }));
        Assert.That(File.ReadAllBytes(InvitesPath), Is.EqualTo(before));
        Assert.That(registry.Find("zed"), Is.Null, "no account was added");
    }

    [Test]
    public void Invite_WhenTheWriteFails()
    {
        Directory.CreateDirectory(InvitesPath);

        Run(console, "player invite bob");

        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.NotSaved }));
        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(console.Messages.Any(m => CodeRun.IsMatch(m)), Is.False, "no code was printed");
    }

    [Test]
    public void Invite_WithAccountsOff()
    {
        server.accounts = null;
        Run(console, "player invite bob");
        Assert.That(console.Failures, Is.EqualTo(new[] { AccountCommandReplies.AccountsOff }));
    }

    [Test]
    public void Invite_WrongArgumentCount()
    {
        Run(console, "player invite");
        Run(console, "player invite a b c");
        var usage = "Usage: " + PlayerInviteCommand.Usage;
        Assert.That(console.Failures, Is.EqualTo(new[] { usage, usage }));
        AssertNothingMade();
    }

    [Test]
    public void Invite_Again_ReplacesTheEarlierCode()
    {
        Run(console, "player invite bob");
        var first = CodeOf(console);
        var firstVerifier = registry.Invites.FindLive("bob")!;
        var second = new PrivateRecordingChatSource();

        Run(second, "player invite bob");

        Assert.That(second.Messages, Has.Count.EqualTo(4));
        Assert.That(second.Messages[3], Is.EqualTo("The earlier code for Bob no longer works."));
        Assert.That(CodeOf(second), Is.Not.EqualTo(first));
        Assert.That(registry.Invites.IsLive("bob", firstVerifier), Is.False);
        Assert.That(registry.Invites.Count, Is.EqualTo(1));
    }

    [Test]
    public void Cancel_FromAnAdmin_Works_AndShowsNoSecret()
    {
        Run(console, "player invite bob");
        var code = CodeOf(console);
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);

        Run(dylan, "player invite bob cancel");

        Assert.That(Said(dylan), Is.EqualTo(new[] { "Cancelled the invite for Bob." }));
        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(File.ReadAllText(InvitesPath), Does.Not.Contain("[invites.bob]"));
        Assert.That(info, Does.Contain("Invite cancelled for Bob, by Dylan."));
        Assert.That(Said(dylan).Any(m => HoldsPartOf(m, code)), Is.False);
    }

    [Test]
    public void Cancel_OfNoInvite_SaysSo()
    {
        Run(console, "player invite bob cancel");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Bob has no live invite." }));
        Assert.That(File.Exists(InvitesPath), Is.False);
    }

    [Test]
    public void PlayerList_ShowsAPendingInvite_WithoutTheCode()
    {
        Run(console, "player invite bob");
        var code = CodeOf(console);
        var list = new PrivateRecordingChatSource();

        Run(list, "player list");

        Assert.That(list.Messages, Does.Contain("- Bob: no password yet, invite until 2026-11-21 12:00 UTC"));
        Assert.That(CodeRun.IsMatch(string.Join("\n", list.Messages)), Is.False);
        Assert.That(list.Messages.Any(m => HoldsPartOf(m, code)), Is.False);
    }

    [Test]
    public void NoCodeReachesALogLineAnEventOrTheFile()
    {
        Run(console, "player invite bob");
        Run(console, "player invite zed 5");
        Run(console, "player invite bob cancel");
        Run(console, "player invite bob");
        var codes = new[] { console.Messages[1], console.Messages[4], console.Messages[8] };
        Run(console, "player list");
        Assert.That(codes.All(c => CodeShape.IsMatch(c)), Is.True);

        var texts = info.Concat(error).Concat(events.Events.Select(e => e.Text)).Concat(events.Kinds).ToList();
        texts.Add(File.ReadAllText(InvitesPath));
        texts.Add(File.ReadAllText(dir.File("players.toml")));
        Assert.That(texts, Has.Count.GreaterThan(5));
        foreach (var text in texts)
            foreach (var code in codes)
                Assert.That(HoldsPartOf(text, code), Is.False, text);
        Assert.That(events.Events.Count(e => e.Kind == "account.invited"), Is.EqualTo(3));
    }

    [Test]
    public void TheRefusedSourceIsNeverGivenTheCode()
    {
        var open = new OpenSource();
        Run(open, "player invite bob");
        Run(open, "player invite bob 1");

        Assert.That(open.Messages.Any(m => CodeRun.IsMatch(m)), Is.False);
        Assert.That(info.Any(l => CodeRun.IsMatch(l)), Is.False);
        Assert.That(registry.Invites.Count, Is.EqualTo(0));
    }

    [Test]
    public void RemovingTheAccount_DropsTheInvite()
    {
        Run(console, "player invite bob");
        Assert.That(registry.Invites.FindLive("bob"), Is.Not.Null);

        Run(console, "player remove bob");

        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(File.ReadAllText(InvitesPath), Does.Not.Contain("[invites.bob]"));
    }

    [Test]
    public void EndToEnd_TheFriendEnrolsOnce()
    {
        registry.Logins.NewIterations = TestLogin.Iterations;
        var serverVerifier = TestLogin.Verifier(ServerPassword, Enumerable.Repeat((byte)9, PasswordHash.SaltBytes).ToArray());
        Run(console, "player invite bob");
        var code = CodeOf(console);

        LoginDecision Enrol(string typed)
        {
            var exchange = TestLogin.Exchange("bob", LoginIntent.SetPassword, LoginMode.Accounts, typed, NewPassword);
            var round = registry.Logins.Start("bob", LoginIntent.SetPassword, exchange.Start.clientNonce, serverVerifier,
                out var refusal);
            if (round == null) return refusal!;
            return registry.Logins.Decide(round, exchange.Answer(round.Challenge) ?? new ClientLoginProofPacket(), false);
        }

        var first = Enrol(code);

        Assert.That(first.Accepted, Is.True);
        Assert.That(registry.Find("bob")!.Hash, Is.Not.Null);
        Assert.That(registry.Find("bob")!.Admin, Is.False);
        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(File.ReadAllText(InvitesPath), Does.Not.Contain("[invites.bob]"));
        Assert.That(info, Does.Contain("Invite used: Bob."));

        var again = Enrol(code);
        Assert.That(again.Accepted, Is.False);
        Assert.That(again.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));

        var list = new PrivateRecordingChatSource();
        Run(list, "player list");
        Assert.That(list.Messages.Any(m => m.Contains("invite until")), Is.False);
        Assert.That(info.Concat(error).Any(l => HoldsPartOf(l, code)), Is.False);
    }

    [Test]
    public void Cancel_WithAnInvalidFile_SaysTheFileIsInvalid_AndNamesTheKind()
    {
        File.WriteAllText(InvitesPath, "version = 2\n[invites.bob]\nsecretvalue = \"hidden-value-1\"\n");
        var before = File.ReadAllBytes(InvitesPath);
        Assert.That(registry.Invites.LoadAtStart(), Is.Not.Null);
        error.Clear();

        Run(console, "player invite bob cancel");

        Assert.That(console.Messages.Any(m => m.Contains("no live invite")), Is.False, "not the plain answer of no invite");
        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(console.Failures[0], Does.StartWith("The invites file could not be read or is invalid (invites.toml"));
        Assert.That(console.Failures[0], Does.Not.Contain("hidden-value-1"));
        Assert.That(console.Failures[0], Does.Not.Contain(dir.Path));
        Assert.That(File.ReadAllBytes(InvitesPath), Is.EqualTo(before));
        Assert.That(error, Is.Empty, "the failure was logged once, at the read");
    }

    [Test]
    public void Cancel_WithAnUnreadableFile_SaysTheFileCannotBeRead()
    {
        MakeUnreadable();
        Assert.That(registry.Invites.LoadAtStart(), Is.Not.Null);
        error.Clear();

        Run(console, "player invite bob cancel");

        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(console.Failures[0], Does.Contain("could not be read or is invalid (invites.toml: unreadable)"));
        Assert.That(console.Failures[0], Does.Not.Contain(dir.Path));
        Run(console, "player invite bob cancel");
        Assert.That(error.Count(l => l.Contains("invites.toml is invalid")), Is.EqualTo(0), "logged once, at the first read");
    }

    // A file that exists and cannot be read. Linux only, and not as root, who reads it anyway.
    private void MakeUnreadable()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("the mode of a file is set on Linux in this test");
        File.WriteAllText(InvitesPath, "version = 1\n");
        File.SetUnixFileMode(InvitesPath, UnixFileMode.None);
        try { File.ReadAllBytes(InvitesPath); Assert.Ignore("this user reads a file of mode 000"); }
        catch (UnauthorizedAccessException) { }
    }

    [Test]
    public void PlayerList_WithAnInvalidInvitesFile_SaysSo()
    {
        File.WriteAllText(InvitesPath, "version = 2\n");
        Assert.That(registry.Invites.LoadAtStart(), Is.Not.Null);

        Run(console, "player list");

        Assert.That(console.Messages.Any(m => m.StartsWith("The invites file could not be read or is invalid (invites.toml")),
            Is.True);
    }
}
