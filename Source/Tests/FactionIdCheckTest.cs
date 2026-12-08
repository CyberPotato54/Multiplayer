using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Final sweep M-3 and SEC1 N1 (A266 lane B): the faction id of Client_SetFaction. Every faction of a world has an id of
// 0 or more, and every command a player sends goes out under that player's faction, so a standalone server refuses a
// move into a negative id from anyone, an admin included.
[TestFixture]
public class FactionIdCheckTest
{
    private const int Host = 12;
    private const int Spectators = 9;
    private const int Gap = FactionIdRules.MaxNewIdGap;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private List<string> info = null!;
    private Action<string>? previousInfo;

    [SetUp]
    public void SetUp()
    {
        info = [];
        previousInfo = ServerLog.info;
        ServerLog.info = info.Add;
        dir = new TempDataDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "Saved"));
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spectators;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = previousInfo;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private ServerPlayer Player(string name, bool admin = false)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, true, admin);
        p.FactionId = Spectators;
        return p;
    }

    private static void Move(ServerPlayer sender, ServerPlayer target, int faction) =>
        ((ServerPlayingState)sender.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(target.id, faction));

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private FactionMemory Memory(FactionMemoryMode mode)
    {
        var memory = new FactionMemory(server, Path.Combine(dir.Path, "Saved"), mode);
        server.factionMemory = memory;
        return memory;
    }

    private static int Broadcasts(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).Sent.Count(x => x.Id == Packets.Server_SetFaction);

    [TestCase(-1)]
    [TestCase(-2)]
    [TestCase(int.MinValue)]
    public void FactionsOff_ANegativeId_IsRefused(int faction)
    {
        var alice = Player("alice");

        Move(alice, alice, faction);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(Broadcasts(alice), Is.Zero);
    }

    [Test]
    public void FactionsOff_AColonyId_IsStillAllowed()
    {
        var alice = Player("alice");

        Move(alice, alice, 40);

        Assert.That(alice.FactionId, Is.EqualTo(40));
    }

    [Test]
    public void AnAdmin_CannotMoveAPlayerIntoANegativeId()
    {
        var dylan = Player("dylan", admin: true);
        var alice = Player("alice");

        Move(dylan, alice, -1);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
    }

    [Test]
    public void FactionsOwned_ANegativeId_IsRefused_AndNothingIsRecorded()
    {
        var memory = new FactionMemory(server, Path.Combine(dir.Path, "Saved"), FactionMemoryMode.Owned);
        server.factionMemory = memory;
        var alice = Player("alice");

        Move(alice, alice, -3);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(memory.FactionIds, Is.Empty);
    }

    // A new colony's id is unknown to the server until its creator moves in, so under Owned a move into an unknown id
    // of 0 or more stays a claim (at most FactionMemory.MaxClaims per account). Telling a new colony from a faction of
    // the game that is no colony needs the world's state; the lane B report records it as open work after v0.1.0.
    [Test]
    public void FactionsOwned_AnUnknownIdOfZeroOrMore_IsAClaim()
    {
        var memory = new FactionMemory(server, Path.Combine(dir.Path, "Saved"), FactionMemoryMode.Owned);
        server.factionMemory = memory;
        var alice = Player("alice");

        Move(alice, alice, 40);

        Assert.That(alice.FactionId, Is.EqualTo(40));
        Assert.That(memory.ClaimedBy(40), Is.EqualTo("alice"));
    }

    // ---- B2: an id far above the known ones is refused ----

    [TestCase(Host + Gap + 1)]
    [TestCase(int.MaxValue)]
    public void FactionsOff_AnIdAboveTheCeiling_IsRefused(int faction)
    {
        var alice = Player("alice");
        var bob = Player("bob");

        Move(alice, alice, faction);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(Chat(alice), Is.EqualTo(new[] { FactionTexts.UnknownColony }));
        Assert.That(AccountTestPlayers.Conn(alice).FactionPackets, Is.EqualTo(new[] { (alice.id, Spectators) }));
        Assert.That(Broadcasts(bob), Is.Zero);
        Assert.That(Chat(bob), Is.Empty);
        Assert.That(info.Any(l => l.Contains("Refused: alice tried to move alice into faction " + faction)), Is.True);
    }

    [TestCase(FactionMemoryMode.Remember)]
    [TestCase(FactionMemoryMode.Owned)]
    public void FactionsRemember_AnIdAboveTheCeiling_IsRefused_AndNothingIsRecorded(FactionMemoryMode mode)
    {
        var memory = Memory(mode);
        var alice = Player("alice");

        Move(alice, alice, Host + Gap + 1);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(memory.FactionIds, Is.Empty);
        Assert.That(memory.ClaimedBy(Host + Gap + 1), Is.Null);
        Assert.That(Chat(alice), Is.EqualTo(new[] { FactionTexts.UnknownColony }));
    }

    [Test]
    public void FactionsOwned_AnIdAtTheCeiling_IsStillAClaim()
    {
        var memory = Memory(FactionMemoryMode.Owned);
        var alice = Player("alice");

        Move(alice, alice, Host + Gap);

        Assert.That(alice.FactionId, Is.EqualTo(Host + Gap));
        Assert.That(memory.ClaimedBy(Host + Gap), Is.EqualTo("alice"));
    }

    [Test]
    public void TheCeilingFollowsAColonyThatWasJustMade()
    {
        var alice = Player("alice");
        var bob = Player("bob");

        Move(bob, bob, Host + Gap);
        Move(alice, alice, Host + 2 * Gap + 1);
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));

        Move(alice, alice, Host + 2 * Gap);
        Assert.That(alice.FactionId, Is.EqualTo(Host + 2 * Gap));
    }

    [Test]
    public void AnAdmin_MovingAnotherPlayerAboveTheCeiling_IsRefused()
    {
        var dylan = Player("dylan", admin: true);
        var alice = Player("alice");

        Move(dylan, alice, Host + Gap + 1);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(Chat(dylan), Is.EqualTo(new[] { $"Unknown faction id {Host + Gap + 1}." }));
        Assert.That(Chat(alice), Is.Empty);
        Assert.That(AccountTestPlayers.Conn(alice).FactionPackets, Is.Empty);
        Assert.That(AccountTestPlayers.Conn(dylan).FactionPackets, Is.Empty);
        Assert.That(info.Any(l => l.Contains($"Refused: dylan tried to move alice into faction {Host + Gap + 1}")), Is.True);
    }

    [Test]
    public void AnAdmin_MovingAnotherPlayerWithinTheCeiling_IsAccepted_WithFactionsOff()
    {
        var dylan = Player("dylan", admin: true);
        var alice = Player("alice");

        Move(dylan, alice, 40);

        Assert.That(alice.FactionId, Is.EqualTo(40));
    }

    [Test]
    public void BootstrapMode_SkipsTheCeiling()
    {
        server.BootstrapMode = true;
        var alice = Player("alice");

        Move(alice, alice, Host + Gap + 5000);

        Assert.That(alice.FactionId, Is.EqualTo(Host + Gap + 5000));
    }

    [Test]
    public void ARefusedMove_OpensNoNewColonyWindow()
    {
        var limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        var alice = Player("alice");

        Move(alice, alice, Host + Gap + 1);
        Assert.That(limiter.CreatedStateCount, Is.Zero);

        Move(alice, alice, Host + Gap);
        Assert.That(limiter.CreatedStateCount, Is.EqualTo(1));
    }

    [Test]
    public void TheRefusalIsLogged_AtMostTenLinesAMinute()
    {
        var alice = Player("alice");

        for (var i = 0; i < 15; i++)
            Move(alice, alice, Host + Gap + 1 + i);

        var lines = info.Count(l => l.Contains("Refused:"));
        Assert.That(lines, Is.GreaterThan(0).And.LessThanOrEqualTo(LimitLog.LinesPerMinute));
        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
    }

    // ---- v0.1.3: the join point's list of the world's factions ----

    private void ListWorld(int next, params (int Id, bool IsPlayer)[] factions) =>
        server.worldData.factionList = new FactionList(next, factions.ToDictionary(f => f.Id, f => f.IsPlayer));

    [Test]
    public void WithAList_AMoveIntoAListedNpcFaction_IsRefused()
    {
        ListWorld(40, (31, false));
        var alice = Player("alice");
        var bob = Player("bob");

        Move(alice, alice, 31);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(Chat(alice), Is.EqualTo(new[] { FactionTexts.UnknownColony }));
        Assert.That(AccountTestPlayers.Conn(alice).FactionPackets, Is.EqualTo(new[] { (alice.id, Spectators) }));
        Assert.That(Broadcasts(bob), Is.Zero);
        Assert.That(Chat(bob), Is.Empty);
        Assert.That(info.Count(l => l.Contains("tried to move") && l.Contains("not a colony of the world")), Is.EqualTo(1));
    }

    [Test]
    public void WithAList_AMoveIntoAnIdBelowTheCounterThatTheListLacks_IsRefused()
    {
        ListWorld(40, (30, true));
        var alice = Player("alice");

        Move(alice, alice, 39);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(info.Any(l => l.Contains("Refused: alice tried to move alice into faction 39, which is not a colony of the world")), Is.True);
    }

    [Test]
    public void WithAList_AMoveIntoAListedPlayerColony_IsAccepted()
    {
        ListWorld(40, (30, true));
        var alice = Player("alice");

        Move(alice, alice, 30);

        Assert.That(alice.FactionId, Is.EqualTo(30));
    }

    [Test]
    public void WithAList_AnHonestNewColonyAtTheCounter_IsAccepted_AndOpensTheCreatedWindow()
    {
        ListWorld(40, (30, true));
        var limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        var alice = Player("alice");

        Move(alice, alice, 40);

        Assert.That(alice.FactionId, Is.EqualTo(40));
        Assert.That(limiter.CreatedStateCount, Is.EqualTo(1));
    }

    [Test]
    public void WithAList_AnIdFarAboveTheCounter_IsRefused_WithTheOldLine()
    {
        ListWorld(40);
        var alice = Player("alice");

        Move(alice, alice, 40 + FactionIdRules.MaxNewIdGapFromCounter + 1);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(info.Any(l => l.Contains("which the server does not know and which is far above")), Is.True);
    }

    [Test]
    public void WithAList_AnAdminsMoveOfAnotherPlayerIntoAnNpcFaction_IsRefusedToo()
    {
        ListWorld(40, (31, false));
        var dylan = Player("dylan", admin: true);
        var alice = Player("alice");

        Move(dylan, alice, 31);

        Assert.That(alice.FactionId, Is.EqualTo(Spectators));
        Assert.That(Chat(dylan), Is.EqualTo(new[] { "Unknown faction id 31." }));
        Assert.That(info.Any(l => l.Contains("Refused: dylan tried to move alice into faction 31, which is not a colony")), Is.True);
    }

    [Test]
    public void AHostedGame_WithAList_StillRefusesOnlyNegativeIds()
    {
        var hosted = TestServers.Hosted("host");
        hosted.worldData.factionList = new FactionList(40, new Dictionary<int, bool> { [31] = false });
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        host.FactionId = Spectators;

        ((ServerPlayingState)host.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(host.id, 31));

        Assert.That(host.FactionId, Is.EqualTo(31));
    }

    [Test]
    public void TheRefusalLine_ForTheList_NamesNoAddress()
    {
        ListWorld(40, (31, false));
        var alice = Player("alice");

        Move(alice, alice, 31);

        var line = info.Single(l => l.Contains("tried to move"));
        Assert.That(line, Does.Not.Contain("127.0.0.1").And.Not.Contain("Address").And.Not.Contain(dir.Path));
    }
}
