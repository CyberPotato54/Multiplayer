using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AccountRegistryTest
{
    private const string Today = "2026-11-15";

    // A verifier text for a made-up password at 50,000 iterations.
    private static string Verifier(string password) => TestLogin.Verifier(password).Format();

    private TempDataDir dir = null!;
    private string path = null!;
    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private List<string> restricted = null!;
    private Action<string>? oldRestrict;
    private FactionMemory memory = null!;
    private string dylanHash = null!;
    private string aliceHash = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        restricted = [];
        AtomicFile.RestrictToOwner = restricted.Add;
        dir = new TempDataDir();
        path = dir.File("players.toml");
        server = TestServers.Standalone(dir.Path);
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        server.UtcNow = () => new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        events = new EventRecorder(server);

        dylanHash = Verifier("dylan-password-0000");
        aliceHash = Verifier("alice-password-0000");
        File.WriteAllText(path, FixtureText());

        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        memory = new FactionMemory(server, saved, FactionMemoryMode.Remember);
        server.factionMemory = memory;
        Assert.That(memory.AddMember("alice", "Alice", 31, "console"), Is.True);
        info.Clear();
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

    private string FixtureText() => AccountFile.Serialize(
    [
        new Account("alice", "Alice", aliceHash, "2026-11-01", Created: "2026-11-01"),
        new Account("dylan", "Dylan", dylanHash, "2026-11-01", Admin: true, Created: "2026-11-01"),
        new Account("mallory", "Mallory", Banned: true, BanReason: "spam", Created: "2026-11-01"),
    ]);

    private AccountRegistry Loaded()
    {
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        info.Clear();
        return registry;
    }

    private List<Account> OnDisk()
    {
        Assert.That(AccountFile.Parse(File.ReadAllText(path), out var list), Is.Null);
        return list;
    }

    private static void AssertSame(IReadOnlyList<Account> memory, List<Account> disk)
    {
        Assert.That(disk.Count, Is.EqualTo(memory.Count));
        for (var i = 0; i < memory.Count; i++)
        {
            var a = memory[i];
            var b = disk[i];
            Assert.That(b.Key, Is.EqualTo(a.Key));
            Assert.That(b.Name, Is.EqualTo(a.Name));
            Assert.That(b.Hash, Is.EqualTo(a.Hash));
            Assert.That(b.PasswordSet, Is.EqualTo(a.PasswordSet));
            Assert.That(b.Admin, Is.EqualTo(a.Admin));
            Assert.That(b.Banned, Is.EqualTo(a.Banned));
            Assert.That(b.BanReason, Is.EqualTo(a.BanReason));
            Assert.That(b.Created, Is.EqualTo(a.Created));
            Assert.That(b.Devices, Is.EqualTo(a.Devices));
        }
    }

    [TestCase("add", "Account added: Carol, by console.", "account.added", "Account added: Carol.", "Carol")]
    [TestCase("remove", "Account removed: Alice, by console.", "account.removed", "Account removed: Alice.", "Alice")]
    [TestCase("reset", "Password reset: Alice, by console.", "account.reset", "Password reset: Alice.", "Alice")]
    [TestCase("ban", "Banned: Alice, by console: grief", "account.banned", "Banned: Alice: grief", "Alice")]
    [TestCase("unban", "Unbanned: Mallory, by console.", "account.unbanned", "Unbanned: Mallory.", "Mallory")]
    [TestCase("grant", "Admin granted: Alice, by console.", "account.admin_granted", "Admin granted: Alice.", "Alice")]
    [TestCase("revoke", "Admin revoked: Dylan, by console.", "account.admin_revoked", "Admin revoked: Dylan.", "Dylan")]
    public void EachChange_MemoryAndFileAgree(string change, string line, string kind, string text, string player)
    {
        var registry = Loaded();
        var result = change switch
        {
            "add" => registry.Add("Carol", "console"),
            "remove" => registry.Remove("alice", "console"),
            "reset" => registry.Reset("alice", "console"),
            "ban" => registry.Ban("alice", "grief", "console"),
            "unban" => registry.Unban("mallory", "console"),
            "grant" => registry.SetAdmin("alice", true, "console"),
            _ => registry.SetAdmin("dylan", false, "console"),
        };

        Assert.That(result.Status, Is.EqualTo(AccountChangeStatus.Done));
        AssertSame(registry.All, OnDisk());
        Assert.That(info, Does.Contain(line));
        var e = events.Events.Single(x => x.Kind == kind);
        Assert.That(e.Text, Is.EqualTo(text));
        Assert.That(e.Player, Is.EqualTo(player));
    }

    [Test]
    public void Grant_WithoutLogin_IsRefused()
    {
        var registry = Loaded();
        var before = File.ReadAllBytes(path);
        Assert.That(registry.SetAdmin("mallory", true, "console").Status, Is.EqualTo(AccountChangeStatus.NoLogin));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void Reset_ClearsTheAdminFlagAndTheDevices()
    {
        var registry = Loaded();
        Assert.That(registry.AddDevice("dylan", DeviceKey.Hash(DeviceKey.Create())), Is.True);
        Assert.That(registry.Find("dylan")!.Devices, Has.Count.EqualTo(1));
        Assert.That(registry.Reset("dylan", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(registry.Find("dylan")!.Admin, Is.False);
        Assert.That(registry.Find("dylan")!.Devices, Is.Empty);
        Assert.That(registry.Find("dylan")!.Hash, Is.Null);
    }

    [Test]
    public void File_IsWrittenAsASecret()
    {
        var registry = Loaded();
        registry.Add("Carol", "console");
        Assert.That(restricted, Does.Contain(path + ".tmp"));
    }

    [Test]
    public void NoOpChanges_ReturnUnchanged_AndWriteNothing()
    {
        var registry = Loaded();
        var before = File.ReadAllBytes(path);
        var results = new[]
        {
            registry.Unban("alice", "console"),
            registry.SetAdmin("alice", false, "console"),
            registry.SetAdmin("dylan", true, "console"),
            registry.Ban("mallory", "spam", "console"),
            registry.Reset("mallory", "console"),
        };
        var keys = new[] { "alice", "alice", "dylan", "mallory", "mallory" };
        for (var i = 0; i < results.Length; i++)
        {
            Assert.That(results[i].Status, Is.EqualTo(AccountChangeStatus.Unchanged), "row " + i);
            Assert.That(results[i].Account, Is.SameAs(registry.Find(keys[i])), "row " + i);
        }

        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Any(l => l.StartsWith("Banned:") || l.StartsWith("Unbanned:") || l.StartsWith("Admin ")
                                  || l.StartsWith("Password reset:")), Is.False);
        var kinds = new[] { "account.reset", "account.banned", "account.unbanned", "account.admin_granted", "account.admin_revoked" };
        Assert.That(events.Events.Any(e => kinds.Contains(e.Kind)), Is.False);
    }

    [Test]
    public void Ban_WithAnotherReason_IsAChange()
    {
        var registry = Loaded();
        Assert.That(registry.Ban("mallory", "grief", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(OnDisk().Single(a => a.Key == "mallory").BanReason, Is.EqualTo("grief"));
        Assert.That(info, Does.Contain("Banned: Mallory, by console: grief"));
    }

    [Test]
    public void Ban_RefusingAdmins_SeesAHandEditMadeBeforeTheChange()
    {
        var registry = Loaded();
        var edited = FixtureText().Replace("[players.alice]\n", "[players.alice]\nadmin = true\n");
        Assert.That(edited, Is.Not.EqualTo(FixtureText()));
        File.WriteAllText(path, edited);

        var change = registry.Ban("alice", null, "dylan", refuseAdmin: true);

        Assert.That(change.Status, Is.EqualTo(AccountChangeStatus.AdminAccount));
        Assert.That(change.Account, Is.Null);
        Assert.That(info.Any(l => l.StartsWith("players.toml changed on disk. Applied the edit")), Is.True);
        var alice = OnDisk().Single(a => a.Key == "alice");
        Assert.That(alice.Admin, Is.True);
        Assert.That(alice.Banned, Is.False);
    }

    [Test]
    public void WriteFailure_LeavesMemoryUnchanged()
    {
        var registry = Loaded();
        var before = registry.All.ToList();
        var bytes = File.ReadAllBytes(path);
        AtomicFile.RestrictToOwner = _ => throw new IOException("disk full");
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.NotSaved));
        Assert.That(registry.All, Is.EqualTo(before));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(error, Does.Contain("Could not save players.toml: disk full. The change was not applied."));
    }

    [Test]
    public void NonIoWriteFailure_LogsTheTypeNameOnly()
    {
        var registry = Loaded();
        AtomicFile.RestrictToOwner = _ => throw new InvalidOperationException("MARKER-W");
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.NotSaved));
        Assert.That(error,
            Does.Contain("Could not save players.toml: InvalidOperationException. The change was not applied."));
        Assert.That(info.Concat(error).Any(l => l.Contains("MARKER-W")), Is.False);
    }

    [Test]
    public void TextThatDoesNotReadBack_FailsAndWritesNothing()
    {
        var registry = Loaded();
        var before = File.ReadAllBytes(path);
        registry.Serializer = list => AccountFile.Serialize(list)
            .Replace("[players.mallory]\n", "[players.mallory]\nadmin = true\n");
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.NotSaved));
        Assert.That(error,
            Does.Contain("Could not save players.toml: the new file did not read back. The change was not applied."));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void ReadBackComparison_CatchesAFieldTheSerializerDrops()
    {
        var registry = Loaded();
        var before = registry.All.ToList();
        var bytes = File.ReadAllBytes(path);
        Assert.That(AccountFile.Serialize(before), Does.Contain("banReason = \"spam\"\n"));
        registry.Serializer = list => AccountFile.Serialize(list).Replace("banReason = \"spam\"\n", "");
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.NotSaved));
        Assert.That(error,
            Does.Contain("Could not save players.toml: the new file did not read back. The change was not applied."));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(registry.All, Is.EqualTo(before));
    }

    [Test]
    public void ReadFile_DropsALeadingBom()
    {
        File.WriteAllText(path, "\uFEFF" + FixtureText());
        var read = new AccountRegistry(server, dir.Path, TestServers.TestSecret).ReadFile();
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Accounts, Has.Count.EqualTo(3));
        Assert.That(AccountRegistry.CountPasswordsOnDisk(dir.Path), Is.EqualTo(2));
    }

    [Test]
    public void ReadFile_InADirectoryThatDoesNotExist_IsMissing()
    {
        var read = new AccountRegistry(server, Path.Combine(dir.Path, "none"), TestServers.TestSecret).ReadFile();
        Assert.That(read.Missing, Is.True);
        Assert.That(read.Problem, Is.Null);
    }

    [Test]
    public void SetPassword_ASpellingOfAnotherKey_IsNotStored()
    {
        var registry = Loaded();
        var bytes = File.ReadAllBytes(path);
        Assert.That(registry.SetPassword("alice", "Bob", Verifier("a long new phrase"), aliceHash, null),
            Is.EqualTo(SetPasswordStatus.NotStored));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(error, Is.Empty);
    }

    [Test]
    public void SetPassword_Change_AddsTheKey_AndKeepsTheNewest8()
    {
        var registry = Loaded();
        var keys = Enumerable.Range(0, 9).Select(_ => DeviceKey.Create()).ToList();
        foreach (var key in keys.Take(8)) Assert.That(registry.AddDevice("alice", DeviceKey.Hash(key)), Is.True);
        Assert.That(registry.SetPassword("alice", "Alice", Verifier("a long new phrase"), aliceHash, DeviceKey.Hash(keys[8])),
            Is.EqualTo(SetPasswordStatus.Stored));
        var devices = registry.Find("alice")!.Devices;
        Assert.That(devices, Has.Count.EqualTo(8));
        Assert.That(devices, Does.Not.Contain(DeviceKey.Hash(keys[0])));
        Assert.That(devices[^1], Is.EqualTo(DeviceKey.Hash(keys[8])));
    }

    [Test]
    public void AddDevice_IsRefused_ForAnUnclaimedAccount_AndForABannedOneWithAHash()
    {
        var registry = Loaded();
        Assert.That(registry.Add("Bob", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        File.WriteAllText(path, File.ReadAllText(path).Replace("[players.mallory]\n",
            "[players.mallory]\nhash = \"" + aliceHash + "\"\npasswordSet = \"2026-11-01\"\n"));
        registry.Apply(registry.ReadFile());
        Assert.That(registry.Find("mallory")!.Hash, Is.Not.Null);
        Assert.That(registry.Find("mallory")!.Banned, Is.True);
        Assert.That(registry.Find("bob")!.Hash, Is.Null);
        var bytes = File.ReadAllBytes(path);
        Assert.That(registry.AddDevice("bob", DeviceKey.Hash(DeviceKey.Create())), Is.False);
        Assert.That(registry.AddDevice("mallory", DeviceKey.Hash(DeviceKey.Create())), Is.False);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(error, Is.Empty);
    }

    [Test]
    public void ApplyToOnline_LeavesAnUnverifiedIdentityAlone()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice", verified: false);
        var identity = player.Identity;
        registry.SetAdmin("alice", true, "console");
        info.Clear();
        registry.Reset("alice", "console");
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.Null);
        Assert.That(player.Identity, Is.SameAs(identity));
        Assert.That(identity!.Verified, Is.False);
        Assert.That(identity.Admin, Is.False);
        Assert.That(info.Any(l => l.StartsWith("Disconnected Alice")), Is.False);
    }

    [Test]
    public void OverMaxAccounts_LoadsWithL136_AndAddIsRefused()
    {
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true\nmaxAccounts = 1").Tables;
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("alice", "Alice", aliceHash, "2026-11-01"),
            new Account("dylan", "Dylan", dylanHash, "2026-11-01")
        ]));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        Assert.That(error, Does.Contain(
            "players.toml holds 2 accounts and maxAccounts is 1. No account can be added until the count is below the limit."));
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.Full));
    }

    [Test]
    public void HandEditBeforeAChange_IsAppliedFirstAndSurvivesTheWrite()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice");
        File.WriteAllText(path, FixtureText().Replace("[players.alice]\n", "[players.alice]\nbanned = true\n"));

        Assert.That(registry.Add("Bob", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(info, Does.Contain(
            "players.toml changed on disk. Applied the edit before the pending change: 3 accounts."));
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.EqualTo(AccountTexts.Banned));
        var disk = OnDisk();
        Assert.That(disk.Single(a => a.Key == "alice").Banned, Is.True);
        Assert.That(disk.Any(a => a.Key == "bob"), Is.True);
    }

    [Test]
    public void InvalidHandEdit_FailsTheChange()
    {
        var registry = Loaded();
        File.WriteAllText(path, FixtureText().Replace("[players.alice]\n", "[players.alice]\nadmin = \"yes\"\n"));
        var edited = File.ReadAllBytes(path);

        Assert.That(registry.Add("Bob", "console").Status, Is.EqualTo(AccountChangeStatus.FileInvalid));
        Assert.That(error.Any(l => l.StartsWith("players.toml changed on disk and is invalid: ")), Is.True);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(edited));
    }

    [Test]
    public void VanishedFile_FailsTheChange_AndKeepsTheAccounts()
    {
        var registry = Loaded();
        File.Delete(path);
        Assert.That(registry.Add("Bob", "console").Status, Is.EqualTo(AccountChangeStatus.FileInvalid));
        Assert.That(error, Does.Contain(
            "players.toml changed on disk and is invalid: players.toml: file not found. The change was not applied."));
        Assert.That(registry.Count, Is.EqualTo(3));
    }

    [Test]
    public void UnreadableFileAtAChange_FailsTheChange()
    {
        var registry = Loaded();
        File.Delete(path);
        Directory.CreateDirectory(path);
        AccountChange result = default;
        Assert.DoesNotThrow(() => result = registry.Add("Bob", "console"));
        Assert.That(result.Status, Is.EqualTo(AccountChangeStatus.FileInvalid));
        Assert.That(error, Does.Contain(
            "players.toml changed on disk and is invalid: players.toml: unreadable. The change was not applied."));
        Assert.That(registry.Count, Is.EqualTo(3));
    }

    [Test]
    public void MissingFileAtFirstLoad_GivesAnEmptyRegistry()
    {
        File.Delete(path);
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        Assert.That(info, Does.Contain("players.toml not found. No player can log in until the file lists a name."));
        Assert.That(registry.Count, Is.EqualTo(0));
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(File.Exists(path), Is.True);
        Assert.That(OnDisk().Single().Key, Is.EqualTo("carol"));
    }

    [Test]
    public void ChangedHashInTheFile_DisconnectsWithT12()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice");
        File.WriteAllText(path, FixtureText().Replace(aliceHash, PasswordHash.Create("other-password-0000", 50000)));
        registry.Apply(registry.ReadFile());
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.EqualTo(AccountTexts.LoginReset));
        Assert.That(info, Does.Contain("Disconnected Alice: password reset."));
    }

    [Test]
    public void PasswordLineInTheFile_FailsTheLoad()
    {
        File.WriteAllText(path, FixtureText().Replace("[players.alice]\n", "[players.alice]\npassword = \"x\"\n"));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        var problem = registry.LoadAtStart();
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
        Assert.That(registry.Count, Is.EqualTo(0));
    }

    [Test]
    public void ApplyRecordsTheFile_SoTheNextChangeLogsNoL124()
    {
        var registry = Loaded();
        var list = OnDisk();
        list.Add(new Account("bob", "Bob"));
        File.WriteAllText(path, AccountFile.Serialize(list));
        registry.Apply(registry.ReadFile());
        info.Clear();
        Assert.That(registry.Add("Carol", "console").Status, Is.EqualTo(AccountChangeStatus.Done));
        Assert.That(info.Any(l => l.StartsWith("players.toml changed on disk")), Is.False);
    }

    [Test]
    public void SetPassword_FirstLogin_StoresTheSpellingAndDate_AndNeverAdmin()
    {
        var registry = Loaded();
        registry.Add("bob", "console");
        var key = DeviceKey.Create();
        var verifier = Verifier("a brand new phrase");
        Assert.That(registry.SetPassword("bob", "BoB", verifier, null, DeviceKey.Hash(key)),
            Is.EqualTo(SetPasswordStatus.Stored));
        var bob = registry.Find("bob")!;
        Assert.That(bob.Name, Is.EqualTo("BoB"));
        Assert.That(bob.PasswordSet, Is.EqualTo(Today));
        Assert.That(bob.Hash, Is.EqualTo(verifier));
        Assert.That(bob.Devices, Is.EqualTo(new[] { DeviceKey.Hash(key) }));
        Assert.That(bob.Admin, Is.False);
        Assert.That(info, Does.Contain("BoB set a password."));
        Assert.That(info, Does.Contain("BoB logged in from a new computer."));
        Assert.That(events.Kinds, Does.Contain("account.claimed"));
        AssertSame(registry.All, OnDisk());
    }

    [Test]
    public void SetPassword_Change_ReplacesTheHash_AndLogsL105()
    {
        var registry = Loaded();
        var verifier = Verifier("another new phrase");
        Assert.That(registry.SetPassword("alice", "Alice", verifier, aliceHash, null),
            Is.EqualTo(SetPasswordStatus.Stored));
        Assert.That(registry.Find("alice")!.Hash, Is.EqualTo(verifier));
        Assert.That(info, Does.Contain("Alice changed the password."));
        Assert.That(events.Kinds, Does.Contain("account.password_changed"));

        var before = File.ReadAllBytes(path);
        Assert.That(registry.SetPassword("mallory", "Mallory", Verifier("another new phrase"), null, null),
            Is.EqualTo(SetPasswordStatus.NotStored));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void SetPassword_RefusesWhenTheHashChangedSinceTheCheck()
    {
        var registry = Loaded();
        var list = OnDisk();
        var i = list.FindIndex(a => a.Key == "alice");
        list[i] = list[i] with { Hash = null, PasswordSet = null };
        File.WriteAllText(path, AccountFile.Serialize(list));
        var bytes = File.ReadAllBytes(path);

        Assert.That(registry.SetPassword("alice", "Alice", Verifier("another new phrase"), aliceHash, null),
            Is.EqualTo(SetPasswordStatus.Stale));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(info.Any(l => l.Contains("changed the password")), Is.False);
    }

    [Test]
    public void SetPassword_FirstLogin_RefusesWhenTheNameWasClaimedMeanwhile()
    {
        var registry = Loaded();
        registry.Add("bob", "console");
        var list = OnDisk();
        var i = list.FindIndex(a => a.Key == "bob");
        list[i] = list[i] with { Hash = PasswordHash.Create("someone-elses-phrase", 50000), PasswordSet = Today };
        File.WriteAllText(path, AccountFile.Serialize(list));
        var bytes = File.ReadAllBytes(path);

        Assert.That(registry.SetPassword("bob", "bob", Verifier("a brand new phrase"), null, null),
            Is.EqualTo(SetPasswordStatus.Stale));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
    }

    [Test]
    public void SetPassword_StoresTheVerifierText()
    {
        var registry = Loaded();
        var verifier = Verifier("another new phrase");
        Assert.That(registry.SetPassword("alice", "Alice", verifier, aliceHash, null), Is.EqualTo(SetPasswordStatus.Stored));
        Assert.That(registry.Find("alice")!.Hash, Is.EqualTo(verifier));
        Assert.That(OnDisk().Single(a => a.Key == "alice").Hash, Is.EqualTo(verifier));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("another new phrase"));

        // The registry stores what the gate opened; the stale check still holds against the old text.
        Assert.That(registry.SetPassword("alice", "Alice", Verifier("a third new phrase"), aliceHash, null),
            Is.EqualTo(SetPasswordStatus.Stale));
        Assert.That(registry.Find("alice")!.Hash, Is.EqualTo(verifier));
    }

    [Test]
    public void AddDevice_TakesTheDeviceHash()
    {
        var registry = Loaded();
        var hash = DeviceKey.Hash(DeviceKey.Create());
        Assert.That(registry.AddDevice("alice", hash), Is.True);
        Assert.That(registry.Find("alice")!.Devices, Is.EqualTo(new[] { hash }));
        Assert.That(OnDisk().Single(a => a.Key == "alice").Devices, Is.EqualTo(new[] { hash }));
        Assert.That(registry.AddDevice("alice", hash), Is.False);
    }

    [Test]
    public void AddDevice_StoresTheKeyHash_OnceAndKeepsTheNewest8()
    {
        var registry = Loaded();
        var keys = Enumerable.Range(0, 9).Select(_ => DeviceKey.Create()).ToList();
        foreach (var key in keys) Assert.That(registry.AddDevice("alice", DeviceKey.Hash(key)), Is.True);
        Assert.That(registry.Find("alice")!.Devices, Is.EqualTo(keys.Skip(1).Select(DeviceKey.Hash)));
        Assert.That(info.Count(l => l == "Alice logged in from a new computer."), Is.EqualTo(9));

        var bytes = File.ReadAllBytes(path);
        info.Clear();
        Assert.That(registry.AddDevice("alice", DeviceKey.Hash(keys[8])), Is.False);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(info, Is.Empty);
        Assert.That(registry.AddDevice("mallory", DeviceKey.Hash(DeviceKey.Create())), Is.False);
        Assert.That(registry.AddDevice("nobody", DeviceKey.Hash(DeviceKey.Create())), Is.False);
    }

    [Test]
    public void AddDevice_WithAnExpectedHash_StoresNothingAfterAHandChangedHash()
    {
        var registry = Loaded();
        var changed = PasswordHash.Create("another-password-1", 50000);
        File.WriteAllText(path, FixtureText().Replace(aliceHash, changed));
        var bytes = File.ReadAllBytes(path);
        Assert.That(registry.AddDevice("alice", DeviceKey.Hash(DeviceKey.Create()), aliceHash), Is.False);
        Assert.That(registry.Find("alice")!.Hash, Is.EqualTo(changed));
        Assert.That(registry.Find("alice")!.Devices, Is.Empty);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(info.Any(l => l.Contains("new computer")), Is.False);

        Assert.That(registry.AddDevice("alice", DeviceKey.Hash(DeviceKey.Create()), changed), Is.True);
        Assert.That(info, Does.Contain("Alice logged in from a new computer."));
    }

    [Test]
    public void Devices_SurviveARestartAndAreDroppedWithoutAHash()
    {
        var registry = Loaded();
        var key = DeviceKey.Create();
        registry.AddDevice("alice", DeviceKey.Hash(key));

        var again = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(again.LoadAtStart(), Is.Null);
        Assert.That(again.Find("alice")!.Devices, Is.EqualTo(new[] { DeviceKey.Hash(key) }));

        again.Reset("alice", "console");
        Assert.That(File.ReadAllText(path), Does.Not.Contain("devices"));
    }

    [Test]
    public void CountPasswordsOnDisk()
    {
        Assert.That(AccountRegistry.CountPasswordsOnDisk(dir.Path), Is.EqualTo(2));
        File.WriteAllText(path, "this is = = not toml [");
        Assert.That(AccountRegistry.CountPasswordsOnDisk(dir.Path), Is.EqualTo(0));
        File.Delete(path);
        Assert.That(AccountRegistry.CountPasswordsOnDisk(dir.Path), Is.EqualTo(0));
        Directory.CreateDirectory(path);
        Assert.That(AccountRegistry.CountPasswordsOnDisk(dir.Path), Is.EqualTo(0));
    }

    [Test]
    public void Ban_OfAnOnlinePlayer_DisconnectsWithT4AndReason()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice");
        registry.Ban("alice", "grief", "console");
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.EqualTo(AccountTexts.BannedWithReason("grief")));
        Assert.That(info, Does.Contain("Disconnected Alice: banned."));
    }

    [Test]
    public void Remove_DisconnectsWithT11_AndForgetsTheFactionMemory()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice");
        registry.Remove("alice", "console");
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.EqualTo(AccountTexts.Removed));
        Assert.That(info, Does.Contain("Disconnected Alice: account removed."));
        Assert.That(memory.MembersOf(31), Does.Not.Contain("alice"));
    }

    [Test]
    public void Reset_DisconnectsWithT12()
    {
        var registry = Loaded();
        var player = AccountTestPlayers.AddPlaying(server, "Alice");
        registry.Reset("alice", "console");
        Assert.That(AccountTestPlayers.Conn(player).CloseText, Is.EqualTo(AccountTexts.LoginReset));
        Assert.That(info, Does.Contain("Disconnected Alice: password reset."));
    }

    [Test]
    public void IsOnline_CountsOnlyAVerifiedSession()
    {
        var registry = Loaded();
        AccountTestPlayers.AddPlaying(server, "Alice", verified: false);
        AccountTestPlayers.AddPlaying(server, "Dylan");
        Assert.That(registry.IsOnline("alice"), Is.False);
        Assert.That(registry.IsOnlineWithoutLogin("alice"), Is.True);
        Assert.That(registry.IsOnline("dylan"), Is.True);
        Assert.That(registry.IsOnlineWithoutLogin("dylan"), Is.False);
        Assert.That(registry.IsOnline("bob"), Is.False);
        Assert.That(registry.IsOnlineWithoutLogin("bob"), Is.False);
    }

    private static string Legacy(byte seed) =>
        PasswordHash.Format(50000, Enumerable.Repeat(seed, 16).ToArray(), Enumerable.Repeat((byte)(seed + 1), 32).ToArray());

    private static string Scrammed(byte seed) =>
        ScramVerifier.FromSaltedPassword(600000, Enumerable.Repeat(seed, 16).ToArray(),
            Enumerable.Repeat((byte)(seed + 1), 32).ToArray()).Format();

    [Test]
    public void LoadAtStart_ConvertsLegacyHashes()
    {
        var carol = Legacy(1);
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("carol", "Carol", carol, "2026-11-03", Created: "2026-11-01"),
            new Account("erin", "Erin", Scrammed(5), "2026-11-05", Created: "2026-11-01")
        ]));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);

        Assert.That(registry.LoadAtStart(), Is.Null);

        ScramVerifier.TryFromStored(carol, out var verifier);
        Assert.That(registry.Find("carol")!.Hash, Is.EqualTo(verifier!.Format()));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("pbkdf2-sha256"));
        Assert.That(info, Does.Contain("Converted 1 password hashes in players.toml to login verifiers."));
        Assert.That(error, Is.Empty);

        // A file without the old form is not written at start.
        var bytes = File.ReadAllBytes(path);
        info.Clear();
        Assert.That(new AccountRegistry(server, dir.Path, TestServers.TestSecret).LoadAtStart(), Is.Null);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        Assert.That(info, Has.None.StartsWith("Converted"));
    }

    [Test]
    public void LoadAtStart_WhenTheConversionCannotWrite_StillStarts()
    {
        // P4: the account stays in the old form in memory and logs in through the gate.
        var secret = TestServers.TestSecret;
        var salt = Enumerable.Repeat((byte)7, PasswordHash.SaltBytes).ToArray();
        var old = PasswordHash.Format(TestLogin.Iterations, salt,
            TestLogin.Hasher.SaltedPassword("carol-password-0000", salt, TestLogin.Iterations));
        File.WriteAllText(path, AccountFile.Serialize([new Account("carol", "Carol", old, "2026-11-03")]));
        var before = File.ReadAllBytes(path);
        var registry = new AccountRegistry(server, dir.Path, secret)
        {
            Serializer = _ => throw new InvalidOperationException("disk")
        };

        Assert.That(registry.LoadAtStart(), Is.Null);
        Assert.That(registry.Find("carol")!.Hash, Is.EqualTo(old));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(error, Does.Contain("Could not save players.toml: InvalidOperationException. The change was not applied."));

        var exchange = TestLogin.Exchange("carol", Multiplayer.Common.Networking.Packet.LoginIntent.Login,
            Multiplayer.Common.Networking.Packet.LoginMode.Accounts, "carol-password-0000");
        var round = registry.Logins.Start("carol", exchange.Start.intent, exchange.Start.clientNonce, null, out _)!;
        var decision = registry.Logins.Decide(round, exchange.Answer(round.Challenge)!.Value, false);
        Assert.That(decision.Accepted, Is.True);
        Assert.That(exchange.CheckResult(new Multiplayer.Common.Networking.Packet.ServerLoginResultPacket(
            decision.ServerSignature!)), Is.True);
    }

    [Test]
    public void ConvertLegacyHashes_RewritesEveryPbkdf2Entry()
    {
        var carol = Legacy(1);
        var dan = Legacy(3);
        var erin = Scrammed(5);
        var guest = new Account("guest", "Guest", Created: "2026-11-02");
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("carol", "Carol", carol, "2026-11-03", Admin: true, Created: "2026-11-01",
                DeviceHashes: new[] { Convert.ToBase64String(new byte[32]) }),
            new Account("dan", "Dan", dan, "2026-11-04", Created: "2026-11-01"),
            new Account("erin", "Erin", erin, "2026-11-05", Created: "2026-11-01"),
            guest
        ]));
        var registry = ReadWithoutConversion();

        Assert.That(registry.ConvertLegacyHashes(), Is.EqualTo(2));

        var text = File.ReadAllText(path);
        Assert.That(text, Does.Not.Contain("pbkdf2-sha256"));
        var disk = OnDisk();
        ScramVerifier.TryFromStored(carol, out var carolVerifier);
        ScramVerifier.TryFromStored(dan, out var danVerifier);
        Assert.That(disk.Single(a => a.Key == "carol").Hash, Is.EqualTo(carolVerifier!.Format()));
        Assert.That(disk.Single(a => a.Key == "dan").Hash, Is.EqualTo(danVerifier!.Format()));
        Assert.That(disk.Single(a => a.Key == "erin").Hash, Is.EqualTo(erin));
        Assert.That(disk.Single(a => a.Key == "guest").Hash, Is.Null);

        var c = disk.Single(a => a.Key == "carol");
        Assert.That(c.Admin, Is.True);
        Assert.That(c.PasswordSet, Is.EqualTo("2026-11-03"));
        Assert.That(c.Created, Is.EqualTo("2026-11-01"));
        Assert.That(c.Devices, Is.EqualTo(new[] { Convert.ToBase64String(new byte[32]) }));
        Assert.That(registry.Find("carol")!.Hash, Is.EqualTo(carolVerifier.Format()));
        Assert.That(info, Does.Contain("Converted 2 password hashes in players.toml to login verifiers."));

        var bytes = File.ReadAllBytes(path);
        Assert.That(registry.ConvertLegacyHashes(), Is.EqualTo(0));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
    }

    [Test]
    public void ConvertLegacyHashes_KeepsMemoryWhenTheWriteFails()
    {
        var old = Legacy(1);
        File.WriteAllText(path, AccountFile.Serialize([new Account("carol", "Carol", old, "2026-11-03")]));
        var registry = ReadWithoutConversion();
        var before = File.ReadAllBytes(path);
        registry.Serializer = _ => throw new InvalidOperationException("disk");

        Assert.That(registry.ConvertLegacyHashes(), Is.EqualTo(0));
        Assert.That(registry.Find("carol")!.Hash, Is.EqualTo(old));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    // The file applied as a reload applies it, which converts nothing.
    private AccountRegistry ReadWithoutConversion()
    {
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        registry.Apply(registry.ReadFile());
        info.Clear();
        return registry;
    }

    [Test]
    public void IterationCounts_ListsEveryHash()
    {
        File.WriteAllText(path, AccountFile.Serialize(
        [
            new Account("carol", "Carol", Legacy(1), "2026-11-03"),
            new Account("erin", "Erin", Scrammed(5), "2026-11-05"),
            new Account("guest", "Guest")
        ]));
        var registry = Loaded();

        Assert.That(registry.IterationCounts, Is.EquivalentTo(new[] { 50000, 600000 }));
    }
}
