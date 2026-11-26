using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class VisitLinkServerFactsTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server = TestServers.Standalone(dir.Path);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ScheduledCommand Parse(byte[] raw) => ScheduledCommand.Deserialize(new ByteReader(raw));

    [Test]
    public void StandaloneMapStreaming_IsOff() =>
        Assert.That(server.CanUseStandaloneMapStreaming(0), Is.False);

    [Test]
    public void HoldPause_HasNoPlayer()
    {
        server.commands.Send(CommandType.MapTimeSpeed, ScheduledCommand.NoFaction, 6, [0]);
        Assert.That(Parse(server.worldData.mapCmds[6][0]).playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
    }

    [TestCase(TimeControl.LowestWins, false)]
    [TestCase(TimeControl.HostOnly, false)]
    [TestCase(TimeControl.EveryoneControls, true)]
    public void OneByteMapTimeSpeed_IsRelayed(TimeControl mode, bool owners)
    {
        server.settings.timeControl = mode;
        if (owners) LagFixtures.SetLag(server, new LagSettings { MapSpeed = MapSpeedRule.Owners });
        var player = AccountTestPlayers.AddPlaying(server, "ann");
        server.worldData.mapData[6] = [1];
        var before = ((CapturingConnection)player.conn).Sent.Count;
        server.commands.Send(CommandType.MapTimeSpeed, ScheduledCommand.NoFaction, 6, [0]);
        Assert.That(server.worldData.mapCmds[6], Has.Count.EqualTo(1));
        Assert.That(((CapturingConnection)player.conn).Sent.Count, Is.GreaterThan(before));
    }
}
