using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>The login gate with invites (Q7): an invite is a one-time server password for one name.</summary>
[TestFixture]
public class LoginGateInviteTest
{
    private const string ServerPassword = "server-password-123";
    private const string CarolPassword = "carol-password-123";
    private const string NewPassword = "a brand new phrase";

    // Test values, not secrets: the text a friend would type, as a made-up string.
    private const string InviteText = "invite-test-text-one";
    private const string OtherInviteText = "invite-test-text-two";

    private const int Iterations = TestLogin.Iterations;

    private sealed class FakeAccounts : IAccountTable
    {
        public readonly Dictionary<string, Account> Map = new();
        public readonly List<(string Key, string Spelling, string Verifier, string? Expected, string? Device)> SetCalls = [];
        public readonly List<string> Order;

        public FakeAccounts(List<string> order) => Order = order;

        public Account? Find(string key) => Map.TryGetValue(key, out var a) ? a : null;

        public IReadOnlyList<int> IterationCounts => Map.Values
            .Select(a => ScramVerifier.TryFromStored(a.Hash, out var v) ? v!.Iterations : 0)
            .Where(c => c > 0).ToList();

        public SetPasswordStatus SetPassword(string key, string spelling, string newVerifier, string? expectedHash,
            string? deviceHash)
        {
            SetCalls.Add((key, spelling, newVerifier, expectedHash, deviceHash));
            Order.Add("Set:" + key);
            var old = Find(key) ?? new Account(key, spelling);
            // The same check as the registry: the stored hash must be the expected one.
            if (!string.Equals(old.Hash, expectedHash, StringComparison.Ordinal)) return SetPasswordStatus.Stale;
            Map[key] = old with { Name = spelling, Hash = newVerifier, PasswordSet = "2026-11-15" };
            return SetPasswordStatus.Stored;
        }

        public bool AddDevice(string key, string deviceHash, string? expectedHash = null) => false;
    }

    private sealed class FakeInvites : IInviteBook
    {
        public readonly Dictionary<string, ScramVerifier> Live = new();
        public readonly List<string> Order;
        public int FindCalls, IsLiveCalls, ConsumeCalls;
        public bool ConsumeRemoves = true;

        public FakeInvites(List<string> order) => Order = order;

        public ScramVerifier? FindLive(string key)
        {
            FindCalls++;
            return Live.TryGetValue(key, out var v) ? v : null;
        }

        public bool IsLive(string key, ScramVerifier verifier)
        {
            IsLiveCalls++;
            return Live.TryGetValue(key, out var v) && v.Format() == verifier.Format();
        }

        public void Consume(string key)
        {
            ConsumeCalls++;
            Order.Add("Consume:" + key);
            if (ConsumeRemoves) Live.Remove(key);
        }
    }

    private static byte[] Salt(byte seed) => Enumerable.Repeat(seed, PasswordHash.SaltBytes).ToArray();

    private static readonly Dictionary<string, ScramVerifier> Cache = new();

    private static ScramVerifier VerifierOf(string password, byte seed)
    {
        lock (Cache)
        {
            var key = password + "/" + seed;
            if (!Cache.TryGetValue(key, out var v)) Cache[key] = v = TestLogin.Verifier(password, Salt(seed));
            return v;
        }
    }

    private static ScramVerifier? ServerVerifierOf(string? password) =>
        string.IsNullOrEmpty(password) ? null : VerifierOf(password, 9);

    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private List<string> order = null!;
    private FakeAccounts accounts = null!;
    private FakeInvites invites = null!;
    private LoginGate gate = null!;
    private ClientLoginExchange? lastExchange;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        order = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        server = TestServers.Standalone();
        events = new EventRecorder(server);
        accounts = new FakeAccounts(order);
        invites = new FakeInvites(order);
        Add(new Account("carol", "Carol", VerifierOf(CarolPassword, 1).Format(), "2026-11-01"));
        Add(new Account("bob", "Bob"));
        Add(new Account("carol_new", "Carol_new"));
        Add(new Account("eve", "Eve", Banned: true));
        gate = new LoginGate(server, accounts, TestServers.TestSecret) { NewIterations = Iterations, Invites = invites };
        invites.Live["bob"] = VerifierOf(InviteText, 5);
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

    private LoginRound Start(string name, LoginIntent intent, string? serverPassword = ServerPassword,
        ClientLoginExchange? exchange = null)
    {
        exchange ??= TestLogin.Exchange(name, intent, LoginMode.Accounts, intent == LoginIntent.SetPassword ? "x" : "y",
            intent == LoginIntent.Login ? null : NewPassword);
        var round = gate.Start(name, intent, exchange.Start.clientNonce, ServerVerifierOf(serverPassword), out var refusal);
        Assert.That(round, Is.Not.Null, refusal?.ToString());
        return round!;
    }

