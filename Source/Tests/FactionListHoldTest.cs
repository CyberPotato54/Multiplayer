using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// v0.1.3 final check M1 and M2: a faction the join point list calls an NPC faction is never a known colony (Judge), a
// player held in one when the server takes a list is moved to the spectators with a packet the game can install, and a
// remembered NPC id never puts a returning account back into that faction.
[TestFixture]
public class FactionListHoldTest
{
    private TempDataDir dir = null!;
    private List<string> lines = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;
    private FactionMemory memory = null!;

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
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        memory = new FactionMemory(server, saved, FactionMemoryMode.Remember);
        server.factionMemory = memory;
        alice = TestServers.AddPlayingPlayer(server, "alice", false, false);
        bob = TestServers.AddPlayingPlayer(server, "bob", false, false);
        alice.FactionId = 30;
        bob.FactionId = 31;
        server.worldData.factionList = List(40, (0, false), (30, true), (31, true));
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static FactionList List(int next, params (int Id, bool IsPlayer)[] factions) =>
        new(next, factions.ToDictionary(f => f.Id, f => f.IsPlayer));

    private static int SetFactionPacketsTo(ServerPlayer p) =>
        ((RecordingConnection)p.conn).SentPackets.Count(x => x == Packets.Server_SetFaction);

    private static ByteReader Upload(params (int Id, bool IsPlayer)[] factions)
    {
        var w = new ByteWriter();
        w.WriteInt32(1);
        w.WriteInt32(3);
        w.WritePrefixedBytes([9]);
        w.WritePrefixedBytes([7]);
        w.WritePrefixedBytes([8]);
        FactionList.Write(w, 40, factions);
        return new ByteReader(w.ToArray());
    }

