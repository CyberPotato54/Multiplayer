using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>The fixes of the Part 3 security review (Q7): an invite that left the book never comes back.</summary>
[TestFixture]
public class InviteReviewFixesTest
{
    private const string ServerPassword = "server-password-123";
    private const string NewPassword = "a brand new phrase";
    private static readonly Regex CodeRun = new("[A-Z2-7]{26}");
    private static readonly DateTime Start = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private AccountRegistry registry = null!;
    private PrivateRecordingChatSource console = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private Action<string>? oldRestrict;
    private bool failInvites;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        failInvites = false;
        oldRestrict = AtomicFile.RestrictToOwner;
        // A write of invites.toml fails while failInvites is set; every other file is written as usual.
        AtomicFile.RestrictToOwner = path =>
        {
            if (failInvites && path.EndsWith("invites.toml.tmp", StringComparison.Ordinal))
                throw new IOException("secret-looking-path-text");
        };
        dir = new TempDataDir();
        now = Start;
        console = new PrivateRecordingChatSource();
        Build("[identity]\naccounts = true", [
            new Account("alice", "Alice", TestLogin.Verifier("alice-password-0000").Format(), "2026-11-01", Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
            new Account("carol", "Carol", Created: "2026-11-01"),
            new Account("mallory", "Mallory", Banned: true, Created: "2026-11-01"),
        ]);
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

    private void Build(string settingsText, Account[] accounts)
    {
        server = TestServers.Standalone(dir.Path);
        server.standaloneSettings = SettingsFile.Read(settingsText).Tables;
        server.UtcNow = () => now;
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(accounts));
        registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
        registry.Logins.NewIterations = TestLogin.Iterations;
        info.Clear();
        error.Clear();
    }

    private InviteBook Book => registry.Invites;
    private string InvitesText => File.ReadAllText(Book.FilePath);

    private string Make(string key)
    {
        Assert.That(Book.Create(key, key, 24, "test", out var code, out _), Is.EqualTo(InviteStatus.Created));
        return code;
    }

    private LoginDecision Enrol(string name, string typed)
    {
        var verifier = TestLogin.Verifier(ServerPassword, Enumerable.Repeat((byte)9, PasswordHash.SaltBytes).ToArray());
        var exchange = TestLogin.Exchange(name, LoginIntent.SetPassword, LoginMode.Accounts, typed, NewPassword);
        var round = registry.Logins.Start(name, LoginIntent.SetPassword, exchange.Start.clientNonce, verifier, out var refusal);
        if (round == null) return refusal!;
        return registry.Logins.Decide(round, exchange.Answer(round.Challenge) ?? new ClientLoginProofPacket(), false);
    }

    // I1 part 1: a failed write on a cancel is said plainly and retried.

    [Test]
    public void Cancel_WhenTheWriteFails_IsMemoryOnly_AndTheRetryRemovesItFromTheFile()
    {
        Make("bob");
        Make("carol");
        failInvites = true;

        var status = Book.Cancel("bob", "Bob", "test");

        Assert.That(status, Is.EqualTo(InviteCancel.MemoryOnly));
        Assert.That(Book.FindLive("bob"), Is.Null, "dead in memory");
        Assert.That(InvitesText, Does.Contain("[invites.bob]"), "the file still holds it");
        Assert.That(Book.Dirty, Is.True);
        Assert.That(Book.SaveFailure, Is.EqualTo("IOException"));
        Assert.That(error.Any(l => l.Contains("secret-looking-path-text")), Is.False, "the exception type only");

        // The disk works again; the book writes it when the retry time has come.
        failInvites = false;
        Book.OnSecond();
        Assert.That(InvitesText, Does.Contain("[invites.bob]"), "not before the retry time");
        now = now.AddSeconds(InviteBook.RetrySeconds + 1);
        Book.OnSecond();

        Assert.That(Book.Dirty, Is.False);
        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"));
        Assert.That(InvitesText, Does.Contain("[invites.carol]"));
        Assert.That(info, Does.Contain("invites.toml was written again after an earlier failure."));
    }

