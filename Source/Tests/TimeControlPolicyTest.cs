using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Plan 4, Task 9: who may change a map's speed (spec 3.5).
[TestFixture]
public class TimeControlPolicyTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    // The texts as players read them (colony 17 is ben's, colony 14 is ann, cid and anna's).
    private const string R20Player =
        "ben's colony is held while ben is away. It runs again when ben plays. " +
        "If this map belongs to your colony, look at it and type /offline claim.";

    private const string R20Admin =
        "ben's colony is held while ben is away. It runs again when ben plays. " +
        "To run it anyway, type /offline release 17. " +
        "If this map belongs to your colony, look at it and type /offline claim.";

    private const string R21Player =
        "This map belongs to ben's colony. Only its players change its speed. " +
        "If this map belongs to your colony, look at it and type /offline claim.";

    private const string R21Admin =
        "This map belongs to ben's colony. Only its players run it. An admin can pause it with a key.";

    private const string R21AdminLowestWins =
        "This map belongs to ben's colony. Only its players run it. An admin can pause every colony with /pause.";

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private MapOwnership owners = null!;
    private OfflinePolicy? policyField;

    // Built on first use, after the test has added its players: Start holds every colony without a player.
    private OfflinePolicy policy => policyField ??= LagFixtures.AttachOffline(server, owners, true);

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.worldData.spectatorFactionId = 15;
        server.settings.timeControl = TimeControl.EveryoneControls;
        SetLag(MapSpeedRule.Owners);
        LagFixtures.Attach(server);

        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "ann", 14, "test");
        memory.AddMember("cid", "cid", 14, "test");
        memory.AddMember("ben", "ben", 17, "test");
        memory.AddMember("anna", "anna", 14, "test");
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Claim(3, 14, "ann", 0);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        server.worldData.mapData[3] = [1];
        policyField = null;
        info.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void SetLag(MapSpeedRule rule) =>
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, MapSpeed = rule });

    private ServerPlayer Add(string name, int faction, bool admin = false)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, admin: admin);
        p.FactionId = faction;
        return p;
    }

    private void Leave(ServerPlayer p) =>
        server.playerManager.SetDisconnected(p.conn, MpDisconnectReason.ClientLeft);

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private int Speed(ServerPlayer p, int mapId, byte speed)
    {
        _ = policy;
        var before = server.commands.SentCmds;
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.MapTimeSpeed, mapId, [speed]));
        return server.commands.SentCmds - before;
    }

    // A real client sends a vote with the global map id (-1); the helper defaults to the tickable's id.
    private int Vote(ServerPlayer p, TimeVote vote, int tickable, int? commandMapId = null)
    {
        _ = policy;
        var before = server.commands.SentCmds;
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(CommandType.TimeSpeedVote, commandMapId ?? tickable,
                ByteWriter.GetBytes(vote, tickable)));
        return server.commands.SentCmds - before;
    }

    [Test]
    public void Owner_MapTimeSpeed_IsAccepted()
    {
        var ben = Add("ben", 17);
        Assert.That(Speed(ben, 6, 2), Is.EqualTo(1));
    }

    [Test]
    public void OtherColony_IsDropped_UnderOwners_AcceptedUnderEveryone()
    {
        using var detail = new DetailCapture();
        var ann = Add("ann", 14);
        Add("ben", 17);

        Assert.That(Speed(ann, 6, 2), Is.EqualTo(0));
        Assert.That(Chat(ann), Does.Contain(R21Player));
        Assert.That(detail.Lines, Has.Some.Contain("not an owner"));

        SetLag(MapSpeedRule.Everyone);
        Assert.That(Speed(ann, 6, 2), Is.EqualTo(1));
    }

    // ---- Item 1 (the owner's variant): an admin's key pauses another colony and never runs it ----

    [Test]
    public void Admin_PauseKey_OnAnotherColonysMap_IsAccepted_RunKeysAreRefused()
    {
        using var detail = new DetailCapture();
        Add("ben", 17);
        var anna = Add("anna", 14, admin: true);

        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1), "a pause key works on another colony's map");
        Assert.That(Speed(anna, 6, 1), Is.EqualTo(0));
        Assert.That(Speed(anna, 6, 3), Is.EqualTo(0));
        Assert.That(Chat(anna), Does.Contain(R21Admin));
        Assert.That(detail.Lines, Has.Some.Contain("not an owner"));
    }

    [Test]
    public void Admin_Votes_OnAnotherColonysMap_AreAllRefused_ButThePauseSpeedIsAccepted()
    {
        server.settings.timeControl = TimeControl.LowestWins;
        Add("ben", 17);
        var ann = Add("ann", 14);
        var anna = Add("anna", 14, admin: true);

        foreach (var vote in new[]
                     { TimeVote.Paused, TimeVote.Normal, TimeVote.Ultrafast, TimeVote.ResetTickable, TimeVote.PlayerResetTickable })
            Assert.That(Vote(anna, vote, 6), Is.EqualTo(0), $"{vote} is refused for an admin on another colony's map");
        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1), "their pause key is the speed command 0");
        Assert.That(Vote(ann, TimeVote.PlayerResetTickable, 6), Is.EqualTo(0), "a non-admin's reset is refused too");
    }

    [TestCase(TimeControl.EveryoneControls)]
    [TestCase(TimeControl.HostOnly)]
    [TestCase(TimeControl.LowestWins)]
    public void Admin_OnAnotherColonysMap_OnlyTheSpeedZeroIsAccepted_InEveryMode(TimeControl mode)
    {
        server.settings.timeControl = mode;
        Add("ben", 17);
        var anna = Add("anna", 14, admin: true);

        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1));
        Assert.That(Speed(anna, 6, 1), Is.EqualTo(0));
        Assert.That(Vote(anna, TimeVote.Paused, 6), Is.EqualTo(0));
        Assert.That(Vote(anna, TimeVote.PlayerResetTickable, 6), Is.EqualTo(0));
    }

    [Test]
    public void Refusal_UnderLowestWins_PointsTheAdminToSlashPause()
    {
        server.settings.timeControl = TimeControl.LowestWins;
        Add("ben", 17);
        var anna = Add("anna", 14, admin: true);
        Assert.That(Vote(anna, TimeVote.Paused, 6, commandMapId: -1), Is.EqualTo(0));
        Assert.That(Chat(anna), Does.Contain(R21AdminLowestWins));
        Assert.That(Chat(anna), Has.None.Contain("with a key"));
    }

    [Test]
    public void Refusal_OnAHeldMap_NamesTheColony_FromTheVotesMap_WhenTheCommandIsGlobal()
    {
        server.settings.timeControl = TimeControl.LowestWins;
        var cid = Add("cid", 14);
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        Assert.That(Vote(cid, TimeVote.Normal, 6, commandMapId: -1), Is.EqualTo(0));
        Assert.That(Chat(cid), Does.Contain(R20Player));
        Assert.That(Vote(anna, TimeVote.Normal, 6, commandMapId: -1), Is.EqualTo(0));
        Assert.That(Chat(anna), Does.Contain(R20Admin));
    }

    [Test]
    public void Admin_PauseVote_OnAHeldMap_IsRefused_ButTheResetIsNotNeeded()
    {
        server.settings.timeControl = TimeControl.LowestWins;
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        Assert.That(Vote(anna, TimeVote.Paused, 6), Is.EqualTo(0), "a held map is paused already and keeps no vote");
        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1), "the pause key as a speed is accepted");
    }

    [Test]
    public void Refusal_NamesTheColony_FromTheVotesMap_WhenTheCommandIsGlobal()
    {
        server.settings.timeControl = TimeControl.LowestWins;
        var ann = Add("ann", 14);
        var anna = Add("anna", 14, admin: true);
        Add("ben", 17);
        Assert.That(Vote(ann, TimeVote.Normal, 6, commandMapId: -1), Is.EqualTo(0));
        Assert.That(Chat(ann), Does.Contain(R21Player));
        Assert.That(Vote(anna, TimeVote.Normal, 6, commandMapId: -1), Is.EqualTo(0));
        Assert.That(Chat(anna), Does.Contain(R21AdminLowestWins));
    }

    [Test]
    public void ReleasedColony_MemberPlaysInTheSameSecondAsTheKey_AdminIsRefused()
    {
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        policy.Release(17, "console");
        Assert.That(Speed(anna, 6, 2), Is.EqualTo(1));
        Add("ben", 17);
        Assert.That(Speed(anna, 6, 2), Is.EqualTo(0), "no second has passed since ben came back");
    }

    [Test]
    public void Admin_OwnUnclaimedAndDisputedMaps_AreOpen()
    {
        Add("ben", 17);
        var anna = Add("anna", 14, admin: true);

        Assert.That(Speed(anna, 3, 2), Is.EqualTo(1), "their own colony's map");
        Assert.That(Speed(anna, 9, 2), Is.EqualTo(1), "an unclaimed map");
        owners.Claim(7, 14, "anna", 0);
        Assert.That(owners.OwnerOf(7), Is.Null, "a second colony makes map 7 disputed");
        Assert.That(Speed(anna, 7, 2), Is.EqualTo(1), "a disputed map");
    }

    [Test]
    public void Admin_UnderEveryone_FollowsThePlayersRule()
    {
        SetLag(MapSpeedRule.Everyone);
        Add("ben", 17);
        var anna = Add("anna", 14, admin: true);
        Assert.That(Speed(anna, 6, 3), Is.EqualTo(1));
    }

    [Test]
    public void NonAdmin_PauseKey_OnAnotherColonysMap_IsStillRefused()
    {
        Add("ben", 17);
        var ann = Add("ann", 14);
        Assert.That(Speed(ann, 6, 0), Is.EqualTo(0), "the pause key is the admin's alone");
    }

    [Test]
    public void Spectator_OwnedMap_IsDropped()
    {
        Add("ben", 17);
        var spec = Add("dan", 15);
        Assert.That(Speed(spec, 6, 1), Is.EqualTo(0));
    }

    [Test]
    public void UnclaimedAndDisputedMaps_AcceptEveryone()
    {
        var ann = Add("ann", 14);
        var ben = Add("ben", 17);
        Assert.That(Speed(ann, 9, 1), Is.EqualTo(1));
        owners.Claim(3, 17, "ben", 0);
        Assert.That(owners.OwnerOf(3), Is.Null);
        Assert.That(Speed(ben, 3, 1), Is.EqualTo(1));
        Assert.That(Speed(ann, 3, 1), Is.EqualTo(1));
    }

    [Test]
    public void PerMapVote_FollowsTheSameRule()
    {
        var ann = Add("ann", 14);
        var ben = Add("ben", 17);
        Assert.That(Vote(ann, TimeVote.Normal, 6), Is.EqualTo(0));
        Assert.That(Vote(ben, TimeVote.Normal, 6), Is.EqualTo(1));
        Assert.That(Vote(ann, TimeVote.Normal, -1), Is.EqualTo(1));
    }

    [Test]
    public void HostOnly_AdminPlaying_DropsANonAdmin_WithoutAnAdmin_Accepts()
    {
        server.settings.timeControl = TimeControl.HostOnly;
        SetLag(MapSpeedRule.Everyone);
        var ann = Add("ann", 14);
        var anna = Add("anna", 14, admin: true);

        Assert.That(Speed(ann, 3, 1), Is.EqualTo(0));
        Assert.That(Speed(ann, 3, 1), Is.EqualTo(0));
        Assert.That(Chat(ann).Count(m => m == OfflineTexts.R22), Is.EqualTo(1));

        Leave(anna);
        Assert.That(Speed(ann, 3, 1), Is.EqualTo(1));
    }

    [Test]
    public void Owners_HasNoFallbackWhenNoAdminPlays()
    {
        server.settings.timeControl = TimeControl.HostOnly;
        var ann = Add("ann", 14);
        Add("ben", 17);
        Assert.That(Speed(ann, 6, 1), Is.EqualTo(0));
    }

    private void HoldColony17()
    {
        var ben = Add("ben", 17);
        _ = policy;
        Leave(ben);
        Assert.That(policy.IsColonyHeld(17), Is.True);
    }

    [Test]
    public void HeldMap_DropsSpeedAndVoteFromANonAdmin()
    {
        using var detail = new DetailCapture();
        var cid = Add("cid", 14);
        HoldColony17();

        Assert.That(Speed(cid, 6, 1), Is.EqualTo(0));
        Assert.That(Vote(cid, TimeVote.Normal, 6), Is.EqualTo(0));
        Assert.That(Chat(cid), Does.Contain(R20Player));
        Assert.That(detail.Lines, Has.Some.Contain("held"));
    }

    [Test]
    public void HeldMap_MemberWhoBecameReady_IsNotRefused()
    {
        HoldColony17();
        var ben = Add("ben", 17);
        Assert.That(Speed(ben, 6, 1), Is.EqualTo(1));
        Assert.That(policy.IsColonyHeld(17), Is.False);
    }

    [Test]
    public void AdminPause_OnAHeldMap_IsAccepted_AndKeepsTheHold()
    {
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1));
        Assert.That(policy.IsColonyHeld(17), Is.True);
        Assert.That(Chat(anna), Has.None.Contain("is lifted"));
        Assert.That(info, Has.None.Contain("was lifted"));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void AdminSpeed_OnAHeldMap_IsRefused_WithoutALift(int speed)
    {
        using var detail = new DetailCapture();
        var anna = Add("anna", 14, admin: true);
        HoldColony17();

        Assert.That(Speed(anna, 6, (byte)speed), Is.EqualTo(0));

        Assert.That(policy.IsColonyHeld(17), Is.True);
        Assert.That(Chat(anna), Does.Contain(R20Admin));
        Assert.That(Chat(anna), Has.None.Contain("is lifted"));
        Assert.That(info, Has.None.Contain("was lifted"));
        Assert.That(detail.Lines, Has.Some.EqualTo(OfflineTexts.L421("MapTimeSpeed", 6, "anna", "held")));
    }

    [TestCase(1)]
    [TestCase(4)]
    public void AdminVote_OnAHeldMap_IsRefused_WithoutALift(int vote)
    {
        server.settings.timeControl = TimeControl.LowestWins;
        var anna = Add("anna", 14, admin: true);
        HoldColony17();

        Assert.That(Vote(anna, (TimeVote)vote, 6), Is.EqualTo(0));
        Assert.That(Vote(anna, TimeVote.ResetTickable, 6), Is.EqualTo(0));

        Assert.That(policy.IsColonyHeld(17), Is.True);
        Assert.That(Chat(anna), Does.Contain(R20Admin));
        Assert.That(info, Has.None.Contain("was lifted"));
    }

    [Test]
    public void NonAdmin_PauseOnAHeldMap_IsRefused()
    {
        var cid = Add("cid", 14);
        HoldColony17();
        Assert.That(Speed(cid, 6, 0), Is.EqualTo(0));
    }

    [Test]
    public void ReleasedColony_AdminMayRunIt_ANonAdminOfAnotherColonyMayNot()
    {
        var anna = Add("anna", 14, admin: true);
        var cid = Add("cid", 14);
        HoldColony17();
        Assert.That(policy.Release(17, "console"), Is.True);

        Assert.That(Speed(anna, 6, 2), Is.EqualTo(1), "release, then press play");
        Assert.That(Vote(anna, TimeVote.Fast, 6), Is.EqualTo(1));
        Assert.That(Speed(cid, 6, 2), Is.EqualTo(0));
        Assert.That(Chat(cid), Does.Contain(R21Player));
    }

    [Test]
    public void ReleasedColony_WhenAMemberIsBack_AdminIsRefusedAgain()
    {
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        policy.Release(17, "console");
        Assert.That(Speed(anna, 6, 2), Is.EqualTo(1));

        Add("ben", 17);
        Seconds(1);
        Assert.That(policy.IsAttended(17), Is.True);

        Assert.That(Speed(anna, 6, 2), Is.EqualTo(0));
        Assert.That(Speed(anna, 6, 0), Is.EqualTo(1));
    }

    [Test]
    public void ReleasedColony_EndsWhenItsMemberPlaysAndLeaves_AdminIsRefusedAgain()
    {
        var anna = Add("anna", 14, admin: true);
        HoldColony17();
        policy.Release(17, "console");
        var ben = Add("ben", 17);
        Seconds(1);
        Leave(ben);
        Assert.That(policy.IsColonyHeld(17), Is.True);

        Assert.That(Speed(anna, 6, 2), Is.EqualTo(0));
    }

    [Test]
    public void Feedback_AtMostOncePerTenSeconds()
    {
        var ann = Add("ann", 14);
        Add("ben", 17);
        for (var i = 0; i < 5; i++) Speed(ann, 6, 1);
        Assert.That(Chat(ann).Count(m => m == R21Player), Is.EqualTo(1));

        Seconds(OfflinePolicy.FeedbackSeconds);
        Speed(ann, 6, 1);
        Assert.That(Chat(ann).Count(m => m == R21Player), Is.EqualTo(2));
    }

    [Test]
    public void Hosted_EveryCaseAsToday()
    {
        MultiplayerServer.instance = server = TestServers.Hosted("host");
        server.settings.timeControl = TimeControl.HostOnly;
        var host = AccountTestPlayers.AddPlaying(server, "host");
        var guest = AccountTestPlayers.AddPlaying(server, "guest");
        var other = AccountTestPlayers.AddPlaying(server, "other");
        Assert.That(host.IsHost, Is.True);

        var before = server.commands.SentCmds;
        server.commands.Send(CommandType.MapTimeSpeed, 0, 0, [1], guest);
        Assert.That(server.commands.SentCmds, Is.EqualTo(before));
        Assert.That(Chat(guest), Is.Empty);

        server.commands.Send(CommandType.TimeSpeedVote, 0, -1, [1, 0], guest);
        Assert.That(server.commands.SentCmds, Is.EqualTo(before + 1));
        Assert.That(AccountTestPlayers.Conn(other).Sent.Count(x => x.Id == Packets.Server_Command), Is.EqualTo(1));
        Assert.That(server.playerManager.Players, Has.Count.EqualTo(3));
    }
}