    private void TakeUpload(params (int Id, bool IsPlayer)[] factions)
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        ((ServerPlayingState)bob.conn.StateObj!).HandleWorldDataUpload(Upload(factions));
    }

    private sealed class ThrowingConnection(string username) : RecordingConnection(username)
    {
        public bool Throw;

        protected override void SendRaw(byte[] raw, bool reliable)
        {
            if (Throw) throw new InvalidOperationException("send failed");
            base.SendRaw(raw, reliable);
        }
    }

    // Audit F5: the held players' move runs between the replacement of the world and the end of the join point. A throw in
    // it is logged and the join point still ends, so the new world is never left paired with the old command log.
    [Test]
    public void AThrowInTheHeldPlayersMove_IsLogged_AndTheJoinPointStillEnds()
    {
        var conn = new ThrowingConnection("carol");
        var carol = server.playerManager.OnConnected(conn);
        carol.hasJoined = true;
        carol.status = PlayerStatus.Playing;
        carol.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        carol.FactionId = 30;

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);
        conn.Throw = true;
        Assert.DoesNotThrow(() =>
            ((ServerPlayingState)bob.conn.StateObj!).HandleWorldDataUpload(Upload((30, false), (31, true))));

        Assert.That(alice.FactionId, Is.EqualTo(30), "a move whose packet was not sent leaves the server's record where it was");
        Assert.That(server.worldData.CreatingJoinPoint, Is.False, "the join point ended");
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 7 }), "the uploaded world is the stored one");
        Assert.That(lines.Any(l => l.Contains("held players") && l.Contains("send failed")), Is.True, string.Join("\n", lines));
    }

    // ---- M2: Judge ----

    [Test]
    public void Judge_ANpcIdOfTheFactionMemory_IsNotPlayer_NotKnown()
    {
        SelfClaim("carol", 0);

        Assert.That(FactionIdRules.Judge(server, alice, 0), Is.EqualTo(FactionIdVerdict.NotPlayer));
    }

    [Test]
    public void Judge_ANpcIdAnotherPlayerIsHeldIn_IsNotPlayer_NotKnown()
    {
        bob.FactionId = 0;

        Assert.That(FactionIdRules.Judge(server, alice, 0), Is.EqualTo(FactionIdVerdict.NotPlayer));
    }

    [Test]
    public void Judge_TheHostAndSpectatorIds_StayKnown_WhateverTheListSays()
    {
        server.worldData.factionList = List(40, (12, false), (9, false), (30, true));

        Assert.That(FactionIdRules.Judge(server, alice, 12), Is.EqualTo(FactionIdVerdict.Known));
        Assert.That(FactionIdRules.Judge(server, alice, 9), Is.EqualTo(FactionIdVerdict.Known));
    }

    [Test]
    public void Judge_WithNoList_AMemoryIdIsStillKnown()
    {
        server.worldData.factionList = null;
        Assert.That(memory.AddMember("carol", "carol", 0, "console"), Is.True);

        Assert.That(FactionIdRules.Judge(server, alice, 0), Is.EqualTo(FactionIdVerdict.Known));
    }

    // ---- the trust rule: a list never overrides what the server knows as a colony ----

    [Test]
    public void OnJoin_ARememberedColonyTheListCallsNpc_IsLeftAlone_AndTheMemoryIsUnchanged()
    {
        Assert.That(memory.AddMember("carol", "carol", 0, "console"), Is.True);
        memory.SetHome("carol", 0);
        var carol = TestServers.AddPlayingPlayer(server, "carol", false, false);

        server.playerManager.OnJoin(carol);

        Assert.That(carol.FactionId, Is.EqualTo(0));
        Assert.That(memory.IsMember("carol", 0), Is.True);
    }

    [Test]
    public void OnJoin_ARememberedColony_StillGivesThatColony()
    {
        Assert.That(memory.AddMember("carol", "carol", 30, "console"), Is.True);
        memory.SetHome("carol", 30);
        var carol = TestServers.AddPlayingPlayer(server, "carol", false, false);

        server.playerManager.OnJoin(carol);

        Assert.That(carol.FactionId, Is.EqualTo(30));
    }

    [Test]
    public void AFalseList_MarkingARememberedColonyNpc_DemotesNobody_AndLeavesTheMemoryUnchanged()
    {
        server.worldData.factionList = null;
        Assert.That(memory.AddMember("alice", "alice", 30, "console"), Is.True);
        memory.SetHome("alice", 30);
        Assert.That(memory.AddMember("bob", "bob", 31, "console"), Is.True);
        var before = SetFactionPacketsTo(alice);

        TakeUpload((30, false), (31, false), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(30));
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(SetFactionPacketsTo(alice), Is.EqualTo(before));
        Assert.That(memory.IsMember("alice", 30), Is.True);
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(30));
        Assert.That(lines.Any(l => l.Contains("spectator")), Is.False);
    }

    [Test]
    public void ACommandFromAPlayerOfARememberedColony_IsNotDropped_WhateverAFalseListSays()
    {
        Assert.That(memory.AddMember("alice", "alice", 30, "console"), Is.True);
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.factionList = List(40, (30, false), (31, true));

        ((ServerPlayingState)alice.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.Designator, ScheduledCommand.Global, [1]));

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
    }

    // ---- M1: a list is taken while a player is held in an NPC faction ----

    [Test]
    public void AnUpload_MovesAForgedHeldNpcPlayerTheServerDoesNotKnow_ToTheSpectators_WithAPacket_AndOneLogLine()
    {
        server.worldData.factionList = null;
        alice.FactionId = 0;
        var before = SetFactionPacketsTo(bob);

        TakeUpload((0, false), (30, true), (31, true), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(9));
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(SetFactionPacketsTo(bob), Is.EqualTo(before + 1), "everyone is told, as for any move");
        Assert.That(SetFactionPacketsTo(alice), Is.GreaterThan(0));
        Assert.That(lines.Count(l => l.Contains("alice") && l.Contains("faction 0") && l.Contains("spectator")), Is.EqualTo(1));
    }

    [Test]
    public void AnUpload_LeavesThePlayersInColoniesTheHostAndTheSpectatorsAlone()
    {
        server.worldData.factionList = null;
        alice.FactionId = 12;
        bob.FactionId = 9;
        var before = SetFactionPacketsTo(alice);

        TakeUpload((12, false), (9, false), (30, true));

        Assert.That(alice.FactionId, Is.EqualTo(12));
        Assert.That(bob.FactionId, Is.EqualTo(9));
        Assert.That(SetFactionPacketsTo(alice), Is.EqualTo(before));
        Assert.That(lines.Any(l => l.Contains("spectator")), Is.False);
    }

    [Test]
    public void AnUploadWithNoList_MovesNobody()
    {
        server.worldData.factionList = List(40, (0, false));
        alice.FactionId = 0;
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);
        var w = new ByteWriter();
        w.WriteInt32(1);
        w.WriteInt32(3);
        w.WritePrefixedBytes([9]);
        w.WritePrefixedBytes([7]);
        w.WritePrefixedBytes([8]);

        ((ServerPlayingState)bob.conn.StateObj!).HandleWorldDataUpload(new ByteReader(w.ToArray()));

        Assert.That(alice.FactionId, Is.EqualTo(0), "the earlier list stays, and the drop still holds the player");
    }

    // ---- provenance: only a source no player's own move can create makes the server know a colony ----

    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private void SelfClaim(string key, int faction)
    {
        Assert.That(memory.DecideSelfMove(key, faction, 9), Is.EqualTo(SelfMoveVerdict.Claim));
        memory.RecordSelfMove(key, key, faction, SelfMoveVerdict.Claim);
        memory.SetHome(key, faction);
    }

    [Test]
    public void AForgedSelfMoveClaimIntoNpcId0_IsHeldAsASpectator_WhenTheListArrives_AndKeepsItsRecord()
    {
        server.worldData.factionList = null;
        ((ServerPlayingState)alice.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(alice.id, 0));
        Assert.That(alice.FactionId, Is.EqualTo(0), "the forge is accepted in the window with no list");
        Assert.That(memory.IsMember("alice", 0), Is.True);

        TakeUpload((0, false), (30, true), (31, true), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(9));
        Assert.That(memory.IsMember("alice", 0), Is.True, "a list never changes the memory");
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(0));
    }

    [Test]
    public void AReturningAccountWhoseClaimIsInAnNpcFaction_JoinsAsASpectator_AndKeepsItsRecord()
    {
        SelfClaim("carol", 0);
        var carol = TestServers.AddPlayingPlayer(server, "carol", false, false);

        server.playerManager.OnJoin(carol);

        Assert.That(carol.FactionId, Is.EqualTo(9));
        Assert.That(memory.IsMember("carol", 0), Is.True);
        Assert.That(memory.FactionOf("carol"), Is.EqualTo(0));
    }

    [Test]
    public void AFalseList_HoldsAnUnknownColonysMembersOnlyForTheSession_AnHonestListFreesThem()
    {
        SelfClaim("carol", 40);
        server.worldData.factionList = List(50, (40, false), (9, true));
        var carol = TestServers.AddPlayingPlayer(server, "carol", false, false);
        server.playerManager.OnJoin(carol);
        Assert.That(carol.FactionId, Is.EqualTo(9), "held as a spectator while the list says NPC");

        server.worldData.factionList = List(50, (40, true), (9, true));
        var again = TestServers.AddPlayingPlayer(server, "carol", false, false);
        server.playerManager.OnJoin(again);

        Assert.That(again.FactionId, Is.EqualTo(40), "nothing persistent was lost");
        Assert.That(memory.IsMember("carol", 40), Is.True);
    }

    private MapOwnership AttachOwners()
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);
        var owners = MapOwnership.Load(Path.Combine(dir.Path, "Saved"), () => Clock, () => 8);
        LagFixtures.AttachOffline(server, owners, true);
        return owners;
    }

    [Test]
    public void AColonyWithAnAdminAssignedMap_IsNeverHeld_EvenByAFalseList()
    {
        server.worldData.factionList = null;
        SelfClaim("alice", 30);
        AttachOwners().Assign(5, 30, "console", 0);

        TakeUpload((30, false), (31, true), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(30));
        Assert.That(memory.IsMember("alice", 30), Is.True);
        Assert.That(lines.Any(l => l.Contains("faction 30") && l.Contains("knows it as a colony")), Is.True);
    }

    [Test]
    public void AColonyWithAMapClaimedByAVouchedMember_IsNeverHeld_EvenByAFalseList()
    {
        server.worldData.factionList = null;
        Assert.That(memory.AddMember("alice", "alice", 30, "console"), Is.True);
        AttachOwners().Claim(5, 30, "alice", 0);

        TakeUpload((30, false), (31, true), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(30));
    }

    [Test]
    public void AMapClaimedByAnUnvouchedSelfClaim_DoesNotMakeAColonyKnown()
    {
        server.worldData.factionList = null;
        SelfClaim("alice", 30);
        AttachOwners().Claim(5, 30, "alice", 0);

        TakeUpload((30, false), (31, true), (9, true));

        Assert.That(alice.FactionId, Is.EqualTo(9));
    }

    [Test]
    public void AForgedMembersClaimOfAnyMap_LiveOrNot_DoesNotMakeTheColonyKnown_AndTheListStillHoldsThem()
    {
        server.worldData.factionList = null;
        server.worldData.mapData[5] = [1];
        var owners = AttachOwners();
        ((ServerPlayingState)alice.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(alice.id, 0));
        Assert.That(alice.FactionId, Is.EqualTo(0));

        // The opus probe: the claim of a map the server does not know, and of a real one, by the unvouched self-claim.
        alice.currentMapId = 777;
        server.HandleChatCommand(alice, "offline claim 777");
        owners.Claim(5, 0, "alice", 0);
        Assert.That(FactionIdRules.IsServerKnownColony(server, 0), Is.False);

        TakeUpload((0, false), (30, true), (31, true), (9, true));
        Assert.That(alice.FactionId, Is.EqualTo(9));
        alice.FactionId = 0;
        var stored = server.worldData.mapCmds.GetValueOrDefault(ScheduledCommand.Global)?.Count ?? 0;
        ((ServerPlayingState)alice.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.Designator, ScheduledCommand.Global, [1]));
        Assert.That(server.worldData.mapCmds.GetValueOrDefault(ScheduledCommand.Global)?.Count ?? 0, Is.EqualTo(stored),
            "the command was dropped");
    }

    [Test]
    public void AnAutoClaimOfAMapNotYetInMapData_ByAnHonestMember_IsAccepted()
    {
        var owners = AttachOwners();
        Assert.That(memory.AddMember("alice", "alice", 30, "console"), Is.True);
        alice.currentMapId = 7;
        Assert.That(server.worldData.mapData.ContainsKey(7), Is.False);

        server.HandleChatCommand(alice, "offline claim 7 auto");

        Assert.That(owners.OwnerOf(7), Is.EqualTo(30));
    }

    [Test]
    public void AClaimFromAFactionTheListCallsNpc_IsRefused()
    {
        server.worldData.mapData[5] = [1];
        var owners = AttachOwners();
        alice.FactionId = 0;
        SelfClaim("alice", 0);
        alice.currentMapId = 5;
        server.worldData.factionList = List(40, (0, false), (30, true));

        server.HandleChatCommand(alice, "offline claim 5");

        Assert.That(owners.Get(5), Is.Null);
    }

    [Test]
    public void AVouchedColonyTheListMarksNpc_CanStillClaimALiveMap_AnUnvouchedOneIsRefused()
    {
        server.worldData.mapData[5] = [1];
        server.worldData.mapData[6] = [1];
        var owners = AttachOwners();
        Assert.That(memory.AddMember("alice", "alice", 30, "console"), Is.True);
        SelfClaim("bob", 31);
        server.worldData.factionList = List(40, (30, false), (31, false), (9, true));
        alice.currentMapId = 5;
        bob.currentMapId = 6;

        server.HandleChatCommand(alice, "offline claim 5");
        server.HandleChatCommand(bob, "offline claim 6");

        Assert.That(owners.OwnerOf(5), Is.EqualTo(30));
        Assert.That(owners.Get(6), Is.Null);
    }

    [Test]
    public void Judge_NeverRefusesAMoveIntoAColonyTheServerKnows_WhateverAFalseListSays()
    {
        Assert.That(memory.AddMember("bob", "bob", 31, "console"), Is.True);
        server.worldData.factionList = List(40, (31, false), (30, true));

        Assert.That(FactionIdRules.Judge(server, alice, 31), Is.EqualTo(FactionIdVerdict.Known));
    }

    [Test]
    public void TheContradictionIsLoggedOncePerFactionAndRun_NotOncePerJoinPoint()
    {
        server.worldData.factionList = null;
        Assert.That(memory.AddMember("bob", "bob", 31, "console"), Is.True);

        TakeUpload((31, false), (30, true), (9, true));
        TakeUpload((31, false), (30, true), (9, true));

        Assert.That(lines.Count(l => l.Contains("faction 31") && l.Contains("knows it as a colony")), Is.EqualTo(1));
    }

    [Test]
    public void AnAdminRecordedMembership_IsNeverDemotedOrRemoved_EvenByAFalseList_AndLogsTheContradiction()
    {
        server.worldData.factionList = null;
        Assert.That(memory.AddMember("bob", "bob", 31, "console"), Is.True);
        memory.SetHome("bob", 31);

        TakeUpload((31, false), (30, true), (9, true));

        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(lines.Count(l => l.Contains("faction 31") && l.Contains("knows it as a colony")), Is.EqualTo(1));
    }

    [Test]
    public void AnOldMemoryFileWithoutProvenance_LoadsSafely_EveryMemberIsAClaim_AndProvenanceRoundTrips()
    {
        var saved = Path.Combine(dir.Path, "Saved");
        File.WriteAllText(Path.Combine(saved, "factions.toml"),
            string.Join(Environment.NewLine, "version = 1", "", "[factions.50]", "since = 0", "members = [\"dave\"]", "claimedBy = \"dave\"", "",
                "[homes]", "dave = 50", ""));
        var old = new FactionMemory(server, saved, FactionMemoryMode.Remember);

        old.Load(100);

        Assert.That(old.IsMember("dave", 50), Is.True);
        Assert.That(old.IsVouched(50), Is.False);

        Assert.That(old.AddMember("dave", "dave", 50, "console"), Is.True);
        var reread = new FactionMemory(server, saved, FactionMemoryMode.Remember);
        reread.Load(100);
        Assert.That(reread.IsVouched(50), Is.True);
    }
}
