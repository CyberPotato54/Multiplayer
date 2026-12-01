using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class JoinPointIssuerTest
{
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = _ => { };
        server = TestServers.Standalone();
        server.worldData.savedGame = [1];
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private static ByteReader Upload(byte[] world, byte[] session, int mapId, byte[] map)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(1);
        writer.WriteInt32(mapId);
        writer.WritePrefixedBytes(map);
        writer.WritePrefixedBytes(world);
        writer.WritePrefixedBytes(session);
        return new ByteReader(writer.ToArray());
    }

    private void SendGlobalCommand() => server.commands.Send(CommandType.GlobalTimeSpeed, ScheduledCommand.NoFaction,
        ScheduledCommand.Global, [0]);

    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;

    [Test]
    public void JoinPoint_RecordsIssuer_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void IssuerLeaving_AbortsJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        SendGlobalCommand();
        var before = server.worldData.mapCmds[ScheduledCommand.Global].ToList();

        bob.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.JoinPointIssuerId, Is.Null);
        Assert.That(before, Has.Count.EqualTo(2)); // CreateJoinPoint and the command after it
        // kept in full; the leave or rejoin may append its own commands after them
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global].Take(before.Count), Is.EqualTo(before));
        Assert.That(logs, Does.Contain("Join point aborted: the issuer bob left."));
    }

    [Test]
    public void OtherPlayerLeaving_KeepsJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void IssuerRejoining_AbortsJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        SendGlobalCommand();
        var before = server.worldData.mapCmds[ScheduledCommand.Global].ToList();

        State(bob).HandleRejoin(new ByteReader([]));

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        // kept in full; the leave or rejoin may append its own commands after them
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global].Take(before.Count), Is.EqualTo(before));
        Assert.That(logs, Does.Contain("Join point aborted: the issuer bob is rejoining."));
    }

    [Test]
    public void UploadFromIssuer_CompletesJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        SendGlobalCommand();

        State(bob).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.mapData[3], Is.EqualTo(new byte[] { 9 }));
        // The log is now the commands sent after CreateJoinPoint: just the one command.
        var log = server.worldData.mapCmds[ScheduledCommand.Global];
        Assert.That(log, Has.Count.EqualTo(1));
        Assert.That(ScheduledCommand.Deserialize(new ByteReader(log[0])).type, Is.EqualTo(CommandType.GlobalTimeSpeed));
    }

    [Test]
    public void UploadFromOtherPlayer_IsIgnored_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        State(alice).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public void UploadOutsideJoinPoint_IsIgnored_OnStandalone()
    {
        State(bob).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData, Is.Empty);
    }

    [Test]
    public void HostedUploadOutsideJoinPoint_IsStillAccepted()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");

        State(host).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(hosted.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
    }

    [Test]
    public void LateUploadFromFormerIssuer_AfterAbort_IsIgnored_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        State(bob).HandleRejoin(new ByteReader([]));
        // bob is back in ServerPlaying and a late upload of the aborted join point arrives
        bob.conn.ChangeState(ConnectionStateEnum.ServerPlaying);

        State(bob).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData, Is.Empty);
    }

    [Test]
    public void NewJoinPointAfterAbort_HasItsOwnIssuer_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        bob.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));

        State(alice).HandleWorldDataUpload(Upload([7], [8], 3, [9]));
        Assert.That(server.worldData.JoinPointIssuerId, Is.Null);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
    }

    [Test]
    public void OtherPlayerRejoining_KeepsJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        State(alice).HandleRejoin(new ByteReader([]));

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void TruncatedUploadFromIssuer_LeavesStoredWorldUntouched_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        server.worldData.mapData[5] = [5];
        var full = Upload([7], [8], 3, [9]).ReadRaw(Upload([7], [8], 3, [9]).Left);

        Assert.That(() => State(bob).HandleWorldDataUpload(new ByteReader(full[..^2])), NUnit.Framework.Throws.Exception);

        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData.Keys, Is.EquivalentTo(new[] { 5 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void UploadWithMissingSave_IsRefused_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        var writer = new ByteWriter();
        writer.WriteInt32(0);
        writer.WritePrefixedBytes(null); // no world save
        writer.WritePrefixedBytes([8]);

        Assert.That(() => State(bob).HandleWorldDataUpload(new ByteReader(writer.ToArray())), NUnit.Framework.Throws.Exception);

        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void RejoiningPlayer_IsNotPickedForAServerChosenJoinPoint_UntilItIsReady()
    {
        State(alice).HandleRejoin(new ByteReader([]));
        alice.conn.ChangeState(ConnectionStateEnum.ServerPlaying); // reloaded; Client_WorldReady has not arrived yet
        Assert.That(server.playerManager.Players, Does.Contain(alice));

        Assert.That(alice.status, Is.EqualTo(PlayerStatus.Simulating));
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));

        server.worldData.AbortJoinPointCreation();
        State(alice).HandleWorldReady(new ByteReader([]));
        Assert.That(alice.status, Is.EqualTo(PlayerStatus.Playing));
    }

    [Test]
    public void SimulatingPlayer_IsNotPickedForAServerChosenJoinPoint()
    {
        alice.simulating = true;

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void HostedRejoin_LeavesTheStatusAsItIs()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        State(guest).HandleRejoin(new ByteReader([]));

        Assert.That(guest.status, Is.EqualTo(PlayerStatus.Playing));
    }

    [Test]
    public void JoinPoint_StartAndCompletion_AreLoggedAtTheDefaultLevel_OnStandalone()
    {
        server.gameTimer = 120;
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        server.gameTimer = 125;
        State(bob).HandleWorldDataUpload(Upload([7], [8], 3, [9]));

        Assert.That(logs, Does.Contain("Join point started at tick 120 by bob."));
        Assert.That(logs, Does.Contain("Join point completed at tick 125."));
    }

    [Test]
    public void RefusedUploadThroughReceivePath_DisconnectsIssuerAndAbortsJoinPoint_OnStandalone()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        var raw = new byte[] { (byte)Packets.Client_WorldDataUpload }.Concat(BitConverter.GetBytes(5)).ToArray();

        bob.HandleReceive(new ByteReader(raw), true); // five maps declared, none sent

        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.JoinPointIssuerId, Is.Null);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData, Is.Empty);
        Assert.That(logs, Does.Contain("Join point aborted: the issuer bob left."));
    }

    [Test]
    public void JoinPointsCompleted_CountsEachEndedJoinPoint()
    {
        Assert.That(server.worldData.JoinPointsCompleted, Is.EqualTo(0));

        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        server.worldData.EndJoinPointCreation();
        Assert.That(server.worldData.JoinPointsCompleted, Is.EqualTo(1));

        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        server.worldData.AbortJoinPointCreation();
        Assert.That(server.worldData.JoinPointsCompleted, Is.EqualTo(1));
    }
}
