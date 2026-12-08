using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

[TestFixture]
public class OfflineHoldTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private MapOwnership owners = null!;
    private EventRecorder events = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);

        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "ann", 14, "test");
        memory.AddMember("ben", "ben", 17, "test");
        memory.AddMember("cid", "cid", 17, "test");
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Claim(3, 14, "ann", 0);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        server.worldData.mapData[3] = [1];
        events = new EventRecorder(server);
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

    private OfflinePolicy Attach(bool? async = true) => LagFixtures.AttachOffline(server, owners, async);

    private ServerPlayer Add(string name) => AccountTestPlayers.AddPlaying(server, name);

    private void Leave(ServerPlayer p) =>
        server.playerManager.SetDisconnected(p.conn, MpDisconnectReason.ClientLeft);

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private List<ServerEvent> Of(string kind) => events.Events.Where(e => e.Kind == kind).ToList();

    private int Offline417() => info.Count(l => l.StartsWith("Offline: faction ") && l.Contains("has no player"));

    [Test]
    public void LastMemberLeaves_HoldsAtOnce_MapsPending_NoCommand()
    {
        var ann = Add("ann");
        var ben = Add("ben");
        var dan = Add("dan");
        var policy = Attach();
        var cmds = server.commands.SentCmds;
        Leave(dan);
        var perLeave = server.commands.SentCmds - cmds;
        cmds = server.commands.SentCmds;

        Leave(ben);

        Assert.That(policy.IsHeld(6), Is.True);
        Assert.That(policy.IsHeld(7), Is.True);
        Assert.That(policy.IsHeld(3), Is.False);
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7 }));
        // A leave sends what it sends today and the hold adds no command.
        Assert.That(server.commands.SentCmds - cmds, Is.EqualTo(perLeave));
        Assert.That(Chat(ann), Does.Contain("ben and cid's colony is held while ben and cid are away."));
        Assert.That(info, Does.Contain(OfflineTexts.L417(17, "ben", "6, 7")));
        Assert.That(Of("faction.offline"), Has.Count.EqualTo(1));
        Assert.That(Of("faction.offline")[0].Data["faction"], Is.EqualTo("17"));
    }

    [Test]
    public void SecondMemberOnline_NoHold()
    {
        Add("ann");
        var ben = Add("ben");
        Add("cid");
        var policy = Attach();

        Leave(ben);

        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.PendingMaps, Is.Empty);
    }

    [Test]
    public void MemberPlayingTheSpectators_KeepsTheColonyPresent()
    {
        server.worldData.spectatorFactionId = 99;
        Add("ann");
        var ben = Add("ben");
        var cid = Add("cid");
        cid.FactionId = 99;
        var policy = Attach();

        Leave(ben);

        Assert.That(policy.IsPresent(17), Is.True);
        Assert.That(policy.IsHeld(6), Is.False);
    }

    [Test]
    public void HoldMapsOff_HoldsNothing()
    {
        LagFixtures.SetLag(server, new LagSettings());
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();

        Leave(ben);

        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.PendingMaps, Is.Empty);
        Assert.That(Offline417(), Is.EqualTo(0));
    }

    [Test]
    public void Inactive_WithoutAsync_HoldsNothing_LogsL420()
    {
        var ben = Add("ben");
        var policy = Attach(async: false);

        Leave(ben);

        Assert.That(info, Does.Contain(OfflineTexts.L420(OfflineTexts.ReasonNoAsync)));
        Assert.That(policy.Active, Is.False);
        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.PendingMaps, Is.Empty);
    }

    private int Hints() => info.Count(l => l == OfflineTexts.HoldMapsMissing);

    [Test]
    public void HoldMapsMissing_InAnActiveWorld_LogsTheHintOnceAndChangesNothing()
    {
        LagFixtures.SetLag(server, new LagSettings());
        var ben = Add("ben");
        var policy = Attach();

        Leave(ben);
        Seconds(30);

        Assert.That(Hints(), Is.EqualTo(1));
        Assert.That(policy.Active, Is.True);
        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.PendingMaps, Is.Empty);
        Assert.That(OfflineTexts.HoldMapsMissing, Does.Contain("holdMaps = true").And.Contain("[offline]"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void HoldMapsWritten_LogsNoHint(bool hold)
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = hold, HoldMapsWritten = true });

        Attach();

        Assert.That(Hints(), Is.EqualTo(0));
    }

    [Test]
    public void HoldMapsMissing_InAnInactiveWorld_LogsNoHint()
    {
        LagFixtures.SetLag(server, new LagSettings());

        Attach(async: false);

        Assert.That(Hints(), Is.EqualTo(0));
    }

    // The file the first-run window writes: preset = "dropin", accounts off, so no faction memory.
    [Test]
    public void ClickThroughFile_OfflinePolicyIsInactive_LogsL420AndNoHint()
    {
        var settings = new ServerSettings();
        SettingsPresets.ApplyFlat(settings, "dropin");
        var read = SettingsFile.Read(TomlSettings.Serialize(settings));
        Assert.That(read.Problem, Is.Null);
        LagFixtures.SetLag(server, read.Tables.Lag);
        server.factionMemory = null;

        var policy = Attach();

        Assert.That(policy.Active, Is.False);
        Assert.That(info, Does.Contain(OfflineTexts.L420(OfflineTexts.ReasonNoFactionMemory)));
        Assert.That(Hints(), Is.EqualTo(0));
    }

    // A coop preset writes holdMaps = false, so the file has the key and the hint stays quiet in an active world.
    [Test]
    public void CoopPresetRead_ThroughSettingsFile_LogsNoHint()
    {
        var read = SettingsFile.Read("preset = \"coop\"\n");
        Assert.That(read.Problem, Is.Null);
        LagFixtures.SetLag(server, read.Tables.Lag);

        var policy = Attach();

        Assert.That(policy.Active, Is.True);
        Assert.That(read.Tables.Lag.HoldMaps, Is.False);
        Assert.That(Hints(), Is.EqualTo(0));
    }

    [Test]
    public void HoldMapsOn_LogsNoHint()
    {
        Attach();

        Assert.That(Hints(), Is.EqualTo(0));
    }

    [Test]
    public void Inactive_WithoutFactionMemory_HoldsNothing_LogsL420()
    {
        server.factionMemory = null;
        var policy = Attach();

        Assert.That(info, Does.Contain(OfflineTexts.L420(OfflineTexts.ReasonNoFactionMemory)));
        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.PendingMaps, Is.Empty);
    }

    [Test]
    public void InactiveReason_BothMissing_NamesTheWorldFirst()
    {
        server.factionMemory = null;
        var policy = Attach(async: false);
        Assert.That(policy.InactiveReason,
            Is.EqualTo("Saved/info.xml says the world was created without async time"));

        var unknown = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, null);
        Assert.That(unknown.InactiveReason, Is.EqualTo("Saved/info.xml is missing or unreadable"));
    }

    [Test]
    public void Start_HoldsEveryColonyWithMaps_OneLine_NoEvent()
    {
        var policy = Attach();

        Assert.That(info, Does.Contain("Offline: holding 2 colonies with 3 maps at start."));
        Assert.That(Of("faction.offline"), Is.Empty);
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 3, 6, 7 }));
        Assert.That(policy.PendingReason(3), Is.EqualTo("start"));
        Assert.That(policy.IsHeld(3), Is.True);
    }

    [Test]
    public void Stop_SendsNoChatAndNoEvent()
    {
        var ann = Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        events.Events.Clear();
        info.Clear();

        server.TryStop();

        Assert.That(Chat(ann), Has.None.Contain("is held while"));
        Assert.That(info, Has.None.StartsWith("Offline: faction"));
        Assert.That(Of("faction.offline"), Is.Empty);
        Assert.That(policy.IsHeld(6), Is.True);
        Assert.That(ben.hasJoined, Is.True);
    }

    [Test]
    public void JoinedButLoading_DoesNotEndTheHold()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);

        var back = Add("ben");
        back.status = PlayerStatus.Simulating;
        Seconds(2);

        Assert.That(policy.IsPresent(17), Is.True);
        Assert.That(policy.IsHeld(6), Is.True);
    }

    [Test]
    public void PlayingMember_EndsTheHold_GetsR32Once()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Seconds(5);
        Leave(ben);
        Seconds(12);

        var back = Add("ben");
        Seconds(1);

        Assert.That(policy.IsAttended(17), Is.True);
        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(info, Does.Contain(OfflineTexts.L418(17, "ben", "6, 7")));
        var online = Of("faction.online");
        Assert.That(online, Has.Count.EqualTo(1));
        Assert.That(online[0].Data["faction"], Is.EqualTo("17"));
        Assert.That(online[0].Data["heldSeconds"], Is.EqualTo("13"));
        Assert.That(Chat(back).Count(m => m == OfflineTexts.R32), Is.EqualTo(1));

        Seconds(5);
        Assert.That(Chat(back).Count(m => m == OfflineTexts.R32), Is.EqualTo(1));
        Assert.That(Of("faction.online"), Has.Count.EqualTo(1));
    }

    private static string R32b(string by, string ago) =>
        $"Welcome back. {by} released your colony {ago} ago, so it ran while you were away.";

    [TestCase(30, "less than a minute")]
    [TestCase(60, "1 minute")]
    [TestCase(2400, "40 minutes")]
    [TestCase(3600, "1 hour")]
    [TestCase(7500, "2 hours")]
    [TestCase(90000, "25 hours")]
    [TestCase(172800, "2 days")]
    public void ReleasedColony_ReturningMember_IsToldWhoReleasedItAndWhen(int seconds, string ago)
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);
        Assert.That(policy.Release(17, "ann"), Is.True);
        Seconds(seconds - 1);

        var back = Add("ben");
        Seconds(1);

        Assert.That(Chat(back).Count(m => m == R32b("ann", ago)), Is.EqualTo(1));
        Assert.That(Chat(back), Does.Not.Contain(OfflineTexts.R32));
        Seconds(5);
        Assert.That(Chat(back).Count(m => m.StartsWith("Welcome back")), Is.EqualTo(1));
    }

    [Test]
    public void ReleasedByTheConsole_ReturningMember_IsToldTheServerConsoleReleasedIt()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);
        policy.Release(17, "console");
        Seconds(2399);

        var back = Add("ben");
        Seconds(1);

        Assert.That(Chat(back), Does.Contain(R32b("The server console", "40 minutes")));
    }

    [Test]
    public void ColonyThatWasNeverReleased_ReturningMember_GetsNoReleaseLine()
    {
        Add("ann");
        var ben = Add("ben");
        Attach();
        Leave(ben);
        Seconds(3);

        var back = Add("ben");
        Seconds(1);

        Assert.That(Chat(back), Has.None.Contain("released your colony"));
        Assert.That(Chat(back), Does.Contain(OfflineTexts.R32));
    }

    [Test]
    public void ReleasedColony_SecondVisit_AfterAHoldAgain_GetsR32NotTheReleaseLine()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);
        policy.Release(17, "ann");
        Seconds(5);
        var back = Add("ben");
        Seconds(1);
        Leave(back);
        Assert.That(policy.IsColonyHeld(17), Is.True);
        Seconds(3);

        var again = Add("ben");
        Seconds(1);

        Assert.That(Chat(again), Has.None.Contain("released your colony"));
        Assert.That(Chat(again), Does.Contain(OfflineTexts.R32));
    }

    [Test]
    public void PendingLiveMap_KeepsTheColonyUnattended()
    {
        server.worldData.mapData[6] = [1];
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);
        Assert.That(policy.PendingMaps, Does.Contain(6));

        Add("ben");
        Seconds(2);

        Assert.That(policy.IsAttended(17), Is.False);
        Assert.That(policy.IsHeld(6), Is.True);
    }

    [Test]
    public void Release_LiftsUntilTheNextLeave()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Leave(ben);

        Assert.That(policy.Release(17, "anna"), Is.True);

        Assert.That(policy.IsHeld(6), Is.False);
        Assert.That(policy.ReleasedBy(17), Is.EqualTo("anna"));
        Assert.That(info, Does.Contain(OfflineTexts.L419(17, "anna")));

        var back = Add("ben");
        Seconds(1);
        Assert.That(policy.IsHeld(6), Is.False);
        Leave(back);
        Assert.That(policy.IsHeld(6), Is.True);
        Assert.That(policy.ReleasedBy(17), Is.Null);
    }

    [Test]
    public void Release_OfANonHeldColony_ReturnsFalse()
    {
        Add("ann");
        Add("ben");
        var policy = Attach();

        Assert.That(policy.Release(17, "anna"), Is.False);
        Assert.That(policy.ReleasedBy(17), Is.Null);
    }

    [Test]
    public void MembershipChange_StartsAHoldWithinOneSecond()
    {
        Add("ann");
        Add("ben");
        var policy = Attach();
        Assert.That(policy.IsHeld(6), Is.False);

        memory.RemoveMember("ben", "ben", 17, "test");
        Seconds(1);

        Assert.That(policy.IsHeld(6), Is.True);
        Assert.That(info, Does.Contain(OfflineTexts.L417NoName(17, "6, 7")));
    }

    [Test]
    public void Reload_KeepsTheColonyAttended()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();

        ((ServerPlayingState)ben.conn.StateObj!).HandleRejoin(new ByteReader([]));
        Seconds(2);

        Assert.That(ben.status, Is.EqualTo(PlayerStatus.Simulating));
        Assert.That(policy.IsAttended(17), Is.True);
        Assert.That(policy.IsHeld(6), Is.False);
    }

    [Test]
    public void DisputedMap_IsNotHeld()
    {
        Add("ann");
        var ben = Add("ben");
        var policy = Attach();
        Assert.That(owners.Claim(7, 14, "ann", 0), Is.EqualTo(ClaimResult.Disputed));

        Leave(ben);

        Assert.That(policy.IsHeld(7), Is.False);
        Assert.That(policy.IsHeld(6), Is.True);
    }

    [Test]
    public void MapAssignedToAnAttendedColony_IsNotHeld()
    {
        Add("ann");
        Add("ben");
        var policy = Attach();

        owners.Assign(6, 14, "console", 0);

        Assert.That(policy.IsHeld(6), Is.False);
    }

    [Test]
    public void HoldTurnedOnByReload_MakesAbsentColoniesPending()
    {
        LagFixtures.SetLag(server, new LagSettings());
        var ann = Add("ann");
        var policy = Attach();
        Assert.That(policy.PendingMaps, Is.Empty);

        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        Seconds(1);

        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7 }));
        Assert.That(info, Does.Contain(OfflineTexts.L417NoName(17, "6, 7")));
        Assert.That(Chat(ann), Does.Contain("ben and cid's colony is held while ben and cid are away."));
    }

    [Test]
    public void FactionMemoryAttachedByReload_MakesAbsentColoniesPending()
    {
        server.factionMemory = null;
        Add("ann");
        var policy = Attach();
        Assert.That(info, Does.Contain(OfflineTexts.L420(OfflineTexts.ReasonNoFactionMemory)));
        Assert.That(policy.Active, Is.False);

        server.factionMemory = memory;
        Seconds(1);

        Assert.That(policy.Active, Is.True);
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7 }));
        Assert.That(info, Does.Contain(OfflineTexts.L417NoName(17, "6, 7")));
        Assert.That(Of("faction.offline"), Has.Count.EqualTo(1));
    }

    [Test]
    public void AssignToAHeldColony_MakesTheMapPending()
    {
        var ann = Add("ann");
        var policy = Attach();
        Assert.That(policy.IsColonyHeld(17), Is.True);
        var before = Offline417();

        owners.Assign(9, 17, "console", 0);
        policy.Reconcile("assign");

        Assert.That(policy.PendingMaps, Does.Contain(9));
        Assert.That(Offline417(), Is.EqualTo(before));
        Assert.That(Chat(ann), Has.None.Contain("is held while"));
    }

    [Test]
    public void ClaimWhileTheColonyLoads_MakesTheMapPending()
    {
        Add("ann");
        var ben = Add("ben");
        ben.status = PlayerStatus.Simulating;
        var policy = Attach();
        Assert.That(policy.IsColonyHeld(17), Is.True);

        Assert.That(owners.Claim(9, 17, "ben", 0), Is.EqualTo(ClaimResult.Added));
        Seconds(1);

        Assert.That(policy.PendingMaps, Does.Contain(9));
        Assert.That(policy.IsHeld(9), Is.True);
    }

    [Test]
    public void ReassertZero_StillPausesANewlyHeldMap()
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, ReassertSeconds = 0 });
        Add("ann");
        var policy = Attach();

        owners.Assign(9, 17, "console", 0);
        policy.Reconcile("assign");

        Assert.That(policy.PendingMaps, Does.Contain(9));
        Assert.That(policy.PendingReason(9), Is.EqualTo("hold"));
    }

    [Test]
    public void Hosted_Leave_HoldsNothing()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        hosted.playerManager.SetDisconnected(guest.conn, MpDisconnectReason.ClientLeft);

        Assert.That(hosted.offlinePolicy, Is.Null);
        Assert.That(info, Has.None.StartsWith("Offline:"));
    }

    [Test]
    public void Reminder_R31_OneMinuteAfterPlaying()
    {
        memory.AddMember("ann", "ann", 20, "test");
        var ann = Add("ann");
        ann.FactionId = 20;
        Attach();

        Seconds(59);
        Assert.That(Chat(ann), Has.None.EqualTo(OfflineTexts.R31));
        Seconds(1);
        Assert.That(Chat(ann).Count(m => m == OfflineTexts.R31), Is.EqualTo(1));
        Seconds(30);
        Assert.That(Chat(ann).Count(m => m == OfflineTexts.R31), Is.EqualTo(1));
    }

    private void JoinPoint(ServerPlayer issuer, int tick)
    {
        server.gameTimer = tick;
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: issuer), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, issuer);
    }

    [Test]
    public void Prune_WaitsForTwoJoinPoints()
    {
        var ann = Add("ann");
        Attach();
        owners.Claim(9, 14, "ann", 10);

        JoinPoint(ann, 100);
        server.RaiseEverySecond();
        Assert.That(owners.Get(9), Is.Not.Null);

        JoinPoint(ann, 200);
        server.RaiseEverySecond();
        Assert.That(owners.Get(9), Is.Null);
    }

    [Test]
    public void Prune_TwoJoinPointsAtOneTick_CountAsTwo()
    {
        var ann = Add("ann");
        Attach();
        owners.Claim(9, 14, "ann", 10);

        JoinPoint(ann, 100);
        server.RaiseEverySecond();
        Assert.That(owners.Get(9), Is.Not.Null);

        JoinPoint(ann, 100);
        server.RaiseEverySecond();
        Assert.That(owners.Get(9), Is.Null);
    }
}