    private (LoginRound Round, ClientLoginProofPacket Proof, ClientLoginExchange Exchange) Prepare(string name,
        LoginIntent intent, string typed, string? newPassword = NewPassword, string? serverPassword = ServerPassword)
    {
        var exchange = TestLogin.Exchange(name, intent, LoginMode.Accounts, typed,
            intent == LoginIntent.Login ? null : newPassword);
        var round = gate.Start(name, intent, exchange.Start.clientNonce, ServerVerifierOf(serverPassword), out var refusal);
        Assert.That(round, Is.Not.Null, refusal?.ToString());
        var proof = exchange.Answer(round!.Challenge) ?? new ClientLoginProofPacket();
        return (round, proof, exchange);
    }

    private LoginDecision Attempt(string name, LoginIntent intent, string typed, string? newPassword = NewPassword,
        string? serverPassword = ServerPassword, bool bootstrap = false)
    {
        var (round, proof, exchange) = Prepare(name, intent, typed, newPassword, serverPassword);
        lastExchange = exchange;
        return gate.Decide(round, proof, bootstrap);
    }

    private LoginDecision Claim(string name, string typed, string? serverPassword = ServerPassword,
        bool bootstrap = false) =>
        Attempt(name, LoginIntent.SetPassword, typed, serverPassword: serverPassword, bootstrap: bootstrap);

    private void Tick(int seconds)
    {
        for (var i = 0; i < seconds; i++) gate.OnSecond();
    }

    private int Failures(string record) => gate.Limiter.FailuresOf(record);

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

    private static bool IsVerifierOf(string text, string password) =>
        ScramVerifier.TryParse(text, out var v) && v!.Iterations == Iterations
        && v.Matches(Scram.SaltedPassword(password, v.Salt, v.Iterations));

    private static bool SameSet(LoginParams? set, ScramVerifier verifier) =>
        set is { } s && s.iterations == verifier.Iterations && s.salt.SequenceEqual(verifier.Salt);

