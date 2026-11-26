using Multiplayer.Common;

namespace Tests;

// Every client saves and reloads when it executes CreateJoinPoint (AsyncWorldTimeComp.ExecuteCmd); JoinPointPolicy
// decides which one uploads. On a standalone server that is the client whose player id the command carries, so the
// server must put exactly the issuer's id on the CreateJoinPoint it sends to everyone.
[TestFixture]
public class JoinPointPolicyTest
{
    [SetUp]
    public void SetUp() { ServerLog.info = _ => { }; ServerLog.error = _ => { }; }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    [TestCase(false, false, true, true, false, false, ExpectedResult = true)]   // standalone issuer
    [TestCase(false, false, true, false, false, false, ExpectedResult = false)] // standalone, another player
    [TestCase(true, false, true, true, false, false, ExpectedResult = false)]   // standalone issuer, simulating
    [TestCase(false, true, true, true, false, false, ExpectedResult = false)]   // replay
    [TestCase(false, false, false, false, true, false, ExpectedResult = true)]  // hosted, the host
    [TestCase(false, false, false, false, false, true, ExpectedResult = true)]  // hosted, the arbiter
    [TestCase(false, false, false, false, false, false, ExpectedResult = false)] // hosted, a guest
    [TestCase(true, false, false, false, true, false, ExpectedResult = false)]  // hosted, the host while simulating
    public bool ShouldUpload(bool simulating, bool replay, bool standalone, bool issuedBySelf, bool hosting, bool arbiter) =>
        JoinPointPolicy.ShouldUpload(simulating, replay, standalone, issuedBySelf, hosting, arbiter);

    // Every combination. Off a standalone server (hosted games and replays) the rule must be the one
    // CreateJoinPointAndSendIfHost used before: !Simulating && !IsReplay && (LocalServer != null || arbiterInstance).
    // On a standalone server only the issuer uploads, and only when it is neither simulating nor in a replay.
    [Test]
    public void EveryCombination_MatchesTheHostedFormulaOffStandalone_AndOnlyTheIssuerUploadsOnStandalone()
    {
        foreach (var simulating in new[] { false, true })
        foreach (var replay in new[] { false, true })
        foreach (var standalone in new[] { false, true })
        foreach (var issuedBySelf in new[] { false, true })
        foreach (var hosting in new[] { false, true })
        foreach (var arbiter in new[] { false, true })
        {
            var expected = standalone
                ? !simulating && !replay && issuedBySelf
                : !simulating && !replay && (hosting || arbiter);
            Assert.That(JoinPointPolicy.ShouldUpload(simulating, replay, standalone, issuedBySelf, hosting, arbiter),
                Is.EqualTo(expected),
                $"simulating={simulating} replay={replay} standalone={standalone} issuedBySelf={issuedBySelf} " +
                $"hosting={hosting} arbiter={arbiter}");
        }
    }

    private static List<ScheduledCommand> JoinPointCmds(MultiplayerServer server) =>
        server.worldData.mapCmds[ScheduledCommand.Global]
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.type == CommandType.CreateJoinPoint)
            .ToList();

    private static int CommandPackets(ServerPlayer p) =>
        ((RecordingConnection)p.conn).SentPackets.Count(x => x == Packets.Server_Command);

    [Test]
    public void ConsoleJoinPoint_ReachesEveryPlayer_AndCarriesOnlyTheIssuersId_OnStandalone()
    {
        var server = TestServers.Standalone();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        var aliceBefore = CommandPackets(alice);
        var bobBefore = CommandPackets(bob);

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);

        var cmd = JoinPointCmds(server).Single();
        Assert.That(cmd.playerId, Is.EqualTo(bob.id));
        Assert.That(cmd.playerId, Is.Not.EqualTo(alice.id));
        Assert.That(CommandPackets(alice), Is.EqualTo(aliceBefore + 1));
        Assert.That(CommandPackets(bob), Is.EqualTo(bobBefore + 1));
    }

    [Test]
    public void ServerChosenJoinPoint_CarriesTheChosenIssuersId_OnStandalone()
    {
        var server = TestServers.Standalone();
        TestServers.AddPlayingPlayer(server, "alice");
        TestServers.AddPlayingPlayer(server, "bob");

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        var cmd = JoinPointCmds(server).Single();
        Assert.That(server.worldData.JoinPointIssuerId, Is.Not.Null);
        Assert.That(cmd.playerId, Is.EqualTo(server.worldData.JoinPointIssuerId));
    }

    [Test]
    public void HostedJoinPoint_CarriesNoPlayer_SoTheHostFlagAloneDecidesTheUpload()
    {
        var server = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(server, "host");
        TestServers.AddPlayingPlayer(server, "guest");

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: host), Is.True);

        Assert.That(JoinPointCmds(server).Single().playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
    }
}
