using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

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
    private const int Iterations = TestLogin.Iterations;

    private sealed class FakeAccounts : IAccountTable
    {
        public readonly Dictionary<string, Account> Map = new();
        public List<int>? Counts;
        public SetPasswordStatus Status = SetPasswordStatus.Stored;
        public readonly List<(string Key, string Spelling, string Verifier, string? Expected, string? Device)> SetCalls = [];
        public readonly List<(string Key, string Device)> DeviceCalls = [];
        public readonly List<string?> ExpectedHashes = [];
        public Action<string>? AfterWrite;

        public Account? Find(string key) => Map.TryGetValue(key, out var a) ? a : null;

        public IReadOnlyList<int> IterationCounts => Counts ?? Map.Values
            .Select(a => ScramVerifier.TryFromStored(a.Hash, out var v) ? v!.Iterations : 0)
            .Where(c => c > 0).ToList();

        public SetPasswordStatus SetPassword(string key, string spelling, string newVerifier, string? expectedHash,
            string? deviceHash)
        {
            SetCalls.Add((key, spelling, newVerifier, expectedHash, deviceHash));
            if (Status != SetPasswordStatus.Stored) return Status;
            var old = Find(key) ?? new Account(key, spelling);
            var devices = old.Devices.ToList();
            if (deviceHash != null && !devices.Contains(deviceHash)) devices.Add(deviceHash);
            Map[key] = old with { Name = spelling, Hash = newVerifier, PasswordSet = "2026-11-15", DeviceHashes = devices };
            AfterWrite?.Invoke(key);
            return Status;
        }

        public bool AddDevice(string key, string deviceHash, string? expectedHash = null)
        {
            DeviceCalls.Add((key, deviceHash));
            ExpectedHashes.Add(expectedHash);
            AfterWrite?.Invoke(key);
            var current = Find(key);
            return current?.Hash != null && (expectedHash == null || current.Hash == expectedHash);
        }
    }

    private static readonly Dictionary<string, ScramVerifier> ServerVerifiers = new();

    // The server verifier of a password at 50,000 iterations with a fixed salt, made once per test run.
    private static ScramVerifier? ServerVerifierOf(string? password)
    {
        if (string.IsNullOrEmpty(password)) return null;
        lock (ServerVerifiers)
        {
            if (!ServerVerifiers.TryGetValue(password, out var verifier))
                ServerVerifiers[password] = verifier = TestLogin.Verifier(password, Salt(9));
            return verifier;
        }
    }

    private static byte[] Salt(byte seed) => Enumerable.Repeat(seed, PasswordHash.SaltBytes).ToArray();

    private static string VerifierText(string password, byte seed) => TestLogin.Verifier(password, Salt(seed)).Format();

    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private FakeAccounts accounts = null!;
    private LoginGate gate = null!;
    private string carolHash = null!;
    private ClientLoginExchange? lastExchange;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        server = TestServers.Standalone();
        events = new EventRecorder(server);
        accounts = new FakeAccounts();

        carolHash = VerifierText(CarolPassword, 1);
        Add(new Account("carol", "Carol", carolHash, "2026-11-01", DeviceHashes: [DeviceKey.Hash(KnownKey)]));
        Add(new Account("mallory", "Mallory", VerifierText(MalloryPassword, 2), Banned: true));
        Add(new Account("dylan", "Dylan", VerifierText(DylanPassword, 3), Admin: true));
        Add(new Account("bob", "Bob"));
        Add(new Account("eve", "Eve", Banned: true));
        gate = new LoginGate(server, accounts, TestServers.TestSecret) { NewIterations = Iterations };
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

    /// <summary>
    /// One login through the gate as the game makes it: the start, the challenge, the proof and the decision. password
    /// is the typed password of a Login, the current own password of a ChangePassword, and the typed server password of
    /// a SetPassword (the configured one when null). serverPassword is the server's configured password, null or empty
    /// for none.
    /// </summary>
    private LoginDecision Attempt(string name, LoginIntent intent, string? password = null, string? newPassword = null,
        string? deviceKey = null, string? serverPassword = ServerPassword, bool bootstrap = false, string? source = null,
        SavedKey? saved = null)
    {
        var typed = intent == LoginIntent.SetPassword ? password ?? serverPassword : password;
        var exchange = TestLogin.Exchange(name, intent, LoginMode.Accounts, typed,
            intent == LoginIntent.Login ? null : newPassword ?? NewPassword, deviceKey, saved);
        lastExchange = exchange;
        var round = gate.Start(name, intent, exchange.Start.clientNonce, ServerVerifierOf(serverPassword),
            out var refusal);
        if (round == null) return refusal!;
        var proof = exchange.Answer(round.Challenge) ?? new ClientLoginProofPacket();
        return gate.Decide(round, proof, bootstrap, source);
    }

    private LoginDecision Login(string name, string? password, string? deviceKey = null, bool bootstrap = false,
        string? serverPassword = ServerPassword) =>
        Attempt(name, LoginIntent.Login, password, deviceKey: deviceKey, bootstrap: bootstrap,
            serverPassword: serverPassword);

    private LoginDecision Claim(string name, string? typedServerPassword = null, string newPassword = NewPassword,
        string? deviceKey = null, bool bootstrap = false) =>
        Attempt(name, LoginIntent.SetPassword, typedServerPassword, newPassword, deviceKey, bootstrap: bootstrap);

    private LoginDecision Change(string name, string current, string newPassword = NewPassword,
        string? deviceKey = null, bool bootstrap = false) =>
        Attempt(name, LoginIntent.ChangePassword, current, newPassword, deviceKey, bootstrap: bootstrap);

    private void Tick(int seconds)
    {
        for (var i = 0; i < seconds; i++) gate.OnSecond();
    }

    private void Wrong(string name, int times)
    {
        for (var i = 0; i < times; i++) Login(name, "guess");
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

    // True when the verifier text is a verifier of the password at the test count.
    private static bool IsVerifierOf(string text, string password) =>
        ScramVerifier.TryParse(text, out var v) && v!.Iterations == Iterations
        && v.Matches(Scram.SaltedPassword(password, v.Salt, v.Iterations));

    // The signature checks with the game's exchange of the last attempt.
    private bool SignatureChecks(LoginDecision d) =>
        d.ServerSignature != null && lastExchange!.CheckResult(new ServerLoginResultPacket(d.ServerSignature));

    // Today's outcomes

    private static readonly string[] TodaysRows =
    [
        "own password on carol", "server password on carol", "server password on bob", "server password on an unlisted name",
        "server password in bootstrap", "dylan's own password in bootstrap", "carol's own password in bootstrap",
        "mallory's own password", "eve with the server password", "a wrong password", "six wrong in a row",
        "an empty budget", "set on bob", "set on carol", "set with a wrong server password", "change on carol",
        "change with a wrong current", "set not stored"
    ];

    [TestCaseSource(nameof(TodaysRows))]
    public void TodaysOutcomes_MapToTheSameOutcome(string row)
    {
        switch (row)
        {
            case "own password on carol":
            {
                var d = Login("carol", CarolPassword);
                Assert.That(d.Accepted, Is.True);
                Assert.That(d.Account!.Key, Is.EqualTo("carol"));
                break;
            }
            case "server password on carol":
                AssertText(Login("carol", ServerPassword), AccountTexts.HasPassword);
                break;
            case "server password on bob":
                AssertText(Login("bob", ServerPassword), AccountTexts.SetupRequired);
                break;
            case "server password on an unlisted name":
                AssertText(Login("zed", ServerPassword), AccountTexts.NotListed);
                break;
            case "server password in bootstrap":
            {
                var d = Login("bob", ServerPassword, bootstrap: true);
                AssertText(d, AccountTexts.SetupAdminsOnly);
                Assert.That(d.ProvedInSetup, Is.Null);
                break;
            }
            case "dylan's own password in bootstrap":
            {
                var d = Login("dylan", DylanPassword, bootstrap: true);
                Assert.That(d.Accepted, Is.True);
                Assert.That(d.Account!.Admin, Is.True);
                break;
            }
            case "carol's own password in bootstrap":
            {
                var d = Login("carol", CarolPassword, bootstrap: true);
                AssertText(d, AccountTexts.SetupAdminsOnly);
                Assert.That(d.ProvedInSetup?.Key, Is.EqualTo("carol"));
                Assert.That(SignatureChecks(d), Is.True);
                break;
            }
            case "mallory's own password":
                AssertText(Login("mallory", MalloryPassword), AccountTexts.BannedWithReason(null));
                break;
            case "eve with the server password":
                AssertText(Login("eve", ServerPassword), AccountTexts.Banned);
                break;
            case "a wrong password":
                AssertBad(Login("carol", "guess"));
                break;
            case "six wrong in a row":
                Wrong("carol", 5);
                AssertText(Login("carol", "guess"), AccountTexts.Locked);
                break;
            case "an empty budget":
                while (gate.Limiter.TryTakeDerivation()) { }
                AssertText(Login("carol", CarolPassword), AccountTexts.OverBudget);
                break;
            case "set on bob":
                Assert.That(Claim("bob").Accepted, Is.True);
                Assert.That(IsVerifierOf(accounts.Map["bob"].Hash!, NewPassword), Is.True);
                break;
            case "set on carol":
                AssertText(Claim("carol"), AccountTexts.HasPassword);
                break;
            case "set with a wrong server password":
                AssertBad(Claim("bob", "not the server password"));
                Assert.That(accounts.SetCalls, Is.Empty);
                break;
            case "change on carol":
                Assert.That(Change("carol", CarolPassword).Accepted, Is.True);
                Assert.That(IsVerifierOf(accounts.Map["carol"].Hash!, NewPassword), Is.True);
                break;
            case "change with a wrong current":
                AssertBad(Change("carol", "guess"));
                Assert.That(accounts.SetCalls, Is.Empty);
                break;
            case "set not stored":
                accounts.Status = SetPasswordStatus.NotStored;
                AssertText(Claim("bob"), AccountTexts.SaveFailed);
                break;
            default:
                Assert.Fail("unknown row " + row);
                break;
        }
    }

    // Rows 1 to 3

    [Test]
    public void Row1_PlainPasswordMatches()
    {
        var d = Login("carol", CarolPassword);
        Assert.That(d.Accepted, Is.True);
        Assert.That(d.Account!.Key, Is.EqualTo("carol"));
        Assert.That(info, Does.Contain("Login: carol (verified)."));
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void Row1_KeyForm_WithAKnownKey()
    {
        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
        Assert.That(accounts.DeviceCalls, Is.Empty);
    }

    [Test]
    public void Row1_KeyForm_WithAnUnknownKey_StoresTheDevice()
    {
        Assert.That(Login("carol", CarolPassword, OtherKey).Accepted, Is.True);
        Assert.That(accounts.DeviceCalls, Is.EqualTo(new[] { ("carol", DeviceKey.Hash(OtherKey)) }));
        // The gate names the hash the password was verified against, so a hand edit that lands first stores nothing.
        Assert.That(accounts.ExpectedHashes, Is.EqualTo(new[] { accounts.Map["carol"].Hash }));
    }

    [Test]
    public void Row1_AdminLine()
    {
        Assert.That(Login("dylan", DylanPassword).Accepted, Is.True);
        Assert.That(info, Does.Contain("Login: dylan (verified, admin)."));
    }

    [Test]
    public void Row1_ASavedKey_LogsIn()
    {
        var verifier = ScramVerifier.TryFromStored(carolHash, out var v) ? v! : null!;
        var saved = new SavedKey(verifier.Iterations, verifier.Salt, Scram.SaltedPassword(CarolPassword, verifier.Salt,
            verifier.Iterations));
        Assert.That(Attempt("carol", LoginIntent.Login, saved: saved).Accepted, Is.True);
    }

    [Test]
    public void ALegacyHash_StillLogsIn()
    {
        // P4: an account whose hash is still in the pbkdf2-sha256 form, as when the conversion could not write.
        Add(accounts.Map["carol"] with { Hash = PasswordHash.Create(CarolPassword, Iterations) });
        Assert.That(Login("carol", CarolPassword).Accepted, Is.True);
        Tick(1);
        AssertBad(Login("carol", "guess"));
    }

    [Test]
    public void Row2_ChangeForm_StoresTheNewPassword()
    {
        var d = Change("carol", CarolPassword);
        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls, Has.Count.EqualTo(1));
        var call = accounts.SetCalls[0];
        Assert.That((call.Key, call.Spelling, call.Expected, call.Device),
            Is.EqualTo(("carol", "carol", (string?)carolHash, (string?)null)));
        Assert.That(IsVerifierOf(call.Verifier, NewPassword), Is.True);
    }

    [Test]
    public void Row2_ChangeForm_PassesTheKeyOn()
    {
        Change("carol", CarolPassword, deviceKey: OtherKey);
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(DeviceKey.Hash(OtherKey)));
    }

    [Test]
    public void Change_ToTheServerPassword_IsRefused()
    {
        AssertText(Change("carol", CarolPassword, ServerPassword), AccountTexts.PasswordNotAllowed);
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(info, Does.Contain("Login refused for carol: the new password breaks the rules."));
    }

    // The server cannot judge a verifier; the game checks the rules before it builds one.
    [TestCase("x")]
    [TestCase("carol")]
    [TestCase("password1234")]
    public void Set_WithAWeakButWellFormedVerifier_IsStored(string weak)
    {
        Assert.That(Claim("bob", newPassword: weak).Accepted, Is.True);
        Assert.That(IsVerifierOf(accounts.Map["bob"].Hash!, weak), Is.True);
        Tick(1);
        Assert.That(Change("bob", weak, NewPassword).Accepted, Is.True);
    }

    // P5 and P17: a newVerifier of another length is refused before any proof check and counts no guess; a seal that
    // does not open under the proving key is refused after the correct proof and stores nothing.
    [TestCase(LoginIntent.SetPassword, 0)]
    [TestCase(LoginIntent.SetPassword, Scram.VerifierBytes)]
    [TestCase(LoginIntent.SetPassword, Scram.SealedVerifierBytes - 1)]
    [TestCase(LoginIntent.ChangePassword, 0)]
    [TestCase(LoginIntent.ChangePassword, Scram.VerifierBytes)]
    [TestCase(LoginIntent.ChangePassword, Scram.SealedVerifierBytes - 1)]
    public void ChangeAndSet_WithABrokenVerifier_AreRefused(LoginIntent intent, int length)
    {
        var name = intent == LoginIntent.SetPassword ? "bob" : "carol";
        var exchange = TestLogin.Exchange(name, intent, LoginMode.Accounts,
            intent == LoginIntent.SetPassword ? ServerPassword : CarolPassword, NewPassword);
        var round = gate.Start(name, intent, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword), out _)!;
        var proof = exchange.Answer(round.Challenge)!.Value;
        proof.newVerifier = proof.newVerifier.Take(length).Concat(new byte[Math.Max(0, length - proof.newVerifier.Length)])
            .ToArray();

        AssertText(gate.Decide(round, proof, false), AccountTexts.PasswordNotAllowed);
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(Failures(name), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [TestCase(LoginIntent.SetPassword)]
    [TestCase(LoginIntent.ChangePassword)]
    public void ChangeAndSet_WithASealUnderAnotherKey_AreRefusedAfterTheProof(LoginIntent intent)
    {
        var set = intent == LoginIntent.SetPassword;
        var name = set ? "bob" : "carol";
        var exchange = TestLogin.Exchange(name, intent, LoginMode.Accounts, set ? ServerPassword : CarolPassword,
            NewPassword);
        var round = gate.Start(name, intent, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword), out _)!;
        var challenge = round.Challenge;

        // A seal made under a key the server does not hold, with the proof signed over it: the proof checks, the seal
        // does not open.
        var verifierBytes = TestLogin.Verifier(NewPassword).ToBytes();
        var baseMessage = Scram.AuthMessage(MpVersion.Protocol, name, intent, exchange.Start.clientNonce, challenge, []);
        var seal = Scram.SealVerifier(Scram.RandomBytes(Scram.KeyBytes), baseMessage, verifierBytes);
        var message = Scram.AuthMessage(MpVersion.Protocol, name, intent, exchange.Start.clientNonce, challenge, seal);
        var primary = (set ? challenge.serverSet : challenge.accountSet)!.Value;
        var sp = Scram.SaltedPassword(set ? ServerPassword : CarolPassword, primary.salt, primary.iterations);
        var proof = new ClientLoginProofPacket
        {
            accountProof = set ? [] : Scram.ClientProof(sp, message),
            serverProof = set ? Scram.ClientProof(sp, message) : [],
            newVerifier = seal,
            newServerProof = [],
            sealedDevice = []
        };

        AssertText(gate.Decide(round, proof, false), AccountTexts.PasswordNotAllowed);
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(Failures(name), Is.EqualTo(0));
    }

    [Test]
    public void AProofFromAnotherRound_Fails()
    {
        var exchange = TestLogin.Exchange("carol", LoginIntent.Login, LoginMode.Accounts, CarolPassword);
        var first = gate.Start("carol", LoginIntent.Login, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword),
            out _)!;
        var second = gate.Start("carol", LoginIntent.Login, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword),
            out _)!;
        var proof = exchange.Answer(first.Challenge)!.Value;

        AssertBad(gate.Decide(second, proof, false));
        Assert.That(Failures("carol"), Is.EqualTo(1));
    }

    [Test]
    public void AnUnknownName_GetsAStableChallengeShapedLikeARealOne()
    {
        var nonce = new byte[Scram.NonceBytes];
        var first = gate.Start("nobody", LoginIntent.Login, nonce, ServerVerifierOf(ServerPassword), out _)!;
        var second = gate.Start("nobody", LoginIntent.Login, nonce, ServerVerifierOf(ServerPassword), out _)!;
        var carol = gate.Start("carol", LoginIntent.Login, nonce, ServerVerifierOf(ServerPassword), out _)!;

        var a = first.Challenge.accountSet!.Value;
        var b = second.Challenge.accountSet!.Value;
        Assert.That(a.salt, Is.EqualTo(b.salt));
        Assert.That(a.iterations, Is.EqualTo(b.iterations));
        Assert.That(a.salt, Has.Length.EqualTo(PasswordHash.SaltBytes));
        Assert.That(accounts.IterationCounts, Does.Contain(a.iterations));
        Assert.That(first.Challenge.Serialize().data, Has.Length.EqualTo(carol.Challenge.Serialize().data.Length));
        Assert.That(first.Challenge.serverSet, Is.Not.Null);
    }

    [Test]
    public void AListedNameWithoutPassword_GetsAFakeSet()
    {
        var nonce = new byte[Scram.NonceBytes];
        var bob = gate.Start("Bob", LoginIntent.Login, nonce, ServerVerifierOf(ServerPassword), out _)!;
        var fake = TestServers.TestSecret.FakeVerifier("bob", accounts.IterationCounts);

        Assert.That(bob.Challenge.accountSet!.Value.salt, Is.EqualTo(fake.Salt));
        Assert.That(bob.Challenge.accountSet!.Value.iterations, Is.EqualTo(fake.Iterations));
        Assert.That(bob.Name, Is.EqualTo("Bob"));
    }

    [Test]
    public void KnownDevice_DrawsOnTheReserve_OnlyWithACorrectProof()
    {
        while (gate.Limiter.TryTakeDerivation()) { }

        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
        AssertText(Login("carol", "guess", KnownKey), AccountTexts.OverBudget);
    }

    [TestCase(1)]
    [TestCase(5)]
    [TestCase(31)]
    public void AProofOfAnotherLength_CountsAsAWrongPassword(int length)
    {
        var exchange = TestLogin.Exchange("carol", LoginIntent.Login, LoginMode.Accounts, CarolPassword);
        var round = gate.Start("carol", LoginIntent.Login, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword),
            out _)!;
        var proof = exchange.Answer(round.Challenge)!.Value;
        proof.accountProof = proof.accountProof.Take(length).ToArray();
        proof.serverProof = proof.serverProof.Take(length).ToArray();

        AssertBad(gate.Decide(round, proof, false));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(1));
    }

    [Test]
    public void TheSignature_IsSetOnAcceptanceAndProvedInSetupOnly()
    {
        Assert.That(SignatureChecks(Login("carol", CarolPassword)), Is.True);
        Tick(1);
        Assert.That(SignatureChecks(Login("carol", CarolPassword, OtherKey)), Is.True);
        Tick(1);
        Assert.That(SignatureChecks(Login("carol", CarolPassword, bootstrap: true)), Is.True);
        Tick(1);
        Assert.That(SignatureChecks(Claim("bob")), Is.True);
        Tick(1);
        Assert.That(SignatureChecks(Change("dylan", DylanPassword)), Is.True);
        Tick(1);

        var refusals = new Func<LoginDecision>[]
        {
            () => Login("carol", ServerPassword), () => Login("eve", ServerPassword), () => Login("zed", ServerPassword),
            () => Login("mallory", MalloryPassword), () => Login("bob", ServerPassword, bootstrap: true),
            () => Login("carol", "guess"), () => Claim("carol"), () => Change("carol", CarolPassword, ServerPassword)
        };
        foreach (var refusal in refusals)
        {
            Tick(2);
            var d = refusal();
            Assert.That(d.Accepted, Is.False);
            Assert.That(d.ServerSignature, Is.Null, d.Text ?? d.Reason?.ToString());
        }
    }

    // Rows 4 to 7

    [TestCase("carol", false)]
    [TestCase("mallory", false)]
    [TestCase("dylan", true)]
    public void Row4_SetFormForAClaimedName_IsT3(string name, bool bootstrap)
    {
        // The new password is the account's own, so a mistaken check of it against the account would accept.
        var own = name switch { "carol" => CarolPassword, "mallory" => MalloryPassword, _ => DylanPassword };
        var d = Claim(name, newPassword: own, bootstrap: bootstrap);
        AssertText(d, AccountTexts.HasPassword);
        Assert.That(Failures(name), Is.EqualTo(0));
    }

    [Test]
    public void Row4_SetFormWithAWrongServerPassword()
    {
        AssertBad(Claim("carol", "not the server password"));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [TestCase("plain")]
    [TestCase("change")]
    [TestCase("key")]
    public void Row5_BannedWithItsPassword(string form)
    {
        var d = form switch
        {
            "plain" => Login("mallory", MalloryPassword),
            "change" => Change("mallory", MalloryPassword),
            _ => Login("mallory", MalloryPassword, OtherKey)
        };
        AssertText(d, AccountTexts.Banned);
        Assert.That(info, Does.Contain("Login refused for mallory: banned."));
        Assert.That(Failures("mallory"), Is.EqualTo(0));
    }

    [TestCase("plain")]
    [TestCase("change")]
    [TestCase("key")]
    public void Row5_BannedWithAReason_NamesTheReason(string form)
    {
        Add(accounts.Map["mallory"] with { BanReason = "griefing" });
        var d = form switch
        {
            "plain" => Login("mallory", MalloryPassword),
            "change" => Change("mallory", MalloryPassword),
            _ => Login("mallory", MalloryPassword, OtherKey)
        };
        AssertText(d, AccountTexts.BannedWithReason("griefing"));
        Assert.That(Failures("mallory"), Is.EqualTo(0));
    }

    [Test]
    public void Row6_ServerPasswordAloneForANameWithAPassword()
    {
        AssertText(Login("carol", ServerPassword), AccountTexts.HasPassword);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(info, Does.Contain("Login refused for carol: the name has a password already."));
    }

    [Test]
    public void Row2_ChangeWhoseCurrentPasswordIsTheServerPassword_IsAPlainFailure()
    {
        // A change carries no server proof, so the server password is a wrong current password here, not T3.
        AssertBad(Change("carol", ServerPassword));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [TestCase(KnownKey)]
    [TestCase(OtherKey)]
    public void Row6_KeyFormWithTheServerPassword_IsT3(string key)
    {
        AssertText(Login("carol", ServerPassword, key), AccountTexts.HasPassword);
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(Failures("carol/" + DeviceKey.Hash(KnownKey)), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(accounts.DeviceCalls, Is.Empty);
    }

    [Test]
    public void Row7_AnythingElseForANameWithAPassword()
    {
        AssertBad(Login("carol", "guess"));
        Assert.That(Failures("carol"), Is.EqualTo(1));
    }

    // Rows 8 to 13

    [Test]
    public void Row8_UnclaimedWithTheServerPassword()
    {
        var before = info.Count;
        AssertText(Login("bob", ServerPassword), AccountTexts.SetupRequired);
        Assert.That(info.Count, Is.EqualTo(before));
    }

    [Test]
    public void Row9_UnclaimedSetForm()
    {
        var d = Claim("Bob");
        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls, Has.Count.EqualTo(1));
        var call = accounts.SetCalls[0];
        Assert.That((call.Key, call.Spelling, call.Expected, call.Device),
            Is.EqualTo(("bob", "Bob", (string?)null, (string?)null)));
        Assert.That(IsVerifierOf(call.Verifier, NewPassword), Is.True);
        Assert.That(info, Does.Contain("Login: Bob (verified)."));
    }

    [Test]
    public void Row9_PassesTheKeyOn()
    {
        Claim("bob", deviceKey: OtherKey);
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(DeviceKey.Hash(OtherKey)));
    }

    [TestCase(SetPasswordStatus.NotStored)]
    [TestCase(SetPasswordStatus.Stale)]
    public void Row9_WhenThePasswordIsNotStored(SetPasswordStatus status)
    {
        accounts.Status = status;
        AssertText(Claim("bob"), AccountTexts.SaveFailed);
    }

    [Test]
    public void Row11_UnclaimedAndBanned()
    {
        AssertText(Login("eve", ServerPassword), AccountTexts.Banned);
        AssertText(Claim("eve"), AccountTexts.Banned);
    }

    [Test]
    public void Row12_NoEntry()
    {
        AssertText(Login("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Claim("zed"), AccountTexts.NotListed);
    }

    [Test]
    public void Row13_WrongPasswordForUnclaimedAndUnknown()
    {
        AssertBad(Login("bob", "guess"));
        AssertBad(Login("zed", "guess"));
        Assert.That(Failures("bob"), Is.EqualTo(1));
        Assert.That(Failures("zed"), Is.EqualTo(1));
    }

    [Test]
    public void Row13_NoServerPasswordSet()
    {
        AssertBad(Login("bob", "anything", serverPassword: null));
        AssertBad(Login("bob", "", serverPassword: null));
        AssertBad(Login("zed", "", serverPassword: ""));
        Assert.That(Failures("bob"), Is.EqualTo(2));
    }

    [Test]
    public void Row8_KeyFormWithTheServerPassword_IsT1()
    {
        AssertText(Login("bob", ServerPassword, OtherKey), AccountTexts.SetupRequired);
        Assert.That(Failures("bob"), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    // Order of checks and limits

    [TestCase("ab", MpDisconnectReason.UsernameLength)]
    [TestCase("abcdefghijklmnopq", MpDisconnectReason.UsernameLength)]
    [TestCase("bad-name", MpDisconnectReason.UsernameChars)]
    [TestCase("carol\n", MpDisconnectReason.UsernameChars)]
    public void NameChecksComeFirst(string name, MpDisconnectReason reason)
    {
        var round = gate.Start(name, LoginIntent.Login, new byte[Scram.NonceBytes], ServerVerifierOf(ServerPassword),
            out var refusal);
        Assert.That(round, Is.Null);
        Assert.That(refusal!.Reason, Is.EqualTo(reason));
        Assert.That(gate.Limiter.TryTakeDerivation(), Is.True, "the refusal took no check");
    }

    [Test]
    public void NoBudget_GivesT6AndNothingElse()
    {
        for (var i = 0; i < 10; i++) Login("bob", "guess");
        var failures = Failures("bob");
        AssertText(Login("bob", "guess"), AccountTexts.OverBudget);
        Assert.That(Failures("bob"), Is.EqualTo(failures));
    }

    private LoginDecision Form(string form, string name, string password, string serverPw, bool bootstrap) => form switch
    {
        "plain" => Login(name, password, bootstrap: bootstrap),
        "set" => Claim(name, serverPw, "x-new-password-1", bootstrap: bootstrap),
        "change" => Change(name, password, bootstrap: bootstrap),
        _ => Login(name, password, OtherKey, bootstrap)
    };

    [Test]
    public void NoAnswerRevealsAMatchWithoutCountingAFailure(
        [Values("plain", "set", "change", "key")] string form,
        [Values("plain", "banned", "bootstrap", "adminbootstrap", "locked", "serverlocked")] string state)
    {
        var name = state switch { "banned" => "mallory", "adminbootstrap" => "dylan", _ => "carol" };
        var password = state switch { "banned" => MalloryPassword, "adminbootstrap" => DylanPassword, _ => CarolPassword };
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
        // A set-up is right with the server password; the account's own password never matters to it.
        var a = Form(form, name, password, ServerPassword, bootstrap);
        if (state == "serverlocked" && form == "set")
        {
            // The server record suppresses the server password's answers: the right one is the plain failure.
            Tick(10);
            Assert.That(a, Is.EqualTo(Form(form, name, "guess", "wrong-server", bootstrap)));
            return;
        }

        var afterRight = Failures(name);
        Tick(10);
        var b = Form(form, name, "guess", "wrong-server", bootstrap);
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
        Wrong("carol", 5);
        Tick(10);
        var before = Failures("carol");
        AssertText(Login("carol", CarolPassword), AccountTexts.Locked);
        Assert.That(Failures("carol"), Is.EqualTo(before));
    }

    [TestCase("carol")]
    [TestCase("bob")]
    [TestCase("zed")]
    public void LockedName_WrongPasswordGetsT5ForEveryKindOfName(string name)
    {
        Wrong(name, 5);
        Tick(10);
        AssertText(Login(name, "guess"), AccountTexts.Locked);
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
        AssertText(Login("bob", ServerPassword), AccountTexts.Locked);
        AssertText(Login("zed", ServerPassword), AccountTexts.Locked);
        AssertText(Login("carol", ServerPassword), AccountTexts.Locked);
        AssertText(Claim("bob"), AccountTexts.Locked);
        AssertText(Claim("carol"), AccountTexts.Locked);
        // After the locks end the table answers again, and a first login passes.
        Tick(60);
        AssertText(Login("bob", ServerPassword), AccountTexts.SetupRequired);
        AssertText(Login("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Login("carol", ServerPassword), AccountTexts.HasPassword);
        Assert.That(Claim("bob").Accepted, Is.True);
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
        AssertText(Login("bob", ServerPassword), AccountTexts.Locked);
        AssertText(Login("zed", ServerPassword), AccountTexts.Locked);
        AssertText(Login("carol", ServerPassword), AccountTexts.Locked);
        AssertText(Login("carol", ServerPassword, OtherKey), AccountTexts.Locked);
        AssertText(Claim("bob"), AccountTexts.Locked);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    private void LockServerRecord()
    {
        foreach (var n in new[] { "zed", "yan", "xia", "wes", "val" }) Login(n, "guess");
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
        Tick(10);
    }

    [Test]
    public void EveryWrongLoginOrSetUp_CountsOnTheServerRecord()
    {
        Login("carol", "guess");
        Tick(1);
        Login("zed", "guess", OtherKey);
        Tick(1);
        Claim("bob", "wrong-server");
        Tick(1);
        Login("carol", "guess", KnownKey);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(4));
    }

    [Test]
    public void ChangesAndBrokenVerifiers_DoNotCountOnTheServerRecord()
    {
        Change("carol", "guess");
        Tick(1);
        var exchange = TestLogin.Exchange("bob", LoginIntent.SetPassword, LoginMode.Accounts, "wrong-server", NewPassword);
        var round = gate.Start("bob", LoginIntent.SetPassword, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword),
            out _)!;
        var proof = exchange.Answer(round.Challenge)!.Value;
        proof.newVerifier = [];
        gate.Decide(round, proof, false);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void AnAttemptDuringALockOfItsRecord_DoesNotCountOnTheServerRecord()
    {
        Wrong("carol", 5);
        Assert.That(gate.Limiter.IsLocked("carol"), Is.True);
        gate.Limiter.Unlock(LoginLimiter.ServerRecord);
        Tick(1);
        Login("carol", "guess");
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void GuessesSpreadOverNames_LockTheServerRecord_AndTheRightServerPasswordGetsAFailure()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.IsLocked("dylan"), Is.False);
        AssertBad(Login("dylan", ServerPassword));
        AssertBad(Login("dylan", ServerPassword, OtherKey));
        AssertBad(Claim("dylan"));
        AssertBad(Login("bob", ServerPassword));
        AssertBad(Claim("bob"));
        AssertBad(Login("newbie", ServerPassword));
        Assert.That(Failures("dylan"), Is.EqualTo(3));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void ServerRecordLocked_TheRightAccountPasswordIsStillAccepted()
    {
        LockServerRecord();
        Assert.That(Login("dylan", DylanPassword).Accepted, Is.True);
        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
    }

    [Test]
    public void ServerRecordLocked_AnswersAgainWhenTheLockEnds()
    {
        LockServerRecord();
        Tick(60);
        AssertText(Login("dylan", ServerPassword), AccountTexts.HasPassword);
        AssertText(Login("bob", ServerPassword), AccountTexts.SetupRequired);
        Assert.That(Claim("bob").Accepted, Is.True);
    }

    [Test]
    public void AChangedServerVerifier_ClearsTheServerRecord()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);

        // The first start with a different server verifier clears #server before the login is decided.
        const string next = "invite-password-789";
        AssertText(Login("dylan", next, serverPassword: next), AccountTexts.HasPassword);
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));

        // The doubling level restarts too: five guesses with the new server password lock #server for 60 seconds again.
        foreach (var n in new[] { "zed", "yan", "xia", "wes", "val" })
            Login(n, "guess", serverPassword: next);
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
        Assert.That(info.Count(l => l == "Setups with the server password are locked for 60 seconds after 5 failed logins."),
            Is.EqualTo(2));
    }

    [Test]
    public void ServerRecord_IsKeptWhileTheServerVerifierStaysTheSame()
    {
        LockServerRecord();
        AssertBad(Login("dylan", ServerPassword));
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
    }

    [Test]
    public void ServerRecordLock_IsEndedByUnlock()
    {
        LockServerRecord();
        Assert.That(gate.Limiter.Unlock(LoginLimiter.ServerRecord), Is.True);
        AssertText(Login("dylan", ServerPassword), AccountTexts.HasPassword);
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
        AssertBad(Claim("bob"));
        Assert.That(Failures("bob"), Is.EqualTo(before + 1));
    }

    [Test]
    public void LockedName_KnownDeviceKey_RightPasswordIsAccepted()
    {
        Wrong("carol", 5);
        Tick(10);
        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
    }

    [Test]
    public void KnownDeviceKey_WrongPasswordsCountOnTheName_AndTheDeviceStillLogsIn()
    {
        // Ruling 11: the device key opens only after a correct proof, so a wrong password counts on the name's record.
        var device = "carol/" + DeviceKey.Hash(KnownKey);
        for (var i = 0; i < 5; i++) AssertBad(Login("carol", "guess", KnownKey));
        Tick(10);
        Assert.That(gate.Limiter.IsLocked("carol"), Is.True);
        Assert.That(gate.Limiter.IsLocked(device), Is.False);
        Assert.That(Failures(device), Is.EqualTo(0));
        AssertText(Login("carol", CarolPassword), AccountTexts.Locked);
        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
    }

    [Test]
    public void LockedName_UnknownKey_GetsT5()
    {
        Wrong("carol", 5);
        Tick(10);
        AssertText(Login("carol", CarolPassword, OtherKey), AccountTexts.Locked);
    }

    [Test]
    public void DeviceKey_IsStoredOnlyAfterTheRightPassword()
    {
        Login("carol", "guess", OtherKey);
        Assert.That(accounts.DeviceCalls, Is.Empty);
        Tick(2);
        Login("carol", CarolPassword, OtherKey);
        Assert.That(accounts.DeviceCalls.Count, Is.EqualTo(1));
        Tick(2);
        Claim("bob", deviceKey: OtherKey);
        Assert.That(accounts.SetCalls[0].Device, Is.EqualTo(DeviceKey.Hash(OtherKey)));
    }

    [Test]
    public void WithoutASecret_EveryNameGetsBadGamePassword()
    {
        foreach (var name in new[] { "carol", "mallory", "bob", "eve", "zed" })
        {
            Tick(2);
            AssertBad(Login(name, "guess"));
        }
    }

    [Test]
    public void ChangeForm_ThenTheOldPasswordFails()
    {
        Assert.That(Change("carol", CarolPassword).Accepted, Is.True);
        Tick(2);
        AssertBad(Login("carol", CarolPassword));
        Tick(2);
        Assert.That(Login("carol", NewPassword).Accepted, Is.True);
    }

    [Test]
    public void Bootstrap_AdminPasses_PlayerAndFirstLoginGetT10()
    {
        Assert.That(Login("dylan", DylanPassword, bootstrap: true).Accepted, Is.True);
        AssertText(Login("carol", CarolPassword, bootstrap: true), AccountTexts.SetupAdminsOnly);
        AssertText(Claim("bob", bootstrap: true), AccountTexts.SetupAdminsOnly);
        AssertText(Login("bob", ServerPassword, bootstrap: true), AccountTexts.SetupAdminsOnly);
    }

    // Plan M task 6: a listed player who proves their own password during the setup is refused as before, and the
    // decision names the account, so the join sends the planned mod list before the refusal.
    [Test]
    public void Bootstrap_AListedPlayersRightPassword_IsRefused_WithTheProvedAccount()
    {
        var d = Login("carol", CarolPassword, bootstrap: true);
        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(d.ProvedInSetup?.Key, Is.EqualTo("carol"));
        Assert.That(d.ProvedInSetup!.Name, Is.EqualTo("Carol"));
        Assert.That(d.ProvedInSetup.Admin, Is.False);
        Assert.That(Failures("carol"), Is.EqualTo(0), "a proved password counts no failure");
        Assert.That(Login("carol", "guess-password-x", bootstrap: true).ProvedInSetup, Is.Null);
        Assert.That(Login("bob", ServerPassword, bootstrap: true).ProvedInSetup, Is.Null);   // server password only
        Assert.That(Login("carol", CarolPassword).ProvedInSetup, Is.Null);                   // not in setup
        Assert.That(Login("carol", CarolPassword).Accepted, Is.True);
    }

    // Every way to prove the own password is a proof; none of them stores anything during the setup.
    [TestCase("plain")]
    [TestCase("known key")]
    [TestCase("new key")]
    [TestCase("change")]
    public void Bootstrap_EveryFormOfTheOwnPassword_IsAProof_AndStoresNothing(string form)
    {
        var d = form switch
        {
            "plain" => Login("carol", CarolPassword, bootstrap: true),
            "known key" => Login("carol", CarolPassword, KnownKey, bootstrap: true),
            "new key" => Login("carol", CarolPassword, OtherKey, bootstrap: true),
            _ => Change("carol", CarolPassword, bootstrap: true)
        };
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
            "wrong" => Login("carol", "guess-password-x", bootstrap: true),
            "server password, no password yet" => Login("bob", ServerPassword, bootstrap: true),
            "server password, set form" => Claim("bob", bootstrap: true),
            "server password, has a password" => Login("carol", ServerPassword, bootstrap: true),
            "unlisted, server password" => Login("zed", ServerPassword, bootstrap: true),
            "unlisted, wrong" => Login("zed", "guess-password-x", bootstrap: true),
            "banned" => Login("mallory", MalloryPassword, bootstrap: true),
            "banned without a password" => Login("eve", ServerPassword, bootstrap: true),
            "locked" => Login("carol", CarolPassword, bootstrap: true),
            _ => Login("carol", CarolPassword, bootstrap: true)
        };

        Assert.That(d.Accepted, Is.False);
        Assert.That(d.ProvedInSetup, Is.Null);
        Assert.That(d.ServerSignature, Is.Null);
        if (attempt == "locked") AssertText(d, AccountTexts.Locked);
        if (attempt == "over budget") AssertText(d, AccountTexts.OverBudget);
        if (attempt == "banned") AssertText(d, AccountTexts.BannedWithReason(null));
    }

    // An admin passes the setup with no proof attached; an account that lost the admin flag in a hand edit during the
    // login's write is refused with the account as read after the write.
    [Test]
    public void Bootstrap_AnAdmin_IsAccepted_AndADemotionDuringTheWrite_ProvesTheCurrentAccount()
    {
        var admin = Login("dylan", DylanPassword, bootstrap: true);
        Assert.That(admin.Accepted, Is.True);
        Assert.That(admin.ProvedInSetup, Is.Null);

        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        var d = Login("dylan", DylanPassword, OtherKey, bootstrap: true);
        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(d.ProvedInSetup, Is.SameAs(accounts.Map["dylan"]));
        Assert.That(d.ProvedInSetup!.Admin, Is.False);
        Assert.That(SignatureChecks(d), Is.True);
    }

    [Test]
    public void ADecisionWithAProvedAccount_PrintsNoAccountAndNoSignature()
    {
        var d = Login("carol", CarolPassword, bootstrap: true);
        Assert.That(d.ProvedInSetup, Is.Not.Null);
        Assert.That(d.ServerSignature, Is.Not.Null);
        Assert.That(d.ToString(), Is.EqualTo("LoginDecision { Accepted = False, Reason = , Account = <redacted> }"));
        Assert.That(d.ToString(), Does.Not.Contain("arol"));
        Assert.That(d.ToString(), Does.Not.Contain(carolHash));
        Assert.That(d.ToString(), Does.Not.Contain(Convert.ToBase64String(d.ServerSignature!)));
    }

    [Test]
    public void Texts_AreAccountTexts()
    {
        AssertText(Login("mallory", MalloryPassword), AccountTexts.Banned);
        Add(accounts.Map["mallory"] with { BanReason = "griefing" });
        AssertText(Login("mallory", MalloryPassword), AccountTexts.BannedWithReason("griefing"));
        AssertText(Login("zed", ServerPassword), AccountTexts.NotListed);
        AssertText(Login("carol", ServerPassword), AccountTexts.HasPassword);
        AssertText(Login("bob", ServerPassword), AccountTexts.SetupRequired);
        Tick(10);
        AssertText(Change("carol", CarolPassword, ServerPassword), AccountTexts.PasswordNotAllowed);
        accounts.Status = SetPasswordStatus.NotStored;
        AssertText(Claim("bob"), AccountTexts.SaveFailed);
    }

    [Test]
    public void UnlistedName_IsNotNamedInTheLogOrTheEvent()
    {
        AssertBad(Login("zed", "guess"));
        Assert.That(info, Does.Contain("Login failed for an unlisted name: wrong password."));
        Assert.That(events.Events.Single(e => e.Kind == "login.failed").Text,
            Is.EqualTo("A login as an unlisted name failed."));
        Assert.That(events.Events.Single(e => e.Kind == "login.failed").Player, Is.Null);
        Login("carol", "guess");
        Assert.That(info, Does.Contain("Login failed for carol: wrong password."));
        Assert.That(events.Events.Last(e => e.Kind == "login.failed").Text, Is.EqualTo("A login as carol failed."));
        AssertText(Login("zed", ServerPassword), AccountTexts.NotListed);
        Assert.That(info, Does.Contain("Login refused for zed: not on the player list."));
    }

    [Test]
    public void FailureLines_AreLimitedToFivePerMinute_AndSummarised()
    {
        for (var i = 0; i < 8; i++)
        {
            Login("user" + i + "x", "guess");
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
        for (var i = 0; i < 3; i++) Login("zed", "guess");
        Assert.That(info.Count(l => l.StartsWith("Login failed for")), Is.EqualTo(1));
        Tick(60);
        Assert.That(info, Does.Contain("Failed logins in the last minute: 3, for 1 names."));
    }

    [Test]
    public void QuietMinute_LogsNoSummary()
    {
        Login("zed", "guess");
        Login("bob", "guess");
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
        var d = Login("carol", CarolPassword, OtherKey);
        AssertText(d, AccountTexts.BannedWithReason(null));
        Assert.That(info, Does.Contain("Login refused for carol: banned."));
        Assert.That(Failures("carol"), Is.EqualTo(0));
    }

    [Test]
    public void NewDevice_AHandEditThatRemovesTheAdminFlag_AcceptsWithoutIt()
    {
        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        var d = Login("dylan", DylanPassword, OtherKey);
        Assert.That(d.Accepted, Is.True);
        Assert.That(d.Account!.Admin, Is.False);
        Assert.That(info, Does.Contain("Login: dylan (verified)."));
    }

    [Test]
    public void NewDevice_InBootstrap_AHandEditThatRemovesTheAdminFlag_IsT10()
    {
        accounts.AfterWrite = k => accounts.Map[k] = accounts.Map[k] with { Admin = false };
        AssertText(Login("dylan", DylanPassword, OtherKey, bootstrap: true), AccountTexts.SetupAdminsOnly);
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
            else accounts.Map[k] = accounts.Map[k] with { Hash = VerifierText("another-password-1", 4) };
        };
        AssertBad(Login("carol", CarolPassword, OtherKey));
        Assert.That(Failures("carol"), Is.EqualTo(0));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(info.Any(l => l.StartsWith("Login: carol")), Is.False);
    }

    // The account changed between the challenge and the proof: the proof was made for the old verifier and counts as a
    // wrong password.
    [Test]
    public void AHashChangedAfterTheChallenge_FailsTheProof()
    {
        var exchange = TestLogin.Exchange("carol", LoginIntent.Login, LoginMode.Accounts, CarolPassword);
        var round = gate.Start("carol", LoginIntent.Login, exchange.Start.clientNonce, ServerVerifierOf(ServerPassword),
            out _)!;
        var proof = exchange.Answer(round.Challenge)!.Value;
        Add(accounts.Map["carol"] with { Hash = VerifierText("another-password-1", 4) });

        AssertBad(gate.Decide(round, proof, false));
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
            ? Change("carol", CarolPassword)
            : Change("dylan", DylanPassword, bootstrap: true);
        AssertText(d, edit == "banned" ? AccountTexts.BannedWithReason(null) : AccountTexts.SetupAdminsOnly);
        Assert.That(Failures(name), Is.EqualTo(0));
        // The player proved the old password, so the new one stays stored whatever the hand edit refused.
        Assert.That(IsVerifierOf(accounts.Map[name].Hash!, NewPassword), Is.True);
    }

    [Test]
    public void LoginEvents_NameTheAccountsSpelling()
    {
        Login("carol", "guess");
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
        Login("carol", "guess");
        Assert.That(info, Does.Contain("Logins as carol are locked for 120 seconds after 6 failures in a row."));
        Assert.That(info, Does.Contain("Setups with the server password are locked for 120 seconds after 6 failed logins."));
    }

    private void Drain()
    {
        for (var i = 0; i < 10; i++) Login("zed", "x");
        AssertText(Login("zed", "x"), AccountTexts.OverBudget);
    }

    [Test]
    public void AKnownDevice_StillLogsInWhenTheSharedBudgetIsDrained()
    {
        Drain();
        Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True);
    }

    [Test]
    public void AKnownDevice_FallsBackToTheSharedPool_AndGetsT6OnlyWhenBothAreEmpty()
    {
        for (var i = 0; i < LoginLimiter.ReservedTokens + LoginLimiter.BudgetTokens; i++)
            Assert.That(Login("carol", CarolPassword, KnownKey).Accepted, Is.True, i.ToString());
        AssertText(Login("carol", CarolPassword, KnownKey), AccountTexts.OverBudget);
    }

    [Test]
    public void AKnownKeyWithAWrongPassword_TakesFromTheSharedPool_AndCountsOnTheName()
    {
        AssertBad(Login("carol", "guess", KnownKey));
        Assert.That(Failures("carol"), Is.EqualTo(1));
        Assert.That(Failures("carol/" + DeviceKey.Hash(KnownKey)), Is.EqualTo(0));
        Drain();
        AssertText(Login("carol", "guess", KnownKey), AccountTexts.OverBudget);
    }

    [Test]
    public void AnUnknownKey_AnUnlistedName_AndAPlainLogin_NeverUseTheReservedPool()
    {
        Drain();
        AssertText(Login("carol", CarolPassword, OtherKey), AccountTexts.OverBudget);
        AssertText(Login("zed", "guess", KnownKey), AccountTexts.OverBudget);
        AssertText(Login("carol", CarolPassword), AccountTexts.OverBudget);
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
        for (var i = 0; i < 12; i++) decisions.Add(Login("bob", "guess"));
        Assert.That(decisions[10].Text, Is.EqualTo(AccountTexts.OverBudget));
        Assert.That(decisions[11].Text, Is.EqualTo(AccountTexts.OverBudget));
        const string line = "Login checks are over budget. Refusing logins unchecked until it refills.";
        Assert.That(info.Count(l => l == line), Is.EqualTo(1));
        Tick(60);
        for (var i = 0; i < 11; i++) Login("bob", "guess");
        Assert.That(info.Count(l => l == line), Is.EqualTo(2));
    }
}
