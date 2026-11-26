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

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;

    [SetUp]
    public void SetUp()
    {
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
}