    [Test]
    public void ASetUp_WithTheInvite_StoresThePassword_AndConsumesIt()
    {
        var d = Claim("bob", InviteText);

        Assert.That(d.Accepted, Is.True);
        Assert.That(d.Account!.Key, Is.EqualTo("bob"));
        Assert.That(d.Account.Admin, Is.False);
        Assert.That(accounts.SetCalls, Has.Count.EqualTo(1));
        Assert.That(accounts.SetCalls[0].Expected, Is.Null);
        Assert.That(IsVerifierOf(accounts.SetCalls[0].Verifier, NewPassword), Is.True);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(1));
        Assert.That(order, Is.EqualTo(new[] { "Set:bob", "Consume:bob" }), "consumed after the password was stored");
        Assert.That(lastExchange!.CheckResult(new ServerLoginResultPacket(d.ServerSignature!)), Is.True,
            "the server signs with the invite's verifier, which the game checks against the challenge");
    }

    [Test]
    public void ASetUp_WithTheServerPassword_WhileAnInviteIsLive_Fails()
    {
        var d = Claim("bob", ServerPassword);

        AssertBad(d);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(accounts.Map["bob"].Hash, Is.Null);
    }

    [Test]
    public void ALogin_WithTheInvite_ForANameWithoutAPassword_GetsSetupRequired()
    {
        var d = Attempt("bob", LoginIntent.Login, InviteText, null);

        AssertText(d, AccountTexts.SetupRequired);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void TheChallenge_CarriesTheInvitesSet_OnlyForTheInvitedName()
    {
        var inviteV = invites.Live["bob"];
        var serverV = ServerVerifierOf(ServerPassword)!;

        foreach (var intent in new[] { LoginIntent.Login, LoginIntent.SetPassword })
        {
            var bob = Start("bob", intent);
            Assert.That(bob.ServerIsInvite, Is.True);
            Assert.That(SameSet(bob.Challenge.serverSet, inviteV), Is.True);
            Assert.That(bob.Server!.Format(), Is.EqualTo(inviteV.Format()));
        }

        foreach (var name in new[] { "carol", "zed_unlisted", "carol_new" })
        {
            var round = Start(name, LoginIntent.SetPassword);
            Assert.That(round.ServerIsInvite, Is.False, name);
            Assert.That(SameSet(round.Challenge.serverSet, serverV), Is.True, name);
        }

        invites.Live.Clear();
        var none = Start("bob", LoginIntent.SetPassword);
        Assert.That(none.ServerIsInvite, Is.False);
        Assert.That(SameSet(none.Challenge.serverSet, serverV), Is.True);
    }

    [Test]
    public void TheChallenge_ForANameWithoutAnInvite_IsWhatItWasBefore()
    {
        // The expected bytes are built without the gate: the round is made by LoginRound.Begin from the verifier the
        // account has (or the fake one of the secret) and the server verifier, as Start did before invites. Every name
        // and intent that has no live invite, and a ChangePassword for the invited name, must give those bytes.
        var fixedNonce = Enumerable.Repeat((byte)7, Scram.NonceBytes).ToArray();

        byte[] Serialized(LoginRound round)
        {
            var challenge = round.Challenge;
            challenge.serverNonce = fixedNonce;
            return challenge.Serialize().data;
        }

        byte[] Expected(string name, LoginIntent intent, string? serverPassword)
        {
            var key = name.ToLowerInvariant();
            var account = accounts.Find(key);
            var accountVerifier = account?.Hash != null && ScramVerifier.TryFromStored(account.Hash, out var stored)
                ? stored!
                : TestServers.TestSecret.FakeVerifier(key, accounts.IterationCounts);
            return Serialized(LoginRound.Begin(name, intent, new byte[Scram.NonceBytes], accountVerifier,
                ServerVerifierOf(serverPassword), newIterations: Iterations));
        }

        var cases = new (string Name, LoginIntent Intent)[]
        {
            ("carol", LoginIntent.Login), ("carol", LoginIntent.SetPassword), ("carol", LoginIntent.ChangePassword),
            ("zed_unlisted", LoginIntent.Login), ("zed_unlisted", LoginIntent.SetPassword),
            ("carol_new", LoginIntent.SetPassword), ("eve", LoginIntent.SetPassword), ("eve", LoginIntent.Login),
            ("bob", LoginIntent.ChangePassword)
        };
        foreach (var password in new[] { ServerPassword, null })
            foreach (var (name, intent) in cases)
            {
                var round = gate.Start(name, intent, new byte[Scram.NonceBytes], ServerVerifierOf(password), out _)!;
                Assert.That(round.ServerIsInvite, Is.False, name);
                Assert.That(Serialized(round), Is.EqualTo(Expected(name, intent, password)),
                    name + " " + intent + " " + (password == null ? "no server password" : "server password"));
            }

        // The same expectation separates the invited name: its challenge is not the old one.
        var invited = gate.Start("bob", LoginIntent.SetPassword, new byte[Scram.NonceBytes],
            ServerVerifierOf(ServerPassword), out _)!;
        Assert.That(Serialized(invited), Is.Not.EqualTo(Expected("bob", LoginIntent.SetPassword, ServerPassword)));
    }

    [Test]
    public void NoServerPassword_AnInviteStillEnrols()
    {
        var d = Claim("bob", InviteText, serverPassword: null);

        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls, Has.Count.EqualTo(1));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(1));
        Assert.That(IsVerifierOf(accounts.Map["bob"].Hash!, NewPassword), Is.True);
    }

    [Test]
    public void NoServerPassword_ForAnotherName_StillHasNoServerSet()
    {
        var round = Start("carol_new", LoginIntent.SetPassword, serverPassword: null);
        Assert.That(round.Challenge.serverSet, Is.Null);
        Assert.That(round.ServerIsInvite, Is.False);
    }

    [Test]
    public void AChangePassword_NeverUsesTheInvite()
    {
        invites.Live["carol"] = VerifierOf(InviteText, 5);
        invites.Live["bob"] = VerifierOf(InviteText, 5);
        var serverV = ServerVerifierOf(ServerPassword)!;

        foreach (var name in new[] { "carol", "bob" })
        {
            var round = Start(name, LoginIntent.ChangePassword);
            Assert.That(round.ServerIsInvite, Is.False, name);
            Assert.That(SameSet(round.Challenge.serverSet, serverV), Is.True, name);
        }

        var d = Attempt("carol", LoginIntent.ChangePassword, CarolPassword);
        Assert.That(d.Accepted, Is.True);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
    }

    [Test]
    public void ABannedName_GetsNoInviteSet()
    {
        invites.Live["eve"] = VerifierOf(InviteText, 5);
        var round = Start("eve", LoginIntent.SetPassword);
        Assert.That(round.ServerIsInvite, Is.False);
        Assert.That(SameSet(round.Challenge.serverSet, ServerVerifierOf(ServerPassword)!), Is.True);

        AssertBad(Claim("eve", InviteText));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void AnAccountWithAPassword_GetsNoInviteSet()
    {
        invites.Live["carol"] = VerifierOf(InviteText, 5);
        var round = Start("carol", LoginIntent.SetPassword);
        Assert.That(round.ServerIsInvite, Is.False);
        Assert.That(SameSet(round.Challenge.serverSet, ServerVerifierOf(ServerPassword)!), Is.True);

        AssertBad(Claim("carol", InviteText));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void AnUnlistedName_GetsNoInviteSet_EvenWithAnInviteInTheBook()
    {
        invites.Live["zed_unlisted"] = VerifierOf(InviteText, 5);
        var round = Start("zed_unlisted", LoginIntent.SetPassword);
        Assert.That(round.ServerIsInvite, Is.False);

        AssertBad(Claim("zed_unlisted", InviteText));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void TheInvite_OfAnotherName_DoesNotOpenThisName()
    {
        // carol_new is listed and has no password, but the invite is bob's.
        var d = Claim("carol_new", InviteText);

        AssertBad(d);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(invites.Live.ContainsKey("bob"), Is.True);

        // A proof made in bob's round does not open carol_new's round either.
        var bob = Prepare("bob", LoginIntent.SetPassword, InviteText);
        var other = Prepare("carol_new", LoginIntent.SetPassword, ServerPassword);
        AssertBad(gate.Decide(other.Round, bob.Proof, false));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void AnExpiredInvite_IsRefusedAsAWrongPassword()
    {
        var (round, proof, _) = Prepare("bob", LoginIntent.SetPassword, InviteText);
        Assert.That(round.ServerIsInvite, Is.True);
        invites.Live.Clear();

        AssertBad(gate.Decide(round, proof, false));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);

        // Expired before the start: the challenge is the server password's, and the invite's text fails.
        var late = Start("bob", LoginIntent.SetPassword);
        Assert.That(late.ServerIsInvite, Is.False);
        AssertBad(Claim("bob", InviteText));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
    }

    [Test]
    public void AnInviteReplacedAfterTheChallenge_IsRefused()
    {
        var (round, proof, _) = Prepare("bob", LoginIntent.SetPassword, InviteText);
        invites.Live["bob"] = VerifierOf(OtherInviteText, 6);

        AssertBad(gate.Decide(round, proof, false));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(invites.Live["bob"].Format(), Is.EqualTo(VerifierOf(OtherInviteText, 6).Format()), "the new invite stays");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TwoInterleavedRounds_WithOneCode_StoreOnlyOnePassword(bool consumeWorks)
    {
        invites.ConsumeRemoves = consumeWorks;
        // Both connections get a challenge before either answers, and both prove the same code.
        var first = Prepare("bob", LoginIntent.SetPassword, InviteText, "first new password 1");
        var second = Prepare("bob", LoginIntent.SetPassword, InviteText, "second new password 2");
        Assert.That(first.Round.ServerIsInvite && second.Round.ServerIsInvite, Is.True);

        var a = gate.Decide(first.Round, first.Proof, false);
        var b = gate.Decide(second.Round, second.Proof, false);

        Assert.That(a.Accepted, Is.True);
        AssertBad(b);
        Assert.That(accounts.SetCalls, Has.Count.EqualTo(1));
        Assert.That(IsVerifierOf(accounts.Map["bob"].Hash!, "first new password 1"), Is.True);
    }

    [Test]
    public void AnAccountThatGotAPasswordMeanwhile_Refuses()
    {
        var (round, proof, _) = Prepare("bob", LoginIntent.SetPassword, InviteText);
        Add(accounts.Map["bob"] with { Hash = VerifierOf("someone-else-123", 3).Format() });

        AssertBad(gate.Decide(round, proof, false));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
    }

    [Test]
    public void AnAccountThatWasBannedMeanwhile_Refuses()
    {
        var (round, proof, _) = Prepare("bob", LoginIntent.SetPassword, InviteText);
        Add(accounts.Map["bob"] with { Banned = true });

        AssertBad(gate.Decide(round, proof, false));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
    }

    [Test]
    public void AWrongProof_OnAnInviteRound_CountsOnTheNameOnly()
    {
        for (var i = 0; i < 4; i++) AssertBad(Claim("bob", "guess-" + i));

        Assert.That(gate.Limiter.IsLocked("bob"), Is.False);
        Assert.That(Failures("bob"), Is.EqualTo(4));
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));

        AssertBad(Claim("bob", "guess-4"));
        Assert.That(gate.Limiter.IsLocked("bob"), Is.True);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
        Assert.That(invites.Live.ContainsKey("bob"), Is.True, "wrong guesses do not kill the invite");
    }

    [Test]
    public void ALockOnTheServerRecord_DoesNotBlockAnInviteRound()
    {
        foreach (var n in new[] { "zed", "yan", "xia", "wes", "val" })
            Attempt(n, LoginIntent.Login, "guess", null);
        Assert.That(gate.Limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
        Tick(10);

        var d = Claim("bob", InviteText);

        Assert.That(d.Accepted, Is.True);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(1));
    }

    [Test]
    public void AnInviteLock_DoesNotBlockTheServerPasswordForOthers()
    {
        for (var i = 0; i < 5; i++) Claim("bob", "guess-" + i);
        Assert.That(gate.Limiter.IsLocked("bob"), Is.True);
        Tick(10);

        var d = Claim("carol_new", ServerPassword);
        Assert.That(d.Accepted, Is.True);
        Assert.That(accounts.SetCalls.Single().Key, Is.EqualTo("carol_new"));
    }

    [Test]
    public void ALockedName_RefusesTheRightCode()
    {
        for (var i = 0; i < 5; i++) Claim("bob", "guess-" + i);
        Tick(10);
        var before = Failures("bob");

        AssertText(Claim("bob", InviteText), AccountTexts.Locked);

        Assert.That(Failures("bob"), Is.EqualTo(before));
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void AnInviteRound_TakesADerivationToken()
    {
        while (gate.Limiter.TryTakeDerivation()) { }

        AssertText(Claim("bob", InviteText), AccountTexts.OverBudget);

        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
        Assert.That(accounts.Map["bob"].Hash, Is.Null);
    }

    [Test]
    public void TheServerPasswordChangeDetection_IgnoresInvites()
    {
        Attempt("zed", LoginIntent.Login, "guess", null);
        Attempt("yan", LoginIntent.Login, "guess", null);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(2));

        // An invite round between two starts with the same server verifier clears nothing.
        var round = Start("bob", LoginIntent.SetPassword);
        Assert.That(round.ServerIsInvite, Is.True);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(2));
        Start("carol_new", LoginIntent.SetPassword);
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(2));

        // A new server password does.
        Start("bob", LoginIntent.SetPassword, serverPassword: "another-server-password");
        Assert.That(Failures(LoginLimiter.ServerRecord), Is.EqualTo(0));
    }

    [Test]
    public void InBootstrap_AnInviteGivesSetupAdminsOnly()
    {
        var d = Claim("bob", InviteText, bootstrap: true);

        AssertText(d, AccountTexts.SetupAdminsOnly);
        Assert.That(invites.ConsumeCalls, Is.EqualTo(0));
        Assert.That(accounts.SetCalls, Is.Empty);
    }

    [Test]
    public void AnInviteRound_NeverLogsTheCodeOrAVerifier()
    {
        Claim("bob", "wrong-guess-text");
        Claim("bob", InviteText);
        Claim("bob", InviteText);

        var inviteV = VerifierOf(InviteText, 5);
        var lines = info.Concat(error).Concat(events.Events.Select(e => e.Text)).ToList();
        Assert.That(lines, Is.Not.Empty);
        foreach (var line in lines)
        {
            Assert.That(line, Does.Not.Contain(InviteText));
            Assert.That(line, Does.Not.Contain("wrong-guess-text"));
            Assert.That(line, Does.Not.Contain("scram-sha256"));
            Assert.That(line, Does.Not.Contain(Convert.ToBase64String(inviteV.StoredKey)));
            Assert.That(line, Does.Not.Contain(Convert.ToBase64String(inviteV.ServerKey)));
        }
    }

    [Test]
    public void AnInviteRound_FindsTheInviteOnlyForTheNamesTheDesignNames()
    {
        // ChangePassword and an unlisted name never ask the book at all.
        invites.FindCalls = 0;
        Start("carol", LoginIntent.ChangePassword);
        Start("zed_unlisted", LoginIntent.SetPassword);
        Start("eve", LoginIntent.Login);
        Start("carol", LoginIntent.Login);
        Assert.That(invites.FindCalls, Is.EqualTo(0));
        Start("bob", LoginIntent.Login);
        Assert.That(invites.FindCalls, Is.EqualTo(1));
    }

    [Test]
    public void AGateWithoutABook_BehavesAsBefore()
    {
        gate = new LoginGate(server, accounts, TestServers.TestSecret) { NewIterations = Iterations };

        Assert.That(Start("bob", LoginIntent.SetPassword).ServerIsInvite, Is.False);
        AssertBad(Claim("bob", InviteText));
        Assert.That(Claim("bob", ServerPassword).Accepted, Is.True);
    }
}
