using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// v0.1.3 item 5: the faction list at the end of a world upload. The tail is a hint: it never refuses an upload. The list
// belongs to the stored world, so every path that puts another world in place drops it.
[TestFixture]
public class WorldUploadTailTest
{
    private TempDataDir dir = null!;
    private List<string> lines = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        lines = [];
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;

        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = 12;
        server.worldData.spectatorFactionId = 9;
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.worldData.mapData[3] = [3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.mapCmds[3] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);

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

    private static ByteWriter Body(byte[] world)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(1);
        writer.WriteInt32(3);
        writer.WritePrefixedBytes([3, 3]);
        writer.WritePrefixedBytes(world);
        writer.WritePrefixedBytes([8]);
        return writer;
    }

    private static byte[] Raw(byte[] body) => new[] { (byte)Packets.Client_WorldDataUpload }.Concat(body).ToArray();

    private static byte[] WithList(byte[] world, int next, params (int, bool)[] factions)
    {
        var w = Body(world);
        FactionList.Write(w, next, factions);
        return w.ToArray();
    }

    private void Upload(byte[] body) => bob.HandleReceive(new ByteReader(Raw(body)), true);

    private static FactionList Listed(int next, params int[] playerIds) =>
        new(next, playerIds.ToDictionary(id => id, _ => true));

    [Test]
    public void AnUploadWithNoTail_LeavesTheListNull_AndStoresTheWorld()
    {
        Upload(Body([7]).ToArray());

        Assert.That(server.worldData.factionList, Is.Null);
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(lines.Any(l => l.Contains("faction list")), Is.False);
    }

    [Test]
    public void AnUploadWithAGoodTail_SetsTheList_AndLogsIt()
    {
        Upload(WithList([7], 40, (30, true), (31, true), (5, false)));

        var list = server.worldData.factionList!;
        Assert.That(list.NextId, Is.EqualTo(40));
        Assert.That(list.IsPlayerById, Is.EquivalentTo(new Dictionary<int, bool> { [30] = true, [31] = true, [5] = false }));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(lines, Does.Contain("Join point faction list: 3 factions, 2 player colonies, next id 40."));
    }

    [TestCase("version")]
    [TestCase("count")]
    [TestCase("truncated")]
    public void AnUploadWithACorruptTail_StoresTheWorld_KeepsThePreviousList_AndLogsOneLine(string kind)
    {
        var previous = Listed(30, 20);
        server.worldData.factionList = previous;
        var w = Body([7]);
        switch (kind)
        {
            case "version":
                w.WriteByte(9);
                w.WriteInt32(40);
                w.WriteInt32(0);
                break;
            case "count":
                w.WriteByte(FactionList.Version);
                w.WriteInt32(40);
                w.WriteInt32(99999);
                break;
            default:
                w.WriteByte(FactionList.Version);
                w.WriteInt32(40);
                w.WriteInt32(2);
                w.WriteInt32(1);
                break;
        }

        Upload(w.ToArray());

        Assert.That(server.worldData.factionList, Is.SameAs(previous));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(bob.conn.State, Is.Not.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(lines.Count(l => l.StartsWith("Ignored the faction list of the join point upload: ")), Is.EqualTo(1));
    }

    // A 0.1.2 handler reads the maps, the save and the session data, and leaves the rest of the body. This is that read,
    // on a body that carries a tail: it sees the same world as on a body that has none. It runs the test's own COPY of
    // the older handler's read shape and calls no product code: it pins the wire layout (the tail sits after the
    // session data), not the server.
    [Test]
    public void ABodyWithATail_ReadsLikeABodyWithoutOne_ByTheOlderHandlerShape_PinsTheLayoutFromACopy()
    {
        static (int, int, string, string, string) OldShape(byte[] body)
        {
            var data = new ByteReader(body);
            var mapCount = data.ReadInt32();
            var mapId = data.ReadInt32();
            var map = data.ReadPrefixedBytes()!;
            var saved = data.ReadPrefixedBytes()!;
            var session = data.ReadPrefixedBytes()!;
            return (mapCount, mapId, Convert.ToHexString(map), Convert.ToHexString(saved), Convert.ToHexString(session));
        }

        var plain = Body([7]).ToArray();
        var tailed = WithList([7], 40, (30, true));

        Assert.That(tailed.Length, Is.GreaterThan(plain.Length));
        Assert.That(OldShape(tailed), Is.EqualTo(OldShape(plain)));
    }

    // ---- a counter that cannot be right: the list is ignored with one line, the world is stored, the list stays ----

    private void AssertIgnoredWithReason(byte[] body, string reasonPart)
    {
        var previous = Listed(30, 20);
        server.worldData.factionList = previous;

        Upload(body);

        Assert.That(server.worldData.factionList, Is.SameAs(previous));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(bob.conn.State, Is.Not.EqualTo(ConnectionStateEnum.Disconnected));
        var ignored = lines.Where(l => l.StartsWith("Ignored the faction list of the join point upload: ")).ToList();
        Assert.That(ignored, Has.Count.EqualTo(1));
        Assert.That(ignored[0], Does.Contain(reasonPart));
    }

    [TestCase(-1)]
    [TestCase(int.MinValue)]
    public void ANegativeCounter_IsIgnored(int next) =>
        AssertIgnoredWithReason(WithList([7], next, (31, true)), "negative");

    [Test]
    public void ACounterNotAboveTheLargestListedId_IsIgnored()
    {
        AssertIgnoredWithReason(WithList([7], 31, (31, true), (5, false)), "not above");
        AssertIgnoredWithReason(WithList([7], 10, (31, true), (5, false)), "not above");
    }

    [Test]
    public void ACounterMoreThanTheGapAboveTheLargestId_IsIgnored() =>
        AssertIgnoredWithReason(WithList([7], 31 + FactionIdRules.MaxNewIdGap + 1, (31, true)), "more than");

    [Test]
    public void AnEmptyList_IsBoundedFromZero()
    {
        AssertIgnoredWithReason(WithList([7], FactionIdRules.MaxNewIdGap + 1), "more than");
    }

    [Test]
    public void ACounterOneAboveTheLargestId_IsAccepted()
    {
        Upload(WithList([7], 32, (31, true), (5, false)));

        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(32));
        Assert.That(lines.Any(l => l.StartsWith("Ignored the faction list")), Is.False);
    }

    [Test]
    public void ACounterExactlyAtTheGapBound_IsAccepted()
    {
        Upload(WithList([7], 31 + FactionIdRules.MaxNewIdGap, (31, true)));

        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(31 + FactionIdRules.MaxNewIdGap));
    }

    [Test]
    public void AnEmptyList_AtTheBoundFromZero_IsAccepted()
    {
        Upload(WithList([7], FactionIdRules.MaxNewIdGap));

        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(FactionIdRules.MaxNewIdGap));
    }

    [Test]
    public void NearIntMaxValue_TheRuleUsesLongArithmetic()
    {
        // The largest id + the gap does not fit an int: a rule in int would wrap and refuse an honest counter.
        Upload(WithList([7], int.MaxValue, (int.MaxValue - 50, true)));
        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(int.MaxValue));
    }

    [Test]
    public void NearIntMaxValue_NothingIsAboveTheLargestId()
    {
        AssertIgnoredWithReason(WithList([7], int.MaxValue, (int.MaxValue, true)), "not above");
    }

    [Test]
    public void AnHonestJoinPoint_MayReplaceAListWithAHigherOrLowerCounter()
    {
        server.worldData.factionList = Listed(500, 400);

        Upload(WithList([7], 40, (30, true)));

        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(40));
    }

    // ---- the tail and the rest of the body ----

    [Test]
    public void ATaillessUpload_AfterATailedOne_KeepsTheList_AndStoresTheWorld()
    {
        Upload(WithList([7], 40, (30, true)));
        var kept = server.worldData.factionList;
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        lines.Clear();

        Upload(Body([9]).ToArray());

        Assert.That(server.worldData.factionList, Is.SameAs(kept));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 9 }));
        Assert.That(lines.Any(l => l.Contains("faction list")), Is.False);
    }

    // The code reads the list from the bytes after the session data and does not look at what follows it: the list is
    // used, the world is stored, and the connection logs its usual "Packet was not fully consumed" line. Pinned as is.
    [Test]
    public void BytesAfterAValidTail_StillUseTheList_AndStoreTheWorld()
    {
        var body = WithList([7], 40, (30, true)).Concat(new byte[] { 1, 2, 3 }).ToArray();

        Upload(body);

        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(40));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(bob.conn.State, Is.Not.EqualTo(ConnectionStateEnum.Disconnected));
    }

    private class CapturingConnection : ConnectionBase
    {
        public readonly List<byte[]> sent = [];
        protected override void SendRaw(byte[] raw, bool reliable) => sent.Add(raw);
        protected override void OnClose(ServerDisconnectPacket? goodbye) { }
    }

    // The same body, larger than one fragment, sent as fragments and reassembled by the connection.
    [Test]
    public void AFragmentedUpload_WithATail_ReachesTheSameHandler_AndSetsTheList()
    {
        var world = new byte[200_000];
        for (var i = 0; i < world.Length; i++) world[i] = (byte)(i % 251);
        var body = WithList(world, 40, (30, true), (5, false));
        var sender = new CapturingConnection();
        sender.SendFragmented(Packets.Client_WorldDataUpload, body);
        Assert.That(sender.sent, Has.Count.GreaterThan(1));

        foreach (var raw in sender.sent)
            bob.conn.HandleReceiveRaw(new ByteReader(raw), true);

        Assert.That(server.worldData.savedGame, Is.EqualTo(world));
        Assert.That(server.worldData.factionList!.NextId, Is.EqualTo(40));
        Assert.That(server.worldData.factionList!.IsPlayerById[30], Is.True);
        Assert.That(lines.Any(l => l.Contains("not fully consumed")), Is.False);
    }

    [Test]
    public void ATail_OnAHostedServer_LogsNothing_AndNeverRefusesTheUpload()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");

        host.HandleReceive(new ByteReader(Raw(WithList([7], 40, (30, true)))), true);

        Assert.That(hosted.worldData.savedGame, Is.EqualTo(new byte[] { 7 }));
        Assert.That(lines.Any(l => l.Contains("faction list")), Is.False);
    }

    // ---- the stored world is replaced some other way: the list goes with it ----

    [Test]
    public void LoadingSavedAtStart_DropsAListSetBefore()
    {
        server.worldData.factionList = Listed(100, 50);

        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.factionList, Is.Null);
    }

    [Test]
    public void ARollbackOrRestoreAppliedAtStart_DropsTheList_AndAnHonestNewColonyIsAccepted()
    {
        // The newer world had counter 100; the rollback target, which Saved/ holds after the restore, has counter 30.
        server.worldData.factionList = Listed(100, 50);
        server.persistence!.LoadInto(server);

        alice.FactionId = 9;
        Assert.That(FactionIdRules.Judge(server, alice, 30), Is.EqualTo(FactionIdVerdict.New));
        ((ServerPlayingState)alice.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(alice.id, 30));
        Assert.That(alice.FactionId, Is.EqualTo(30));
    }

    // The same move against the stale list, which the rollback would have kept without ForgetFactionList: refused.
    [Test]
    public void TheStaleListOfANewerWorld_WouldRefuseThatMove()
    {
        server.worldData.factionList = Listed(100, 50);

        Assert.That(FactionIdRules.Judge(server, alice, 30), Is.EqualTo(FactionIdVerdict.Stale));
    }
}
