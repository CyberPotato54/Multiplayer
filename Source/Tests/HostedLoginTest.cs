using System.Collections.Concurrent;
using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// A game hosted from the game, set up as HostUtil.PrepareLocalServer does it: a new login secret for the session and
/// the verifier of the host's password. Friends join on a real LiteNet connection with the test client, as the game
/// password window does. LoginJoinTest covers the hosted refusals and the absence of a limiter.
[TestFixture]
[NonParallelizable]
public class HostedLoginTest
{
    private const string HostPassword = "made-up host phrase";
    private const int Iterations = 50000;

    private readonly List<Action> teardown = new();
    private ConcurrentQueue<string> lines = null!;
    private MultiplayerServer server = null!;
    private int port;

    [SetUp]
    public void SetUp()
    {
        lines = new ConcurrentQueue<string>();
        ServerLog.info = lines.Enqueue;
        ServerLog.error = lines.Enqueue;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var action in teardown) action();
        teardown.Clear();
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Host(bool hasPassword, bool throughTheHostStart = false)
    {
        server = TestServers.Hosted("host");
        var settings = server.settings;
        settings.direct = true;
        settings.directAddress = "127.0.0.1:0";
        settings.autoJoinPoint = 0;
        settings.hasPassword = hasPassword;
        settings.password = hasPassword ? HostPassword : "";
        server.running = true;

        if (throughTheHostStart)
            server.serverVerifier = ServerPasswordSetting.ResolveForHostedGame(server, Pbkdf2Hasher.Instance, Iterations).Result;
        else
            server.serverVerifier = ServerPasswordSetting.Resolve(settings, LoginSecret.CreateRandom(), Pbkdf2Hasher.Instance,
                Iterations);

        server.worldData.savedGame = Array.Empty<byte>();
        server.StartInitData().SetResult(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([]), false, "1.0.0", [], [],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), []));

        Assert.That(settings.TryParseEndpoints(out var endpoints), Is.Null);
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

    private LoginNetListener Connect(string name, string? password) =>
        LoginTestClient.Connect(port, new LoginClientOptions(name, password, StopAfterUsernameOk: true), teardown);

    private static void WaitFor(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 10000) Assert.Fail("Timeout waiting for " + what);
            Thread.Sleep(50);
        }
    }

    private static void WaitUsernameOk(LoginNetListener client)
    {
        WaitFor(() => client.State is { UsernameOk: true } || client.Disconnected, "the hosted login");
        Assert.That(client.Disconnected, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HostedGame_TheRightPasswordJoins(bool throughTheHostStart)
    {
        Host(hasPassword: true, throughTheHostStart);
        var friend = Connect("carol", HostPassword);

        WaitUsernameOk(friend);
        var state = friend.State!;
        Assert.That(state.HasPasswordAsked, Is.True);
        Assert.That(state.ModeAsked, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(state.Proved, Is.True);
        var received = state.Received;
        Assert.That(Array.IndexOf(received, Packets.Server_LoginResult),
            Is.GreaterThan(Array.IndexOf(received, Packets.Server_LoginChallenge)));
        Assert.That(Array.IndexOf(received, Packets.Server_UsernameOk),
            Is.GreaterThan(Array.IndexOf(received, Packets.Server_LoginResult)));
        Assert.That(lines, Has.None.Contains(HostPassword));
    }

    [Test]
    public void HostedGame_AWrongPasswordGetsBadGamePassword()
    {
        Host(hasPassword: true);
        var friend = Connect("dave", "not the host phrase");

        WaitFor(() => friend.Disconnected, "the refusal");
        var refusal = ClientLoginPolicy.ReadRefusal(friend.RefusalBytes);
        Assert.That(refusal?.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(friend.State!.Received, Does.Contain(Packets.Server_LoginChallenge));
        Assert.That(friend.State.Received, Does.Not.Contain(Packets.Server_LoginResult));
        Assert.That(friend.State.Proved, Is.False);
    }

    [Test]
    public void HostedGame_WithoutAPassword_TakesClientUsername()
    {
        Host(hasPassword: false);
        Assert.That(server.serverVerifier, Is.Null);
        var friend = Connect("erin", null);

        WaitUsernameOk(friend);
        var state = friend.State!;
        Assert.That(state.HasPasswordAsked, Is.False);
        Assert.That(state.ModeAsked, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(state.Received, Does.Not.Contain(Packets.Server_LoginChallenge));
        Assert.That(state.Received, Does.Not.Contain(Packets.Server_LoginResult));
    }
}

// The client cannot be referenced from this project, so these tests read its source: the hosting start and the
// bootstrap configurator call the Common code the tests above and ServerPasswordSettingTest cover.
[TestFixture]
public class HostAndBootstrapWiringTest
{
    private const string HostUtil = "Networking/HostUtil.cs";
    private const string SettingsUi = "Windows/BootstrapConfiguratorWindow.SettingsUi.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string[] Statements(string file, string type, string method) =>
        ClientSource.Method(file, type, method).Body!.Statements.Select(s => Squash(s.ToString())).ToArray();

    [Test]
    public void TheHostingStart_SetsTheVerifierBeforeTheServerThreadStarts()
    {
        var prepare = Squash(ClientSource.Method(HostUtil, "HostUtil", "PrepareLocalServer").ToString());
        Assert.That(prepare,
            Does.Contain(Squash("ServerPasswordSetting.ResolveForHostedGame(localServer, Pbkdf2Hasher.Instance)")));

        var host = Statements(HostUtil, "HostUtil", "HostServer");
        var prepared = Array.IndexOf(host, Squash("var serverVerifier = PrepareLocalServer(settings, fromReplay);"));
        var taken = Array.IndexOf(host,
            Squash("Multiplayer.LocalServer.serverVerifier = serverVerifier.GetAwaiter().GetResult();"));
        var started = Array.IndexOf(host, Squash("StartLocalServer();"));
        Assert.That(prepared, Is.GreaterThanOrEqualTo(0));
        Assert.That(taken, Is.GreaterThan(prepared));
        Assert.That(started, Is.EqualTo(taken + 1));
    }

    [Test]
    public void TheBootstrapUpload_MakesTheVerifierOnAWorker_AndSendsOnlyTheCopy()
    {
        var start = ClientSource.Method(SettingsUi, "BootstrapConfiguratorWindow", "StartUploadSettingsToml");
        var calls = ClientSource.Calls(start);
        Assert.That(calls, Does.Contain("System.Threading.Tasks.Task.Run"));
        Assert.That(calls, Does.Contain("ServerPasswordSetting.UploadCopy"));
        Assert.That(calls, Does.Contain("OnMainThread.Enqueue"));
        Assert.That(calls, Has.None.Contains("Send"));
        var worker = start.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "System.Threading.Tasks.Task.Run");
        Assert.That(ClientSource.Calls(worker), Does.Contain("ServerPasswordSetting.UploadCopy"));

        var finish = Squash(ClientSource.Method(SettingsUi, "BootstrapConfiguratorWindow", "FinishUploadSettingsToml")
            .ToString());
        Assert.That(finish, Does.Contain(Squash("connection.Send(new ClientBootstrapSettingsPacket(upload));")));
        Assert.That(finish, Does.Contain(Squash("Messages.Message(refusal, MessageTypeDefOf.RejectInput, false);")));

        // No other place of the client uploads settings.
        var clientDir = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File(SettingsUi)))!;
        var uploads = Directory.GetFiles(clientDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("new ClientBootstrapSettingsPacket("))
            .Select(Path.GetFileName)
            .ToList();
        Assert.That(uploads, Is.EqualTo(new[] { "BootstrapConfiguratorWindow.SettingsUi.cs" }));
    }

    [Test]
    public void ThePreview_ShowsNeitherThePasswordNorAVerifier()
    {
        var preview = Squash(ClientSource.Method(SettingsUi, "BootstrapConfiguratorWindow", "GenerateToml").ToString());

        Assert.That(preview, Does.Contain(Squash("preview.password = \"\";")));
        Assert.That(preview, Does.Contain(Squash("preview.passwordVerifier = \"\";")));
        Assert.That(preview, Does.Contain(Squash("TomlSettings.Serialize(preview)")));
    }
}
