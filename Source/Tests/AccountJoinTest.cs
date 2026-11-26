using System.Collections.Concurrent;
using System.Diagnostics;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class AccountJoinTest
{
    private const string ServerPassword = "invite-password-123";
    private const string AlicePassword = "alice-password-1";
    private const string BobPhrase = "bob has a phrase";
    private const int Iterations = 50000;

    // 50,000 iterations keep each hash fast; the registry reads the count from the hash.
    private sealed class FastHasher : ICredentialHasher
    {
        public string Create(string password) => PasswordHash.Create(password, Iterations);
        public bool Verify(string password, string hash) => Pbkdf2Hasher.Instance.Verify(password, hash);
        public void Spend(int iterations) => Pbkdf2Hasher.Instance.Spend(iterations);
    }

    private readonly List<Action> teardown = new();
    private TempDataDir dir = null!;
    private ConcurrentQueue<string> info = null!;
    private ConcurrentQueue<string?> joined = null!;
    private ConcurrentQueue<PlayerIdentity?> joinedIdentities = null!;
    private ConcurrentQueue<string> errors = null!;
    private Action<string>? oldRestrict;
    private MultiplayerServer server = null!;
    private int port;
    private string aliceHash = null!;

    [SetUp]
    public void SetUp()
    {
        info = new ConcurrentQueue<string>();
        joined = new ConcurrentQueue<string?>();
        joinedIdentities = new ConcurrentQueue<PlayerIdentity?>();
        ServerLog.info = info.Enqueue;
        errors = new ConcurrentQueue<string>();
        // A client that stays connected gets packets that the join test client has no handler for (the player list);
        // the client logs those through the shared ServerLog. Only those lines are dropped, the ones that start with
        // "No handler for packet" and end with "in state ClientJoining". Every other error fails the test in TearDown.
        ServerLog.error = line =>
        {
            if (!(line.StartsWith("No handler for packet", StringComparison.Ordinal) &&
                  line.EndsWith("in state ClientJoining", StringComparison.Ordinal)))
                errors.Enqueue(line);
        };
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
        aliceHash = PasswordHash.Create(AlicePassword, Iterations);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var action in teardown) action();
        teardown.Clear();
        var unexpected = errors.ToArray();
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
        Assert.That(unexpected, Is.Empty, "ServerLog.Error lines");
    }

    private string PlayersPath => dir.File("players.toml");

    private void StartServer(bool accounts = true, bool standalone = true, bool hasPassword = true,
        bool allowUnsafe = false)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test",
            direct = true,
            directAddress = "127.0.0.1:0",
            lan = false,
            autoJoinPoint = 0,
            hasPassword = hasPassword,
            password = ServerPassword,
            allowUnsafeActions = allowUnsafe
        })
        {
            running = true,
            IsStandaloneServer = standalone
        };
        server.worldData.savedGame = Array.Empty<byte>();
        server.StartInitData().SetResult(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([]), false, "1.0.0", [], [],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), []));
        server.events.Raised += e =>
        {
            if (e.Kind != "player.joined") return;
            joined.Enqueue(e.Player);
            // This handler runs on the server thread, where the player list is safe to read.
            joinedIdentities.Enqueue(server.playerManager.Players.First(p => p.Username == e.Player).Identity);
        };

        if (accounts)
        {
            server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
            File.WriteAllText(PlayersPath, AccountFile.Serialize(
            [
                new Account("alice", "Alice", aliceHash, "2026-11-01", Created: "2026-11-01"),
                new Account("bob", "Bob", Created: "2026-11-01"),
            ]));
            var registry = new AccountRegistry(server, dir.Path, new FastHasher());
            Assert.That(registry.LoadAtStart(), Is.Null);
            server.accounts = registry;
        }

        Assert.That(server.settings.TryParseEndpoints(out var endpoints), Is.Null);
        Assert.That(LiteNetManager.Create(server, endpoints, out var liteNet), Is.True);
        server.netManagers.Add(liteNet);
        port = liteNet.netManagers[0].manager.LocalPort;

        var thread = new Thread(server.Run) { IsBackground = true };
        server.serverThread = thread;
        thread.Start();
        teardown.Add(() =>
        {
            server.running = false;
            thread.Join(TimeSpan.FromSeconds(2));
        });
    }

    private LoginNetListener Connect(string name, string? password, bool stop = false) =>
        LoginTestClient.Connect(port, new LoginClientOptions(name, password, stop), teardown);

    private static void WaitFor(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 5000) Assert.Fail("Timeout waiting for " + what);
            Thread.Sleep(50);
        }
    }

    private bool LogHas(string line) => info.Contains(line);

    private (MpDisconnectReason Reason, string? Text) WaitRefusal(LoginNetListener client)
    {
        WaitFor(() => client.Disconnected, "the refusal");
        var refusal = ClientLoginPolicy.ReadRefusal(client.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        return refusal!.Value;
    }

    private void WaitJoined(LoginNetListener client)
    {
        WaitFor(() => client.State?.GotWorldData == true, "the world data");
        Assert.That(client.Disconnected, Is.False);
    }

    private static string KeyForm(string key, string password) => LoginField.BuildKey(key, password);

    [Test]
    public void AccountsOn_ProtocolOkAsksForAPassword()
    {
        StartServer(hasPassword: false);
        var client = Connect("alice", AlicePassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.HasPasswordAsked, Is.True);
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void VerifiedLogin_JoinsWithTheAccountsSpelling()
    {
        StartServer();
        var client = Connect("alice", AlicePassword);

        WaitJoined(client);
        Assert.That(LogHas("Login: alice (verified)."), Is.True);
        Assert.That(joined, Does.Contain("Alice"));
        Assert.That(joinedIdentities.TryPeek(out var identity), Is.True);
        Assert.That(identity, Is.Not.Null);
        Assert.That(identity!.Verified, Is.True);
        Assert.That(identity.Admin, Is.False);
        Assert.That(identity.Name, Is.EqualTo("Alice"));
        Assert.That(info, Has.None.Contains("does not have a PacketHandlerClass attribute"));
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void AccountsOff_HasPasswordFalse_IsNotAsked()
    {
        StartServer(accounts: false, hasPassword: false);
        var client = Connect("carol", null, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.HasPasswordAsked, Is.False);
    }

    [Test]
    public void WrongPassword_IsRefusedWithBadGamePassword()
    {
        StartServer();
        var client = Connect("alice", "wrong");

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void SecondLoginOfSameKey_ClosesTheOlder()
    {
        StartServer();
        var first = Connect("Alice", AlicePassword, stop: true);
        WaitFor(() => first.State is { UsernameOk: true }, "the first username ok");

        var second = Connect("alice", AlicePassword);

        var refusal = WaitRefusal(first);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.LoggedInElsewhere));
        WaitJoined(second);
        Assert.That(info.Count(l => l == "Alice logged in again. The older connection was closed."), Is.EqualTo(1));
        Assert.That(second.RefusalBytes, Is.Null);
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void ChangeFormFromASecondPlace_ClosesTheOlderWithT9_NotAPasswordReset()
    {
        StartServer();
        var first = Connect("Alice", AlicePassword, stop: true);
        WaitFor(() => first.State is { UsernameOk: true }, "the first username ok");

        var second = Connect("Alice", LoginField.BuildChange(AlicePassword, "alice has a phrase", null));

        var refusal = WaitRefusal(first);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.LoggedInElsewhere));
        WaitJoined(second);
        Assert.That(LogHas("Alice changed the password."), Is.True);
        Assert.That(info.Count(l => l == "Alice logged in again. The older connection was closed."), Is.EqualTo(1));
        Assert.That(info, Has.None.StartsWith("Disconnected Alice: password reset"));
    }

    [Test]
    public void ListedName_GetsT1_AndThePolicyOffersSetUp()
    {
        StartServer();
        var store = new SavedLoginStore(Path.Combine(dir.Path, SavedLoginStore.FileName));
        var policy = new ClientLoginPolicy(store);
        var start = policy.OnProtocolOk("host", "bob", true, true, false);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        policy.OnSent(LoginForm.Plain, ServerPassword, true);

        var client = Connect("bob", ServerPassword);

        var refusal = WaitRefusal(client);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.SetupRequired));
        Assert.That(policy.OnRefused(refusal.Reason, refusal.Text), Is.EqualTo(RefusalOutcome.OfferSetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo(ServerPassword));
    }

    [Test]
    public void FirstLogin_SetForm_StoresThePasswordAndJoins()
    {
        StartServer();
        var first = Connect("Bob", LoginField.BuildSet(ServerPassword, BobPhrase, null));
        WaitJoined(first);
        Assert.That(LogHas("Bob set a password."), Is.True);
        Assert.That(LogHas("Login: Bob (verified)."), Is.True);

        Assert.That(AccountFile.Parse(File.ReadAllText(PlayersPath), out var list), Is.Null);
        Assert.That(list.Single(a => a.Key == "bob").Hash, Is.Not.Null);

        var second = Connect("bob", BobPhrase);
        WaitFor(() => second.State?.GotWorldData == true || second.Disconnected, "the second login");
        Assert.That(second.State!.GotWorldData, Is.True);
    }

    [Test]
    public void ChangeForm_ChangesThePassword()
    {
        StartServer();
        var first = Connect("Alice", LoginField.BuildChange(AlicePassword, "alice has a phrase", null));
        WaitJoined(first);
        Assert.That(LogHas("Alice changed the password."), Is.True);

        var old = Connect("alice", AlicePassword);
        Assert.That(WaitRefusal(old).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
    }

    [Test]
    public void SetForm_WithAWrongServerPassword_IsBadGamePassword()
    {
        StartServer();
        var before = File.ReadAllText(PlayersPath);
        var client = Connect("bob", LoginField.BuildSet("wrong", BobPhrase, null));

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(File.ReadAllText(PlayersPath), Is.EqualTo(before));
    }

    [Test]
    public void SavedPassword_RefusedWithBadGamePassword_IsForgotten()
    {
        StartServer();
        var store = new SavedLoginStore(Path.Combine(dir.Path, SavedLoginStore.FileName));
        store.Save(new SavedLogin("host", "bob", "stale-password-1", ""));
        var policy = new ClientLoginPolicy(store);
        var start = policy.OnProtocolOk("host", "bob", true, true, false);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));

        var client = Connect("bob", start.Field);

        var refusal = WaitRefusal(client);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(policy.OnRefused(refusal.Reason, refusal.Text), Is.EqualTo(RefusalOutcome.SavedForgotten));
        Assert.That(store.Find("host", "bob")?.Password ?? "", Is.Empty);
    }

    [Test]
    public void AccountsOff_KeepsTheOldRefusalOrder()
    {
        StartServer(accounts: false);
        var client = Connect("ab", "wrong");

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
    }

    [Test]
    public void KeyForm_JoinsWithAccountsOn()
    {
        StartServer();
        var key = DeviceKey.Create();
        var first = Connect("alice", KeyForm(key, AlicePassword));
        WaitJoined(first);
        var second = Connect("alice", KeyForm(key, AlicePassword));
        WaitJoined(second);

        var refusal = WaitRefusal(first);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.LoggedInElsewhere));
        Assert.That(AccountFile.Parse(File.ReadAllText(PlayersPath), out var list), Is.Null);
        Assert.That(list.Single(a => a.Key == "alice").Devices, Is.EqualTo(new[] { DeviceKey.Hash(key) }));
        Assert.That(info.Count(l => l == "Alice logged in from a new computer."), Is.EqualTo(1));
    }

    [Test]
    public void KeyForm_WithAccountsOff_OnAStandaloneServer_IsReadAsItsPassword()
    {
        StartServer(accounts: false);
        var client = Connect("carol", KeyForm(DeviceKey.Create(), ServerPassword));

        WaitJoined(client);
    }

    [Test]
    public void Hosted_ProtocolOkAndRefusalsUnchanged()
    {
        StartServer(accounts: false, standalone: false);
        var wrong = Connect("ab", "wrong");
        Assert.That(WaitRefusal(wrong).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));

        var probe = Connect("Bob", ServerPassword, stop: true);
        WaitFor(() => probe.State is { UsernameOk: true }, "the username ok");
        Assert.That(probe.State!.HasPasswordAsked, Is.EqualTo(server.settings.hasPassword));

        var other = Connect("bob", ServerPassword);
        WaitFor(() => other.State is { UsernameOk: true } || other.Disconnected, "the second hosted login");
        Assert.That(other.Disconnected, Is.False);
    }

    [Test]
    public void Hosted_KeyForm_IsAWrongPassword()
    {
        StartServer(accounts: false, standalone: false);
        var client = Connect("carol", KeyForm(DeviceKey.Create(), ServerPassword));

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
    }

    [Test]
    public void Hosted_SetForm_IsAWrongPassword()
    {
        StartServer(accounts: false, standalone: false);
        var client = Connect("carol", LoginField.BuildSet(ServerPassword, BobPhrase, null));

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
    }

    [Test]
    public void ProtocolOk_Accounts_WhenAccountsAreOn()
    {
        StartServer(hasPassword: false);
        var client = Connect("alice", AlicePassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.Accounts));
    }

    [Test]
    public void ProtocolOk_Accounts_WhenAccountsAreOnWithAServerPassword()
    {
        StartServer();
        var client = Connect("alice", AlicePassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.Accounts));
    }

    [Test]
    public void ProtocolOk_SharedPassword_WhenAccountsAreOffAndThereIsAPassword()
    {
        StartServer(accounts: false);
        var client = Connect("carol", ServerPassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.SharedPassword));
        Assert.That(client.State.HasPasswordAsked, Is.True);
    }

    [Test]
    public void ProtocolOk_None_WhenAccountsAreOffAndThereIsNoPassword()
    {
        StartServer(accounts: false, hasPassword: false);
        var client = Connect("carol", null, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.None));
        Assert.That(client.State.HasPasswordAsked, Is.False);
    }

    [Test]
    public void ProtocolOk_Unspecified_OnAHostedGame()
    {
        StartServer(accounts: false, standalone: false);
        var client = Connect("carol", ServerPassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.Unspecified));
    }

    [Test]
    public void ProtocolOk_CarriesAllowUnsafeActions_WhenTheServerAllowsThem()
    {
        StartServer(hasPassword: false, allowUnsafe: true);
        var client = Connect("alice", AlicePassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.UnsafeAllowed, Is.True);
        Assert.That(client.State.ModeAsked, Is.EqualTo(LoginMode.Accounts));
    }

    [Test]
    public void ProtocolOk_UnsafeActionsOff_ByDefault()
    {
        StartServer(hasPassword: false);
        var client = Connect("alice", AlicePassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.UnsafeAllowed, Is.False);
    }

    [Test]
    public void ProtocolOk_HostedGame_CarriesTheFlagAndStaysUnspecified()
    {
        StartServer(accounts: false, standalone: false, allowUnsafe: true);
        var client = Connect("carol", ServerPassword, stop: true);

        WaitFor(() => client.State is { UsernameOk: true }, "the username ok");
        Assert.That(client.State!.ModeAsked, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(client.State.UnsafeAllowed, Is.True);
    }

    [Test]
    public void AccountsOff_SetForm_IsT14_WhateverItHolds()
    {
        StartServer(accounts: false);
        var right = Connect("carol", LoginField.BuildSet(ServerPassword, BobPhrase, null));
        var wrong = Connect("dave", LoginField.BuildSet("wrong", BobPhrase, null));
        var withKey = Connect("erin", LoginField.BuildSet(ServerPassword, BobPhrase, DeviceKey.Create()));

        var refusal = WaitRefusal(right);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.NoPersonalPasswords));
        Assert.That(WaitRefusal(wrong), Is.EqualTo(refusal));
        Assert.That(WaitRefusal(withKey), Is.EqualTo(refusal));
        Assert.That(wrong.RefusalBytes, Is.EqualTo(right.RefusalBytes));
        Assert.That(withKey.RefusalBytes, Is.EqualTo(right.RefusalBytes));
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void AccountsOff_ChangeForm_IsT14()
    {
        StartServer(accounts: false);
        var client = Connect("carol", LoginField.BuildChange(ServerPassword, BobPhrase, null));
        var wrong = Connect("dave", LoginField.BuildChange("wrong", BobPhrase, null));

        var refusal = WaitRefusal(client);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.NoPersonalPasswords));
        Assert.That(WaitRefusal(wrong), Is.EqualTo(refusal));
        Assert.That(wrong.RefusalBytes, Is.EqualTo(client.RefusalBytes));
    }

    [Test]
    public void AccountsOff_OtherWrongFields_KeepBadGamePassword()
    {
        StartServer(accounts: false);
        var plain = Connect("carol", "wrong");
        var key = Connect("dave", KeyForm(DeviceKey.Create(), "wrong"));
        var notUnderstood = Connect("erin", "set\nonly-one-more-line");
        var empty = Connect("frank", "");

        Assert.Multiple(() =>
        {
            foreach (var client in new[] { plain, key, notUnderstood, empty })
            {
                var refusal = WaitRefusal(client);
                Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
                Assert.That(refusal.Text, Is.Null);
            }
        });
    }

    [Test]
    public void AccountsOff_T14_LeavesTheServerAsItWas()
    {
        StartServer(accounts: false);
        for (var i = 0; i < 8; i++)
            WaitRefusal(Connect("carol" + i, LoginField.BuildSet("wrong", BobPhrase, null)));

        var right = Connect("zed", ServerPassword, stop: true);
        WaitFor(() => right.State is { UsernameOk: true }, "a right login after eight T14 refusals");
        Assert.That(info, Has.None.Contains("#server"));
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void PacketWithoutAPassword_IsBadGamePassword()
    {
        StartServer();
        var client = Connect("alice", null);

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
    }

    [Test]
    public void NameWithATrailingLineFeed_IsRefusedWithAccountsOn()
    {
        StartServer();
        var client = Connect("Alice\n", AlicePassword);

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.UsernameChars));
    }
}
