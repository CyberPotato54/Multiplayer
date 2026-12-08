using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// v0.1.3 rig round 5 F4: the join point faction list is saved with the world and loaded at start, so the NPC and stale
// refusals hold after a restart. It belongs to the world save it was written with: any other world drops it.
[TestFixture]
public class FactionListPersistenceTest
{
    private TempDataDir dir = null!;
    private List<string> lines = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        lines = [];
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private MultiplayerServer NewServer()
    {
        var server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        return server;
    }

    private static FactionList Listed(int next, params (int Id, bool IsPlayer)[] factions) =>
        new(next, factions.ToDictionary(f => f.Id, f => f.IsPlayer));

    private static void Fill(WorldData data, byte world, FactionList? list)
    {
        data.savedGame = [world];
        data.sessionData = [2];
        data.mapData[3] = [3];
        data.mapCmds[ScheduledCommand.Global] = [];
        data.mapCmds[3] = [];
        data.factionList = list;
    }

    private MultiplayerServer SavedWithList()
    {
        var first = NewServer();
        Fill(first.worldData, 1, Listed(40, (0, false), (30, true), (31, false)));
        first.persistence!.WriteJoinPoint(first.worldData, 100);
        return first;
    }

    [Test]
    public void AListSaved_ThenTheServerRestarted_RefusesTheNpcIdBeforeAnyJoinPoint()
    {
        SavedWithList();

        var restarted = NewServer();
        restarted.persistence!.LoadInto(restarted);
        restarted.worldData.hostFactionId = 12;
        restarted.worldData.spectatorFactionId = 9;
        var alice = AccountTestPlayers.AddPlaying(restarted, "alice");
        alice.FactionId = 9;

        Assert.That(restarted.worldData.factionList, Is.Not.Null);
        Assert.That(restarted.worldData.factionList!.NextId, Is.EqualTo(40));
        Assert.That(FactionIdRules.Judge(restarted, alice, 0), Is.EqualTo(FactionIdVerdict.NotPlayer));
        Assert.That(FactionIdRules.Judge(restarted, alice, 31), Is.EqualTo(FactionIdVerdict.NotPlayer));
        Assert.That(FactionIdRules.Judge(restarted, alice, 5), Is.EqualTo(FactionIdVerdict.Stale));
        Assert.That(FactionIdRules.Judge(restarted, alice, 30), Is.EqualTo(FactionIdVerdict.Known));

        ((ServerPlayingState)alice.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(alice.id, 0));
        Assert.That(alice.FactionId, Is.EqualTo(9));
    }

    [Test]
    public void ANewerJoinPointWithoutAList_ClearsTheSavedList()
    {
        var first = SavedWithList();
        first.worldData.savedGame = [1];
        first.worldData.factionList = null;
        first.persistence!.WriteJoinPoint(first.worldData, 200);

        var restarted = NewServer();
        restarted.persistence!.LoadInto(restarted);

        Assert.That(restarted.worldData.factionList, Is.Null);
    }

    [Test]
    public void AnotherWorldInPlace_DropsTheSavedList_WithOneLogLine()
    {
        SavedWithList();
        // A rollback, a restored checkpoint, a seeded save.zip: world.dat of another world next to the old list file.
        File.WriteAllBytes(Path.Combine(dir.Path, "Saved", "world.dat"), [99, 98]);

        var restarted = NewServer();
        restarted.persistence!.LoadInto(restarted);

        Assert.That(restarted.worldData.factionList, Is.Null);
        Assert.That(lines.Count(l => l.Contains("faction list")), Is.EqualTo(1));
    }

    [Test]
    public void AMissingFile_MeansNoList_AndNoLogLine()
    {
        var first = NewServer();
        Fill(first.worldData, 1, null);
        first.persistence!.WriteJoinPoint(first.worldData, 100);

        var restarted = NewServer();
        restarted.persistence!.LoadInto(restarted);

        Assert.That(restarted.worldData.factionList, Is.Null);
        Assert.That(lines.Any(l => l.Contains("faction list")), Is.False);
    }

    [Test]
    public void AnUnreadableFile_MeansNoList_WithOneLogLine_AndTheWorldStillLoads()
    {
        SavedWithList();
        File.WriteAllBytes(Path.Combine(dir.Path, "Saved", "factions.bin"), [1, 2, 3]);

        var restarted = NewServer();
        restarted.persistence!.LoadInto(restarted);

        Assert.That(restarted.worldData.factionList, Is.Null);
        Assert.That(restarted.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(lines.Count(l => l.Contains("faction list")), Is.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(32)]
    public void ATooShortFile_NeverStopsAStart_NoList_WithOneLogLine(int length)
    {
        SavedWithList();
        File.WriteAllBytes(Path.Combine(dir.Path, "Saved", "factions.bin"), new byte[length].Select(_ => (byte)1).ToArray());

        var restarted = NewServer();
        Assert.DoesNotThrow(() => restarted.persistence!.LoadInto(restarted));

        Assert.That(restarted.worldData.factionList, Is.Null);
        Assert.That(restarted.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
        Assert.That(lines.Count(l => l.Contains("faction list")), Is.EqualTo(1));
    }

    [Test]
    public void TheListFile_IsAWorldFileOfAGeneration_SoARestoreBringsItsOwnOrNone()
    {
        Assert.That(GenerationSet.IsWorldFile("factions.bin"), Is.True);

        var data = NewServer().worldData;
        Fill(data, 1, Listed(40, (30, true)));
        Assert.That(StandalonePersistence.JoinPointFiles(data, 5).Files.Select(f => f.Path), Does.Contain("factions.bin"));

        data.factionList = null;
        Assert.That(StandalonePersistence.JoinPointFiles(data, 5).Files.Select(f => f.Path), Does.Not.Contain("factions.bin"));
    }

    [Test]
    public void TheFileWrittenToSaved_IsTheOneTheGenerationSetHolds()
    {
        var server = SavedWithList();
        var set = StandalonePersistence.JoinPointFiles(server.worldData, 100).Files.Single(f => f.Path == "factions.bin");

        Assert.That(File.ReadAllBytes(Path.Combine(dir.Path, "Saved", "factions.bin")), Is.EqualTo(set.Data));
    }
}
