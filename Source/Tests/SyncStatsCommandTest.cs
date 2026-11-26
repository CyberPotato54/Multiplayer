using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class SyncStatsCommandTest
{
    private List<string> logs = null!;

    [SetUp]
    public void SetUp() { logs = new List<string>(); ServerLog.info = logs.Add; ServerLog.error = logs.Add; }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private sealed class Source : IChatSource
    {
        public List<string> Messages { get; } = [];
        public void SendMsg(string msg) => Messages.Add(msg);
        public void SendRawMsg(string msg) => Messages.Add(msg);
    }

    [Test]
    public void SyncStats_OnAnEmptyServer_PrintsTheMonitorLineAndTheEnd()
    {
        var server = TestServers.Standalone();
        var source = new Source();

        server.HandleChatCommand(source, "syncstats");

        Assert.That(source.Messages, Is.EqualTo(new[]
        {
            "syncstats monitor mode=Log reference=none lastReferenceTick=-1 changes=0",
            "syncstats end players=0 segments=0"
        }));
    }

    [Test]
    public void SyncStats_PrintsPlayersThenSegments()
    {
        var server = TestServers.Standalone();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        Send(alice, Opinion(30)); Send(bob, Opinion(30)); Send(alice, Opinion(60)); Send(bob, Opinion(60));
        var source = new Source();

        server.HandleChatCommand(source, "syncstats");

        Assert.That(source.Messages, Is.EqualTo(new[]
        {
            "syncstats monitor mode=Log reference=alice lastReferenceTick=60 changes=1",
            "syncstats player=alice reference=true expected=0 compared=0 dropped=0 last=-1 diverged=false at=-1",
            "syncstats player=bob reference=false expected=1 compared=2 dropped=0 last=60 diverged=false at=-1",
            "syncstats segment player=bob reference=alice first=30 last=60 expected=1 compared=2 dropped=0 closed=open",
            "syncstats end players=2 segments=1"
        }));
    }

    [Test]
    public void SyncStats_PrintsTheReportModeAndADivergedPlayer()
    {
        var server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        Send(alice, Opinion(30)); Send(bob, Opinion(30, world: 2));
        var source = new Source();

        server.HandleChatCommand(source, "syncstats");

        Assert.That(source.Messages[0], Does.StartWith("syncstats monitor mode=Report reference=alice "));
        Assert.That(source.Messages, Does.Contain(
            "syncstats player=bob reference=false expected=0 compared=1 dropped=0 last=30 diverged=true at=30"));
    }

    [Test]
    public void SyncStats_IsRefusedForPlayers()
    {
        var server = TestServers.Standalone();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        Assert.That(server.chatCmdManager.TryGetCommandInfo("syncstats", out var info), Is.True);
        Assert.That(info.CanUse(alice), Is.False);
        Assert.That(info.CanUse(new Source()), Is.True);

        server.HandleChatCommand(alice, "syncstats");
        Assert.That(((RecordingConnection)alice.conn).SentPackets.Count(p => p == Packets.Server_Chat), Is.EqualTo(1));

        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("syncstats", out var hostedInfo), Is.True);
        Assert.That(hostedInfo.CanUse(host), Is.False);
    }
}
