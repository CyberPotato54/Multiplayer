using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class InviteBookTest
{
    private static readonly DateTime Start = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private InviteBook book = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private List<string> restricted = null!;
    private Action<string>? oldRestrict;
    private DateTime now;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        restricted = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = path => restricted.Add(path);
        dir = new TempDataDir();
        now = Start;
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => now;
        events = new EventRecorder(server);
        book = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(book.LoadAtStart(), Is.Null);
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

    private static string Window(string code, int length) => code.Substring(0, length);

    // True when the text holds the code or any run of 8 or more of its characters.
    private static bool HoldsPartOf(string text, string code)
    {
        for (var length = 8; length <= code.Length; length++)
            for (var start = 0; start + length <= code.Length; start++)
                if (text.Contains(code.Substring(start, length), StringComparison.Ordinal))
                    return true;
        return false;
    }

    private static string ValidEntry(string table = "alice", string verifier = "") =>
        "[invites." + table + "]\ncreated = \"2026-11-20T12:00:00Z\"\nexpires = \"2026-11-21T12:00:00Z\"\nverifier = \"" +
        (verifier == "" ? TestLogin.Verifier("invite-test-text-one").Format() : verifier) + "\"\n";

    private SettingsProblem? ParseText(string text) => InviteFile.Parse(text, out _);

    private string MakeInvite(string key, int hours = 24)
    {
        Assert.That(book.Create(key, key, hours, "control", out var code, out _), Is.AnyOf(InviteStatus.Created, InviteStatus.Replaced));
        return code;
    }

    [Test]
    public void InviteCode_HasTheRightLengthAndAlphabet()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 1000; i++)
        {
            var code = InviteCode.New();
            Assert.That(code, Has.Length.EqualTo(26));
            Assert.That(code.All(c => c is >= 'A' and <= 'Z' or >= '2' and <= '7'), Is.True);
            Assert.That(seen.Add(code), Is.True);
        }
    }

    [Test]
    public void InviteCode_From_FixedBytes()
    {
        Assert.That(InviteCode.From(new byte[16]), Is.EqualTo(new string('A', 26)));
        // 128 bits are 25 groups of 5 bits (each 31, which is '7') and 3 bits left over. The 3 bits 111 are padded with
        // two zero bits to 11100 = 28, which is '4' (index 26 is '2').
        Assert.That(InviteCode.From(Enumerable.Repeat((byte)0xFF, 16).ToArray()), Is.EqualTo(new string('7', 25) + "4"));
    }

    [Test]
    public void InviteCode_UsesTheSecureRandom()
    {
        var source = File.ReadAllText(ServerSourcePath("Source/Common/Standalone/Accounts/InviteCode.cs"));
        Assert.That(source, Does.Contain("Scram.RandomBytes(Bytes)"));
        Assert.That(source, Does.Not.Contain("System.Random"));
        Assert.That(source, Does.Not.Contain("new Random"));
    }

    private static string ServerSourcePath(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(System.IO.Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, relative);
        return System.IO.Path.Combine(dir!.FullName, relative);
    }

    [Test]
    public void Create_StoresOnlyAVerifier()
    {
        var code = MakeInvite("alice");

        var text = File.ReadAllText(book.FilePath);
        Assert.That(text, Does.Contain("scram-sha256$50000$"));
        Assert.That(text, Does.Contain("[invites.alice]"));
        Assert.That(text, Does.Not.Contain(code));
        Assert.That(text, Does.Not.Contain(Window(code, 8)));
        Assert.That(text, Does.Not.Contain(Convert.ToBase64String(Encoding.UTF8.GetBytes(code))));
        Assert.That(HoldsPartOf(text, code), Is.False);
        // The mode 600 hook ran on the temp file of the write.
        Assert.That(restricted, Does.Contain(book.FilePath + ".tmp"));
    }

    [Test]
    public void Create_ReturnsACodeThatTheVerifierAccepts()
    {
        var code = MakeInvite("alice");
        var verifier = book.FindLive("alice")!;
        Assert.That(verifier.Iterations, Is.EqualTo(PasswordHash.MinIterations));
        Assert.That(verifier.Matches(TestLogin.Hasher.SaltedPassword(code, verifier.Salt, verifier.Iterations)), Is.True);
        Assert.That(verifier.Matches(TestLogin.Hasher.SaltedPassword(code + "A", verifier.Salt, verifier.Iterations)), Is.False);
    }

    [Test]
    public void Create_NeverLogsOrEventsTheCode()
    {
        var code = MakeInvite("alice");
        book.Consume("alice");
        book.Create("bob", "Bob", 2, "control", out var second, out _);
        book.Cancel("bob", "Bob", "control");

        var all = info.Concat(error).Concat(events.Events.Select(e => e.Text)).Concat(events.Kinds).ToList();
        Assert.That(all, Is.Not.Empty);
        foreach (var line in all)
        {
            Assert.That(HoldsPartOf(line, code), Is.False, line);
            Assert.That(HoldsPartOf(line, second), Is.False, line);
        }

        Assert.That(info, Does.Contain("Invite made for alice, valid 24 hours, by control."));
        Assert.That(events.Events.Any(e => e.Kind == "account.invited" && e.Text == "Invite made for alice."), Is.True);
        Assert.That(info, Does.Contain("Invite used: alice."));
        Assert.That(events.Events.Any(e => e.Kind == "account.invite_used" && e.Text == "Invite used: alice."), Is.True);
        Assert.That(info, Does.Contain("Invite cancelled for Bob, by control."));
    }

    [TestCase(1)]
    [TestCase(24)]
    [TestCase(168)]
    public void Create_WithHours_SetsTheExpiry(int hours)
    {
        Assert.That(book.Create("alice", "Alice", hours, "control", out _, out var expires), Is.EqualTo(InviteStatus.Created));
        Assert.That(expires, Is.EqualTo(Start.AddHours(hours)));
        Assert.That(book.ExpiresOf("alice"), Is.EqualTo(Start.AddHours(hours)));
        Assert.That(File.ReadAllText(book.FilePath), Does.Contain("expires = \"" + Start.AddHours(hours).ToString(InviteFile.TimeFormat) + "\""));
    }

    [Test]
    public void FindLive_IsNullAfterTheExpiry()
    {
        MakeInvite("alice", 2);
        now = Start.AddHours(2).AddSeconds(-1);
        Assert.That(book.FindLive("alice"), Is.Not.Null);
        Assert.That(book.Count, Is.EqualTo(1));
        now = Start.AddHours(2);
        Assert.That(book.FindLive("alice"), Is.Null);
        Assert.That(book.IsLive("alice", TestLogin.Verifier("invite-test-text-one")), Is.False);
        Assert.That(book.ExpiresOf("alice"), Is.Null);
        Assert.That(book.Count, Is.EqualTo(0));
    }

    [Test]
    public void Replace_KillsTheOldCode()
    {
        MakeInvite("alice");
        var old = book.FindLive("alice")!;
        Assert.That(book.IsLive("alice", old), Is.True);

        Assert.That(book.Create("alice", "Alice", 24, "control", out var code2, out _), Is.EqualTo(InviteStatus.Replaced));

        Assert.That(book.IsLive("alice", old), Is.False);
        Assert.That(book.Count, Is.EqualTo(1));
        var current = book.FindLive("alice")!;
        Assert.That(current.Matches(TestLogin.Hasher.SaltedPassword(code2, current.Salt, current.Iterations)), Is.True);
    }

    [Test]
    public void Consume_RemovesItAndRewritesTheFile()
    {
        MakeInvite("alice");
        MakeInvite("bob");
        book.Consume("alice");

        Assert.That(book.FindLive("alice"), Is.Null);
        Assert.That(book.FindLive("bob"), Is.Not.Null);
        var text = File.ReadAllText(book.FilePath);
        Assert.That(text, Does.Not.Contain("[invites.alice]"));
        Assert.That(text, Does.Contain("[invites.bob]"));
    }

    [Test]
    public void Consume_OfNothing_IsSilent()
    {
        info.Clear();
        book.Consume("alice");
        Assert.That(info, Is.Empty);
        Assert.That(error, Is.Empty);
        Assert.That(events.Events, Is.Empty);
        Assert.That(File.Exists(book.FilePath), Is.False);
    }

    [Test]
    public void Consume_WhenTheWriteFails_StillDropsIt()
    {
        var code = MakeInvite("alice");
        File.Delete(book.FilePath);
        Directory.CreateDirectory(book.FilePath);

        book.Consume("alice");

        Assert.That(book.FindLive("alice"), Is.Null);
        Assert.That(error, Has.Count.EqualTo(1));
        Assert.That(error[0], Does.StartWith("Could not save invites.toml"));
        Assert.That(error[0], Does.Contain("The invite is already void."));
        Assert.That(HoldsPartOf(error[0], code), Is.False);
    }

    [Test]
    public void Create_WhenTheWriteFails_ReturnsNotSaved_AndKeepsMemory()
    {
        MakeInvite("alice");
        var before = book.FindLive("alice")!.Format();
        File.Delete(book.FilePath);
        Directory.CreateDirectory(book.FilePath);

        Assert.That(book.Create("bob", "Bob", 24, "control", out var code, out _), Is.EqualTo(InviteStatus.NotSaved));
        Assert.That(code, Is.Empty);
        Assert.That(book.FindLive("bob"), Is.Null);
        Assert.That(book.FindLive("alice")!.Format(), Is.EqualTo(before));
        Assert.That(book.Create("alice", "Alice", 24, "control", out code, out _), Is.EqualTo(InviteStatus.NotSaved));
        Assert.That(code, Is.Empty);
        Assert.That(book.FindLive("alice")!.Format(), Is.EqualTo(before));
        Assert.That(error, Is.Not.Empty);
    }

    [Test]
    public void Full_At64LiveInvites()
    {
        for (var i = 0; i < 64; i++)
            Assert.That(book.Create("user" + i.ToString("D3"), "user", i == 0 ? 1 : 24, "control", out _, out _),
                Is.EqualTo(InviteStatus.Created));
        Assert.That(book.Count, Is.EqualTo(64));

        Assert.That(book.Create("extra", "extra", 24, "control", out var code, out _), Is.EqualTo(InviteStatus.Full));
        Assert.That(code, Is.Empty);
        // Replacing one of the 64 does not count as a new one.
        Assert.That(book.Create("user005", "user", 24, "control", out _, out _), Is.EqualTo(InviteStatus.Replaced));

        // The first one ends after an hour and frees its slot.
        now = Start.AddHours(1);
        Assert.That(book.Create("extra", "extra", 24, "control", out _, out _), Is.EqualTo(InviteStatus.Created));
        Assert.That(book.Count, Is.EqualTo(64));
    }

    [Test]
    public void LoadAtStart_ReadsWhatWasWritten()
    {
        MakeInvite("alice", 1);
        MakeInvite("bob", 24);
        MakeInvite("carol", 168);

        var again = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(again.LoadAtStart(), Is.Null);
        Assert.That(again.Usable, Is.True);
        Assert.That(again.Count, Is.EqualTo(3));
        foreach (var key in new[] { "alice", "bob", "carol" })
        {
            Assert.That(again.FindLive(key)!.Format(), Is.EqualTo(book.FindLive(key)!.Format()));
            Assert.That(again.ExpiresOf(key), Is.EqualTo(book.ExpiresOf(key)));
        }
    }

    [Test]
    public void LoadAtStart_MissingFile_IsEmpty_AndUsable()
    {
        var fresh = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(fresh.LoadAtStart(), Is.Null);
        Assert.That(fresh.Usable, Is.True);
        Assert.That(fresh.Count, Is.EqualTo(0));
        Assert.That(File.Exists(fresh.FilePath), Is.False);
    }

    [Test]
    public void File_UnsupportedVersion()
    {
        var problem = ParseText("version = 2\n");
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnsupportedVersion));
        Assert.That(problem.Key, Is.EqualTo("version"));
        Assert.That(problem.File, Is.EqualTo("invites.toml"));
    }

    [Test]
    public void File_WrongType()
    {
        Assert.That(ParseText("version = \"1\"\n")!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
        Assert.That(ParseText("version = 1\ninvites = 3\n")!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
        Assert.That(ParseText("version = 1\n[invites]\nalice = 3\n")!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
    }

    [Test]
    public void File_UnknownKey_NamesTheTable_NotTheValue()
    {
        var problem = ParseText("version = 1\n" + ValidEntry() + "code = \"valuethatmustnotshow\"\n");
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
        Assert.That(problem.Table, Is.EqualTo("invites.alice"));
        Assert.That(problem.Render(), Does.Not.Contain("valuethatmustnotshow"));
        Assert.That(ParseText("version = 1\nextra = 1\n")!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
    }

    [Test]
    public void File_UnknownTable()
    {
        Assert.That(ParseText("version = 1\n[other]\nx = 1\n")!.Kind, Is.EqualTo(SettingsProblemKind.UnknownTable));
    }

    [Test]
    public void File_NameDoesNotMatchTable()
    {
        Assert.That(ParseText("version = 1\n" + ValidEntry("Alice"))!.Kind, Is.EqualTo(SettingsProblemKind.NameDoesNotMatchTable));
        Assert.That(ParseText("version = 1\n" + ValidEntry("a"))!.Kind, Is.EqualTo(SettingsProblemKind.NameDoesNotMatchTable));
    }

    [Test]
    public void File_ValueNotAllowed_ABadTime()
    {
        var text = "version = 1\n[invites.alice]\ncreated = \"tomorrow\"\nexpires = \"2026-11-21T12:00:00Z\"\nverifier = \"" +
                   TestLogin.Verifier("invite-test-text-one").Format() + "\"\n";
        var problem = ParseText(text);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.ValueNotAllowed));
        Assert.That(problem.Key, Is.EqualTo("created"));
        Assert.That(problem.Render(), Does.Not.Contain("tomorrow"));
        Assert.That(ParseText(text.Replace("created = \"tomorrow\"", "created = \"2026-11-20T12:00:00+02:00\""))!.Kind,
            Is.EqualTo(SettingsProblemKind.ValueNotAllowed));
    }

    [Test]
    public void File_VerifierDoesNotParse()
    {
        var oneIteration = new ScramVerifier(1, new byte[16], new byte[32], new byte[32]).Format();
        foreach (var bad in new[] { "garbage", "pbkdf2-sha256$50000$AAAAAAAAAAAAAAAAAAAAAA==$AAAA", oneIteration })
        {
            var problem = ParseText("version = 1\n" + ValidEntry("alice", bad));
            Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.VerifierDoesNotParse), bad);
            Assert.That(problem.Key, Is.EqualTo("verifier"));
            Assert.That(problem.Render(), Does.Not.Contain("garbage"));
        }
    }

    [Test]
    public void File_TooManyEntries()
    {
        var text = new StringBuilder("version = 1\n");
        for (var i = 0; i < 65; i++) text.Append(ValidEntry("user" + i.ToString("D3")));
        Assert.That(ParseText(text.ToString())!.Kind, Is.EqualTo(SettingsProblemKind.TooManyEntries));
    }

    [Test]
    public void File_SyntaxError()
    {
        Assert.That(ParseText("version = \n")!.Kind, Is.EqualTo(SettingsProblemKind.SyntaxError));
    }

    [Test]
    public void File_AValidEntryParses()
    {
        Assert.That(ParseText("version = 1\n" + ValidEntry()), Is.Null);
        Assert.That(InviteFile.Parse("version = 1\n" + ValidEntry(), out var list), Is.Null);
        Assert.That(list.Single().Key, Is.EqualTo("alice"));
        Assert.That(list.Single().Expires, Is.EqualTo(new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void AnInvalidFile_DisablesInvites_AndIsNotOverwritten()
    {
        var bad = "version = 2\n" + ValidEntry();
        File.WriteAllText(book.FilePath, bad);
        var before = File.ReadAllBytes(book.FilePath);

        var problem = book.LoadAtStart();

        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnsupportedVersion));
        Assert.That(book.Usable, Is.False);
        Assert.That(book.FindLive("alice"), Is.Null);
        Assert.That(book.Create("alice", "Alice", 24, "control", out var code, out _), Is.EqualTo(InviteStatus.NotUsable));
        Assert.That(code, Is.Empty);
        book.Consume("alice");
        book.Remove("alice");
        Assert.That(File.ReadAllBytes(book.FilePath), Is.EqualTo(before));

        // Fixed by hand: the next Create reads it again, with no restart.
        File.WriteAllText(book.FilePath, "version = 1\n");
        Assert.That(book.Create("alice", "Alice", 24, "control", out code, out _), Is.EqualTo(InviteStatus.Created));
        Assert.That(book.Usable, Is.True);
        Assert.That(code, Has.Length.EqualTo(26));
    }

    [Test]
    public void ToStringOfTheTypes_PrintsNoVerifier()
    {
        MakeInvite("alice");
        var invite = new InviteFile.Invite("alice", "Alice", Start, Start.AddHours(1), book.FindLive("alice")!.Format());
        Assert.That(invite.ToString(), Does.Not.Contain("scram-sha256"));
        Assert.That(invite.ToString(), Does.Contain("alice"));
        Assert.That(book.ToString(), Does.Not.Contain("scram-sha256"));
        Assert.That(book.ToString(), Is.EqualTo("InviteBook(1)"));
    }

    // The registry owns the book (C3)

    private AccountRegistry NewRegistry(params Account[] accounts)
    {
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(accounts));
        return new AccountRegistry(server, dir.Path, TestServers.TestSecret);
    }

    [Test]
    public void Registry_LoadAtStart_LoadsInvites()
    {
        MakeInvite("bob");
        var registry = NewRegistry(new Account("bob", "Bob"));
        Assert.That(registry.Invites.WasRead, Is.False, "nothing is read before the first question or LoadAtStart");

        Assert.That(registry.LoadAtStart(), Is.Null);

        Assert.That(registry.Invites.Usable, Is.True);
        Assert.That(registry.Invites.FindLive("bob")!.Format(), Is.EqualTo(book.FindLive("bob")!.Format()));
    }

    [Test]
    public void Registry_WithAnInvalidInvitesFile_StillLoadsPlayers_AndLogsTheProblem()
    {
        var registry = NewRegistry(new Account("bob", "Bob"), new Account("carol", "Carol"));
        File.WriteAllText(registry.Invites.FilePath, "version = 2\n[invites.bob]\nsecretvalue = \"hidden-value-1\"\n");
        var before = File.ReadAllBytes(registry.Invites.FilePath);

        Assert.That(registry.LoadAtStart(), Is.Null, "players.toml loads");

        Assert.That(registry.Count, Is.EqualTo(2));
        Assert.That(registry.Invites.Usable, Is.False);
        Assert.That(error, Has.Count.EqualTo(1));
        Assert.That(error[0], Does.Contain("invites.toml is invalid: invites.toml"));
        Assert.That(error[0], Does.Contain("Invites are off until it is fixed."));
        Assert.That(error[0], Does.Not.Contain("hidden-value-1"));
        Assert.That(registry.Invites.Create("bob", "Bob", 24, "test", out _, out _), Is.EqualTo(InviteStatus.NotUsable));
        Assert.That(File.ReadAllBytes(registry.Invites.FilePath), Is.EqualTo(before));
    }

    [Test]
    public void Registry_Remove_DropsTheInvite()
    {
        var registry = NewRegistry(new Account("bob", "Bob"));
        Assert.That(registry.LoadAtStart(), Is.Null);
        registry.Invites.Create("bob", "Bob", 24, "test", out _, out _);
        info.Clear();

        Assert.That(registry.Remove("Bob", "test").Status, Is.EqualTo(AccountChangeStatus.Done));

        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(File.ReadAllText(registry.Invites.FilePath), Does.Not.Contain("[invites.bob]"));
        Assert.That(info.Any(l => l.StartsWith("Invite")), Is.False, "a removal of the account says nothing about the invite");
    }

    [Test]
    public void Registry_Logins_UseTheRegistrysBook()
    {
        var registry = NewRegistry();
        Assert.That(registry.Logins.Invites, Is.SameAs(registry.Invites));
    }

    [Test]
    public void AMissingInvitesFile_IsAnEmptyBook_AndWritesNothing()
    {
        var registry = NewRegistry(new Account("bob", "Bob"));
        Assert.That(registry.LoadAtStart(), Is.Null);

        Assert.That(registry.Invites.Usable, Is.True);
        Assert.That(registry.Invites.Count, Is.EqualTo(0));
        Assert.That(File.Exists(registry.Invites.FilePath), Is.False);
        Assert.That(restricted.Any(p => p.Contains("invites.toml")), Is.False);
    }

    [Test]
    public void ABookThatHasNotReadTheFile_DoesNotOverwriteIt()
    {
        MakeInvite("alice");
        var fresh = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(fresh.Usable, Is.False);

        Assert.That(fresh.Create("bob", "Bob", 24, "test", out _, out _), Is.EqualTo(InviteStatus.Created));

        Assert.That(File.ReadAllText(fresh.FilePath), Does.Contain("[invites.alice]"));
        Assert.That(fresh.FindLive("alice"), Is.Not.Null);

        File.WriteAllText(fresh.FilePath, "version = 2\n");
        var other = new InviteBook(server, dir.Path, TestLogin.Hasher);
        Assert.That(other.Create("bob", "Bob", 24, "test", out _, out _), Is.EqualTo(InviteStatus.NotUsable));
        Assert.That(File.ReadAllText(other.FilePath), Is.EqualTo("version = 2\n"));
    }
}
