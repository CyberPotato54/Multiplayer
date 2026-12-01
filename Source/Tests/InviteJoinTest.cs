using System.Collections.Concurrent;
using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// An invite code through the real join path of a LiteNet server (Q7), with and without a server password.
[TestFixture]
[NonParallelizable]
public class InviteJoinTest
{
    private const string ServerPassword = "invite-password-123";
    private const string Phrase = "bob has a phrase";

    private readonly List<Action> teardown = new();
    private TempDataDir dir = null!;
    private ConcurrentQueue<string> info = null!;
    private ConcurrentQueue<string> errors = null!;
    private Action<string>? oldRestrict;
    private MultiplayerServer server = null!;
    private AccountRegistry registry = null!;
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

    private void StartServer(string? password)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test", direct = true, directAddress = "127.0.0.1:0", lan = false, autoJoinPoint = 0
        })
        {
            running = true,
            IsStandaloneServer = true
        };
        if (password != null) TestServers.SetServerPassword(server, password);
        server.worldData.savedGame = Array.Empty<byte>();
        server.StartInitData().SetResult(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([]), false, "1.0.0", [], [],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), []));

        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize([new Account("bob", "Bob", Created: "2026-11-01")]));
        registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        registry.Logins.NewIterations = TestLogin.Iterations;
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;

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

    private LoginNetListener Connect(string name, string password, LoginIntent intent = LoginIntent.Login,
        string? newPassword = null) =>
        LoginTestClient.Connect(port, new LoginClientOptions(name, password, false, intent, newPassword), teardown);

    private static void WaitFor(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 10000) Assert.Fail("Timeout waiting for " + what);
            Thread.Sleep(50);
        }
    }

    private static void WaitJoined(LoginNetListener client)
    {
        WaitFor(() => client.State?.GotWorldData == true || client.Disconnected, "the world data");
        Assert.That(client.Disconnected, Is.False);
        Assert.That(client.State!.Proved, Is.True);
    }

    private static (MpDisconnectReason Reason, string? Text) WaitRefusal(LoginNetListener client)
    {
        WaitFor(() => client.Disconnected, "the refusal");
        var refusal = ClientLoginPolicy.ReadRefusal(client.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        return refusal!.Value;
    }

    [TestCase(ServerPassword)]
    [TestCase(null)]
    public void TheFriendEnrolsOnceWithTheCode_WithAndWithoutAServerPassword(string? serverPassword)
    {
        StartServer(serverPassword);
        Assert.That(registry.Invites.Create("bob", "Bob", 24, "test", out var code, out _), Is.EqualTo(InviteStatus.Created));

        var first = Connect("Bob", code, LoginIntent.SetPassword, Phrase);
        WaitJoined(first);
        Assert.That(registry.Find("bob")!.Hash, Is.Not.Null);
        Assert.That(registry.Find("bob")!.Admin, Is.False);
        Assert.That(registry.Invites.FindLive("bob"), Is.Null);
        Assert.That(info, Does.Contain("Bob set a password."));

        var second = Connect("bob", Phrase);
        WaitJoined(second);

        var again = Connect("bob", code, LoginIntent.SetPassword, "another phrase 12");
        var hash = registry.Find("bob")!.Hash;
        if (serverPassword == null)
        {
            // Without a server password the challenge has no server set once the invite is used, so the game has
            // nothing to prove against and the connection ends without a text.
            WaitFor(() => again.Disconnected, "the end of the connection");
            Assert.That(again.State!.Proved, Is.False);
        }
        else
        {
            Assert.That(WaitRefusal(again).Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        }

        Assert.That(registry.Find("bob")!.Hash, Is.EqualTo(hash));

        foreach (var line in info.Concat(errors))
            Assert.That(line, Does.Not.Contain(code));
    }
}
