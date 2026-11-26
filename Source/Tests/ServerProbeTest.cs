using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common;
using ServerProbe;

namespace Tests;

// Design-ops 5.4 step 3: the watchdog checks that the server answers on its public address as a friend's game
// would reach it. The probe sends the protocol packet and stops at the server's protocol answer.
[TestFixture]
[NonParallelizable]
public class ServerProbeTest
{
    private readonly List<Action> teardown = new();
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private int port;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var action in teardown) action();
        teardown.Clear();
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void StartServer(bool standalone = true, bool withWorld = true)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test", direct = true, directAddress = "127.0.0.1:0", lan = false, autoJoinPoint = 0
        })
        {
            running = true,
            IsStandaloneServer = standalone
        };
        // Without a world the server is not fully started, and OnPreConnect refuses every connection (ServerStarting).
        if (withWorld) server.worldData.savedGame = Array.Empty<byte>();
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

    private static int FreeUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    }

    [Test]
    public void AServerThatSpeaksTheProtocolAnswers()
    {
        StartServer();
        Assert.That(ProbeClient.Run("127.0.0.1", port, TimeSpan.FromSeconds(10)), Is.EqualTo(ProbeResult.Answered));
    }

    [Test]
    public void AHostedGameAnswersToo()
    {
        StartServer(standalone: false);
        Assert.That(ProbeClient.Run("127.0.0.1", port, TimeSpan.FromSeconds(10)), Is.EqualTo(ProbeResult.Answered));
    }

    [Test]
    public void TheProbeLeavesNoPlayerBehind()
    {
        StartServer();
        Assert.That(ProbeClient.Run("127.0.0.1", port, TimeSpan.FromSeconds(10)), Is.EqualTo(ProbeResult.Answered));
        var watch = Stopwatch.StartNew();
        while (server.playerManager.Players.Count > 0 && watch.ElapsedMilliseconds < 3000)
            Thread.Sleep(50);
        Assert.That(server.playerManager.Players, Is.Empty);
    }

    // A server that refuses the connection request with its own reason (ServerStarting here; ServerFull and Throttled
    // take the same path) answered: the tunnel works. MpServerNetListener.OnConnectionRequest used to throw while it
    // built that refusal (the packet's data was null), so the refused peer heard nothing and timed out.
    [Test]
    public void ARefusalAtTheConnectionRequestIsAnAnswer()
    {
        StartServer(withWorld: false);
        Assert.That(server.FullyStarted, Is.False);
        var watch = Stopwatch.StartNew();
        Assert.That(ProbeClient.Run("127.0.0.1", port, TimeSpan.FromSeconds(10)), Is.EqualTo(ProbeResult.Answered));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
    }

    // A bare LiteNetLib server, so a test decides what the peer sees: the reply to the connection request, and what
    // the server sends after it accepted.
    private int StartStub(Action<ConnectionRequest> onRequest, Action<NetPeer>? onConnected = null)
    {
        var listener = new EventBasedNetListener();
        listener.ConnectionRequestEvent += request => onRequest(request);
        if (onConnected != null) listener.PeerConnectedEvent += peer => onConnected(peer);
        var stub = new NetManager(listener);
        Assert.That(stub.Start(0), Is.True);
        var running = true;
        var thread = new Thread(() =>
        {
            while (running)
            {
                stub.PollEvents();
                Thread.Sleep(5);
            }
        }) { IsBackground = true };
        thread.Start();
        teardown.Add(() =>
        {
            running = false;
            thread.Join(TimeSpan.FromSeconds(2));
            stub.Stop();
        });
        return stub.LocalPort;
    }

    // A refusal at the connection request that carries the server's reason is an answer, and one without a reason is
    // not: the data is what tells a server from a dead path.
    [Test]
    public void ARefusalWithItsReasonIsAnAnswerAndOneWithoutIsNot()
    {
        var withReason = StartStub(request => request.Reject(new byte[] { 7, 1, 2 }));
        Assert.That(ProbeClient.Run("127.0.0.1", withReason, TimeSpan.FromSeconds(10)),
            Is.EqualTo(ProbeResult.Answered));
        var without = StartStub(request => request.RejectForce());
        Assert.That(ProbeClient.Run("127.0.0.1", without, TimeSpan.FromSeconds(3)), Is.EqualTo(ProbeResult.NoAnswer));
    }

    // A server that accepts and then sends some other packet than Server_ProtocolOk has not answered the handshake.
    [Test]
    public void AnotherPacketThanTheProtocolAnswerIsNoAnswer()
    {
        var other = (byte)(((byte)Packets.Server_ProtocolOk + 1) & 0x3F);
        var stubPort = StartStub(request => request.Accept(),
            peer => peer.Send(new[] { other, (byte)1 }, DeliveryMethod.ReliableOrdered));
        var watch = Stopwatch.StartNew();
        Assert.That(ProbeClient.Run("127.0.0.1", stubPort, TimeSpan.FromSeconds(2)), Is.EqualTo(ProbeResult.NoAnswer));
        Assert.That(watch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1.5)));
    }

    [Test]
    public void AClosedPortIsNoAnswerAndEndsBeforeTheDeadline()
    {
        var watch = Stopwatch.StartNew();
        Assert.That(ProbeClient.Run("127.0.0.1", FreeUdpPort(), TimeSpan.FromSeconds(4)),
            Is.EqualTo(ProbeResult.NoAnswer));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
    }

    [Test]
    public void ASocketThatNeverAnswersIsNoAnswerAtTheDeadline()
    {
        using var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var silentPort = ((IPEndPoint)silent.Client.LocalEndPoint!).Port;
        var watch = Stopwatch.StartNew();
        Assert.That(ProbeClient.Run("127.0.0.1", silentPort, TimeSpan.FromSeconds(2)),
            Is.EqualTo(ProbeResult.NoAnswer));
        Assert.That(watch.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1.5)));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
    }

    [Test]
    public void AnAddressThatDoesNotResolveIsNoAnswer()
    {
        Assert.That(ProbeClient.Run("no-such-host.invalid", 25565, TimeSpan.FromSeconds(3)),
            Is.EqualTo(ProbeResult.NoAnswer));
    }

    [Test]
    public void TheExitCodeIs0ForAnAnswerAnd1ForNone()
    {
        StartServer();
        Assert.That(Program.Main(["127.0.0.1", port.ToString(), "10"]), Is.EqualTo(0));
        Assert.That(Program.Main(["127.0.0.1", FreeUdpPort().ToString(), "3"]), Is.EqualTo(1));
    }

    private static IEnumerable<string[]> WrongCommandLines()
    {
        yield return [];
        yield return ["127.0.0.1"];
        yield return ["127.0.0.1", "notaport"];
        yield return ["127.0.0.1", "0"];
        yield return ["127.0.0.1", "70000"];
        yield return ["127.0.0.1", "25565", "0"];
        yield return ["127.0.0.1", "25565", "10", "extra"];
    }

    [TestCaseSource(nameof(WrongCommandLines))]
    public void AWrongCommandLineExits2(string[] args)
    {
        Assert.That(Program.Main(args), Is.EqualTo(2));
    }
}
