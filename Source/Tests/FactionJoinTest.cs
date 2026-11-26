using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class FactionJoinTest
{
    private const int Host = 12;
    private const int Spectators = 9;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "Saved"));
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spectators;
        memory = new FactionMemory(server, Path.Combine(dir.Path, "Saved"), FactionMemoryMode.Owned);
        server.factionMemory = memory;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private ServerPlayer Join(string name)
    {
        var player = AccountTestPlayers.AddJoining(server, name);
        server.playerManager.OnJoin(player);
        player.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        return player;
    }

    [Test]
    public void Owned_HomeOnAnEmptyServer_IsTheColony()
    {
        memory.AddMember("alice", "alice", 31, "console");
        memory.SetHome("alice", 31);
        Assert.That(Join("alice").FactionId, Is.EqualTo(31));
    }

    [Test]
    public void Owned_NoHome_GivesTheSpectators()
    {
        memory.AddMember("alice", "alice", 31, "console");
        Assert.That(Join("carol").FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void Owned_HostFaction_GoesToNobodyByDefault()
    {
        Assert.That(Join("alice").FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void HomeWithoutMembership_GivesTheSpectators()
    {
        memory.AddMember("alice", "alice", 31, "console");
        memory.SetHome("alice", 31);
        memory.RemoveMember("alice", "alice", 31, "console");
        Assert.That(Join("alice").FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void MultifactionOff_GivesTheHostFaction()
    {
        server.settings.multifaction = false;
        memory.AddMember("alice", "alice", 31, "console");
        memory.SetHome("alice", 31);
        Assert.That(Join("alice").FactionId, Is.EqualTo(Host));
    }

    [Test]
    public void MemoryOff_Standalone_KeepsTodaysResult()
    {
        server.factionMemory = null;
        Assert.That(Join("alice").FactionId, Is.EqualTo(Host));
        Assert.That(Join("bob").FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void Hosted_KeepsTodaysResult()
    {
        var hosted = TestServers.Hosted("host");
        hosted.settings.multifaction = true;
        hosted.worldData.hostFactionId = Host;
        hosted.worldData.spectatorFactionId = Spectators;
        var first = TestServers.AddPlayingPlayer(hosted, "host");
        var second = TestServers.AddPlayingPlayer(hosted, "guest");
        hosted.playerManager.OnJoin(first);
        hosted.playerManager.OnJoin(second);
        Assert.That(first.FactionId, Is.EqualTo(Host));
        Assert.That(second.FactionId, Is.EqualTo(Spectators));
    }
}
