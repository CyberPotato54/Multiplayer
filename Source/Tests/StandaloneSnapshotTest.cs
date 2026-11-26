using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StandaloneSnapshotTest
{
    private string tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-snapshot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    [Test]
    public void WorldSnapshot_IsRecordedButDoesNotReplaceStoredWorld()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];

        var accepted = server.worldData.TryAcceptStandaloneWorldSnapshot(alice, 500, [9, 9], [8], []);

        Assert.That(accepted, Is.True);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.sessionData, Is.EqualTo(new byte[] { 2 }));
        Assert.That(server.worldData.standaloneWorldSnapshot.tick, Is.EqualTo(500));
        Assert.That(server.worldData.standaloneWorldSnapshot.producerUsername, Is.EqualTo("alice"));
        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "world.dat")), Is.False);
        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "state.bin")), Is.False);
    }

    [Test]
    public void MapSnapshot_IsRecordedButDoesNotReplaceStoredMap()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.mapData[3] = [1];

        var accepted = server.worldData.TryAcceptStandaloneMapSnapshot(alice, 3, 500, [9], []);

        Assert.That(accepted, Is.True);
        Assert.That(server.worldData.mapData[3], Is.EqualTo(new byte[] { 1 }));
        Assert.That(server.worldData.standaloneMapSnapshots[3].tick, Is.EqualTo(500));
        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "maps", "3.dat")), Is.False);
    }

    [Test]
    public void OlderWorldSnapshot_IsStillRejected()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryAcceptStandaloneWorldSnapshot(alice, 500, [9], [8], []);

        var accepted = server.worldData.TryAcceptStandaloneWorldSnapshot(alice, 400, [7], [8], []);

        Assert.That(accepted, Is.False);
        Assert.That(server.worldData.standaloneWorldSnapshot.tick, Is.EqualTo(500));
    }

    // A snapshot with a wrong hash must change and record nothing, on the world and the map path.
    [Test]
    public void SnapshotWithWrongHash_IsRejectedAndRecordsNothing()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.savedGame = [1];
        server.worldData.mapData[3] = [1];

        var accepted = server.worldData.TryAcceptStandaloneWorldSnapshot(alice, 500, [9], [8], [1, 2, 3]);
        var mapAccepted = server.worldData.TryAcceptStandaloneMapSnapshot(alice, 3, 500, [9], [1, 2, 3]);

        Assert.That(accepted, Is.False);
        Assert.That(server.worldData.standaloneWorldSnapshot.tick, Is.EqualTo(0));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(mapAccepted, Is.False);
        Assert.That(server.worldData.standaloneMapSnapshots, Is.Empty);
        Assert.That(server.worldData.mapData[3], Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public void MapSnapshotOfUnknownOrNegativeMap_IsRefusedAndAddsNoEntry()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.mapData[3] = [1];

        Assert.That(server.worldData.TryAcceptStandaloneMapSnapshot(alice, 99, 500, [9], []), Is.False);
        Assert.That(server.worldData.TryAcceptStandaloneMapSnapshot(alice, -1, 500, [9], []), Is.False);
        Assert.That(server.worldData.standaloneMapSnapshots, Is.Empty);
    }

    [Test]
    public void OlderMapSnapshot_IsRejectedAndAddsNoEntryForOtherMaps()
    {
        var server = TestServers.Standalone(tempDir);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.mapData[3] = [1];
        server.worldData.TryAcceptStandaloneMapSnapshot(alice, 3, 500, [9], []);

        Assert.That(server.worldData.TryAcceptStandaloneMapSnapshot(alice, 3, 400, [7], []), Is.False);
        Assert.That(server.worldData.standaloneMapSnapshots[3].tick, Is.EqualTo(500));
        Assert.That(server.worldData.standaloneMapSnapshots, Has.Count.EqualTo(1));
    }
}
