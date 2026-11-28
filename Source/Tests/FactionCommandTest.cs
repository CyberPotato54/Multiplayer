using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class FactionCommandTest
{
    private const int Host = 12;
    private const int Spectators = 9;
    private const string BadName = "A name is 3 to 15 letters, digits or underscores.";
    private const string Usage = "Usage: faction list | faction add <name> <id> | faction remove <name> <id> | faction invite <name> | faction leave";

    private TempDataDir dir = null!;
    private string saved = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        error = [];
        ServerLog.error = error.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        console = new PrivateRecordingChatSource();
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spectators;
        server.gameTimer = 700;
        events = new EventRecorder(server);
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
        [
            new Account("dylan", "Dylan", Created: "2026-11-01"),
            new Account("alice", "Alice", Created: "2026-11-01"),
            new Account("carol", "Carol", Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
        ]));
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        server.factionMemory = memory;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
        Assert.That(error, Is.Empty, "no test of this fixture expects an error line");
    }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private string Last() => console.Messages[^1];

    private void Member(string key, string name, int faction, bool home = true)
    {
        memory.AddMember(key, name, faction, "console");
        if (home) memory.SetHome(key, faction);
    }

    private ServerPlayer Player(string name, bool admin = false, int faction = Spectators)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, true, admin);
        p.FactionId = faction;
        return p;
    }

    private static void Move(ServerPlayer p, int faction) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(p.id, faction));

    private static CapturingConnection C(ServerPlayer p) => AccountTestPlayers.Conn(p);

    private string FilePath => Path.Combine(saved, FactionMemory.FileName);

    [Test]
    public void List_ShowsTheFirstColonyClaimsAndSpectators()
    {
        Member("dylan", "Dylan", 12);
        Member("alice", "Alice", 31);
        Member("carol", "Carol", 31);
        memory.RecordSelfMove("bob", "Bob", 40, SelfMoveVerdict.Claim);
        Run(console, "faction list");
        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "Faction 12 (first colony): Dylan", "Faction 31: Alice, Carol", "Faction 40: Bob (claimed by Bob)",
            "Faction 9 (spectators)"
        }));

        console.Messages.Clear();
        server.factionMemory = new FactionMemory(server, Path.Combine(dir.Path, "Other"), FactionMemoryMode.Owned);
        Run(console, "faction list");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Faction 12 (first colony): no members", "Faction 9 (spectators)" }));
    }

    [Test]
    public void List_LeavesOutAnEntryWithoutMembers()
    {
        memory.RecordSelfMove("bob", "Bob", 40, SelfMoveVerdict.Claim);
        memory.RemoveMember("bob", "Bob", 40, "console");
        Run(console, "faction list");
        Assert.That(console.Messages.Any(m => m.StartsWith("Faction 40")), Is.False);
        Assert.That(console.Messages, Is.Not.Empty);
    }

    [Test]
    public void Add_MakesAMember_AndMovesAnOnlinePlayer()
    {
        Member("alice", "Alice", 31);
        var bob = Player("bob");
        Run(console, "faction add bob 31");
        Assert.That(Last(), Is.EqualTo("Bob is now a member of faction 31."));
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(C(bob).FactionPackets, Does.Contain((bob.id, 31)));
    }

    [Test]
    public void Add_UnknownId_IsRefused()
    {
        Run(console, "faction add bob 77");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Unknown faction id 77." }));
        Assert.That(memory.IsMember("bob", 77), Is.False);
    }

    [Test]
    public void Add_AtALimit_AnswersF3()
    {
        for (var i = 0; i < FactionMemory.MaxMemberships; i++) memory.AddMember("bob", "Bob", 100 + i, "console");
        Member("alice", "Alice", 31);
        Run(console, "faction add bob 31");
        Assert.That(console.Failures, Is.EqualTo(new[] { FactionTexts.Full }));
    }

    [Test]
    public void Add_InvalidName_IsRefused()
    {
        Member("alice", "Alice", 31);
        Run(console, "faction add Bob-1 31");
        Assert.That(Last(), Is.EqualTo(BadName));
        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(memory.MembersOf(31), Is.EqualTo(new[] { "alice" }));
    }

    [Test]
    public void Add_NonIntegerId_GivesTheUsage()
    {
        Run(console, "faction add bob x");
        Assert.That(Last(), Is.EqualTo(Usage));
    }

    [Test]
    public void Add_OfAPlayerWhoIsNotPlaying_RecordsWithoutAPacket()
    {
        Member("alice", "Alice", 31);
        var bob = AccountTestPlayers.AddJoining(server, "bob");
        Run(console, "faction add bob 31");
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(C(bob).Sent.Any(s => s.Id == Packets.Server_SetFaction), Is.False);
    }

    // The server puts a joiner's connection in ServerPlaying as soon as it has sent the world
    // (ServerLoadingState.RunState); the status stays Simulating until Client_WorldReady. A faction add in between
    // reaches a client whose game still loads. That client records the faction and sets it when its load ends
    // (LoadWindowWiringTest, A204).
    [Test]
    public void Add_OfAPlayerWhoseGameStillLoads_SendsThePacket()
    {
        Member("alice", "Alice", 31);
        var bob = Player("bob");
        bob.status = PlayerStatus.Simulating;
        Run(console, "faction add bob 31");
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(C(bob).FactionPackets, Is.EqualTo(new[] { (bob.id, 31) }));
    }

    [Test]
    public void Remove_EndsTheMembershipAndTheClaim_AndMovesToTheSpectators()
    {
        memory.RecordSelfMove("bob", "Bob", 40, SelfMoveVerdict.Claim);
        var bob = Player("bob", faction: 40);
        Run(console, "faction remove bob 40");
        Assert.That(Last(), Is.EqualTo("Bob is no longer a member of faction 40."));
        Assert.That(memory.IsMember("bob", 40), Is.False);
        Assert.That(memory.ClaimedBy(40), Is.Null);
        Assert.That(bob.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(bob).FactionPackets, Does.Contain((bob.id, Spectators)));
    }

    [Test]
    public void Remove_OfANonMember_IsRefused()
    {
        Run(console, "faction remove bob 40");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Bob is not a member of faction 40." }));
    }

    [Test]
    public void Invite_NeedsMembership()
    {
        Player("bob");
        var alice = Player("alice");
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("You are not in a colony of your own."));

        alice.FactionId = 31;
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("You are not in a colony of your own."));

        Run(console, "faction invite bob");
        Assert.That(Last(), Is.EqualTo("You are not in a colony of your own."));
    }

    [Test]
    public void Invite_NeedsAnOnlineTarget()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("bob is not online."));
        Run(alice, "faction invite b-b");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo(BadName));
    }

    [Test]
    public void Invite_OfAJoiningPlayer_IsRefused()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        var bob = AccountTestPlayers.AddJoining(server, "bob");
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("bob is not online."));
        Assert.That(C(bob).ChatMessages, Is.Empty);
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    private const string I2For31 = "Alice invites you to faction 31. Use Join in the faction list within 10 minutes.";
    private const string NotInColony = "You are not in a colony of your own.";
    private const string NotLoggedIn = "You are not logged in to an account. Join again first.";

    [Test]
    public void Invite_RecordsAPendingInvite_AndTellsTheTarget()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        var bob = Player("bob");
        File.Delete(FilePath);
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("Bob may now join your colony."));
        Assert.That(C(bob).ChatMessages[^1], Is.EqualTo(I2For31));
        Assert.That(memory.IsMember("bob", 31), Is.False);
        Assert.That(File.Exists(FilePath), Is.False);

        Move(bob, 31);
        Assert.That(bob.FactionId, Is.EqualTo(31));
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(info, Does.Contain("bob joined faction 31 on Alice's invite."));
    }

    [Test]
    public void Invite_Repeated_TellsTheTargetOnce()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        var bob = Player("bob");
        Run(alice, "faction invite bob");
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages.Count(m => m == "Bob may now join your colony."), Is.EqualTo(2));
        Assert.That(C(bob).ChatMessages.Count(m => m == I2For31), Is.EqualTo(1));
        Assert.That(C(bob).ChatMessages, Has.Count.EqualTo(1));
        Assert.That(info.Count(l => l == "Alice invited Bob to faction 31."), Is.EqualTo(1));
    }

    [Test]
    public void Invite_OfAMember_RepliesAndInvitesNobody()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        var bob = Player("bob");
        Member("bob", "Bob", 31);
        File.Delete(FilePath);
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("Bob is a member of faction 31 already."));
        Assert.That(C(bob).ChatMessages, Is.Empty);
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(File.Exists(FilePath), Is.False);
    }

    [Test]
    public void Invites_NeverFillAnotherPlayersMemberships()
    {
        var alice = Player("alice");
        Player("bob");
        for (var id = 100; id < 108; id++)
        {
            Member("alice", "Alice", id, home: false);
            alice.FactionId = id;
            Run(alice, "faction invite bob");
            Assert.That(memory.HasInvite("bob", id), Is.True, "invite " + id);
        }

        for (var id = 100; id < 108; id++) Assert.That(memory.IsMember("bob", id), Is.False, id.ToString());
    }

    [Test]
    public void Invite_ByAPlayerNotLoggedIn_IsRefusedWithAccountsOn()
    {
        Member("alice", "Alice", 31);
        var alice = AccountTestPlayers.AddPlaying(server, "alice", verified: false);
        alice.FactionId = 31;
        Player("bob");
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo(NotLoggedIn));
        Assert.That(memory.HasInvite("bob", 31), Is.False);
    }

    [Test]
    public void Invite_OfAPlayerNotLoggedIn_IsRefusedWithAccountsOn()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        AccountTestPlayers.AddPlaying(server, "bob", verified: false);
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1],
            Is.EqualTo("Bob is not logged in to an account. Invite Bob after they join again."));
        Assert.That(memory.HasInvite("bob", 31), Is.False);
    }

    [Test]
    public void Invite_WithAccountsOff_WorksOnNames()
    {
        server.accounts = null;
        Member("alice", "Alice", 31);
        var alice = AccountTestPlayers.AddPlaying(server, "alice", verified: false);
        alice.FactionId = 31;
        var bob = AccountTestPlayers.AddPlaying(server, "bob", verified: false);
        bob.FactionId = Spectators;
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo("bob may now join your colony."));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        Assert.That(memory.IsMember("bob", 31), Is.False);
    }

    [Test]
    public void Invite_AtALimit_AnswersF3()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        Player("bob");
        for (var i = 0; i < FactionMemory.MaxMemberships; i++) memory.AddMember("bob", "Bob", 100 + i, "console");
        Run(alice, "faction invite bob");
        Assert.That(C(alice).ChatMessages[^1], Is.EqualTo(FactionTexts.Full));
    }

    [Test]
    public void Leave_EndsTheMembershipAndTheClaim_AndMovesToTheSpectators()
    {
        memory.RecordSelfMove("carol", "Carol", 31, SelfMoveVerdict.Claim);
        memory.AddMember("alice", "Alice", 31, "console");
        var carol = Player("carol", faction: 31);
        Run(carol, "faction leave");
        Assert.That(C(carol).ChatMessages[^1], Is.EqualTo("You left faction 31."));
        Assert.That(memory.IsMember("carol", 31), Is.False);
        Assert.That(memory.ClaimedBy(31), Is.Null);
        Assert.That(memory.FactionOf("carol"), Is.Null);
        Assert.That(carol.FactionId, Is.EqualTo(Spectators));
        Assert.That(C(carol).FactionPackets, Does.Contain((carol.id, Spectators)));
        Assert.That(info, Does.Contain("Carol is no longer a member of faction 31, by Carol."));
    }

    [Test]
    public void Leave_AgainWithinAMinute_IsRefusedWithI9()
    {
        Member("alice", "Alice", 31);
        Member("alice", "Alice", 40);
        Member("carol", "Carol", 31);
        Member("carol", "Carol", 40, home: false);
        var carol = Player("carol", faction: 31);
        Run(carol, "faction leave");
        carol.FactionId = 40;
        Run(carol, "faction leave");
        Assert.That(C(carol).ChatMessages[^2], Is.EqualTo("You left faction 31."));
        Assert.That(C(carol).ChatMessages[^1],
            Is.EqualTo("You can leave a colony once a minute. Try again in 60 seconds."));
        Assert.That(memory.IsMember("carol", 40), Is.True);
        Assert.That(carol.FactionId, Is.EqualTo(40));
        Assert.That(info.Count(l => l.StartsWith("Carol is no longer a member")), Is.EqualTo(1));
    }

    [Test]
    public void Leave_ByTheLastMember_IsRefused()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        Run(alice, "faction leave");
        Assert.That(C(alice).ChatMessages[^1],
            Is.EqualTo("You are the last member of faction 31. An admin can remove you with /faction remove."));
        Assert.That(memory.IsMember("alice", 31), Is.True);
    }

    [Test]
    public void Leave_OutsideAColonyOfYourOwn_IsRefused()
    {
        var bob = Player("bob");
        Run(bob, "faction leave");
        bob.FactionId = 40;
        Run(bob, "faction leave");
        Run(console, "faction leave");
        Member("carol", "Carol", 31);
        var carol = Player("carol", faction: 31);
        carol.Identity = null;
        Run(carol, "faction leave");
        Assert.That(C(bob).ChatMessages, Is.EqualTo(new[] { NotInColony, NotInColony }));
        Assert.That(console.Failures, Is.EqualTo(new[] { NotInColony }));
        Assert.That(C(carol).ChatMessages[^1], Is.EqualTo(NotInColony));
        Assert.That(memory.IsMember("carol", 31), Is.True);
    }

    [Test]
    public void Leave_ByAPlayerNotLoggedIn_IsRefusedWithAccountsOn()
    {
        Member("alice", "Alice", 31);
        Member("carol", "Carol", 31);
        var carol = AccountTestPlayers.AddPlaying(server, "carol", verified: false);
        carol.FactionId = 31;
        Run(carol, "faction leave");
        Assert.That(C(carol).ChatMessages[^1], Is.EqualTo(NotLoggedIn));
        Assert.That(memory.IsMember("carol", 31), Is.True);
    }

    [Test]
    public void Add_ToTheSpectators_IsRefused()
    {
        Run(console, "faction add bob 9");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Faction 9 is the spectators, which have no members." }));
        Assert.That(memory.IsMember("bob", 9), Is.False);
    }

    [Test]
    public void Add_OfAPlayerAlreadyInThatFaction_SendsNoPacket()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        var bob = Player("bob", faction: 31);
        Run(console, "faction add bob 31");
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(C(bob).Sent.Any(s => s.Id == Packets.Server_SetFaction), Is.False);
        Assert.That(C(alice).Sent.Any(s => s.Id == Packets.Server_SetFaction), Is.False);
    }

    [Test]
    public void Remove_OfAPlayerNotPlayingOrElsewhere_SendsNoPacket()
    {
        Member("alice", "Alice", 31);
        var alice = Player("alice", faction: 31);
        Member("bob", "Bob", 40);
        var bob = AccountTestPlayers.AddJoining(server, "bob");
        bob.FactionId = 40;
        Member("carol", "Carol", 40);
        Member("carol", "Carol", 41);
        var carol = Player("carol", faction: 41);
        Run(console, "faction remove bob 40");
        Run(console, "faction remove carol 40");
        Assert.That(memory.IsMember("bob", 40), Is.False);
        Assert.That(memory.IsMember("carol", 40), Is.False);
        Assert.That(bob.FactionId, Is.EqualTo(40));
        Assert.That(carol.FactionId, Is.EqualTo(41));
        Assert.That(C(alice).Sent.Any(s => s.Id == Packets.Server_SetFaction), Is.False);
    }

    [Test]
    public void ListAddRemove_NeedAdmin()
    {
        Member("alice", "Alice", 31);
        var bob = Player("bob");
        foreach (var line in new[] { "faction list", "faction add bob 31", "faction remove alice 31" })
        {
            Run(bob, line);
            Assert.That(C(bob).ChatMessages[^1], Is.EqualTo("No permission"), line);
        }

        Assert.That(memory.IsMember("alice", 31), Is.True);
        Assert.That(memory.IsMember("bob", 31), Is.False);

        var dylan = Player("dylan", admin: true);
        Run(dylan, "faction list");
        Assert.That(C(dylan).ChatMessages[^1], Is.EqualTo("Faction 9 (spectators)"));
    }

    [Test]
    public void UsageLines()
    {
        Run(console, "faction");
        Run(console, "faction frob");
        Run(console, "faction list extra");
        Assert.That(console.Failures, Is.EqualTo(new[] { Usage, Usage, Usage }));
    }

    [Test]
    public void MemoryOff_AnswersOff()
    {
        server.factionMemory = null;
        Run(console, "faction list");
        Run(console, "faction invite bob");
        Run(console, "faction leave");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "The faction memory is off on this server.", "The faction memory is off on this server.",
            "The faction memory is off on this server."
        }));
    }

    [Test]
    public void Hosted_IsNotUsable()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("faction", out var found), Is.True);
        Assert.That(found.CanUse(host), Is.False);
    }
}
