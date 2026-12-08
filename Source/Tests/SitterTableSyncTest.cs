using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// Fix round 1 of the sitter server (I1, M5, the time votes, the first second): the Sitters table every client holds always
/// equals what the server's SittingPairs says, a case-twin connection is handled with its key, a sitter's votes go with the
/// sit, and nothing ends a grant while the policy's state is unknown. Colonies as in SitterServiceTest: 17 is ben's and
/// cid's, 20 is sam's.
/// </summary>
[TestFixture]
public class SitterTableSyncTest
{
    private const int Host = 12, Spec = 9;
    private static readonly DateTime T0 = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private MapOwnership owners = null!;
    private SitterService service = null!;
    private OfflinePolicy policy = null!;
    private DateTime now;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        now = T0;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spec;
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.UtcNow = () => now;
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);

        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        Member("ann", 14);
        Member("ben", 17);
        Member("cid", 17);
        Member("sam", 20);
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => now, () => 8);
        owners.Claim(3, 14, "ann", 0);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        owners.Claim(9, 20, "sam", 0);

        service = new SitterService(server, new SitterTable(), () => now, saved);
        server.sitters = service;
        server.EverySecond += service.OnSecond;
        policy = LagFixtures.AttachOffline(server, owners, true);
        info.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Member(string key, int faction)
    {
        memory.AddMember(key, key, faction, "test");
        memory.SetHome(key, faction);
    }

    private ServerPlayer Add(string name, int faction, bool admin = false)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, true, admin);
        p.FactionId = faction;
        return p;
    }

    private void Leave(ServerPlayer p) => server.playerManager.SetDisconnected(p.conn, MpDisconnectReason.ClientLeft);

    private void Run(IChatSource who, string line) => server.HandleChatCommand(who, line);

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    private static void Move(ServerPlayer mover, int who, int faction) =>
        ((ServerPlayingState)mover.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(who, faction));

    private List<ScheduledCommand> Global() =>
        server.worldData.mapCmds[ScheduledCommand.Global].Select(b => ScheduledCommand.Deserialize(new ByteReader(b))).ToList();

    private IReadOnlyList<(int PlayerId, int FactionId)> LastSent() =>
        Global().Where(c => c.type == CommandType.Sitters).Select(c => SittersPayload.TryRead(c.data)!)
            .LastOrDefault() ?? [];

    /// The votes of a player that the server cleared: a PlayerResetGlobal sent in his name.
    private int Resets(ServerPlayer p) =>
        Global().Count(c => c.type == CommandType.TimeSpeedVote && c.playerId == p.id &&
                            c.data[0] == (byte)TimeVote.PlayerResetGlobal);

    private (ServerPlayer Sam, ServerPlayer Adm) Away(int hours = 12)
    {
        var ben = Add("ben", 17);
        var cid = Add("cid", 17);
        var sam = Add("sam", 20);
        var adm = Add("adm", Spec, admin: true);
        Seconds(1);
        Run(ben, $"sitter sam {hours}");
        Leave(ben);
        Leave(cid);
        return (sam, adm);
    }

    private void Synced(string after)
    {
        Assert.That(LastSent(), Is.EqualTo(service.SittingPairs()), "right after: " + after);
        Seconds(1);
        Assert.That(LastSent(), Is.EqualTo(service.SittingPairs()), "a second after: " + after);
    }

    // ---- I1 ----

    [Test]
    public void TheTable_EqualsTheServersState_AfterEveryActionOfALongSequence()
    {
        var (sam, adm) = Away();
        Synced("grant");

        Run(sam, "sitter take");
        Synced("take");
        Assert.That(LastSent(), Is.EqualTo(new[] { (sam.id, 17) }));

        Move(sam, sam.id, 20);
        Synced("home by the window");
        Assert.That(LastSent(), Is.Empty);

        Move(sam, sam.id, 17);
        Synced("in again by the window");
        Assert.That(LastSent(), Is.EqualTo(new[] { (sam.id, 17) }));

        Move(adm, sam.id, Spec);
        Synced("an admin moves him out");
        Assert.That(LastSent(), Is.Empty);

        Move(sam, sam.id, 17);
        Synced("in from the spectators");
        Run(adm, "sitter end 17");
        Synced("end by an admin");
        Assert.That(sam.FactionId, Is.EqualTo(20));

        Run(adm, "sitter sam 12 17");
        Move(sam, sam.id, 17);
        Synced("a new grant and take");
        Run(sam, "sitter back");
        Synced("back");

        Run(adm, "sitter sam 12 17");
        Run(sam, "sitter take");
        Synced("take on a third grant");
        Leave(sam);
        Synced("disconnect");
        Assert.That(LastSent(), Is.Empty);
        var sam2 = Add("sam", 20);
        Synced("rejoin");
        Run(sam2, "sitter take");
        Synced("take after the rejoin");
        Assert.That(LastSent(), Is.EqualTo(new[] { (sam2.id, 17) }));

        now = now.AddHours(13);
        Seconds(1);
        Synced("expiry");
        Assert.That(LastSent(), Is.Empty);
        Assert.That(sam2.FactionId, Is.EqualTo(20));
    }

    [Test]
    public void TheTable_FollowsAnAdminsFactionAdd_OfTheSitter()
    {
        var (sam, adm) = Away();
        Run(sam, "sitter take");

        Run(adm, "faction add sam 17");
        Synced("faction add");

        Assert.That(LastSent(), Is.Empty);
        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(service.Table.Count, Is.Zero);
    }

    [Test]
    public void TheSittersOwnMoveHome_IsInTheTableAtOnce_NotAtTheNextPoll()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");
        Assert.That(LastSent(), Is.EqualTo(new[] { (sam.id, 17) }));

        Move(sam, sam.id, 20);

        Assert.That(LastSent(), Is.Empty, "sent in the turn of the move, with no second between");
    }

    [Test]
    public void ALostTable_IsSentByThePoll_WhateverTheCause()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");

        sam.FactionId = Spec;   // a route nobody hooked
        Seconds(1);

        Assert.That(LastSent(), Is.Empty);
        Assert.That(service.SittingPairs(), Is.Empty);
    }

    // ---- M5 ----

    [Test]
    public void TwoConnectionsOfOneKey_AreBothMovedOutAtTheEnd_AndBothAreInTheTable()
    {
        var (sam1, adm) = Away();
        var sam2 = Add("SAM", 20);
        Run(sam1, "sitter take");
        Run(sam2, "sitter take");
        Assert.That(LastSent(), Is.EqualTo(new[] { (sam1.id, 17), (sam2.id, 17) }.OrderBy(p => p.Item1)));

        Run(adm, "sitter end 17");

        Assert.That(sam1.FactionId, Is.EqualTo(20));
        Assert.That(sam2.FactionId, Is.EqualTo(20), "the twin does not stay behind with no grant");
        Assert.That(LastSent(), Is.Empty);
        Assert.That(service.SittingPairs(), Is.Empty);
    }

    // ---- The votes of a sitter ----

    [Test]
    public void EveryEndOfASit_ClearsTheSittersVotes()
    {
        var (sam, adm) = Away();
        Run(sam, "sitter take");
        Run(adm, "sitter end 17");
        Assert.That(Resets(sam), Is.EqualTo(1), "an end by an admin");

        Run(adm, "sitter sam 12 17");
        Run(sam, "sitter take");
        Run(sam, "sitter back");
        Assert.That(Resets(sam), Is.EqualTo(2), "back");

        Run(adm, "sitter sam 1 17");
        Run(sam, "sitter take");
        now = now.AddHours(2);
        Seconds(1);
        Assert.That(Resets(sam), Is.EqualTo(3), "expiry");

        Run(adm, "sitter sam 12 17");
        Run(sam, "sitter take");
        var ben = Add("ben", 17);
        Seconds(1);
        Assert.That(Resets(sam), Is.EqualTo(4), "the owner is back");
        Assert.That(ben.FactionId, Is.EqualTo(17));
    }

    [Test]
    public void EveryMoveOutOfTheColony_ClearsTheSittersVotes()
    {
        var (sam, adm) = Away();
        Run(sam, "sitter take");

        Move(sam, sam.id, 20);
        Assert.That(Resets(sam), Is.EqualTo(1), "his own move home");

        Move(sam, sam.id, 17);
        Move(adm, sam.id, Spec);
        Assert.That(Resets(sam), Is.EqualTo(2), "an admin's move");
    }

    [Test]
    public void AGrantThatWasNeverUsed_ClearsNobodysVotes_AndTakingInClearsNone()
    {
        var (sam, adm) = Away();
        Run(adm, "sitter end 17");
        Run(adm, "sitter sam 12 17");
        Run(sam, "sitter take");

        Assert.That(Resets(sam), Is.Zero, "the end of a grant he never used moved nobody; the take is no move out");
    }

    // ---- The first second after a start ----

    [Test]
    public void WhileThePolicysStateIsUnknown_NoGrantEnds()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");
        // The world's info was not readable at the start: the policy cannot tell whether holds apply.
        var unknown = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, null);
        server.offlinePolicy = unknown;

        Seconds(5);
        Assert.That(service.Table.Count, Is.EqualTo(1), "no grant ends as Disabled while the state is unknown");
        Assert.That(info, Has.None.StartsWith("Sitter: the sit of"));

        server.offlinePolicy = policy;
        Seconds(1);
        Assert.That(service.Table.Count, Is.EqualTo(1), "and the known state keeps it");
    }

    [Test]
    public void WhenThePolicyIsKnownAndOff_TheGrantsStillEnd()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, false);

        Seconds(1);

        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(sam.FactionId, Is.EqualTo(20));
    }

    // ---- M1 ----

    [Test]
    public void AFailedWrite_OfTheLastEndedGrant_IsRetriedEvenWithAnEmptyTable()
    {
        var (_, adm) = Away();
        var file = Path.Combine(saved, "sitters.toml");
        File.Delete(file);
        Directory.CreateDirectory(file);   // the write cannot replace a folder

        Run(adm, "sitter end 17");
        Assert.That(service.Table.Count, Is.Zero);
        Directory.Delete(file);

        Seconds(SitterService.SecondsWriteEvery + 1);

        Assert.That(File.Exists(file), Is.True, "the retry wrote the empty table");
        Assert.That(SitterTable.Parse(File.ReadAllText(file)).Count, Is.Zero);
    }

    // ---- I2 ----

    [Test]
    public void FiftyTakes_BySitterWhoIsInside_GiveOneEventOneWriteAndNoLog()
    {
        var events = new EventRecorder(server);
        var (sam, _) = Away();
        Run(sam, "sitter take");
        Assert.That(events.Events.Count(e => e.Kind == "colony.sitter_started"), Is.EqualTo(1));
        var file = Path.Combine(saved, "sitters.toml");
        File.Delete(file);
        info.Clear();
        var chat = AccountTestPlayers.Conn(sam).ChatMessages.Count;
        var sent = Global().Count;

        for (var i = 0; i < 50; i++) Run(sam, "sitter take");

        Assert.That(events.Events.Count(e => e.Kind == "colony.sitter_started"), Is.EqualTo(1), "one event");
        Assert.That(File.Exists(file), Is.False, "no write");
        Assert.That(info, Is.Empty, "no log line");
        Assert.That(Global().Count, Is.EqualTo(sent), "no command");
        Assert.That(AccountTestPlayers.Conn(sam).ChatMessages.Count - chat, Is.LessThanOrEqualTo(1), "at most one reply");
        Assert.That(service.Table.ForFaction(17)!.TakenUtc, Is.EqualTo(T0), "the take time stays the first one");
    }

    [Test]
    public void ATakeByTheWindow_WhileInside_ChangesNothingEither()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");
        File.Delete(Path.Combine(saved, "sitters.toml"));
        info.Clear();

        for (var i = 0; i < 30; i++) Move(sam, sam.id, 17);

        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml")), Is.False);
        Assert.That(info, Is.Empty);
    }

    [Test]
    public void ATake_AfterAMoveHome_StillWorksAsBefore()
    {
        var (sam, _) = Away();
        Run(sam, "sitter take");
        Move(sam, sam.id, 20);

        Run(sam, "sitter take");

        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(service.IsSitting(sam), Is.True);
    }
}
