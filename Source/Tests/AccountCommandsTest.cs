using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class AccountCommandsTest
{
    private const string ServerPassword = "invite-password-123";
    private const string AlicePassword = "alice-password-0000";

    private sealed class FastHasher : ICredentialHasher
    {
        public string Create(string password) => PasswordHash.Create(password, 50000);
        public bool Verify(string password, string hash) => Pbkdf2Hasher.Instance.Verify(password, hash);
        public void Spend(int iterations) => Pbkdf2Hasher.Instance.Spend(iterations);
    }

    private TempDataDir dir = null!;
    private string path = null!;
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
        path = dir.File("players.toml");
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
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("alice", "Alice", PasswordHash.Create(AlicePassword, 50000), "2026-11-01", Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
            new Account("dylan", "Dylan", PasswordHash.Create("dylan-password-0000", 50000), "2026-11-20", Admin: true,
                Created: "2026-11-01"),
            new Account("mallory", "Mallory", Banned: true, BanReason: "griefing", Created: "2026-11-01"),
        ]));
        registry = new AccountRegistry(server, dir.Path, new FastHasher());
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
        info.Clear();
        error.Clear();
    }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private string Last() => console.Messages[^1];

    private Account Find(string key) => registry.Find(key)!;

    private static IReadOnlyList<string> Said(ServerPlayer player) => AccountTestPlayers.Conn(player).ChatMessages;

    private static string? Closed(ServerPlayer player) => AccountTestPlayers.Conn(player).CloseText;

    [Test]
    public void PlayerList_ShowsEachKindOfAccount()
    {
        AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Run(console, "player list");
        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "Accounts (4 of 32):", "- Alice", "- Bob: no password yet", "- Dylan: admin, online",
            "- Mallory: banned (griefing)"
        }));
    }

    [Test]
    public void PlayerUnlock_ClearsTheLock()
    {
        for (var i = 0; i < 5; i++) registry.Logins.Decide("alice", "wrong-password-" + i, ServerPassword, false);
        Assert.That(registry.Logins.Decide("alice", AlicePassword, ServerPassword, false).Accepted, Is.False);

        Run(console, "player unlock alice");

        Assert.That(Last(), Is.EqualTo("Unlocked Alice."));
        Assert.That(info, Does.Contain("Login unlocked: Alice, by console."));
        Assert.That(events.Events.Any(e => e.Kind == "account.unlocked" && e.Text == "Login unlocked: Alice."), Is.True);
        Assert.That(registry.Logins.Decide("alice", AlicePassword, ServerPassword, false).Accepted, Is.True);
    }

    [Test]
    public void PlayerUnlock_OfAnUnknownName_RepliesAnyway()
    {
        Run(console, "player unlock nobody");
        Assert.That(Last(), Is.EqualTo("Unlocked nobody."));
    }

    [Test]
    public void PlayerUnlock_ServerRecord()
    {
        var limiter = registry.Logins.Limiter;
        for (var i = 0; i < 5; i++) limiter.RecordFailure(LoginLimiter.ServerRecord);
        Assert.That(limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);

        Run(console, "player unlock #server");

        Assert.That(limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
        Assert.That(Last(), Is.EqualTo("Unlocked #server."));
        Assert.That(info, Does.Contain("Login unlocked: #server, by console."));
        Assert.That(events.Events.Any(e => e.Kind == "account.unlocked" && e.Text == "Login unlocked: #server." && e.Player == null), Is.True);
    }

    [Test]
    public void PlayerUnlock_BadName()
    {
        var before = events.Events.Count(e => e.Kind == "account.unlocked");
        Run(console, "player unlock \"bad\u0001name\"");
        Run(console, "player unlock b-b");

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "A name is 3 to 15 letters, digits or underscores.", "A name is 3 to 15 letters, digits or underscores."
        }));
        Assert.That(info, Has.None.StartsWith("Login unlocked"));
        Assert.That(events.Events.Count(e => e.Kind == "account.unlocked"), Is.EqualTo(before));
    }

    [Test]
    public void PlayerAdd_ListsTheName()
    {
        Run(console, "player add Carol");
        Assert.That(Last(), Is.EqualTo(
            "Added Carol. Carol joins with the server password and chooses a personal password in the join window."));
        Assert.That(File.ReadAllText(path), Does.Contain("[players.carol]"));
    }

    [Test]
    public void PlayerAdd_Refusals()
    {
        Build("[identity]\naccounts = true\nmaxAccounts = 1");
        Run(console, "player add alice");
        Run(console, "player add carol");
        Run(console, "player add b-b");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Alice has an account already.", "No free account (1).",
            "A name is 3 to 15 letters, digits or underscores."
        }));
    }

    [Test]
    public void PlayerRemove_DisconnectsWithT11()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        Run(console, "player remove alice");
        Assert.That(Last(), Is.EqualTo("Removed Alice."));
        Assert.That(Closed(alice), Is.EqualTo(AccountTexts.Removed));
        Assert.That(registry.Find("alice"), Is.Null);
    }

    [Test]
    public void PlayerRemove_OfAnUnknownName_Fails()
    {
        Run(console, "player remove nobody");
        Assert.That(console.Failures, Is.EqualTo(new[] { "No account named nobody." }));
    }

    [Test]
    public void PlayerReset_DisconnectsWithT12()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        Run(console, "player reset alice");
        Assert.That(Last(), Is.EqualTo(
            "Reset Alice's password. Anyone who holds the server password can claim the name until Alice sets a new one: change the server password now and give it to Alice alone."));
        Assert.That(Closed(alice), Is.EqualTo(AccountTexts.LoginReset));
    }

    [Test]
    public void PlayerReset_ClearsTheDeviceKeys()
    {
        Assert.That(registry.AddDevice("alice", "AAAAAAAAAAAAAAAAAAAAAA"), Is.True);
        Assert.That(File.ReadAllText(path), Does.Contain("devices"));
        Run(console, "player reset alice");
        Assert.That(Find("alice").Devices, Is.Empty);
        Assert.That(File.ReadAllText(path), Does.Not.Contain("devices"));
    }

    [Test]
    public void Ban_DisconnectsWithT4AndTheReason()
    {
        var bob = AccountTestPlayers.AddPlaying(server, "Bob");
        Run(console, "ban Bob grief and spam");
        Assert.That(Last(), Is.EqualTo("Banned Bob."));
        Assert.That(Closed(bob), Is.EqualTo("You are banned from this server: grief and spam"));
    }

    [Test]
    public void Ban_OfAnUnknownName_CreatesTheEntry()
    {
        Run(console, "ban Zed");
        Assert.That(Last(), Is.EqualTo("Banned Zed."));
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("[players.zed]"));
        Assert.That(text.Substring(text.IndexOf("[players.zed]", StringComparison.Ordinal)), Does.Contain("banned = true"));
        Assert.That(Find("zed").Banned, Is.True);
    }

    [Test]
    public void Ban_OfAnUnknownNameAtTheLimit_IsRefused()
    {
        Build("[identity]\naccounts = true\nmaxAccounts = 1");
        Run(console, "ban Zed");
        Assert.That(console.Failures, Is.EqualTo(new[] { "No free account (1)." }));
    }

    [Test]
    public void Ban_ReasonWithAControlCharacter_IsRefused()
    {
        Run(console, "ban Bob a\u0007b");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "A ban reason is at most 100 characters without control characters."
        }));
        Assert.That(Find("bob").Banned, Is.False);
    }

    [Test]
    public void Unban_ClearsTheBan()
    {
        Run(console, "unban Mallory");
        Assert.That(Last(), Is.EqualTo("Unbanned Mallory."));
        Assert.That(Find("mallory").Banned, Is.False);
    }

    [Test]
    public void AdminList()
    {
        registry.SetAdmin("alice", true, "console");
        Run(console, "admin list");
        Assert.That(Last(), Is.EqualTo("Admins: Alice, Dylan."));

        registry.SetAdmin("alice", false, "console");
        registry.SetAdmin("dylan", false, "console");
        Run(console, "admin list");
        Assert.That(Last(), Is.EqualTo("No admins."));
    }

    [Test]
    public void AdminAdd_FromTheConsole_Grants()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        Run(console, "admin add alice");
        Assert.That(Last(), Does.StartWith("Alice is now an admin."));
        Assert.That(Find("alice").Admin, Is.True);
        Assert.That(alice.Identity!.Admin, Is.True);
    }

    [Test]
    public void AdminRemove_FromTheConsole_Revokes()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Run(console, "admin remove dylan");
        Assert.That(Last(), Is.EqualTo("Dylan is no longer an admin."));
        Assert.That(Find("dylan").Admin, Is.False);
        Assert.That(dylan.Identity!.Admin, Is.False);
    }

    [Test]
    public void AdminAdd_OfAnOfflineAccount_IsRefused()
    {
        registry.SetAdmin("dylan", false, "console");
        Run(console, "admin add dylan");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Dylan is not online. Grant admin while the player is in the game."
        }));
        Assert.That(Find("dylan").Admin, Is.False);
    }

    [Test]
    public void AdminAdd_OfAnOfflineAdmin_IsRefusedAsNotOnline_BeforeTheNoOpReply()
    {
        Assert.That(Find("dylan").Admin, Is.True);
        var before = File.ReadAllBytes(path);
        Run(console, "admin add dylan");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Dylan is not online. Grant admin while the player is in the game."
        }));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void TheConsole_CanBanAnAdminAccount()
    {
        Run(console, "ban dylan");
        Assert.That(Last(), Is.EqualTo("Banned Dylan."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(Find("dylan").Banned, Is.True);
        Assert.That(Find("dylan").Admin, Is.True);
    }

    [Test]
    public void TheConsole_CanUnlockAnAdminAccount()
    {
        for (var i = 0; i < 5; i++) registry.Logins.Decide("dylan", "wrong-password-" + i, ServerPassword, false);
        Assert.That(registry.Logins.Limiter.IsLocked("dylan"), Is.True);
        Run(console, "player unlock dylan");
        Assert.That(Last(), Is.EqualTo("Unlocked Dylan."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(registry.Logins.Limiter.IsLocked("dylan"), Is.False);
        Assert.That(info, Does.Contain("Login unlocked: Dylan, by console."));
    }

    [Test]
    public void AdminAdd_ReplyNamesThePasswordDate()
    {
        registry.SetAdmin("dylan", false, "console");
        AccountTestPlayers.AddPlaying(server, "Dylan");
        Run(console, "admin add dylan");
        Assert.That(Last(), Does.Contain("Dylan's password was set on 2026-11-20."));
    }

    [Test]
    public void AdminAdd_OfAPlayerNotLoggedIn_IsRefused()
    {
        AccountTestPlayers.AddPlaying(server, "Alice", verified: false);
        var before = File.ReadAllBytes(path);
        Run(console, "admin add alice");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Alice is in the game without logging in to the account. Grant admin after Alice joins again."
        }));
        Assert.That(Find("alice").Admin, Is.False);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Admin granted")), Is.False);
    }

    [Test]
    public void PlayerList_MarksASessionWithoutALogin()
    {
        AccountTestPlayers.AddPlaying(server, "Alice", verified: false);
        Run(console, "player list");
        Assert.That(console.Messages, Does.Contain("- Alice: online without a login"));
    }

    [Test]
    public void AdminAdd_WithoutAPasswordDate_SaysAnUnknownDay()
    {
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("erin", "Erin", PasswordHash.Create("erin-password-0000", 50000), Created: "2026-11-01")
        ]));
        registry.Apply(registry.ReadFile());
        AccountTestPlayers.AddPlaying(server, "Erin");
        Run(console, "admin add erin");
        Assert.That(Last(), Is.EqualTo("Erin is now an admin. Erin's password was set on an unknown day."));
    }

    [Test]
    public void AdminAdd_WithoutALogin_IsRefused()
    {
        Run(console, "admin add bob");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Bob has no password yet. Grant admin after the first join." }));
    }

    [Test]
    public void AdminAddAndRemove_FromAnAdminPlayer_AreRefused()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        AccountTestPlayers.AddPlaying(server, "Alice");
        Run(dylan, "admin add alice");
        Run(dylan, "admin remove dylan");
        Assert.That(Said(dylan), Is.EqualTo(new[] { "No permission", "No permission" }));
        Assert.That(Find("alice").Admin, Is.False);
        Assert.That(Find("dylan").Admin, Is.True);
    }

    [Test]
    public void DevModeSentence_OnlyWithDebugModeAndHostOnly()
    {
        server.settings.debugMode = false;
        server.settings.devModeScope = DevModeScope.HostOnly;
        Assert.That(AdminCommand.DevModeSentence("Dylan"), Is.EqualTo(""));

        server.settings.debugMode = true;
        server.settings.devModeScope = DevModeScope.Everyone;
        Assert.That(AdminCommand.DevModeSentence("Dylan"), Is.EqualTo(""));

        server.settings.devModeScope = DevModeScope.HostOnly;
        Assert.That(AdminCommand.DevModeSentence("Dylan"), Is.EqualTo(" Dev mode in Dylan's game follows at the next join."));

        AccountTestPlayers.AddPlaying(server, "Alice");
        Run(console, "admin add alice");
        Assert.That(Last(), Does.EndWith(" Dev mode in Alice's game follows at the next join."));
    }

    [TestCase("player reset alice")]
    [TestCase("player reset dylan")]
    [TestCase("player remove alice")]
    [TestCase("player remove dylan")]
    public void PlayerResetAndRemove_ByAnAdmin_AreRefused(string line)
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        var before = registry.All.ToList();
        Run(dylan, line);
        Assert.That(Said(dylan), Is.EqualTo(new[] { "Only the server console can do that." }));
        Assert.That(registry.All, Is.EqualTo(before));
    }

    [Test]
    public void AnAdminCannotBanAnAdminAccount()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Run(dylan, "ban dylan");
        Assert.That(Said(dylan), Is.EqualTo(new[] { "Only the server console can do that." }));
        Assert.That(Find("dylan").Banned, Is.False);
    }

    [Test]
    public void Unban_OfAnAccountThatIsNotBanned_ChangesNothing()
    {
        var before = File.ReadAllBytes(path);
        Run(console, "unban bob");
        Assert.That(Last(), Is.EqualTo("Bob is not banned."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Unbanned: Bob")), Is.False);
        Assert.That(events.Events.Any(e => e.Kind == "account.unbanned"), Is.False);
    }

    [Test]
    public void AdminRemove_OfANonAdmin_ChangesNothing()
    {
        var before = File.ReadAllBytes(path);
        Run(console, "admin remove alice");
        Assert.That(Last(), Is.EqualTo("Alice is not an admin."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Admin revoked")), Is.False);
    }

    [Test]
    public void AdminAdd_OfAnAdmin_ChangesNothing()
    {
        AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        var before = File.ReadAllBytes(path);
        Run(console, "admin add dylan");
        Assert.That(Last(), Is.EqualTo("Dylan is an admin already."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Admin granted")), Is.False);
    }

    [Test]
    public void Ban_OfAnAccountBannedWithThatReason_ChangesNothing()
    {
        var before = File.ReadAllBytes(path);
        Run(console, "ban mallory griefing");
        Assert.That(Last(), Is.EqualTo("Mallory is banned already with that reason."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Banned: Mallory")), Is.False);
        Assert.That(events.Events.Any(e => e.Kind == "account.banned"), Is.False);
    }

    [Test]
    public void PlayerReset_OfAnAccountWithoutAPassword_ChangesNothing()
    {
        var before = File.ReadAllBytes(path);
        Run(console, "player reset bob");
        Assert.That(Last(), Is.EqualTo("Bob has no password yet, so nothing was reset."));
        Assert.That(console.Failures, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.Contains("Password reset: Bob")), Is.False);
        Assert.That(events.Events.Any(e => e.Kind == "account.reset"), Is.False);
    }

    [Test]
    public void Ban_OfAnAccountMadeAdminByAHandEdit_IsRefusedForAnAdmin()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        File.WriteAllText(path, File.ReadAllText(path).Replace("[players.alice]\n", "[players.alice]\nadmin = true\n"));
        Run(dylan, "ban alice");
        Assert.That(Said(dylan), Is.EqualTo(new[] { "Only the server console can do that." }));
        Assert.That(AccountFile.Parse(File.ReadAllText(path), out var list), Is.Null);
        var alice = list.Single(a => a.Key == "alice");
        Assert.That(alice.Admin, Is.True);
        Assert.That(alice.Banned, Is.False);
    }

    [TestCase("#server")]
    [TestCase("dylan")]
    public void PlayerUnlock_OfTheServerRecordOrAnAdminAccount_ByAnAdmin_IsRefused(string record)
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        for (var i = 0; i < 5; i++)
        {
            if (record == LoginLimiter.ServerRecord) registry.Logins.Limiter.RecordFailure(record);
            else registry.Logins.Decide(record, "wrong-password-" + i, ServerPassword, false);
        }

        Assert.That(registry.Logins.Limiter.IsLocked(record), Is.True);
        Run(dylan, "player unlock " + record);

        Assert.That(Said(dylan), Is.EqualTo(new[] { "Only the server console can do that." }));
        Assert.That(registry.Logins.Limiter.IsLocked(record), Is.True);
        Assert.That(info.Any(l => l.StartsWith("Login unlocked")), Is.False);
        Assert.That(events.Events.Any(e => e.Kind == "account.unlocked"), Is.False);
    }

    [Test]
    public void PlayerUnlock_OfAFriend_ByAnAdmin_Unlocks()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        for (var i = 0; i < 5; i++) registry.Logins.Decide("alice", "wrong-password-" + i, ServerPassword, false);
        Assert.That(registry.Logins.Limiter.IsLocked("alice"), Is.True);
        Run(dylan, "player unlock alice");
        Assert.That(Said(dylan), Is.EqualTo(new[] { "Unlocked Alice." }));
        Assert.That(registry.Logins.Limiter.IsLocked("alice"), Is.False);
        Assert.That(info, Does.Contain("Login unlocked: Alice, by Dylan."));
    }

    [Test]
    public void AnAdminCanBanAFriend()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Run(dylan, "ban bob");
        Assert.That(Said(dylan), Is.EqualTo(new[] { "Banned Bob." }));
        Assert.That(Find("bob").Banned, Is.True);
    }

    [Test]
    public void APlayer_IsRefusedEveryCommand()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        foreach (var line in new[] { "player list", "ban x", "unban x", "admin list" }) Run(alice, line);
        Assert.That(Said(alice), Is.EqualTo(new[] { "No permission", "No permission", "No permission", "No permission" }));
    }

    [Test]
    public void NoReplyHoldsAHash()
    {
        AccountTestPlayers.AddPlaying(server, "Alice");
        foreach (var line in new[]
                 {
                     "player list", "player add carol", "player reset alice", "ban bob", "unban bob", "admin list",
                     "admin add dylan", "player unlock alice", "player remove carol"
                 })
            Run(console, line);
        Assert.That(console.Messages, Is.Not.Empty);
        Assert.That(console.Messages.Any(m => m.Contains("pbkdf2-sha256")), Is.False);
        Assert.That(info.Any(m => m.Contains("pbkdf2-sha256")), Is.False);
        Assert.That(error.Any(m => m.Contains("pbkdf2-sha256")), Is.False);
        Assert.That(events.Events.Any(e => e.Text.Contains("pbkdf2-sha256")), Is.False);
    }

    [Test]
    public void AccountsOff_AnswersAccountsAreOff()
    {
        server.accounts = null;
        foreach (var line in new[] { "player list", "ban x", "unban x", "admin list" }) Run(console, line);
        Assert.That(console.Failures, Is.EqualTo(Enumerable.Repeat("Accounts are off on this server.", 4)));
    }

    [Test]
    public void Hosted_CommandsAreNotUsable()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        foreach (var name in new[] { "player", "ban", "unban", "admin" })
        {
            Assert.That(hosted.chatCmdManager.TryGetCommandInfo(name, out var found), Is.True, name);
            Assert.That(found.CanUse(host), Is.False, name);
        }
    }

    [Test]
    public void UsageLines()
    {
        foreach (var line in new[] { "player", "player add", "player frob x", "ban", "unban", "unban a b", "admin", "admin add" })
            Run(console, line);
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Usage: player list | player add <name> | player remove <name> | player reset <name> | player unlock <name>",
            "Usage: player list | player add <name> | player remove <name> | player reset <name> | player unlock <name>",
            "Usage: player list | player add <name> | player remove <name> | player reset <name> | player unlock <name>",
            "Usage: ban <name> [reason]",
            "Usage: unban <name>",
            "Usage: unban <name>",
            "Usage: admin list | admin add <name> | admin remove <name>",
            "Usage: admin list | admin add <name> | admin remove <name>",
        }));
    }

    [Test]
    public void WriteFailure_RepliesThatNothingWasApplied()
    {
        AtomicFile.RestrictToOwner = _ => throw new IOException("disk full");
        Run(console, "player add carol");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Could not save players.toml. The change was not applied." }));
        Assert.That(registry.Find("carol"), Is.Null);
    }
}
