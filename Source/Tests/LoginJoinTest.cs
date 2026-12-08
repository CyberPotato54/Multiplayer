using System.Collections.Concurrent;
using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// The login of protocol 5710 on a real LiteNet server (LoginTestClient), and its refusals of broken packets through
/// ServerPlayer.HandleReceive (LimitFixtures), where a test needs a packet no game sends.
[TestFixture]
[NonParallelizable]
public class LoginJoinTest
{
    private const string ServerPassword = "invite-password-123";
    private const string AlicePassword = "alice-password-1";

    private readonly List<Action> teardown = new();
    private TempDataDir dir = null!;
    private ConcurrentQueue<string> info = null!;
    private ConcurrentQueue<string> errors = null!;
    private Action<string>? oldRestrict;
    private MultiplayerServer server = null!;
    private int port;

    [SetUp]
    public void SetUp()
    {
        info = new ConcurrentQueue<string>();
        errors = new ConcurrentQueue<string>();
        ServerLog.info = info.Enqueue;
        ServerLog.error = errors.Enqueue;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var action in teardown) action();
        teardown.Clear();
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private IEnumerable<string> Lines => info.Concat(errors);

    private void StartServer(bool accounts = false, bool standalone = true, string? password = ServerPassword,
        bool bootstrap = false, Action<MultiplayerServer>? arrange = null)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test", direct = true, directAddress = "127.0.0.1:0", lan = false, autoJoinPoint = 0
        })
        {
            running = true,
            IsStandaloneServer = standalone,
            BootstrapMode = bootstrap
        };
        if (password != null) TestServers.SetServerPassword(server, password);
        server.worldData.savedGame = Array.Empty<byte>();
        server.StartInitData().SetResult(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([]), false, "1.0.0", [], [],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), []));

        if (accounts)
        {
            server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
            File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
            [
                new Account("alice", "Alice", TestLogin.Verifier(AlicePassword).Format(), "2026-11-01",
                    Created: "2026-11-01"),
                new Account("bob", "Bob", Created: "2026-11-01"),
            ]));
            var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
            registry.Logins.NewIterations = TestLogin.Iterations;
            Assert.That(registry.LoadAtStart(), Is.Null);
            server.accounts = registry;
        }

        arrange?.Invoke(server);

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

    private LoginNetListener Connect(LoginClientOptions options) => LoginTestClient.Connect(port, options, teardown);

    private LoginNetListener Connect(string name, string? password, LoginIntent intent = LoginIntent.Login,
        string? newPassword = null, bool stop = false) =>
        Connect(new LoginClientOptions(name, password, stop, intent, newPassword));

    private static void WaitFor(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 10000) Assert.Fail("Timeout waiting for " + what);
            Thread.Sleep(50);
        }
    }

    private static (MpDisconnectReason Reason, string? Text) WaitRefusal(LoginNetListener client)
    {
        WaitFor(() => client.Disconnected, "the refusal");
        var refusal = ClientLoginPolicy.ReadRefusal(client.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        return refusal!.Value;
    }

    private static void WaitJoined(LoginNetListener client)
    {
        WaitFor(() => client.State?.GotWorldData == true || client.Disconnected, "the world data");
        Assert.That(client.Disconnected, Is.False);
        Assert.That(client.State!.GotWorldData, Is.True);
    }

    private static int IndexOf(LoginNetListener client, Packets id) => Array.IndexOf(client.State!.Received, id);

    [Test]
    public void Accounts_OwnPassword_GetsTheResultBeforeUsernameOk()
    {
        StartServer(accounts: true);
        var client = Connect("alice", AlicePassword);

        WaitJoined(client);
        Assert.That(client.State!.Proved, Is.True);
        Assert.That(IndexOf(client, Packets.Server_LoginChallenge), Is.GreaterThan(IndexOf(client, Packets.Server_ProtocolOk)));
        Assert.That(IndexOf(client, Packets.Server_LoginResult), Is.GreaterThan(IndexOf(client, Packets.Server_LoginChallenge)));
        Assert.That(IndexOf(client, Packets.Server_UsernameOk), Is.GreaterThan(IndexOf(client, Packets.Server_LoginResult)));
        Assert.That(Lines, Does.Contain("Login: alice (verified)."));
        Assert.That(server.OffThreadCalls, Is.Zero);
    }

    [Test]
    public void Accounts_WrongPassword_GetsNoResult()
    {
        StartServer(accounts: true);
        var client = Connect("alice", "wrong-password-1");

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(client.State!.Received, Does.Not.Contain(Packets.Server_LoginResult));
        Assert.That(client.State.Proved, Is.False);
    }

    [Test]
    public void Accounts_SetUpThenLogIn()
    {
        StartServer(accounts: true);
        var first = Connect("Bob", ServerPassword, LoginIntent.SetPassword, "bob has a phrase");
        WaitJoined(first);
        Assert.That(first.State!.Proved, Is.True);
        Assert.That(Lines, Does.Contain("Bob set a password."));

        var second = Connect("bob", "bob has a phrase");
        WaitJoined(second);
        Assert.That(second.State!.Proved, Is.True);
    }

    [Test]
    public void Shared_CorrectAndWrong()
    {
        StartServer();
        var right = Connect("carol", ServerPassword);
        WaitJoined(right);
        Assert.That(right.State!.Proved, Is.True);
        Assert.That(IndexOf(right, Packets.Server_UsernameOk), Is.GreaterThan(IndexOf(right, Packets.Server_LoginResult)));

        var wrong = Connect("dave", "not the password");
        var refusal = WaitRefusal(wrong);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(refusal.Text, Is.Null);
        Assert.That(wrong.State!.Received, Does.Contain(Packets.Server_LoginChallenge));
        Assert.That(wrong.State.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }

    [TestCase(LoginIntent.SetPassword)]
    [TestCase(LoginIntent.ChangePassword)]
    public void Shared_SetIntent_GetsNoPersonalPasswordsWithoutAChallenge(LoginIntent intent)
    {
        StartServer();
        var client = Connect("carol", ServerPassword, intent, "carol has a phrase");

        var refusal = WaitRefusal(client);
        Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(refusal.Text, Is.EqualTo(AccountTexts.NoPersonalPasswords));
        Assert.That(client.State!.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
    }

    [Test]
    public void Hosted_CorrectWrongAndThirtyWrongInARow()
    {
        StartServer(standalone: false);
        var right = Connect("carol", ServerPassword, stop: true);
        WaitFor(() => right.State is { UsernameOk: true }, "the hosted login");
        Assert.That(right.State!.Proved, Is.True);
        Assert.That(right.State.ModeAsked, Is.EqualTo(LoginMode.Unspecified));

        // A hosted game has no limiter: every wrong password is checked and refused, and the right one still passes.
        for (var i = 0; i < 31; i++)
        {
            var wrong = Connect("dave", "not the password");
            Assert.That(WaitRefusal(wrong).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword), $"attempt {i}");
        }

        var again = Connect("erin", ServerPassword, stop: true);
        WaitFor(() => again.State is { UsernameOk: true } || again.Disconnected, "the login after the wrong ones");
        Assert.That(again.Disconnected, Is.False);
        Assert.That(Lines, Has.None.Contains("over budget"));
    }

    [Test]
    public void Protocol5709_IsRefusedBeforeAName()
    {
        StartServer(accounts: true);
        var client = Connect(new LoginClientOptions("alice", AlicePassword, Protocol: 5709));

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.Protocol));
        Assert.That(client.State!.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
        Assert.That(Lines.Any(l => l.Contains("client protocol 5709, this server uses 5712")), Is.True);
    }

    [Test]
    public void NoPasswordServer_StillTakesClientUsername()
    {
        StartServer(password: null);
        var client = Connect("carol", null);

        WaitJoined(client);
        Assert.That(client.State!.HasPasswordAsked, Is.False);
        Assert.That(client.State.ModeAsked, Is.EqualTo(LoginMode.None));
        Assert.That(client.State.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
        Assert.That(client.State.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }

    // P16: a server with only passwordVerifier has an empty password key. No login compares the typed password to it.
    [TestCase("")]
    [TestCase(null)]
    public void VerifierOnlyServer_RefusesAnEmptyPassword(string? typed)
    {
        StartServer(arrange: s =>
        {
            TestServers.SetServerPassword(s, ServerPassword);
            s.settings.password = "";
        });
        var empty = Connect("carol", typed);
        Assert.That(WaitRefusal(empty).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));

        var right = Connect("dave", ServerPassword);
        WaitJoined(right);
    }

    // P16: fail closed. With accounts off, hasPassword with neither password nor passwordVerifier refuses every login
    // with its own text, before any challenge (fix wave item 1).
    [TestCase("shared")]
    [TestCase("hosted")]
    public void AccountsOff_HasPasswordWithoutAKey_RefusesEveryLogin(string kind)
    {
        StartServer(standalone: kind != "hosted", arrange: s =>
        {
            s.settings.password = "";
            s.serverVerifier = null;
        });
        foreach (var password in new[] { ServerPassword, "", null })
        {
            var client = Connect("alice", password);
            var refusal = WaitRefusal(client);
            Assert.That(refusal.Reason, Is.EqualTo(MpDisconnectReason.GenericKeyed), password);
            Assert.That(refusal.Text, Is.EqualTo(ServerPasswordSetting.NoPasswordSetRefusal), password);
            Assert.That(client.State!.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
            Assert.That(client.State.Received, Does.Not.Contain(Packets.Server_LoginResult));
        }
    }

    // Fix wave item 1: with accounts on, hasPassword with neither key means no server password, as in v0.1.0. An own
    // password logs in through the account proof, and the game still requires the server's proof.
    [Test]
    public void AccountsOn_HasPasswordWithoutAKey_OwnPasswordLogsInProved()
    {
        StartServer(accounts: true, password: null, arrange: s => s.settings.hasPassword = true);
        var client = Connect("alice", AlicePassword);

        WaitJoined(client);
        Assert.That(client.State!.HasPasswordAsked, Is.True);
        Assert.That(client.State.ModeAsked, Is.EqualTo(LoginMode.Accounts));
        Assert.That(client.State.Proved, Is.True);
        Assert.That(IndexOf(client, Packets.Server_UsernameOk), Is.GreaterThan(IndexOf(client, Packets.Server_LoginResult)));

        var wrong = Connect("alice", "wrong-password-1");
        Assert.That(WaitRefusal(wrong).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(wrong.State!.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }

    // Fix wave item 1: the same server refuses a set-up, which needs the server set. The challenge carries none, and a
    // proof without a server proof is a wrong password; no password is stored.
    [Test]
    public void AccountsOn_HasPasswordWithoutAKey_RefusesASetUp()
    {
        var limits = LimitFixtures.Started();
        limits.settings.hasPassword = true;
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize([new Account("bob", "Bob", Created: "2026-11-01")]));
        var registry = new AccountRegistry(limits, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        limits.accounts = registry;
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());

        LimitFixtures.Send(player, new ClientLoginStartPacket("Bob", new byte[Scram.NonceBytes], LoginIntent.SetPassword));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));
        LimitFixtures.Send(player, new ClientLoginProofPacket
        {
            serverProof = new byte[Scram.KeyBytes], newVerifier = new byte[Scram.VerifierBytes]
        });

        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginResult), Is.Zero);
        Assert.That(registry.Find("bob")!.Hash, Is.Null);
    }

    // Packets no game sends, through ServerPlayer.HandleReceive.

    [Test]
    public void ASecondLoginStart_ClosesTheConnection()
    {
        var limits = LimitFixtures.Started(password: ServerPassword);
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());
        var start = new ClientLoginStartPacket("carol", new byte[Scram.NonceBytes], LoginIntent.Login);
        LimitFixtures.Send(player, start);
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));

        LimitFixtures.Send(player, start);

        Assert.That(player.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(23)]
    [TestCase(16)]
    public void AClientNonceOfAnotherLength_IsClosedWithoutAChallenge(int length)
    {
        var limits = LimitFixtures.Started(password: ServerPassword);
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());
        LimitFixtures.Send(player, new ClientLoginStartPacket("carol", new byte[length], LoginIntent.Login));

        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(MpDisconnectReason.Generic));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.Zero);
    }

    [Test]
    public void ABrokenProof_LogsNoPacketBytes()
    {
        var lines = new List<string>();
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;
        var limits = LimitFixtures.Started(password: ServerPassword);
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());
        LimitFixtures.Send(player, new ClientLoginStartPacket("carol", new byte[Scram.NonceBytes], LoginIntent.Login));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));

        // accountProof declares 32 bytes and holds 5.
        byte[] payload = [32, 0, 0, 0, 0xA1, 0xB2, 0xC3, 0xD4, 0xE5];
        LimitFixtures.Send(player, Packets.Client_LoginProof, payload);

        Assert.That(player.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        // The proof fails in the awaited packet's bind, whose line names the packet and the reader's length message.
        Assert.That(lines, Has.Some.StartsWith("Failed to bind packet Client_LoginProof"));
        Assert.That(lines, Has.None.Contains("bytes:"));
        Assert.That(lines, Has.None.Contains("a1b2c3d4e5").IgnoreCase);
        Assert.That(lines, Has.None.Contains(Convert.ToHexString(payload)).IgnoreCase);
    }

    // P7: a handler that throws on a login packet gives a failure that names the id and the length, never the bytes.
    [TestCase(Packets.Client_LoginStart)]
    [TestCase(Packets.Server_LoginChallenge)]
    [TestCase(Packets.Client_LoginProof)]
    [TestCase(Packets.Server_LoginResult)]
    public void AHandlerFailure_OnALoginPacket_NamesTheIdAndTheLengthOnly(Packets id)
    {
        var conn = new RecordingConnection("carol");
        byte[] payload = [0xA1, 0xB2, 0xC3, 0xD4, 0xE5];
        var handler = new PacketHandlerInfo((_, _) => throw new InvalidOperationException("handler failed"), false);

        var e = Assert.Throws<PacketReadException>(() => conn.ExecuteMessageHandler(handler, id, new ByteReader(payload)))!;

        Assert.That(e.Message, Is.EqualTo($"Exception handling packet {id} in state {conn.State} (5 bytes)"));
        Assert.That(e.ToString(), Does.Not.Contain("a1b2c3d4e5").IgnoreCase);
    }

    // Fix wave item 2: the open bootstrap's settings upload carries the server password's verifier, so a handler that
    // throws on it names the id and the length only, as for the login packets.
    [Test]
    public void AHandlerFailure_OnTheBootstrapSettings_NamesTheIdAndTheLengthOnly()
    {
        var conn = new RecordingConnection("carol");
        byte[] payload = [0xA1, 0xB2, 0xC3, 0xD4, 0xE5];
        var handler = new PacketHandlerInfo((_, _) => throw new InvalidOperationException("handler failed"), false);

        var e = Assert.Throws<PacketReadException>(() =>
            conn.ExecuteMessageHandler(handler, Packets.Client_BootstrapSettings, new ByteReader(payload)))!;

        Assert.That(e.Message,
            Is.EqualTo($"Exception handling packet {Packets.Client_BootstrapSettings} in state {conn.State} (5 bytes)"));
        Assert.That(e.ToString(), Does.Not.Contain("a1b2c3d4e5").IgnoreCase);
    }

    [Test]
    public void AHandlerFailure_OnAnotherPacket_StillShowsItsFirstBytes()
    {
        var conn = new RecordingConnection("carol");
        byte[] payload = [0xA1, 0xB2, 0xC3, 0xD4, 0xE5];
        var handler = new PacketHandlerInfo((_, _) => throw new InvalidOperationException("handler failed"), false);

        var e = Assert.Throws<PacketReadException>(() =>
            conn.ExecuteMessageHandler(handler, Packets.Client_JoinData, new ByteReader(payload)))!;

        Assert.That(e.Message, Does.EndWith("(first 5/5 bytes: a1b2c3d4e5)"));
    }

    // Review fix 1: the login path is chosen at Client_Protocol. A reload that adds a password or turns accounts on
    // before Client_Username refuses the bare name. The test applies what such a reload sets.
    [TestCase("password")]
    [TestCase("accounts")]
    public void AReloadThatAddsAPassword_AfterProtocolOk_RefusesTheBareName(string kind)
    {
        var limits = LimitFixtures.Started();
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());

        if (kind == "password") TestServers.SetServerPassword(limits, ServerPassword);
        else limits.accounts = new AccountRegistry(limits, dir.Path, TestServers.TestSecret);
        LimitFixtures.Send(player, new ClientUsernamePacket("carol"));

        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(player.conn.username, Is.Null);
        Assert.That(player.Identity, Is.Null);
    }

    // Review fixes 2 and fix round 2: on the shared path the checks that depend on the typed name alone come before the
    // challenge, so a refused name gets today's refusal and neither a challenge nor a result.
    [TestCase("ab", MpDisconnectReason.UsernameLength)]
    [TestCase("abcdefghijklmnop", MpDisconnectReason.UsernameLength)]
    [TestCase("bad-name", MpDisconnectReason.UsernameChars)]
    public void Shared_ABadName_GetsTodaysRefusal_AndNoChallengeOrResult(string name, MpDisconnectReason reason)
    {
        var limits = LimitFixtures.Started(password: ServerPassword);
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());

        LimitFixtures.Send(player, new ClientLoginStartPacket(name, new byte[Scram.NonceBytes], LoginIntent.Login));

        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(reason));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.Zero);
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginResult), Is.Zero);
    }

    // Fix round 2: whether a name is online is not told before a correct proof. A wrong proof for an online name gets
    // the same answer as for an offline one.
    [TestCase("carol")]
    [TestCase("dave")]
    public void Shared_AWrongProof_GetsBadGamePassword_WhetherTheNameIsOnlineOrNot(string name)
    {
        var limits = LimitFixtures.Started(password: ServerPassword);
        LimitFixtures.Playing(limits, "carol");
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());

        LimitFixtures.LogIn(player, name, "not the password");

        // BadGamePassword carries no text, so neither "already online" nor anything else about the name goes out.
        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginResult), Is.Zero);
    }

    [Test]
    public void Shared_ACorrectProofForAnOnlineName_GetsAlreadyOnline_AndNoResult()
    {
        var limits = LimitFixtures.Started(password: ServerPassword);
        LimitFixtures.Playing(limits, "carol");
        var player = LimitFixtures.Connect(limits);
        LimitFixtures.Send(player, ClientProtocolPacket.Current());

        LimitFixtures.LogIn(player, "carol", ServerPassword);

        Assert.That(LimitFixtures.Conn(player).CloseReason, Is.EqualTo(MpDisconnectReason.UsernameAlreadyOnline));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginChallenge), Is.EqualTo(1));
        Assert.That(LimitFixtures.Received(player, Packets.Server_LoginResult), Is.Zero);
        Assert.That(player.conn.username, Is.Null);
    }

    [Test]
    public void Hosted_AnOnlineName_IsToldOnlyAfterACorrectProof()
    {
        StartServer(standalone: false);
        var first = Connect("carol", ServerPassword, stop: true);
        WaitFor(() => first.State is { UsernameOk: true }, "the first login");

        var wrong = Connect("carol", "not the password");
        Assert.That(WaitRefusal(wrong).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));

        var right = Connect("carol", ServerPassword);
        Assert.That(WaitRefusal(right).Reason, Is.EqualTo(MpDisconnectReason.UsernameAlreadyOnline));
        Assert.That(right.State!.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }

    [Test]
    public void Hosted_ABadName_GetsTodaysRefusal_AndNoChallenge()
    {
        StartServer(standalone: false);
        var client = Connect("bad-name", ServerPassword);

        Assert.That(WaitRefusal(client).Reason, Is.EqualTo(MpDisconnectReason.UsernameChars));
        Assert.That(client.State!.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
        Assert.That(client.State.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }
}
