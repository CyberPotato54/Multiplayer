using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// v0.1.3 rig round 5 F4, risk 3: the server stamps a command with the faction of the player who sent it, and every client
// resolves that id to a faction; for a faction that is no colony a client runs the command under its own faction, so
// the clients would diverge. A player the server holds in a faction that its join point list calls an NPC faction
// (the move was accepted before the list existed) sends no command through.
[TestFixture]
public class NpcFactionCommandTest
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
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.worldData.hostFactionId = 12;
        server.worldData.spectatorFactionId = 9;
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
        alice.FactionId = 30;
        bob.FactionId = 31;
        server.worldData.factionList = new FactionList(40, new Dictionary<int, bool> { [0] = false, [30] = true, [31] = true });
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static void Command(ServerPlayer p) =>
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.Designator, ScheduledCommand.Global, [1]));

    private static int CommandsSentTo(ServerPlayer p) =>
        ((RecordingConnection)p.conn).SentPackets.Count(x => x == Packets.Server_Command);

    [Test]
    public void ACommandFromAPlayerInAListedNpcFaction_IsDropped_AndNeverRelayed()
    {
        alice.FactionId = 0;

        Command(alice);

        Assert.That(CommandsSentTo(bob), Is.EqualTo(0));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(lines.Any(l => l.Contains("alice") && l.Contains("faction 0")), Is.True);
    }

    [Test]
    public void ACommandFromAColonyPlayer_IsRelayedAsBefore()
    {
        Command(alice);

        Assert.That(CommandsSentTo(bob), Is.EqualTo(1));
    }

    [Test]
    public void WithNoList_NothingIsDropped_TheServerCannotTellAnNpcFactionYet()
    {
        server.worldData.factionList = null;
        alice.FactionId = 0;

        Command(alice);

        Assert.That(CommandsSentTo(bob), Is.EqualTo(1));
    }

    [Test]
    public void TheDropIsLoggedOncePerPlayerAndHeldFaction_NotPerCommand_AndLeavesTheSharedLimitBudgetAlone()
    {
        alice.FactionId = 0;

        for (var i = 0; i < 50; i++) Command(alice);

        Assert.That(lines.Count(l => l.Contains("alice") && l.Contains("faction 0")), Is.EqualTo(1));
        // A later hold in another NPC faction is a new line; the shared budget of 10 lines a minute is untouched.
        server.worldData.factionList = new FactionList(40, new Dictionary<int, bool> { [0] = false, [1] = false, [30] = true, [31] = true });
        alice.FactionId = 1;
        Command(alice);
        Command(alice);
        Assert.That(lines.Count(l => l.Contains("alice") && l.Contains("faction 1")), Is.EqualTo(1));
        lines.Clear();
        for (var i = 0; i < LimitLog.LinesPerMinute; i++) server.playerManager.LimitLog.Line("budget " + i);
        Assert.That(lines.Count(l => l.StartsWith("budget")), Is.EqualTo(LimitLog.LinesPerMinute));
    }

    [Test]
    public void TheHostAndSpectatorFactions_AreNeverDropped_WhateverTheListSays()
    {
        server.worldData.factionList = new FactionList(40, new Dictionary<int, bool> { [12] = false, [9] = false, [30] = true });
        alice.FactionId = 12;
        bob.FactionId = 9;

        Command(alice);
        Command(bob);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(2), "both commands were stored and relayed");
    }
}