    [Test]
    public void Cancel_WhenTheWriteFails_TheCommandSaysItIsMemoryOnly()
    {
        server.HandleChatCommand(console, "player invite bob");
        console.Messages.Clear();
        failInvites = true;

        server.HandleChatCommand(console, "player invite bob cancel");

        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(console.Failures[0], Does.StartWith("The invite for Bob is cancelled in memory only."));
        Assert.That(console.Failures[0], Does.Contain("(IOException)"));
        Assert.That(console.Failures[0], Does.Contain("a restart would bring the code back"));
        Assert.That(console.Failures[0], Does.Not.Contain("secret-looking-path-text"));
    }

    [Test]
    public void ARetry_AlsoRunsAtTheNextChangeOfTheBook()
    {
        Make("bob");
        failInvites = true;
        Book.Cancel("bob", "Bob", "test");
        failInvites = false;

        // No time has passed. A command that changes the book writes at once.
        Assert.That(Book.Precheck("carol"), Is.EqualTo(InviteStatus.Created));

        Assert.That(Book.Dirty, Is.False);
        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"));
    }

    [Test]
    public void Consume_WhenTheWriteFails_LogsMarksDirty_AndRetries()
    {
        Make("bob");
        failInvites = true;

        Book.Consume("bob");

        Assert.That(Book.FindLive("bob"), Is.Null);
        Assert.That(Book.Dirty, Is.True);
        Assert.That(error.Any(l => l.StartsWith("Could not save invites.toml (IOException)")), Is.True);
        Assert.That(error.Any(l => l.Contains("secret-looking-path-text")), Is.False);

        failInvites = false;
        now = now.AddSeconds(InviteBook.RetrySeconds + 1);
        Book.OnSecond();

        Assert.That(Book.Dirty, Is.False);
        var restarted = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(restarted.LoadAtStart(), Is.Null);
        Assert.That(restarted.FindLive("bob"), Is.Null);
    }

    // I1 part 2: a book that was never loaded answers from the file.

