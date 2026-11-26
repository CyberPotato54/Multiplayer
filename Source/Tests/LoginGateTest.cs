using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LoginGateTest
{
    private const string ServerPassword = "invite-password-123";
    private const string CarolPassword = "carol-password-123";
    private const string MalloryPassword = "mallory-password-1";
    private const string DylanPassword = "dylan-password-123";
    private const string NewPassword = "a brand new phrase";
    private const string KnownKey = "AAAAAAAAAAAAAAAAAAAAAA";
    private const string OtherKey = "BBBBBBBBBBBBBBBBBBBBBB";
    private const int Iterations = 50000;

    private sealed class FakeAccounts(CountingHasher hasher) : IAccountTable
    {
        public readonly Dictionary<string, Account> Map = new();
        public int Highest = Iterations;
        public SetPasswordStatus Status = SetPasswordStatus.Stored;
        public readonly List<(string Key, string Spelling, string Password, string? Expected, string? Device)> SetCalls = [];
        public readonly List<(string Key, string Device)> DeviceCalls = [];
        public readonly List<string?> ExpectedHashes = [];
        public Action<string>? AfterWrite;

        public Account? Find(string key) => Map.TryGetValue(key, out var a) ? a : null;

        public int HighestIterations => Highest;

        public SetPasswordStatus SetPassword(string key, string spelling, string newPassword, string? expectedHash,
            string? deviceKey)
        {
            SetCalls.Add((key, spelling, newPassword, expectedHash, deviceKey));
            if (Status != SetPasswordStatus.Stored) return Status;
            var old = Find(key) ?? new Account(key, spelling);
            var devices = old.Devices.ToList();
            if (deviceKey != null && !devices.Contains(DeviceKey.Hash(deviceKey))) devices.Add(DeviceKey.Hash(deviceKey));
            Map[key] = old with
            {
                Name = spelling, Hash = hasher.Create(newPassword), PasswordSet = "2026-11-15", DeviceHashes = devices
            };
            AfterWrite?.Invoke(key);
            return Status;
        }

        public bool AddDevice(string key, string deviceKey, string? expectedHash = null)
        {
            DeviceCalls.Add((key, deviceKey));
            ExpectedHashes.Add(expectedHash);
            AfterWrite?.Invoke(key);
            var current = Find(key);
            return current?.Hash != null && (expectedHash == null || current.Hash == expectedHash);
        }
    }

    private sealed class CountingHasher : ICredentialHasher
    {
        public readonly List<int> Verified = [];
        public readonly List<int> Spent = [];
        public int Creates;

        public int Total => Verified.Sum() + Spent.Sum();

        public string Create(string password)
        {
            Creates++;
            return PasswordHash.Create(password, Iterations);
        }

        public bool Verify(string password, string hash)
        {
            Verified.Add(PasswordHash.IterationsOf(hash));
            return Pbkdf2Hasher.Instance.Verify(password, hash);
        }

        public void Spend(int iterations) => Spent.Add(iterations);
    }

    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private FakeAccounts accounts = null!;
    private CountingHasher hasher = null!;
    private LoginGate gate = null!;
    private string carolHash = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        server = TestServers.Standalone();
        events = new EventRecorder(server);
        hasher = new CountingHasher();
        accounts = new FakeAccounts(hasher);

        carolHash = PasswordHash.Create(CarolPassword, Iterations);
        Add(new Account("carol", "Carol", carolHash, "2026-11-01", DeviceHashes: [DeviceKey.Hash(KnownKey)]));
        Add(new Account("mallory", "Mallory", PasswordHash.Create(MalloryPassword, Iterations), Banned: true));
        Add(new Account("dylan", "Dylan", PasswordHash.Create(DylanPassword, Iterations), Admin: true));
        Add(new Account("bob", "Bob"));
        Add(new Account("eve", "Eve", Banned: true));
        gate = new LoginGate(server, accounts, hasher);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Assert.That(error, Is.Empty);
    }

    private void Add(Account a) => accounts.Map[a.Key] = a;

    private LoginDecision Decide(string name, string? field, bool bootstrap = false, string? serverPassword = ServerPassword) =>
        gate.Decide(name, field, serverPassword, bootstrap);

    private void Tick(int seconds)
    {
        for (var i = 0; i < seconds; i++) gate.OnSecond();
    }

    private void Wrong(string name, int times)
    {
        for (var i = 0; i < times; i++) Decide(name, "guess");
    }

    private static void AssertText(LoginDecision d, string text)
    {
        Assert.That(d.Accepted, Is.False);
        Assert.That(d.Text, Is.EqualTo(text));
        Assert.That(d.Reason, Is.Null);
    }

    private static void AssertBad(LoginDecision d)
    {
        Assert.That(d.Accepted, Is.False);
        Assert.That(d.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(d.Text, Is.Null);
    }

    private int Failures(string recordKey) => gate.Limiter.FailuresOf(recordKey);

    private static string Set(string serverPw, string? key = null) => LoginField.BuildSet(serverPw, NewPassword, key);

    // Rows 1 to 3

    [Test]
    public void Row1_PlainPasswordMatches()
    {
        var d = Decide("carol", CarolPassword);
        Assert.That(d.Accepted, Is.True);
        Assert.That(d.Account!.Key, Is.EqualTo("carol"));
        Assert.That(info, Does.Contain("Login: carol (verified)."));
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void Row1_KeyForm_WithAKnownKey()
    {
        Assert.That(Decide("carol", LoginField.BuildKey(KnownKey, CarolPassword)).Accepted, Is.True);
        Assert.That(accounts.DeviceCalls, Is.Empty);
    }

    [Test]
    public void Row1_KeyForm_WithAnUnknownKey_StoresTheDevice()
    {
        Assert.That(Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword)).Accepted, Is.True);
        Assert.That(accounts.DeviceCalls, Is.EqualTo(new[] { ("carol", OtherKey) }));
        // The gate names the hash the password was verified against, so a hand edit that lands first stores nothing.
        Assert.That(accounts.ExpectedHashes, Is.EqualTo(new[] { accounts.Map["carol"].Hash }));
    }

    [Test]
    public void Row1_AdminLine()
    {
        Assert.That(Decide("dylan", DylanPassword).Accepted, Is.True);
        Assert.That(info, Does.Contain("Login: dylan (verified, admin)."));
    }

    [Test]
    public void Row2_ChangeForm_StoresTheNewPassword()
    {
        var d = Decide("carol", LoginField.BuildChange(CarolPassword, NewPassword, null));
        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls, Is.EqualTo(new[] { ("carol", "carol", NewPassword, (string?)carolHash, (string?)null) }));
        Assert.That(hasher.Creates, Is.EqualTo(1));
        Assert.That(hasher.Verified.Count, Is.EqualTo(1));
    }

    [Test]
    public void Row2_ChangeForm_PassesTheKeyOn()
    {
        Decide("carol", LoginField.BuildChange(CarolPassword, NewPassword, OtherKey));
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(OtherKey));
    }

    [TestCase("short-one-1")]
    [TestCase("x")]
    [TestCase("with a\u0001control")]
    [TestCase("carol")]
    [TestCase(ServerPassword)]
    [TestCase("password1234")]
    public void Row3_ChangeForm_WithABadNewPassword(string bad)
    {
        var d = Decide("carol", LoginField.BuildChange(CarolPassword, bad, null));
        AssertText(d, AccountTexts.PasswordNotAllowed);
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void Row3_ChangeForm_With129Characters()
    {
        var d = Decide("carol", LoginField.BuildChange(CarolPassword, new string('x', 129), null));
        AssertText(d, AccountTexts.PasswordNotAllowed);
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    // Rows 4 to 7

    [TestCase("carol", false)]
    [TestCase("mallory", false)]
    [TestCase("dylan", true)]
    public void Row4_SetFormForAClaimedName_IsT3_AndNeverConsultsItsHash(string name, bool bootstrap)
    {
        accounts.Highest = 60000;
        // The form's new password is the account's own, so a mistaken check of it against the hash would accept.
        var own = name switch { "carol" => CarolPassword, "mallory" => MalloryPassword, _ => DylanPassword };
        var d = Decide(name, LoginField.BuildSet(ServerPassword, own, null), bootstrap);
        AssertText(d, AccountTexts.HasPassword);
        Assert.That(Failures(name), Is.EqualTo(0));
        Assert.That(hasher.Verified, Is.EqualTo(new[] { 60000 }));
    }

    [Test]
    public void Row4_SetFormWithAWrongServerPassword()
    {
        accounts.Highest = 60000;
        AssertBad(Decide("carol", Set("not the server password")));
        Assert.That(hasher.Verified, Is.EqualTo(new[] { 60000 }));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [TestCase("plain")]
    [TestCase("change")]
    [TestCase("key")]
    public void Row5_BannedWithItsPassword(string form)
    {
        var field = form switch
        {
            "plain" => MalloryPassword,
            "change" => LoginField.BuildChange(MalloryPassword, NewPassword, null),
            _ => LoginField.BuildKey(OtherKey, MalloryPassword)
        };
        AssertText(Decide("mallory", field), AccountTexts.Banned);
        Assert.That(info, Does.Contain("Login refused for mallory: banned."));
        Assert.That(Failures("mallory"), Is.EqualTo(0));
    }

    [TestCase("plain")]
    [TestCase("change")]
    [TestCase("key")]
    public void Row5_BannedWithAReason_NamesTheReason(string form)
    {
        Add(accounts.Map["mallory"] with { BanReason = "griefing" });
        var field = form switch
        {
            "plain" => MalloryPassword,
            "change" => LoginField.BuildChange(MalloryPassword, NewPassword, null),
            _ => LoginField.BuildKey(OtherKey, MalloryPassword)
        };
        AssertText(Decide("mallory", field), AccountTexts.BannedWithReason("griefing"));
        Assert.That(Failures("mallory"), Is.EqualTo(0));
    }

    [Test]
    public void Row6_ServerPasswordAloneForANameWithAPassword()
    {
        AssertText(Decide("carol", ServerPassword), AccountTexts.HasPassword);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(info, Does.Contain("Login refused for carol: the name has a password already."));
    }

    [Test]
    public void Row2_ChangeFormWhoseCurrentPasswordIsTheServerPassword_IsAPlainFailure()
    {
        // A change form carries no server proof, so the server password is a wrong current password here, not T3.
        AssertBad(Decide("carol", LoginField.BuildChange(ServerPassword, NewPassword, null)));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [TestCase(KnownKey)]
    [TestCase(OtherKey)]
    public void Row6_KeyFormWithTheServerPassword_IsT3(string key)
    {
        AssertText(Decide("carol", LoginField.BuildKey(key, ServerPassword)), AccountTexts.HasPassword);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(Failures("carol/" + DeviceKey.Hash(KnownKey)), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(accounts.DeviceCalls, Is.Empty);
    }

    [Test]
    public void Row7_AnythingElseForANameWithAPassword()
    {
        AssertBad(Decide("carol", "guess"));
        Assert.That(Failures("carol"), Is.EqualTo(1));
    }

    // Rows 8 to 13

    [Test]
    public void Row8_UnclaimedWithTheServerPassword()
    {
        var before = info.Count;
        AssertText(Decide("bob", ServerPassword), AccountTexts.SetupRequired);
        Assert.That(info.Count, Is.EqualTo(before));
    }

    [Test]
    public void Row9_UnclaimedSetForm()
    {
        var d = Decide("Bob", Set(ServerPassword));
        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls, Is.EqualTo(new[] { ("bob", "Bob", NewPassword, (string?)null, (string?)null) }));
        Assert.That(hasher.Verified.Count, Is.EqualTo(1));
        Assert.That(hasher.Creates, Is.EqualTo(1));
        Assert.That(info, Does.Contain("Login: Bob (verified)."));
    }

    [Test]
    public void Row9_PassesTheKeyOn()
    {
        Decide("bob", Set(ServerPassword, OtherKey));
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(OtherKey));
    }

    [TestCase(SetPasswordStatus.NotStored)]
    [TestCase(SetPasswordStatus.Stale)]
    public void Row9_WhenThePasswordIsNotStored(SetPasswordStatus status)
    {
        accounts.Status = status;
        AssertText(Decide("bob", Set(ServerPassword)), AccountTexts.SaveFailed);
    }

    [Test]
    public void Row10_UnclaimedSetForm_WithABadNewPassword()
    {
        var d = Decide("bob", LoginField.BuildSet(ServerPassword, "short", null));
        AssertText(d, AccountTexts.PasswordNotAllowed);
        Assert.That(info, Does.Contain("Login refused for bob: the new password breaks the rules."));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void Row11_UnclaimedAndBanned()
    {
        AssertText(Decide("eve", ServerPassword), AccountTexts.Banned);
        AssertText(Decide("eve", Set(ServerPassword)), AccountTexts.Banned);
    }

    [Test]
    public void Row12_NoEntry()
    {
        AssertText(Decide("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Decide("zed", Set(ServerPassword)), AccountTexts.NotListed);
    }

    [Test]
    public void Row13_WrongPasswordForUnclaimedAndUnknown()
    {
        AssertBad(Decide("bob", "guess"));
        AssertBad(Decide("zed", "guess"));
        Assert.That(Failures("bob"), Is.EqualTo(1));
        Assert.That(Failures("zed"), Is.EqualTo(1));
    }

    [Test]
    public void Row13_NoServerPasswordSet()
    {
        AssertBad(Decide("bob", "anything", serverPassword: null));
        AssertBad(Decide("bob", "", serverPassword: null));
        AssertBad(Decide("zed", "", serverPassword: ""));
        Assert.That(Failures("bob"), Is.EqualTo(2));
    }

    [Test]
    public void Row8_KeyFormWithTheServerPassword_IsT1()
    {
        AssertText(Decide("bob", LoginField.BuildKey(OtherKey, ServerPassword)), AccountTexts.SetupRequired);
        Assert.That(Failures("bob"), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void FormsThatAreNotUnderstood_AreBadGamePassword()
    {
        var fields = new[]
        {
            "a\nb", "set\nx\ny\nnot-a-key", "reset\nx\ny", "key\n" + new string('A', 21) + "\npassword",
            LoginField.BuildChange("x", NewPassword, null)
        };
        foreach (var name in new[] { "bob", "zed" })
        foreach (var field in fields)
        {
            Tick(10);
            hasher.Verified.Clear();
            var failures = Failures(name);
            var serverFailures = Failures(LoginLimiter.ServerRecord);
            AssertBad(Decide(name, field));
            Assert.That(hasher.Verified.Count, Is.EqualTo(1), name);
            // No field of the list is a guess: the name's record counts it and the server record does not.
            Assert.That(Failures(name), Is.EqualTo(failures + 1), name);
            Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(serverFailures), name);
        }

        foreach (var field in fields.Take(4))
        {
            Tick(10);
            hasher.Verified.Clear();
            AssertBad(Decide("carol", field));
            Assert.That(hasher.Verified.Count, Is.EqualTo(1));
        }
    }

    // Order of checks and limits

    [TestCase("ab", MpDisconnectReason.UsernameLength)]
    [TestCase("bad-name", MpDisconnectReason.UsernameChars)]
    [TestCase("carol\n", MpDisconnectReason.UsernameChars)]
    public void NameChecksComeFirst(string name, MpDisconnectReason reason)
    {
        var d = Decide(name, "x");
        Assert.That(d.Reason, Is.EqualTo(reason));
        Assert.That(hasher.Verified, Is.Empty);
        Assert.That(hasher.Spent, Is.Empty);
    }

    [Test]
    public void FieldOver300_TakesATokenAndIsAFailureWithoutADerivation()
    {
        AssertBad(Decide("carol", new string('x', 301)));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(hasher.Verified, Is.Empty);
        for (var i = 0; i < 9; i++) Decide("zed", "x");
        AssertText(Decide("zed", "x"), AccountTexts.OverBudget);

        Tick(1);
        hasher.Verified.Clear();
        Decide("carol", new string('x', 300));
        Assert.That(hasher.Verified.Count, Is.EqualTo(1));
    }

    [Test]
    public void NoBudget_GivesT6AndNothingElse()
    {
        for (var i = 0; i < 10; i++) Decide("bob", "guess");
        hasher.Verified.Clear();
        var failures = Failures("bob");
        AssertText(Decide("bob", "guess"), AccountTexts.OverBudget);
        Assert.That(hasher.Verified, Is.Empty);
        Assert.That(Failures("bob"), Is.EqualTo(failures));
    }

    [Test]
    public void EveryRow_RunsOneVerificationDerivation()
    {
        accounts.Highest = 60000;
        Add(accounts.Map["dylan"] with { Hash = PasswordHash.Create(DylanPassword, 60000) });
        // Name, field, whether the verified hash is a dummy at the highest count, creates.
        var cases = new (string Name, string Field, bool Dummy, int Creates)[]
        {
            ("carol", CarolPassword, false, 0),
            ("carol", LoginField.BuildChange(CarolPassword, "short", null), false, 0),
            ("carol", LoginField.BuildChange(CarolPassword, NewPassword, null), false, 1),
            ("carol", Set(ServerPassword), true, 0),
            ("mallory", MalloryPassword, false, 0),
            ("carol", ServerPassword, false, 0),
            ("carol", "guess", false, 0),
            ("bob", ServerPassword, true, 0),
            ("bob", Set(ServerPassword), true, 1),
            ("bob", LoginField.BuildSet(ServerPassword, "short", null), true, 0),
            ("eve", ServerPassword, true, 0),
            ("zed", ServerPassword, true, 0),
            ("zed", "guess", true, 0)
        };
        foreach (var c in cases)
        {
            Tick(2);
            hasher.Verified.Clear();
            hasher.Creates = 0;
            Decide(c.Name, c.Field);
            var label = c.Name + " " + c.Field.Replace('\n', '|');
            Assert.That(hasher.Verified.Count, Is.EqualTo(1), label);
            Assert.That(hasher.Creates, Is.EqualTo(c.Creates), label);
            if (c.Dummy) Assert.That(hasher.Verified[0], Is.EqualTo(60000), label);
            if (c.Name == "bob") accounts.Map["bob"] = new Account("bob", "Bob");
        }
    }

    [Test]
    public void EveryAnswerWithoutASecret_CostsTheHighestCount()
    {
        accounts.Highest = 60000;
        Add(accounts.Map["dylan"] with { Hash = PasswordHash.Create(DylanPassword, 60000) });
        foreach (var name in new[] { "carol", "dylan", "bob", "zed" })
        {
            Tick(3);
            hasher.Verified.Clear();
            hasher.Spent.Clear();
            AssertBad(Decide(name, "guess"));
            Assert.That(hasher.Total, Is.EqualTo(60000), name);
        }

        Wrong("carol", 4);
        Tick(10);
        hasher.Verified.Clear();
        hasher.Spent.Clear();
        AssertText(Decide("carol", "guess"), AccountTexts.Locked);
        Assert.That(hasher.Total, Is.EqualTo(60000));
    }

    [Test]
    public void SetForm_ForAClaimedName_NeverConsultsItsHash()
    {
        accounts.Highest = 60000;
        AssertText(Decide("carol", LoginField.BuildSet(ServerPassword, CarolPassword, null)), AccountTexts.HasPassword);
        Assert.That(hasher.Verified, Is.EqualTo(new[] { 60000 }));
        Assert.That(hasher.Spent, Is.Empty);
    }

    private static string FieldFor(string form, string password, string serverPw) => form switch
    {
        "plain" => password,
        "set" => LoginField.BuildSet(serverPw, "x-new-password-1", null),
        "change" => LoginField.BuildChange(password, NewPassword, null),
        _ => LoginField.BuildKey(OtherKey, password)
    };

    [Test]
    public void NoAnswerRevealsAMatchWithoutCountingAFailure(
        [Values("plain", "set", "change", "key")] string form,
        [Values("plain", "banned", "bootstrap", "adminbootstrap", "locked", "serverlocked")] string state)
    {
        var name = state switch { "banned" => "mallory", "adminbootstrap" => "dylan", _ => "carol" };
        var password = state switch { "banned" => MalloryPassword, "adminbootstrap" => DylanPassword, _ => CarolPassword };
        // A set form is right with the server password; the account's own password never matters to it.
        var right = FieldFor(form, password, ServerPassword);
        var wrong = form == "set" ? FieldFor(form, password, "wrong-server") : FieldFor(form, "guess", ServerPassword);
        var bootstrap = state is "bootstrap" or "adminbootstrap";
        if (state == "locked")
        {
            // The name's lock is tested alone: the failures also locked the server record, which is lifted here.
            Wrong(name, 5);
            gate.Limiter.Unlock(LoginLimiter.ServerRecord);
            Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
            Assert.That(gate.Limiter.IsLocked(name), Is.True);
        }

        if (state == "serverlocked") LockServerRecord();

        Tick(10);
        var before = Failures(name);
        var a = Decide(name, right, bootstrap);
        if (state == "serverlocked" && form == "set")
        {
            // The server record suppresses the server password's answers: the right one is the plain failure.
            Tick(10);
            Assert.That(a, Is.EqualTo(Decide(name, wrong, bootstrap)));
            return;
        }

        var afterRight = Failures(name);
        Tick(10);
        var b = Decide(name, wrong, bootstrap);
        var afterWrong = Failures(name);

        Assert.That(afterRight, Is.EqualTo(before), "the matching attempt counted a failure");
        // While the name's record is locked, every form gets the same answer, so the lock reveals no match.
        if (state == "locked") Assert.That(a, Is.EqualTo(b), $"{form}: every form of a locked name gets the same answer");
        else if (a != b)
            Assert.That(afterWrong, Is.GreaterThan(afterRight), $"{form}/{state}: answers differ without a failure");
    }

    [Test]
    public void LockedName_RightPasswordGetsT5()
    {
        accounts.Highest = 60000;
        Wrong("carol", 5);
        Tick(10);
        hasher.Verified.Clear();
        var before = Failures("carol");
        AssertText(Decide("carol", CarolPassword), AccountTexts.Locked);
        Assert.That(Failures("carol"), Is.EqualTo(before));
        Assert.That(hasher.Verified, Is.EqualTo(new[] { accounts.Highest }));
    }

    [TestCase("carol")]
    [TestCase("bob")]
    [TestCase("zed")]
    public void LockedName_WrongPasswordGetsT5ForEveryKindOfName(string name)
    {
        Wrong(name, 5);
        Tick(10);
        AssertText(Decide(name, "guess"), AccountTexts.Locked);
    }

    [Test]
    public void LockedName_ServerPasswordAnswersAsTheTable()
    {
        // Ruling A33a: a lock of the record that applies suppresses the server password's answers, so the right
        // server password gets the plain failure (T5) and no T1, T2, T3 or set-up.
        foreach (var n in new[] { "bob", "zed", "carol" })
        {
            Tick(5);
            Wrong(n, 5);
        }

        Tick(10);
        AssertText(Decide("bob", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("zed", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("carol", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("bob", Set(ServerPassword)), AccountTexts.Locked);
        AssertText(Decide("carol", Set(ServerPassword)), AccountTexts.Locked);
        // After the locks end the table answers again, and a first login passes.
        Tick(60);
        AssertText(Decide("bob", ServerPassword), AccountTexts.SetupRequired);
        AssertText(Decide("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Decide("carol", ServerPassword), AccountTexts.HasPassword);
        Assert.That(Decide("bob", Set(ServerPassword)).Accepted, Is.True);
    }

    [Test]
    public void LockedNamesRecord_AloneSuppressesTheServerPasswordsAnswers()
    {
        foreach (var n in new[] { "bob", "zed", "carol" })
        {
            Tick(5);
            Wrong(n, 5);
        }

        // Only the names' records stay locked, so the lock of the record that applies is tested alone.
        gate.Limiter.Unlock(LoginLimiter.ServerRecord);
        Tick(10);
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
        AssertText(Decide("bob", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("zed", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("carol", ServerPassword), AccountTexts.Locked);
        AssertText(Decide("carol", LoginField.BuildKey(OtherKey, ServerPassword)), AccountTexts.Locked);
        AssertText(Decide("bob", Set(ServerPassword)), AccountTexts.Locked);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    private void LockServerRecord()
    {
        foreach (var n in new[] { "zed", "yan", "xia", "wes", "val" }) Decide(n, "guess");
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
        Tick(10);
    }

    [Test]
    public void EveryWrongPlainKeyOrSetField_CountsOnTheServerRecord()
    {
        Decide("carol", "guess");
        Tick(1);
        Decide("zed", LoginField.BuildKey(OtherKey, "guess"));
        Tick(1);
        Decide("bob", LoginField.BuildSet("wrong-server", NewPassword, null));
        Tick(1);
        Decide("carol", LoginField.BuildKey(KnownKey, "guess"));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(4));
    }

    [Test]
    public void ChangeFormsOversizeAndNotUnderstoodFields_DoNotCountOnTheServerRecord()
    {
        Decide("carol", LoginField.BuildChange("guess", NewPassword, null));
        Tick(1);
        Decide("carol", "a\nb");
        Tick(1);
        Decide("carol", new string('x', 301));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void AnAttemptDuringALockOfItsRecord_DoesNotCountOnTheServerRecord()
    {
        Wrong("carol", 5);
        Assert.That(gate.Limiter.IsLocked("carol"), Is.True);
        gate.Limiter.Unlock(LoginLimiter.ServerRecord);
        Tick(1);
        Decide("carol", "guess");
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void GuessesSpreadOverNames_LockTheServerRecord_AndTheRightServerPasswordGetsAFailure()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.IsLocked("dylan"), Is.False);
        AssertBad(Decide("dylan", ServerPassword));
        AssertBad(Decide("dylan", LoginField.BuildKey(OtherKey, ServerPassword)));
        AssertBad(Decide("dylan", Set(ServerPassword)));
        AssertBad(Decide("bob", ServerPassword));
        AssertBad(Decide("bob", Set(ServerPassword)));
        AssertBad(Decide("newbie", ServerPassword));
        Assert.That(Failures("dylan"), Is.EqualTo(3));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void ServerRecordLocked_TheRightAccountPasswordIsStillAccepted()
    {
        LockServerRecord();
        Assert.That(Decide("dylan", DylanPassword).Accepted, Is.True);
        Assert.That(Decide("carol", LoginField.BuildKey(KnownKey, CarolPassword)).Accepted, Is.True);
    }

    [Test]
    public void ServerRecordLocked_AnswersAgainWhenTheLockEnds()
    {
        LockServerRecord();
        Tick(60);
        AssertText(Decide("dylan", ServerPassword), AccountTexts.HasPassword);
        AssertText(Decide("bob", ServerPassword), AccountTexts.SetupRequired);
        Assert.That(Decide("bob", Set(ServerPassword)).Accepted, Is.True);
    }

    [Test]
    public void ServerRecord_IsClearedWhenTheServerPasswordChanges()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);

        // The first call with a different server password clears #server before it decides.
        AssertText(Decide("dylan", "invite-password-789", serverPassword: "invite-password-789"), AccountTexts.HasPassword);
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));

        // The doubling level restarts too: five guesses with the new server password lock #server for 60 seconds again.
        foreach (var n in new[] { "zed", "yan", "xia", "wes", "val" })
            Decide(n, "guess", serverPassword: "invite-password-789");
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
        Assert.That(info.Count(l => l == "Setups with the server password are locked for 60 seconds after 5 failed logins."),
            Is.EqualTo(2));
    }

    [Test]
    public void ServerRecord_IsKeptWhileTheServerPasswordStaysTheSame()
    {
        LockServerRecord();
        AssertBad(Decide("dylan", ServerPassword));
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
    }

    [Test]
    public void ServerRecordLock_IsEndedByUnlock()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.Unlock(LoginLimiter.ServerRecord), Is.True);
        AssertText(Decide("dylan", ServerPassword), AccountTexts.HasPassword);
    }

    [Test]
    public void ServerRecordLock_LogsAndRaisesItsOwnLine()
    {
        LockServerRecord();
        Assert.That(info, Does.Contain(
            "Setups with the server password are locked for 60 seconds after 5 failed logins."));
        var e = events.Events.Single(x => x.Kind == "login.locked");
        Assert.That(e.Text, Is.EqualTo("Setups with the server password are locked for 60 seconds."));
        Assert.That(e.Player, Is.Null);
    }

    [Test]
    public void ServerRecordLocked_ASetFormForAnUnclaimedName_CountsAFailureOnItsRecord()
    {
        LockServerRecord();
        var before = Failures("bob");
        AssertBad(Decide("bob", Set(ServerPassword)));
        Assert.That(Failures("bob"), Is.EqualTo(before + 1));
    }

    [Test]
    public void LockedName_KnownDeviceKey_RightPasswordIsAccepted()
    {
        Wrong("carol", 5);
        Tick(10);
        Assert.That(Decide("carol", LoginField.BuildKey(KnownKey, CarolPassword)).Accepted, Is.True);
    }

    [Test]
    public void KnownDeviceKey_WrongPasswordsLockOnlyThatKey()
    {
        var device = "carol/" + DeviceKey.Hash(KnownKey);
        for (var i = 0; i < 5; i++) AssertBad(Decide("carol", LoginField.BuildKey(KnownKey, "guess")));
        Tick(10);
        AssertText(Decide("carol", LoginField.BuildKey(KnownKey, "guess")), AccountTexts.Locked);
        Assert.That(gate.Limiter.IsLocked(device), Is.True);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(Decide("carol", CarolPassword).Accepted, Is.True);
    }

    [Test]
    public void LockedName_UnknownKey_GetsT5()
    {
        Wrong("carol", 5);
        Tick(10);
        AssertText(Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword)), AccountTexts.Locked);
    }

    [Test]
    public void DeviceKey_IsStoredOnlyAfterTheRightPassword()
    {
        Decide("carol", LoginField.BuildKey(OtherKey, "guess"));
        Assert.That(accounts.DeviceCalls, Is.Empty);
        Tick(2);
        Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword));
        Assert.That(accounts.DeviceCalls.Count, Is.EqualTo(1));
        Tick(2);
        Decide("bob", Set(ServerPassword, OtherKey));
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(OtherKey));
    }

    [Test]
    public void WithoutASecret_EveryNameGetsBadGamePassword()
    {
        foreach (var name in new[] { "carol", "mallory", "bob", "eve", "zed" })
        {
            Tick(2);
            AssertBad(Decide(name, "guess"));
        }
    }

    [Test]
    public void ChangeForm_ThenTheOldPasswordFails()
    {
        Assert.That(Decide("carol", LoginField.BuildChange(CarolPassword, NewPassword, null)).Accepted, Is.True);
        Tick(2);
        AssertBad(Decide("carol", CarolPassword));
        Tick(2);
        Assert.That(Decide("carol", NewPassword).Accepted, Is.True);
    }

    [Test]
    public void Bootstrap_AdminPasses_PlayerAndFirstLoginGetT10()
    {
        Assert.That(Decide("dylan", DylanPassword, bootstrap: true).Accepted, Is.True);
        AssertText(Decide("carol", CarolPassword, bootstrap: true), AccountTexts.SetupAdminsOnly);
        AssertText(Decide("bob", Set(ServerPassword), bootstrap: true), AccountTexts.SetupAdminsOnly);
        AssertText(Decide("bob", ServerPassword, bootstrap: true), AccountTexts.SetupAdminsOnly);
    }

    // Plan M task 6: a listed player who proves their own password during the setup is refused as before, and the
    // decision names the account, so the join sends the planned mod list before the refusal.
    [Test]
    public void Bootstrap_AListedPlayersRightPassword_IsRefused_WithTheProvedAccount()
    {
        var d = Decide("carol", CarolPassword, bootstrap: true);
        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(d.ProvedInSetup?.Key, Is.EqualTo("carol"));
        Assert.That(d.ProvedInSetup!.Name, Is.EqualTo("Carol"));
        Assert.That(d.ProvedInSetup.Admin, Is.False);
        Assert.That(Failures("carol"), Is.EqualTo(0), "a proved password counts no failure");
        Assert.That(Decide("carol", "guess-password-x", bootstrap: true).ProvedInSetup, Is.Null);
        Assert.That(Decide("bob", ServerPassword, bootstrap: true).ProvedInSetup, Is.Null);   // server password only
        Assert.That(Decide("carol", CarolPassword).ProvedInSetup, Is.Null);                   // not in setup
        Assert.That(Decide("carol", CarolPassword).Accepted, Is.True);
    }

    // Every way to prove the own password is a proof; none of them stores anything during the setup.
    [TestCase("plain")]
    [TestCase("known key")]
    [TestCase("new key")]
    [TestCase("change")]
    public void Bootstrap_EveryFormOfTheOwnPassword_IsAProof_AndStoresNothing(string form)
    {
        var field = form switch
        {
            "plain" => CarolPassword,
            "known key" => LoginField.BuildKey(KnownKey, CarolPassword),
            "new key" => LoginField.BuildKey(OtherKey, CarolPassword),
            _ => LoginField.BuildChange(CarolPassword, NewPassword, null)
        };
        var d = Decide("carol", field, bootstrap: true);
        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(d.ProvedInSetup?.Key, Is.EqualTo("carol"));
        Assert.That(accounts.DeviceCalls, Is.Empty);
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(accounts.Map["carol"].Hash, Is.EqualTo(carolHash));
    }

    // Nothing short of the account's own password is a proof: the server password, a wrong password, a name that is
    // not listed, a banned account, a locked name and a spent budget all give no account.
    [TestCase("wrong")]
    [TestCase("server password, no password yet")]
    [TestCase("server password, set form")]
    [TestCase("server password, has a password")]
    [TestCase("unlisted, server password")]
    [TestCase("unlisted, wrong")]
    [TestCase("banned")]
    [TestCase("banned without a password")]
    [TestCase("locked")]
    [TestCase("over budget")]
    public void Bootstrap_NoProof_GivesNoAccount(string attempt)
    {
        if (attempt == "locked")
        {
            Wrong("carol", 5);
            Assert.That(gate.Limiter.IsLocked("carol"), Is.True);
            Tick(10);
        }

        if (attempt == "over budget")
            while (gate.Limiter.TryTakeDerivation()) { }

        var d = attempt switch
        {
            "wrong" => Decide("carol", "guess-password-x", bootstrap: true),
            "server password, no password yet" => Decide("bob", ServerPassword, bootstrap: true),
            "server password, set form" => Decide("bob", Set(ServerPassword), bootstrap: true),
            "server password, has a password" => Decide("carol", ServerPassword, bootstrap: true),
            "unlisted, server password" => Decide("zed", ServerPassword, bootstrap: true),
            "unlisted, wrong" => Decide("zed", "guess-password-x", bootstrap: true),
            "banned" => Decide("mallory", MalloryPassword, bootstrap: true),
            "banned without a password" => Decide("eve", ServerPassword, bootstrap: true),
            "locked" => Decide("carol", CarolPassword, bootstrap: true),
            _ => Decide("carol", CarolPassword, bootstrap: true)
        };

        Assert.That(d.Accepted, Is.False);
        Assert.That(d.ProvedInSetup, Is.Null);
        if (attempt == "locked") AssertText(d, AccountTexts.Locked);
        if (attempt == "over budget") AssertText(d, AccountTexts.OverBudget);
        if (attempt == "banned") AssertText(d, AccountTexts.BannedWithReason(null));
    }

    // An admin passes the setup with no proof attached; an account that lost the admin flag in a hand edit during the
    // login's write is refused with the account as read after the write.
    [Test]
    public void Bootstrap_AnAdmin_IsAccepted_AndADemotionDuringTheWrite_ProvesTheCurrentAccount()
    {
        var admin = Decide("dylan", DylanPassword, bootstrap: true);
        Assert.That(admin.Accepted, Is.True);
        Assert.That(admin.ProvedInSetup, Is.Null);

        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        var d = Decide("dylan", LoginField.BuildKey(OtherKey, DylanPassword), bootstrap: true);
        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(d.ProvedInSetup, Is.SameAs(accounts.Map["dylan"]));
        Assert.That(d.ProvedInSetup!.Admin, Is.False);
    }

    [Test]
    public void ADecisionWithAProvedAccount_PrintsNoAccount()
    {
        var d = Decide("carol", CarolPassword, bootstrap: true);
        Assert.That(d.ProvedInSetup, Is.Not.Null);
        Assert.That(d.ToString(), Is.EqualTo("LoginDecision { Accepted = False, Reason = , Account = <redacted> }"));
        Assert.That(d.ToString(), Does.Not.Contain("arol"));
        Assert.That(d.ToString(), Does.Not.Contain(carolHash));
    }

    [Test]
    public void Texts_AreAccountTexts()
    {
        AssertText(Decide("mallory", MalloryPassword), AccountTexts.Banned);
        Add(accounts.Map["mallory"] with { BanReason = "griefing" });
        AssertText(Decide("mallory", MalloryPassword), AccountTexts.BannedWithReason("griefing"));
        AssertText(Decide("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Decide("carol", ServerPassword), AccountTexts.HasPassword);
        AssertText(Decide("bob", ServerPassword), AccountTexts.SetupRequired);
        Tick(10);
        AssertText(Decide("carol", LoginField.BuildChange(CarolPassword, "x", null)), AccountTexts.PasswordNotAllowed);
        accounts.Status = SetPasswordStatus.NotStored;
        AssertText(Decide("bob", Set(ServerPassword)), AccountTexts.SaveFailed);
    }

    [Test]
    public void UnlistedName_IsNotNamedInTheLogOrTheEvent()
    {
        AssertBad(Decide("zed", "guess"));
        Assert.That(info, Does.Contain("Login failed for an unlisted name: wrong password."));
        Assert.That(events.Events.Single(e => e.Kind == "login.failed").Text,
            Is.EqualTo("A login as an unlisted name failed."));
        Assert.That(events.Events.Single(e => e.Kind == "login.failed").Player, Is.Null);
        Decide("carol", "guess");
        Assert.That(info, Does.Contain("Login failed for carol: wrong password."));
        Assert.That(events.Events.Last(e => e.Kind == "login.failed").Text, Is.EqualTo("A login as carol failed."));
        AssertText(Decide("zed", ServerPassword), AccountTexts.NotListed);
        Assert.That(info, Does.Contain("Login refused for zed: not on the player list."));
    }

    [Test]
    public void FailureLines_AreLimitedToFivePerMinute_AndSummarised()
    {
        for (var i = 0; i < 8; i++)
        {
            Decide("user" + i + "x", "guess");
            gate.Limiter.OnSecond();
        }

        Assert.That(info.Count(l => l.StartsWith("Login failed for")), Is.EqualTo(5));
        Assert.That(events.Events.Count(e => e.Kind == "login.failed"), Is.EqualTo(5));
        Tick(60);
        Assert.That(info, Does.Contain("Failed logins in the last minute: 8, for 8 names."));
    }

    [Test]
    public void RepeatedFailuresOfOneName_AreSummarised()
    {
        for (var i = 0; i < 3; i++) Decide("zed", "guess");
        Assert.That(info.Count(l => l.StartsWith("Login failed for")), Is.EqualTo(1));
        Tick(60);
        Assert.That(info, Does.Contain("Failed logins in the last minute: 3, for 1 names."));
    }

    [Test]
    public void QuietMinute_LogsNoSummary()
    {
        Decide("zed", "guess");
        Decide("bob", "guess");
        Assert.That(info.Count(l => l.StartsWith("Login failed for")), Is.EqualTo(2));
        Tick(60);
        Assert.That(info.Any(l => l.StartsWith("Failed logins in the last minute")), Is.False);
    }

    [Test]
    public void LockStart_LogsL113AndRaisesLoginLocked()
    {
        Wrong("carol", 5);
        Assert.That(info, Does.Contain("Logins as carol are locked for 60 seconds after 5 failures in a row."));
        Assert.That(events.Events.Single(e => e.Kind == "login.locked" && e.Text.StartsWith("Logins as")).Text,
            Is.EqualTo("Logins as carol are locked for 60 seconds."));
    }

    [Test]
    public void NewDevice_AHandEditThatBansTheAccount_IsT4()
    {
        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Banned = true };
        var d = Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword));
        AssertText(d, AccountTexts.BannedWithReason(null));
        Assert.That(info, Does.Contain("Login refused for carol: banned."));
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void NewDevice_AHandEditThatRemovesTheAdminFlag_AcceptsWithoutIt()
    {
        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        var d = Decide("dylan", LoginField.BuildKey(OtherKey, DylanPassword));
        Assert.That(d.Accepted, Is.True);
        Assert.That(d.Account!.Admin, Is.False);
        Assert.That(info, Does.Contain("Login: dylan (verified)."));
    }

    [Test]
    public void NewDevice_InBootstrap_AHandEditThatRemovesTheAdminFlag_IsT10()
    {
        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        AssertText(Decide("dylan", LoginField.BuildKey(OtherKey, DylanPassword), bootstrap: true),
            AccountTexts.SetupAdminsOnly);
    }

    [TestCase("removed")]
    [TestCase("reset")]
    [TestCase("changed")]
    public void NewDevice_AHandEditThatRemovesTheAccountOrChangesItsHash_IsBadGamePassword(string edit)
    {
        accounts.AfterWrite = k =>
        {
            if (edit == "removed") accounts.Map.Remove(k);
            else if (edit == "reset") accounts.Map[k] = accounts.Map[k] with { Hash = null };
            else accounts.Map[k] = accounts.Map[k] with { Hash = PasswordHash.Create("another-password-1", Iterations) };
        };
        AssertBad(Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword)));
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(info.Any(l => l.StartsWith("Login: carol")), Is.False);
    }

    [TestCase("banned")]
    [TestCase("demoted")]
    public void ChangeForm_AHandEditDuringTheWrite_IsCheckedAgain(string edit)
    {
        var name = edit == "banned" ? "carol" : "dylan";
        accounts.AfterWrite = k => accounts.Map[k] = edit == "banned"
            ? accounts.Map[k] with { Banned = true }
            : accounts.Map[k] with { Admin = false };
        var d = edit == "banned"
            ? Decide("carol", LoginField.BuildChange(CarolPassword, NewPassword, null))
            : Decide("dylan", LoginField.BuildChange(DylanPassword, NewPassword, null), bootstrap: true);
        AssertText(d, edit == "banned" ? AccountTexts.BannedWithReason(null) : AccountTexts.SetupAdminsOnly);
        Assert.That(Failures(name), Is.EqualTo(0));
        // The player proved the old password, so the new one stays stored whatever the hand edit refused.
        Assert.That(Pbkdf2Hasher.Instance.Verify(NewPassword, accounts.Map[name].Hash!), Is.True);
    }

    [Test]
    public void LoginEvents_NameTheAccountsSpelling()
    {
        Decide("carol", "guess");
        Wrong("carol", 4);
        var failed = events.Events.First(e => e.Kind == "login.failed");
        Assert.That(failed.Player, Is.EqualTo("Carol"));
        Assert.That(failed.Text, Is.EqualTo("A login as carol failed."));
        Assert.That(events.Events.Single(e => e.Kind == "login.locked" && e.Text.StartsWith("Logins as")).Player,
            Is.EqualTo("Carol"));
    }

    [Test]
    public void DoubledLock_LogsTheRecordsFailureCount()
    {
        Wrong("carol", 5);
        Tick(60);
        Decide("carol", "guess");
        Assert.That(info, Does.Contain("Logins as carol are locked for 120 seconds after 6 failures in a row."));
        Assert.That(info, Does.Contain("Setups with the server password are locked for 120 seconds after 6 failed logins."));
    }

    private void Drain()
    {
        for (var i = 0; i < 10; i++) Decide("zed", "x");
        AssertText(Decide("zed", "x"), AccountTexts.OverBudget);
    }

    private static string KnownKeyLogin(string password) => LoginField.BuildKey(KnownKey, password);

    [Test]
    public void AKnownDevice_StillLogsInWhenTheSharedBudgetIsDrained()
    {
        Drain();
        Assert.That(Decide("carol", KnownKeyLogin(CarolPassword)).Accepted, Is.True);
    }

    [Test]
    public void AKnownDevice_FallsBackToTheSharedPool_AndGetsT6OnlyWhenBothAreEmpty()
    {
        for (var i = 0; i < LoginLimiter.ReservedTokens + LoginLimiter.BudgetTokens; i++)
            Assert.That(Decide("carol", KnownKeyLogin(CarolPassword)).Accepted, Is.True, i.ToString());
        AssertText(Decide("carol", KnownKeyLogin(CarolPassword)), AccountTexts.OverBudget);
    }

    [Test]
    public void AKnownKeyWithAWrongPassword_DrawsOnTheReservedPool_AndCountsOnItsDeviceRecord()
    {
        Drain();
        AssertBad(Decide("carol", KnownKeyLogin("guess")));
        Assert.That(Failures("carol/" + DeviceKey.Hash(KnownKey)), Is.EqualTo(1));
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void AnUnknownKey_AnUnlistedName_AndAPlainLogin_NeverUseTheReservedPool()
    {
        Drain();
        AssertText(Decide("carol", LoginField.BuildKey(OtherKey, CarolPassword)), AccountTexts.OverBudget);
        AssertText(Decide("zed", KnownKeyLogin("guess")), AccountTexts.OverBudget);
        AssertText(Decide("carol", CarolPassword), AccountTexts.OverBudget);
    }

    [Test]
    public void AnOversizeField_IsNotParsed_AndTakesFromTheSharedPool()
    {
        Drain();
        AssertText(Decide("carol", LoginField.BuildKey(KnownKey, new string('x', 300))), AccountTexts.OverBudget);
    }

    [Test]
    public void UnlistedName_LockLineAndEvent_HideTheName()
    {
        Wrong("zed", 5);
        Assert.That(info, Does.Contain("Logins as an unlisted name are locked for 60 seconds after 5 failures in a row."));
        var e = events.Events.Single(x => x.Kind == "login.locked" && x.Text.StartsWith("Logins as"));
        Assert.That(e.Text, Is.EqualTo("Logins as an unlisted name are locked for 60 seconds."));
        Assert.That(e.Player, Is.Null);
    }

    [Test]
    public void OverBudget_LogsL114OncePerMinute()
    {
        var decisions = new List<LoginDecision>();
        for (var i = 0; i < 12; i++) decisions.Add(Decide("bob", "guess"));
        Assert.That(decisions[10].Text, Is.EqualTo(AccountTexts.OverBudget));
        Assert.That(decisions[11].Text, Is.EqualTo(AccountTexts.OverBudget));
        const string line = "Login checks are over budget. Refusing logins unchecked until it refills.";
        Assert.That(info.Count(l => l == line), Is.EqualTo(1));
        Tick(60);
        for (var i = 0; i < 11; i++) Decide("bob", "guess");
        Assert.That(info.Count(l => l == line), Is.EqualTo(2));
    }
}
