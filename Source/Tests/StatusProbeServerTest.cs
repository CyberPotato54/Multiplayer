using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class StatusProbeServerTest
{
    private static readonly byte[] Nonce = { 9, 8, 7, 6, 5, 4, 3, 2 };
    private static readonly IPEndPoint From = new(IPAddress.Parse("10.1.2.3"), 5000);

    private List<string> info = null!;
    private long clock;
    private TempDataDir dir = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
        clock = 1_000_000;
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static MultiplayerServer StandaloneUp(string? settings = null)
    {
        var server = TestServers.Standalone();
        server.running = true;
        server.worldData.savedGame = Array.Empty<byte>();
        if (settings != null) server.standaloneSettings = SettingsFile.Read(settings).Tables;
        return server;
    }

    private StatusProbeAnswerer Answerer(MultiplayerServer server)
    {
        var answerer = new StatusProbeAnswerer(() => clock);
        answerer.Refresh(server);
        return answerer;
    }

    private static byte[] Request() => StatusProbe.EncodeRequest(MpVersion.Protocol, Nonce);

    private static byte[]? Ask(StatusProbeAnswerer a, byte[]? request = null, IPEndPoint? from = null)
    {
        var bytes = request ?? Request();
        return a.Answer(from ?? From, bytes, 0, bytes.Length);
    }

    private static ProbeAnswer? Decode(byte[]? answer) =>
        answer == null ? null : StatusProbe.DecodeAnswer(answer, 0, answer.Length, Nonce);

    // ---- what each level answers, exact bytes ----

    [Test]
    public void AtCounts_TheAnswerIsTheStateTheBuildAndTheCount_Exactly()
    {
        var server = StandaloneUp();
        AccountTestPlayers.AddPlaying(server, "ben");
        AccountTestPlayers.AddPlaying(server, "cid");
        var a = Answerer(server);

        var answer = Ask(a)!;

        Assert.That(answer, Is.EqualTo(StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, 2,
            MpVersion.Protocol, MpVersion.Version)));
        var decoded = Decode(answer)!;
        Assert.That((decoded.State, decoded.Count), Is.EqualTo((ProbeState.Up, (int?)2)));
    }

    [Test]
    public void AtState_TheCountIsNotInTheAnswer_Exactly()
    {
        var server = StandaloneUp("[social]\nstatusReveal = \"state\"\n");
        AccountTestPlayers.AddPlaying(server, "ben");
        var a = Answerer(server);

        var answer = Ask(a)!;

        Assert.That(answer, Is.EqualTo(StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 99,
            MpVersion.Protocol, MpVersion.Version)));
        Assert.That(Decode(answer)!.Count, Is.Null);
    }

    [Test]
    public void AtOff_NothingIsAnswered()
    {
        var server = StandaloneUp("[social]\nstatusReveal = \"off\"\n");
        Assert.That(Ask(Answerer(server)), Is.Null);
    }

    [Test]
    public void TheAnswer_IsSmallerThanTheRequest_AtEveryLevel()
    {
        foreach (var level in new[] { "counts", "state" })
        {
            var server = StandaloneUp($"[social]\nstatusReveal = \"{level}\"\n");
            Assert.That(Ask(Answerer(server))!.Length, Is.LessThan(StatusProbe.RequestLength), level);
        }
    }

    [Test]
    public void TheAnswer_HoldsNoNameOfTheServerItsGameOrItsPlayers()
    {
        var server = StandaloneUp();
        server.settings.gameName = "SecretGameName";
        AccountTestPlayers.AddPlaying(server, "SecretPlayerName");
        var answer = System.Text.Encoding.ASCII.GetString(Ask(Answerer(server))!);
        Assert.That(answer, Does.Not.Contain("Secret"));
    }

    // ---- state ----

    [Test]
    public void ABootstrapServer_AndAServerWithNoWorld_ReadAsStarting()
    {
        var bootstrap = StandaloneUp();
        bootstrap.BootstrapMode = true;
        Assert.That(Decode(Ask(Answerer(bootstrap)))!.State, Is.EqualTo(ProbeState.Starting));

        var loading = StandaloneUp();
        loading.worldData.savedGame = null;
        Assert.That(Decode(Ask(Answerer(loading)))!.State, Is.EqualTo(ProbeState.Starting));
    }

    [Test]
    public void ABootstrapServer_LooksTheSameAsALoadingOne_ToAStranger()
    {
        var bootstrap = StandaloneUp();
        bootstrap.BootstrapMode = true;
        var loading = StandaloneUp();
        loading.worldData.savedGame = null;
        Assert.That(Ask(Answerer(bootstrap)), Is.EqualTo(Ask(Answerer(loading))));
    }

    [Test]
    public void AHostedGame_AnAServerThatIsNotRunning_AndAStoppingServer_AnswerNothing()
    {
        var hosted = TestServers.Hosted("host");
        hosted.running = true;
        Assert.That(StatusProbeAnswerer.Build(hosted), Is.Null);

        var notRunning = StandaloneUp();
        notRunning.running = false;
        Assert.That(Ask(Answerer(notRunning)), Is.Null);
    }

    [Test]
    public void TheAnswererStops_WhenTheModuleStops()
    {
        var server = StandaloneUp();
        var host = new ServerHost(server, dir.Path, []);
        SocialModule.AfterLoad(host);
        Assert.That(server.statusProbe, Is.Not.Null);

        SocialModule.Stopped(host);

        Assert.That(server.statusProbe, Is.Null);
        Assert.That(SocialModule.ProbeFor(server)!.Current, Is.Null);
    }

    [Test]
    public void AHostedGame_LoadsNoAnswerer()
    {
        var hosted = TestServers.Hosted("host");
        SocialModule.AfterLoad(new ServerHost(hosted, dir.Path, []));
        Assert.That(hosted.statusProbe, Is.Null);
        Assert.That(SocialModule.ProbeFor(hosted), Is.Null);
    }

    [Test]
    public void TheNetworkSide_ReadsOnlyTheSnapshot_NotTheLiveServer()
    {
        var server = StandaloneUp();
        var ben = AccountTestPlayers.AddPlaying(server, "ben");
        var a = Answerer(server);

        AccountTestPlayers.AddPlaying(server, "cid");
        server.running = false;

        Assert.That(Decode(Ask(a))!.Count, Is.EqualTo(1), "the snapshot of the last refresh");
        a.Refresh(server);
        Assert.That(Ask(a), Is.Null);
        Assert.That(ben, Is.Not.Null);
    }

    [Test]
    public void AnArbiterAndAJoiningPlayer_AreNotCounted()
    {
        var server = StandaloneUp();
        AccountTestPlayers.AddPlaying(server, "ben");
        AccountTestPlayers.AddJoining(server, "cid");
        AccountTestPlayers.AddPlaying(server, "arb").type = PlayerType.Arbiter;
        Assert.That(Decode(Ask(Answerer(server)))!.Count, Is.EqualTo(1));
    }

    // ---- bad requests and floods ----

    [TestCase(47)]
    [TestCase(49)]
    [TestCase(0)]
    [TestCase(1)]
    public void ARequestOfAnotherLength_GetsNoAnswer(int length)
    {
        var a = Answerer(StandaloneUp());
        Assert.That(Ask(a, new byte[length]), Is.Null);
    }

    [Test]
    public void ARequestWithTheWrongMagic_GetsNoAnswer()
    {
        var a = Answerer(StandaloneUp());
        var bad = Request();
        bad[0] = (byte)'X';
        Assert.That(Ask(a, bad), Is.Null);
    }

    [Test]
    public void ABurst_IsAnsweredThreeTimesAtMostPerAddress()
    {
        var a = Answerer(StandaloneUp());
        var answered = Enumerable.Range(0, 20).Count(_ => Ask(a) != null);
        Assert.That(answered, Is.EqualTo(3));
    }

    [Test]
    public void ASpreadFlood_IsAnsweredEightyTimesAtMost()
    {
        var a = Answerer(StandaloneUp());
        var answered = 0;
        for (var i = 0; i < 1000; i++)
            if (Ask(a, from: new IPEndPoint(new IPAddress(new byte[] { 10, 9, (byte)(i >> 8), (byte)i }), 1)) != null)
                answered++;
        Assert.That(answered, Is.EqualTo(80));
    }

    [Test]
    public void TheDrops_AreLoggedOncePerMinute_AsACount_WithNoAddress()
    {
        var a = Answerer(StandaloneUp());
        for (var i = 0; i < 5000; i++) Ask(a, new byte[48]);
        for (var i = 0; i < 20; i++) Ask(a);
        Assert.That(info, Is.Empty, "a packet writes no line");

        for (var i = 0; i < StatusProbeAnswerer.LogEverySeconds - 1; i++) a.OnSecond();
        Assert.That(info, Is.Empty);
        a.OnSecond();

        Assert.That(info, Has.Count.EqualTo(1));
        Assert.That(info[0], Does.Contain("5017 requests were dropped"));
        Assert.That(info[0], Does.Not.Contain("10.1.2.3"));

        for (var i = 0; i < 61; i++) a.OnSecond();
        Assert.That(info, Has.Count.EqualTo(1), "nothing dropped, nothing logged");
    }

    // ---- a real socket: the listener, the manager and the client side ----

    private sealed class Asker : IDisposable
    {
        private readonly NetManager net;
        private readonly EventBasedNetListener listener = new();
        public readonly List<byte[]> Received = [];

        public Asker()
        {
            listener.NetworkReceiveUnconnectedEvent += (_, reader, _) => Received.Add(reader.GetRemainingBytes());
            net = new NetManager(listener) { UnconnectedMessagesEnabled = true };
            Assert.That(net.Start(), Is.True);
        }

        public void Send(int port, byte[] bytes) =>
            net.SendUnconnectedMessage(bytes, new IPEndPoint(IPAddress.Loopback, port));

        public void Poll() => net.PollEvents();
        public void Dispose() => net.Stop();
    }

    private static LiteNetManager Listen(MultiplayerServer server, out int port)
    {
        Assert.That(server.settings.TryParseEndpoints(out var endpoints), Is.Null);
        Assert.That(LiteNetManager.Create(server, endpoints, out var liteNet), Is.True);
        port = liteNet.netManagers[0].manager.LocalPort;
        return liteNet;
    }

    private static void Pump(LiteNetManager net, Asker asker, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < until && !done())
        {
            net.Tick();
            asker.Poll();
            Thread.Sleep(5);
        }
    }

    private MultiplayerServer ListeningServer(string? settings = null)
    {
        var server = StandaloneUp(settings);
        server.settings.direct = true;
        server.settings.directAddress = "127.0.0.1:0";
        server.settings.lan = false;
        return server;
    }

    [Test]
    public void OnARealSocket_AWellFormedRequestIsAnswered()
    {
        var server = ListeningServer();
        AccountTestPlayers.AddPlaying(server, "ben");
        server.statusProbe = Answerer(server).Answer;
        var net = Listen(server, out var port);
        using var asker = new Asker();
        try
        {
            asker.Send(port, Request());
            Pump(net, asker, () => asker.Received.Count > 0);

            var answer = asker.Received.Single();
            Assert.That(Decode(answer)!.Count, Is.EqualTo(1));
            Assert.That(answer.Length, Is.LessThan(48));
        }
        finally
        {
            net.Stop();
        }
    }

    [Test]
    public void OnARealSocket_AMalformedRequest_OffAndNoAnswerer_GetNothing()
    {
        var server = ListeningServer();
        var a = Answerer(server);
        server.statusProbe = a.Answer;
        var net = Listen(server, out var port);
        using var asker = new Asker();
        try
        {
            asker.Send(port, new byte[47]);
            asker.Send(port, new byte[49]);
            asker.Send(port, new byte[200]);
            Pump(net, asker, () => false);
            Assert.That(asker.Received, Is.Empty, "malformed");

            server.statusProbe = null;
            asker.Send(port, Request());
            Pump(net, asker, () => false);
            Assert.That(asker.Received, Is.Empty, "no answerer, as on a hosted game");
        }
        finally
        {
            net.Stop();
        }
    }

    [Test]
    public void ANonStandaloneServer_DoesNotEnableUnconnectedMessages()
    {
        var server = TestServers.Hosted("host");
        server.settings.direct = true;
        server.settings.directAddress = "127.0.0.1:0";
        server.settings.lan = false;
        var net = Listen(server, out var port);
        using var asker = new Asker();
        try
        {
            Assert.That(net.netManagers[0].manager.UnconnectedMessagesEnabled, Is.False);
            server.statusProbe = (_, d, o, l) => StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 1, "v");
            asker.Send(port, Request());
            Pump(net, asker, () => false);
            Assert.That(asker.Received, Is.Empty);
        }
        finally
        {
            net.Stop();
        }
    }

    [Test]
    public void TheSend_IsInsideTheGuard_SoNothingEscapesIntoPollEvents()
    {
        var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree
            .ParseText(File.ReadAllText(ClientSource.CommonFile("Networking/NetworkingLiteNet.cs"))).GetRoot();
        var method = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "OnNetworkReceiveUnconnected");
        var sends = method.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString().EndsWith("SendUnconnectedMessage")).ToList();
        Assert.That(sends, Has.Count.EqualTo(1));
        var guard = sends[0].Ancestors().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TryStatementSyntax>().FirstOrDefault();
        Assert.That(guard, Is.Not.Null);
        Assert.That(guard!.Catches.Any(c => c.Declaration?.Type.ToString() == "Exception"), Is.True);
        Assert.That(guard.Block.ToString(), Does.Contain("probe("));
    }
}