    [Test]
    public void AReloadBuiltRegistry_LoadsTheBook_SoACancelFindsTheInvite()
    {
        Make("bob");
        var built = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        // What SettingsReloader does when a reload turns accounts on: read the file and apply it, no LoadAtStart.
        built.Apply(built.ReadFile());

        Assert.That(built.Invites.WasRead, Is.True);
        Assert.That(built.Invites.ExpiresOf("bob"), Is.Not.Null);
        Assert.That(built.Invites.Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.Cancelled));
        Assert.That(File.ReadAllText(built.Invites.FilePath), Does.Not.Contain("[invites.bob]"));
        // The next invite for another name does not bring the cancelled one back.
        Assert.That(built.Invites.Create("carol", "Carol", 24, "test", out _, out _), Is.EqualTo(InviteStatus.Created));
        Assert.That(built.Invites.FindLive("bob"), Is.Null);
    }

    [Test]
    public void ABookThatWasNeverLoaded_AnswersFromTheFile_InEveryEntryPoint()
    {
        var code = Make("bob");
        var verifier = Book.FindLive("bob")!;

        InviteBook Fresh() => new(server, dir.Path, TestLogin.Hasher);

        Assert.That(Fresh().FindLive("bob")!.Format(), Is.EqualTo(verifier.Format()));
        Assert.That(Fresh().IsLive("bob", verifier), Is.True);
        Assert.That(Fresh().ExpiresOf("bob"), Is.Not.Null);
        Assert.That(Fresh().Count, Is.EqualTo(1));
        Assert.That(Fresh().Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.Cancelled));
        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"));
        Assert.That(code, Has.Length.EqualTo(26));
    }

    // I1 part 3: an entry never outlives its account's state.

    [Test]
    public void Reset_RemovesTheInvite()
    {
        // An entry for an account with a password: stale. Reset drops it.
        Make("alice");
        Assert.That(registry.Reset("alice", "test").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(Book.FindLive("alice"), Is.Null);
        Assert.That(InvitesText, Does.Not.Contain("[invites.alice]"));
    }

    [Test]
    public void Ban_RemovesTheInvite_AndAnUnbanDoesNotReviveIt()
    {
        Make("bob");
        Assert.That(registry.Ban("bob", null, "test").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(Book.FindLive("bob"), Is.Null);
        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"));

        Assert.That(registry.Unban("bob", "test").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(Book.FindLive("bob"), Is.Null);
        Assert.That(new InviteBook(server, dir.Path, TestLogin.Hasher).FindLive("bob"), Is.Null);
    }

    [Test]
    public void SetPassword_ByAnyPath_RemovesTheInvite()
    {
        Make("bob");
        var verifier = TestLogin.Verifier(NewPassword).Format();

        Assert.That(registry.SetPassword("bob", "Bob", verifier, null, null), Is.EqualTo(SetPasswordStatus.Stored));

        Assert.That(Book.FindLive("bob"), Is.Null);
        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"));
    }

    [Test]
    public void AChangeOfAnExistingPassword_LeavesAnInviteForAnotherNameAlone()
    {
        Make("bob");
        var alice = registry.Find("alice")!;
        var verifier = TestLogin.Verifier(NewPassword).Format();

        Assert.That(registry.SetPassword("alice", "Alice", verifier, alice.Hash, null), Is.EqualTo(SetPasswordStatus.Stored));

        Assert.That(Book.FindLive("bob"), Is.Not.Null);
    }

    [Test]
    public void AResetAfterAUsedInvite_DoesNotMakeTheOldCodeWorkAgain()
    {
        var code = Make("bob");
        failInvites = true;

        // The friend enrols. The password is stored; the write of invites.toml fails.
        Assert.That(Enrol("bob", code).Accepted, Is.True);
        Assert.That(registry.Find("bob")!.Hash, Is.Not.Null);
        Assert.That(Book.FindLive("bob"), Is.Null);
        Assert.That(InvitesText, Does.Contain("[invites.bob]"), "the file still holds the used invite");
        Assert.That(Book.Dirty, Is.True);

        // The disk is back. The owner resets the name.
        failInvites = false;
        Assert.That(registry.Reset("bob", "test").Status, Is.EqualTo(AccountChangeStatus.Done));

        Assert.That(InvitesText, Does.Not.Contain("[invites.bob]"), "the reset wrote the book");
        var again = Enrol("bob", code);
        Assert.That(again.Accepted, Is.False);
        Assert.That(again.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(registry.Find("bob")!.Hash, Is.Null);
        Assert.That(new InviteBook(server, dir.Path, TestLogin.Hasher).FindLive("bob"), Is.Null);
    }

    [Test]
    public void StaleEntries_AreDroppedAtLoad_WithOneLineThatNamesCountAndNames()
    {
        // A book without a registry writes entries for names the registry will find stale.
        var plain = new InviteBook(server, dir.Path, TestLogin.Hasher);
        foreach (var key in new[] { "alice", "bob", "ghost", "mallory" })
            Assert.That(plain.Create(key, key, 24, "test", out _, out _), Is.EqualTo(InviteStatus.Created));
        Assert.That(File.ReadAllText(plain.FilePath), Does.Contain("[invites.ghost]"));
        info.Clear();

        var loaded = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(loaded.LoadAtStart(), Is.Null);

        Assert.That(loaded.Invites.FindLive("bob"), Is.Not.Null);
        foreach (var key in new[] { "alice", "ghost", "mallory" }) Assert.That(loaded.Invites.FindLive(key), Is.Null, key);
        var text = File.ReadAllText(loaded.Invites.FilePath);
        Assert.That(text, Does.Contain("[invites.bob]"));
        foreach (var key in new[] { "alice", "ghost", "mallory" }) Assert.That(text, Does.Not.Contain("[invites." + key + "]"));
        var lines = info.Where(l => l.StartsWith("Dropped 3 invites")).ToList();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.Contain("alice, ghost, mallory"));
        Assert.That(lines[0], Does.Not.Contain("scram-sha256"));
    }

    [Test]
    public void AnInviteFileForAnUnloadedRegistry_IsNotPrunedBeforeTheAccountsAreApplied()
    {
        Make("bob");
        var built = new AccountRegistry(server, dir.Path, TestServers.TestSecret);

        // No account is applied yet: asking the book must not drop the entry as "missing account".
        Assert.That(built.Invites.FindLive("bob"), Is.Not.Null);
        built.Apply(built.ReadFile());
        Assert.That(built.Invites.FindLive("bob"), Is.Not.Null);
    }

    // The minors.

    [Test]
    public void Create_RefusesAKeyThatIsNoAccountKey_AndWritesNothing()
    {
        foreach (var key in new[] { "Bob", "ab", "b-b", "bob]\nx", "" })
            Assert.That(Book.Create(key, key, 24, "test", out var code, out _), Is.EqualTo(InviteStatus.BadKey), key);
        Assert.That(Book.Precheck("b-b"), Is.EqualTo(InviteStatus.BadKey));
        Assert.That(File.Exists(Book.FilePath), Is.False);
    }

    [Test]
    public void AFileWithoutAVersion_IsInvalid()
    {
        var text = "[invites.bob]\ncreated = \"2026-11-20T12:00:00Z\"\nexpires = \"2026-11-21T12:00:00Z\"\nverifier = \"" +
                   TestLogin.Verifier("invite-test-text-one").Format() + "\"\n";
        var problem = InviteFile.Parse(text, out _);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnsupportedVersion));
        Assert.That(problem.Key, Is.EqualTo("version"));
        Assert.That(InviteFile.Parse("", out _)!.Kind, Is.EqualTo(SettingsProblemKind.UnsupportedVersion));
    }

    [Test]
    public void Invite_ForANewName_WhenTheWriteFails_RemovesTheAccountItAdded()
    {
        failInvites = true;

        server.HandleChatCommand(console, "player invite zed");

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            PlayerInviteCommand.NotSaved + " The account that was just added for zed was removed again."
        }));
        Assert.That(registry.Find("zed"), Is.Null);
        Assert.That(console.Messages.Any(m => CodeRun.IsMatch(m)), Is.False);
    }

    [Test]
    public void Invite_ForAnExistingName_WhenTheWriteFails_KeepsTheAccount()
    {
        failInvites = true;

        server.HandleChatCommand(console, "player invite bob");

        Assert.That(console.Failures, Is.EqualTo(new[] { PlayerInviteCommand.NotSaved }));
        Assert.That(registry.Find("bob"), Is.Not.Null);
    }

    [Test]
    public void TheReply_SaysHowToUnlock_AndThatTheCodeIsTypedInCapitals()
    {
        server.HandleChatCommand(console, "player invite bob");

        Assert.That(console.Messages[2], Does.Contain("in capitals exactly as shown"));
        Assert.That(console.Messages[2], Does.Contain("run player unlock Bob."));
        Assert.That(console.Messages, Has.Count.EqualTo(3));
    }

    // R4: "used" only when the round that stored the password proved the invite.

    [Test]
    public void TheRoundThatProvedTheInvite_IsLoggedAsUsed_NotAsDropped()
    {
        var events = new EventRecorder(server);
        var code = Make("bob");
        info.Clear();

        Assert.That(Enrol("bob", code).Accepted, Is.True);

        Assert.That(info.Count(l => l == "Invite used: bob."), Is.EqualTo(1));
        Assert.That(info.Any(l => l.StartsWith("Invite dropped")), Is.False);
        Assert.That(events.Events.Count(e => e.Kind == "account.invite_used"), Is.EqualTo(1));
        Assert.That(events.Kinds, Does.Not.Contain("account.invite_dropped"));
        Assert.That(info.Concat(error).Concat(events.Events.Select(e => e.Text)).Any(l => l.Contains(code)), Is.False);
    }

    [Test]
    public void AFirstPasswordByTheServerPassword_WhileAnInviteIsLive_IsLoggedAsDropped()
    {
        var events = new EventRecorder(server);
        var verifier = TestLogin.Verifier(ServerPassword, Enumerable.Repeat((byte)9, PasswordHash.SaltBytes).ToArray());
        var exchange = TestLogin.Exchange("bob", LoginIntent.SetPassword, LoginMode.Accounts, ServerPassword, NewPassword);
        // The round starts before the invite exists, so it runs on the server password.
        var round = registry.Logins.Start("bob", LoginIntent.SetPassword, exchange.Start.clientNonce, verifier, out _)!;
        Assert.That(round.ServerIsInvite, Is.False);
        var code = Make("bob");
        info.Clear();

        var decision = registry.Logins.Decide(round, exchange.Answer(round.Challenge) ?? new ClientLoginProofPacket(), false);

        Assert.That(decision.Accepted, Is.True);
        Assert.That(registry.Find("bob")!.Hash, Is.Not.Null);
        Assert.That(Book.FindLive("bob"), Is.Null, "the invite is gone");
        Assert.That(info, Does.Contain("Invite dropped: bob has a password now."));
        Assert.That(info.Any(l => l.StartsWith("Invite used")), Is.False);
        Assert.That(events.Events.Any(e => e.Kind == "account.invite_dropped" &&
                                           e.Text == "Invite dropped: bob has a password now."), Is.True);
        Assert.That(events.Kinds, Does.Not.Contain("account.invite_used"));
        Assert.That(info.Concat(error).Concat(events.Events.Select(e => e.Text)).Any(l => l.Contains(code)), Is.False);
    }

    [Test]
    public void APasswordSetByAnyOtherPath_IsLoggedAsDropped()
    {
        var events = new EventRecorder(server);
        Make("bob");
        info.Clear();

        registry.SetPassword("bob", "Bob", TestLogin.Verifier(NewPassword).Format(), null, null);

        Assert.That(info, Does.Contain("Invite dropped: bob has a password now."));
        Assert.That(events.Kinds, Does.Contain("account.invite_dropped"));
        Assert.That(events.Kinds, Does.Not.Contain("account.invite_used"));
    }

    [Test]
    public void TheProvedMark_DoesNotOutliveTheRound()
    {
        // A mark that was set and cleared must not turn a later drop into "used".
        Book.MarkProved("bob");
        Book.MarkProved(null);
        Make("bob");
        info.Clear();

        registry.SetPassword("bob", "Bob", TestLogin.Verifier(NewPassword).Format(), null, null);

        Assert.That(info, Does.Contain("Invite dropped: bob has a password now."));
    }

    // R1: an invites file that cannot be read is said so, and logged once.

    [Test]
    public void AnInvalidInvitesFile_IsLoggedOnce_ByTheLazyRead()
    {
        var path = Path.Combine(dir.Path, "invites.toml");
        File.WriteAllText(path, "version = 2\n[invites.bob]\nsecretvalue = \"hidden-value-1\"\n");
        var built = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        info.Clear();
        error.Clear();

        Assert.That(built.Invites.FindLive("bob"), Is.Null);
        Assert.That(built.Invites.ExpiresOf("bob"), Is.Null);
        Assert.That(built.Invites.Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.FileInvalid));
        Assert.That(built.Invites.Precheck("bob"), Is.EqualTo(InviteStatus.NotUsable));

        Assert.That(error, Has.Count.EqualTo(1));
        Assert.That(error[0], Does.StartWith("invites.toml is invalid: invites.toml"));
        Assert.That(error[0], Does.Not.Contain("hidden-value-1"));
        Assert.That(built.Invites.ReadProblem, Is.Not.Null);
    }

    [Test]
    public void AnUnreadableInvitesFile_CancelSaysSo_AndWritesNothing()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("the mode of a file is set on Linux in this test");
        var path = Path.Combine(dir.Path, "invites.toml");
        File.WriteAllText(path, "version = 1\n");
        File.SetUnixFileMode(path, UnixFileMode.None);
        try { File.ReadAllBytes(path); Assert.Ignore("this user reads a file of mode 000"); }
        catch (UnauthorizedAccessException) { }
        var built = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        error.Clear();

        Assert.That(built.Invites.Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.FileInvalid));

        Assert.That(built.Invites.ReadProblem!.Kind, Is.EqualTo(SettingsProblemKind.Unreadable));
        Assert.That(error, Has.Count.EqualTo(1));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.That(File.ReadAllText(path), Is.EqualTo("version = 1\n"), "nothing was written");
    }

    [Test]
    public void AFileThatIsFixed_IsReadAgainByACancel_AndANewFailureIsLoggedAgain()
    {
        var path = Path.Combine(dir.Path, "invites.toml");
        File.WriteAllText(path, "version = 2\n");
        var built = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        error.Clear();
        Assert.That(built.Invites.Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.FileInvalid));

        File.Delete(path);
        Assert.That(built.Invites.Cancel("bob", "Bob", "test"), Is.EqualTo(InviteCancel.NoInvite));
        Assert.That(built.Invites.ReadProblem, Is.Null);

        // A later read that fails again is logged again, because the read in between was clean.
        File.WriteAllText(path, "version = 2\n");
        Assert.That(built.Invites.LoadAtStart(), Is.Not.Null);
        Assert.That(error, Has.Count.EqualTo(2));
    }
}
