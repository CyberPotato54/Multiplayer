using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The map limit on a world upload (Task 11): a count over 64 or a negative map id is refused before WorldData is touched.
[TestFixture]
public class WorldUploadLimitTest
{
    private TempDataDir dir = null!;
    private List<string> errors = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;
    private Dictionary<string, byte[]> before = null!;

    private string SavedDir => Path.Combine(dir.Path, "Saved");

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        errors = [];
        ServerLog.info = errors.Add;
        ServerLog.error = errors.Add;

        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        before = Snapshot(SavedDir);

        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static Dictionary<int, byte[]> Maps(int n) => Enumerable.Range(0, n).ToDictionary(i => i, i => new[] { (byte)i });

    private static byte[] Upload(byte[] world, byte[] session, Dictionary<int, byte[]> maps)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(maps.Count);
        foreach (var (id, map) in maps)
        {
            writer.WriteInt32(id);
            writer.WritePrefixedBytes(map);
        }
        writer.WritePrefixedBytes(world);
        writer.WritePrefixedBytes(session);
        return writer.ToArray();
    }

    private static byte[] Raw(byte[] body) => new[] { (byte)Packets.Client_WorldDataUpload }.Concat(body).ToArray();

    private static Dictionary<string, byte[]> Snapshot(string root) =>
        Directory.Exists(root)
            ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllBytes)
            : new Dictionary<string, byte[]>();

    [Test]
    public void UploadWith65Maps_IsRefused()
    {
        bob.HandleReceive(new ByteReader(Raw(Upload([7], [8], Maps(65)))), true);

        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData.Keys, Is.EquivalentTo(new[] { 3 }));
        Assert.That(Snapshot(SavedDir).Keys, Is.EquivalentTo(before.Keys));
        foreach (var (path, bytes) in before)
            Assert.That(Snapshot(SavedDir)[path], Is.EqualTo(bytes), path);
        Assert.That(errors, Does.Contain("World upload from bob refused: it holds 65 maps, more than 64."));
    }

    [TestCase(-1)]
    [TestCase(-7)]
    public void UploadWithANegativeMapId_IsRefused(int id)
    {
        bob.HandleReceive(new ByteReader(Raw(Upload([7], [8], new Dictionary<int, byte[]> { [id] = [1] }))), true);

        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.mapData.Keys, Is.EquivalentTo(new[] { 3 }));
        Assert.That(errors, Does.Contain($"World upload from bob refused: it names map {id}."));
    }

    [Test]
    public void UploadWith64Maps_IsAccepted()
    {
        bob.HandleReceive(new ByteReader(Raw(Upload([7], [8], Maps(64)))), true);

        Assert.That(bob.conn.State, Is.Not.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.mapData.Count, Is.EqualTo(64));
        Assert.That(Directory.GetFiles(Path.Combine(SavedDir, "maps"), "*.dat")
            .Count(f => !f.EndsWith("_cmds.dat")), Is.EqualTo(64));
    }

    [Test]
    public void HostedServer_Accepts65Maps()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");

        host.HandleReceive(new ByteReader(Raw(Upload([7], [8], Maps(65)))), true);

        Assert.That(hosted.worldData.mapData.Count, Is.EqualTo(65));
        Assert.That(hosted.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
    }
}
