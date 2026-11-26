using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class SetFactionOwnershipTest
{
    private const int Host = 12;
    private const int Spectators = 9;
    private const string F1 = "That colony belongs to other players. A member can let you in with /faction invite <your name>.";
    private const string F2 = "You have claimed 2 colonies already. An admin can release one with /faction remove.";
    private const string F3 = "The server's colony list is full. Tell an admin.";

    private TempDataDir dir = null!;
    private string saved = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private List<string> info = null!;
    private List<string> error = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        error = [];
        ServerLog.error = error.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spectators;
        server.gameTimer = 700;
        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        server.factionMemory = memory;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
        Assert.That(error, Is.Empty, "no test of this fixture expects an error line");
    }

    private ServerPlayer Player(string name, bool admin = false)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, true, admin);
        p.FactionId = Spectators;
        return p;
    }

    private static void Move(ServerPlayer sender, ServerPlayer target, int faction) =>
        ((ServerPlayingState)sender.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(target.id, faction));

    private static void Move(ServerPlayer p, int faction) => Move(p, p, faction);

    private static CapturingConnection C(ServerPlayer p) => AccountTestPlayers.Conn(p);

    private void Member(string key, int faction)
    {
        memory.AddMember(key, key, faction, "console");
        memory.SetHome(key, faction);
    }

    [Test]
    public void ToTheSpectators_IsAllowed_AndTheHomeStays()
    {
        Member("alice", 31);
        var alice = Player("alice");
        alice.FactionId = 31;
        Move(alice, Spectators);
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(31));
    }

    [Test]
    public void ToOwnColony_IsAllowed_AndBecomesTheHome()
    {
        memory.AddMember("alice", "alice", 31, "console");
        memory.AddMember("alice", "alice", 40, "console");
        memory.SetHome("alice", 31);
        var alice = Player("alice");
        Move(alice, 40);
        Assert.That(alice.FactionId, Is.EqualTo(40));
        for (var i = 0; i < 10; i++) memory.OnSecond();
        var reread = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        reread.Load(1000);
        Assert.That(reread.FactionOf("alice"), Is.EqualTo(40));
    }

    [Test]
    public void ToAMemberlessFaction_IsAClaim()
    {
        var alice = Player("alice");
        Move(alice, 40);
        Assert.That(alice.FactionId, Is.EqualTo(40));
        Assert.That(info, Does.Contain("Faction 40 claimed by alice at tick 700."));
        Assert.That(memory.ClaimedBy(40), Is.EqualTo("alice"));
    }

    [TestCase(FactionMemoryMode.Owned)]
    [TestCase(FactionMemoryMode.Remember)]
    public void SelfClaimOfTheEmptyHostFaction_ByANonAdmin_IsRefusedWithF1(FactionMemoryMode mode)
    {
        memory.Mode = mode;
        var carol = Player("carol");
        Move(carol, Host);
        Assert.That(carol.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(carol).ChatMessages, Does.Contain(F1));
        Assert.That(C(carol).FactionPackets.Last(), Is.EqualTo((carol.id, Spectators)));
        Assert.That(memory.IsMember("carol", Host), Is.False);
        Assert.That(memory.ClaimedBy(Host), Is.Null);
    }

    [TestCase(FactionMemoryMode.Owned)]
    [TestCase(FactionMemoryMode.Remember)]
    public void SelfMoveToTheEmptyHostFaction_ByANonAdminAtTheClaimLimit_IsRefusedWithF1(FactionMemoryMode mode)
    {
        memory.Mode = mode;
        var carol = Player("carol");
        Move(carol, 40);
        Move(carol, 41);
        Move(carol, Spectators);
        Assert.That(memory.ClaimedBy(40), Is.EqualTo("carol"));
        Assert.That(memory.ClaimedBy(41), Is.EqualTo("carol"));

        Move(carol, Host);
        Assert.That(carol.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(carol).ChatMessages, Does.Contain(F1));
        Assert.That(C(carol).FactionPackets.Last(), Is.EqualTo((carol.id, Spectators)));
        Assert.That(memory.IsMember("carol", Host), Is.False);
    }

    [TestCase(FactionMemoryMode.Owned)]
    [TestCase(FactionMemoryMode.Remember)]
    public void SelfMoveToTheEmptyHostFaction_ByANonAdminHoldingEightMemberships_IsRefusedWithF1(FactionMemoryMode mode)
    {
        memory.Mode = mode;
        for (var i = 0; i < FactionMemory.MaxMemberships; i++) memory.AddMember("carol", "carol", 50 + i, "console");
        var carol = Player("carol");

        Move(carol, Host);
        Assert.That(carol.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(carol).ChatMessages, Does.Contain(F1));
        Assert.That(C(carol).FactionPackets.Last(), Is.EqualTo((carol.id, Spectators)));
        Assert.That(memory.IsMember("carol", Host), Is.False);
    }

    [TestCase(FactionMemoryMode.Owned)]
    [TestCase(FactionMemoryMode.Remember)]
    public void SelfClaimOfTheEmptyHostFaction_ByAVerifiedAdmin_IsRecorded(FactionMemoryMode mode)
    {
        memory.Mode = mode;
        var dylan = Player("dylan", admin: true);
        Move(dylan, Host);
        Assert.That(dylan.FactionId, Is.EqualTo(Host));
        Assert.That(memory.IsMember("dylan", Host), Is.True);
        Assert.That(memory.ClaimedBy(Host), Is.EqualTo("dylan"));
    }

    [Test]
    public void AMemberOfTheHostFaction_MovesBackFreely()
    {
        Member("alice", Host);
        var alice = Player("alice");
        Move(alice, Spectators);
        Move(alice, Host);
        Assert.That(alice.FactionId, Is.EqualTo(Host));
        Assert.That(C(alice).ChatMessages, Does.Not.Contain(F1));
    }

    [Test]
    public void ThirdClaim_IsRefusedWithF2()
    {
        var alice = Player("alice");
        Move(alice, 40);
        Move(alice, 41);
        var before = C(alice).Sent.Count;
        Move(alice, 42);
        Assert.That(alice.FactionId, Is.EqualTo(41));
        Assert.That(C(alice).ChatMessages, Does.Contain(F2));
        Assert.That(C(alice).FactionPackets.Last(), Is.EqualTo((alice.id, 41)));
        Assert.That(C(alice).Sent.Count, Is.GreaterThan(before));
        Assert.That(info, Has.Some.EqualTo("Refused: alice could not enter faction 42: 2 claims already."));
    }

    [Test]
    public void ToAnotherColony_IsRefusedWithF1()
    {
        Member("alice", 31);
        var carol = Player("carol");
        Move(carol, 31);
        Assert.That(carol.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(carol).ChatMessages, Does.Contain(F1));
        Assert.That(C(carol).FactionPackets.Last(), Is.EqualTo((carol.id, Spectators)));
        Assert.That(info, Does.Contain("Refused: carol tried to enter faction 31. Members: alice."));
    }

    [Test]
    public void AtTheColonyLimit_IsRefusedWithF3()
    {
        for (var i = 0; i < FactionMemory.MaxColonies; i++)
            memory.AddMember("pl" + i.ToString("D3"), "pl" + i, 100 + i, "console");
        var alice = Player("alice");
        Move(alice, 40);
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(alice).ChatMessages, Does.Contain(F3));
        Assert.That(info, Does.Contain("Refused: alice could not enter faction 40: the colony list is full."));
    }

    [Test]
    public void RefusalLines_AreLimitedPerPlayer()
    {
        Member("alice", 31);
        var carol = Player("carol");
        Move(carol, 31);
        Move(carol, 31);
        Assert.That(info.Count(l => l.StartsWith("Refused: carol tried")), Is.EqualTo(1));
        Assert.That(C(carol).ChatMessages.Count(m => m == F1), Is.EqualTo(2));
        Assert.That(C(carol).FactionPackets.Count, Is.EqualTo(2));
        for (var i = 0; i < FactionMemory.RefusalLogSeconds; i++) memory.OnSecond();
        Move(carol, 31);
        Assert.That(info.Count(l => l.StartsWith("Refused: carol tried")), Is.EqualTo(2));
    }

    [Test]
    public void Remember_AllowsAndRecords()
    {
        memory.Mode = FactionMemoryMode.Remember;
        Member("alice", 31);
        var carol = Player("carol");
        Move(carol, 31);
        Assert.That(carol.FactionId, Is.EqualTo(31));
        Assert.That(memory.IsMember("carol", 31), Is.True);
    }

    [Test]
    public void Remember_AtALimit_AllowsWithoutRecording()
    {
        memory.Mode = FactionMemoryMode.Remember;
        var alice = Player("alice");
        Move(alice, 40);
        Move(alice, 41);
        Move(alice, 42);
        Assert.That(alice.FactionId, Is.EqualTo(42));
        Assert.That(memory.IsMember("alice", 42), Is.False);
        Assert.That(info, Does.Contain("Not recorded: alice in faction 42: 2 claims already."));
    }

    [Test]
    public void TurningOwnershipOn_KeepsEachPlayerInTheirColony()
    {
        memory.Mode = FactionMemoryMode.Remember;
        var alice = Player("alice");
        var carol = Player("carol");
        Move(alice, 31);
        Move(carol, 40);
        memory.Mode = FactionMemoryMode.Owned;
        Move(alice, 40);
        Move(carol, 31);
        Assert.That(alice.FactionId, Is.EqualTo(31));
        Assert.That(carol.FactionId, Is.EqualTo(40));
    }

    [Test]
    public void AdminMovesAPlayer_ToAKnownColony()
    {
        Member("dylan", 31);
        var admin = Player("admin", admin: true);
        var bob = Player("bob");
        Move(admin, bob, 31);
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
    }

    [Test]
    public void AdminMove_ToAnUnknownId_IsRefused()
    {
        var admin = Player("admin", admin: true);
        var bob = Player("bob");
        Move(admin, bob, 77);
        Assert.That(bob.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(admin).ChatMessages, Does.Contain("Unknown faction id 77."));
    }

    [Test]
    public void NonAdmin_CannotMoveAnotherPlayer()
    {
        Member("dylan", 31);
        var carol = Player("carol");
        var bob = Player("bob");
        Move(carol, bob, 31);
        Assert.That(bob.FactionId, Is.EqualTo(Spectators));
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    [Test]
    public void InvitedPlayer_EntersOnTheClick_UnderOwned()
    {
        Member("alice", 31);
        Player("alice");
        var bob = Player("bob");
        memory.AddInvite("alice", "alice", "bob", "bob", 31);
        Move(bob, 31);
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(C(bob).ChatMessages, Does.Not.Contain(F1));
        Assert.That(info, Does.Contain("bob joined faction 31 on alice's invite."));
    }

    [Test]
    public void InvitedPlayer_EntersUnderRemember_AndTheInviteIsUsed()
    {
        memory.Mode = FactionMemoryMode.Remember;
        Member("alice", 31);
        var bob = Player("bob");
        memory.AddInvite("alice", "alice", "bob", "bob", 31);
        Move(bob, 31);
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.HasInvite("bob", 31), Is.False);
    }

    [Test]
    public void ExpiredInvite_IsRefusedWithF1()
    {
        Member("alice", 31);
        var bob = Player("bob");
        memory.AddInvite("alice", "alice", "bob", "bob", 31);
        for (var i = 0; i < 600; i++) memory.OnSecond();
        Move(bob, 31);
        Assert.That(C(bob).ChatMessages, Does.Contain(F1));
        Assert.That(C(bob).FactionPackets.Last(), Is.EqualTo((bob.id, Spectators)));
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    [Test]
    public void InviteFromAPlayerWhoLeft_IsRefusedWithF1()
    {
        Member("alice", 31);
        Member("carol", 31);
        var bob = Player("bob");
        memory.AddInvite("alice", "alice", "bob", "bob", 31);
        memory.RemoveMember("alice", "alice", 31, "console");
        Move(bob, 31);
        Assert.That(C(bob).ChatMessages, Does.Contain(F1));
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    [Test]
    public void InvitedPlayerAtTheMembershipLimit_GetsF3_AndKeepsTheInvite()
    {
        Member("alice", 31);
        var bob = Player("bob");
        memory.AddInvite("alice", "alice", "bob", "bob", 31);
        for (var i = 0; i < FactionMemory.MaxMemberships; i++) memory.AddMember("bob", "bob", 100 + i, "console");
        Move(bob, 31);
        Assert.That(C(bob).ChatMessages, Does.Contain(F3));
        Assert.That(C(bob).FactionPackets.Last(), Is.EqualTo((bob.id, Spectators)));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    [Test]
    public void AdminMoveToTheSpectators_RecordsNothing()
    {
        Member("alice", 31);
        var alice = Player("alice");
        alice.FactionId = 31;
        var dylan = Player("dylan", admin: true);
        Move(dylan, alice, Spectators);
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(memory.IsMember("alice", 31), Is.True);
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(31));
    }

    [Test]
    public void AdminMoveAtALimit_AnswersF3ToTheAdmin()
    {
        Member("carol", 31);
        for (var i = 0; i < FactionMemory.MaxMemberships; i++) memory.AddMember("alice", "alice", 100 + i, "console");
        var alice = Player("alice");
        var dylan = Player("dylan", admin: true);
        Move(dylan, alice, 31);
        Assert.That(C(dylan).ChatMessages, Does.Contain(F3));
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void AdminMoveOfAPlayerWithoutAnIdentity_SkipsTheMemory()
    {
        Member("carol", 31);
        var alice = Player("alice");
        alice.Identity = null;
        var dylan = Player("dylan", admin: true);
        Move(dylan, alice, 31);
        Assert.That(alice.FactionId, Is.EqualTo(31));
        Assert.That(memory.MembersOf(31), Is.EqualTo(new[] { "carol" }));
    }
}
