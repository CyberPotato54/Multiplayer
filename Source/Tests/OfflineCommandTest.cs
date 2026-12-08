using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class OfflineCommandTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private MapOwnership owners = null!;
    private EventRecorder events = null!;
    private PrivateRecordingChatSource console = null!;
    private ServerPlayer ben = null!;
    private ServerPlayer anna = null!;
    private OfflinePolicy policy = null!;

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
        server.worldData.hostFactionId = 1;
        server.worldData.spectatorFactionId = 15;
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);

        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("anna", "anna", 14, "test");
        memory.AddMember("ben", "ben", 17, "test");
        memory.AddMember("cid", "cid", 17, "test");
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Claim(3, 14, "anna", 0);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        server.worldData.mapData[3] = [1];
        server.worldData.mapData[4] = [1];
        events = new EventRecorder(server);

        console = new PrivateRecordingChatSource();
        anna = Add("anna", 14, admin: true);
        ben = Add("ben", 17);
        ben.currentMapId = 8;
        policy = LagFixtures.AttachOffline(server, owners, true);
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

    private ServerPlayer Add(string name, int faction, bool admin = false)
    {
        var p = AccountTestPlayers.AddPlaying(server, name, admin: admin);
        p.FactionId = faction;
        return p;
    }

    private const string R24Colony17 =
        "The hold on ben and cid's colony is lifted. It stays lifted until ben and cid play and leave again, " +
        "or the server restarts.";

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private List<ServerEvent> Of(string kind) => events.Events.Where(e => e.Kind == kind).ToList();

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    [Test]
    public void Offline_ListsTheRulesAndEachColony()
    {
        memory.AddMember("cid", "cid", 17, "test");
        Run(console, "offline");

        Assert.That(console.Messages, Does.Contain("Colonies: hold on, map speed Everyone"));
        Assert.That(console.Messages, Does.Contain("faction 14: anna | attended | maps 3"));
        Assert.That(console.Messages, Does.Contain("faction 17: ben, cid | attended | maps 6, 7"));
        Assert.That(console.Messages.Last(), Is.EqualTo("unclaimed maps: 4"));
    }

    [Test]
    public void Offline_TheWorldCommandKey_IsNotAnUnclaimedMap()
    {
        // A player's command on the world (key -1) makes the key live in the gate; it is not a map.
        var cmd = new ScheduledCommand(CommandType.Designator, 0, ScheduledCommand.NoFaction,
            ScheduledCommand.Global, ben.id, [1]);
        server.worldData.mapCmds[ScheduledCommand.Global] = [ScheduledCommand.Serialize(cmd)];
        Assert.That(server.lagPolicy!.Gate.IsLiveMap(ScheduledCommand.Global), Is.True);

        Run(console, "offline");

        Assert.That(console.Messages.Last(), Is.EqualTo("unclaimed maps: 4"));
    }

    [Test]
    public void Offline_AHeldColony_ShowsHeld()
    {
        server.playerManager.SetDisconnected(ben.conn, MpDisconnectReason.ClientLeft);
        Run(console, "offline");
        Assert.That(console.Messages, Does.Contain("faction 17: ben, cid | held | maps 6, 7"));
    }

    [Test]
    public void Offline_Inactive_SaysWhy()
    {
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, false);
        Run(console, "offline");
        Assert.That(console.Messages[0], Does.EndWith(
            ", inactive: Saved/info.xml says the world was created without async time"));
    }

    [Test]
    public void Offline_ShowsDisputedMaps()
    {
        Run(ben, "offline claim 3");
        console.Messages.Clear();
        Run(console, "offline");
        Assert.That(console.Messages, Does.Contain("disputed maps: 3"));
    }

    [Test]
    public void Claim_WithoutArgument_UsesTheViewedMap()
    {
        server.worldData.mapData[8] = [1];
        Run(ben, "offline claim");

        Assert.That(owners.OwnerOf(8), Is.EqualTo(17));
        Assert.That(Chat(anna), Does.Contain(OfflineTexts.R15("ben", 8)));
        Assert.That(info, Does.Contain(OfflineTexts.L414(8, 17, "ben")));
        Assert.That(Of("map.claimed")[0].Data["state"], Is.EqualTo("claimed"));
        Assert.That(Of("map.claimed")[0].Data["map"], Is.EqualTo("8"));
    }

    [Test]
    public void Claim_WithAMapId_ClaimsThatMap()
    {
        Run(ben, "offline claim 4");
        Assert.That(owners.OwnerOf(4), Is.EqualTo(17));
    }

    [Test]
    public void Claim_FromTheWorldView_GetsR12()
    {
        ben.currentMapId = -2;
        Run(ben, "offline claim");
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R12));
        Assert.That(owners.Get(-2), Is.Null);
    }

    [Test]
    public void Claim_FromTheConsole_GetsR10_MarkedFailed()
    {
        Run(console, "offline claim 4");
        Assert.That(console.Failures, Is.EqualTo(new[] { OfflineTexts.R10 }));
    }

    [Test]
    public void Claim_ByANonMember_GetsR11()
    {
        var dan = Add("dan", 17);
        Run(dan, "offline claim 4");
        Assert.That(Chat(dan), Does.Contain(OfflineTexts.R11));
        Assert.That(owners.Get(4), Is.Null);
    }

    [Test]
    public void Claim_AsSpectator_GetsR11()
    {
        ben.FactionId = 15;
        Run(ben, "offline claim 4");
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R11));
    }

    [Test]
    public void Claim_WithoutFactionMemory_GetsR36()
    {
        server.factionMemory = null;
        Run(ben, "offline claim 4");
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R36(OfflineTexts.ReasonNoFactionMemory)));
    }

    [Test]
    public void Claim_Disputed_R13ToSender_R34ToAll_L423_Event()
    {
        Run(ben, "offline claim 3");

        Assert.That(owners.Get(3)!.State, Is.EqualTo(ClaimState.Disputed));
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R13(3)));
        Assert.That(Chat(anna), Does.Contain(OfflineTexts.R34("ben", 3)));
        Assert.That(Chat(anna), Does.Not.Contain(OfflineTexts.R13(3)));
        Assert.That(info, Does.Contain(OfflineTexts.L423(3, 14, "anna", "ben", 17)));
        var e = Of("map.disputed");
        Assert.That(e, Has.Count.EqualTo(1));
        Assert.That(e[0].Data["other"], Is.EqualTo("17"));
        Assert.That(e[0].Data["faction"], Is.EqualTo("14"));

        Run(ben, "offline claim 3");
        Assert.That(Of("map.disputed"), Has.Count.EqualTo(1));

        var dan = Add("dan", 22);
        memory.AddMember("dan", "dan", 22, "test");
        Run(dan, "offline claim 3");
        Assert.That(Chat(dan), Does.Contain(OfflineTexts.R37(3)));
    }

    [Test]
    public void Claim_AssignedByAnAdmin_GetsR35AndL415()
    {
        Run(console, "offline assign 4 14");
        info.Clear();
        Run(ben, "offline claim 4");
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R35(4)));
        Assert.That(info, Does.Contain(OfflineTexts.L415(4, "ben", "assigned by an admin")));
    }

    [Test]
    public void Claim_ColonyFull_GetsR14AndL415()
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, MaxMapsPerFaction = 2 });
        owners = MapOwnership.Load(Path.Combine(dir.Path, "Other"), () => Clock, () => 2);
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, true);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        Run(ben, "offline claim 4");
        Assert.That(Chat(ben), Does.Contain(OfflineTexts.R14(2)));
        Assert.That(info, Does.Contain(OfflineTexts.L415(4, "ben", "the colony holds 2 maps")));
    }

    [Test]
    public void Claim_Auto_FromAnAdmin_RaisesNoCommandRunEvent_ButTheTypedFormDoes()
    {
        anna.currentMapId = 3;
        Run(anna, "offline claim 3 auto");
        Run(anna, "offline claim auto");
        Assert.That(Of("command.run"), Is.Empty);

        Run(anna, "offline claim 3");
        Assert.That(Of("command.run"), Has.Count.EqualTo(1));

        // Only the claim form skips the event: an admin's release that ends in the word auto is still an event.
        Run(anna, "offline release auto");
        Assert.That(Of("command.run"), Has.Count.EqualTo(2));
    }

    [Test]
    public void Claim_Auto_SendsNoReply_InAnyCase()
    {
        using var detail = new DetailCapture();
        Run(console, "offline assign 4 14");
        int Replies() => Chat(ben).Count(l => l != OfflineTexts.R34("ben", 3));
        var before = Replies();
        info.Clear();

        // R35: assigned by an admin.
        Run(ben, "offline claim 4 auto");
        // R37: disputed.
        Run(ben, "offline claim 3 auto");
        var afterDispute = Replies();
        Run(ben, "offline claim 3 auto");
        // R12: no map in view.
        ben.currentMapId = -1;
        Run(ben, "offline claim auto");
        // R11: a spectator.
        ben.FactionId = 15;
        Run(ben, "offline claim 9 auto");
        ben.FactionId = 17;

        Assert.That(Replies(), Is.EqualTo(before));
        Assert.That(afterDispute, Is.EqualTo(before));
        Assert.That(detail.Lines, Does.Contain(OfflineTexts.L415(4, "ben", "assigned by an admin")));
        Assert.That(info.Any(l => l.StartsWith("Offline: claim of map")), Is.False);
        Assert.That(Chat(anna), Does.Contain(OfflineTexts.R34("ben", 3)));
    }

    [Test]
    public void Claim_Auto_ColonyFull_IsADetailLine()
    {
        owners = MapOwnership.Load(Path.Combine(dir.Path, "Other"), () => Clock, () => 1);
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, true);
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, MaxMapsPerFaction = 1 });
        owners.Claim(6, 17, "ben", 0);
        using var detail = new DetailCapture();
        var before = Chat(ben).Count;

        Run(ben, "offline claim 4 auto");

        Assert.That(Chat(ben).Count, Is.EqualTo(before));
        Assert.That(detail.Lines, Does.Contain(OfflineTexts.L415(4, "ben", "the colony holds 1 maps")));
        Assert.That(info.Any(l => l.StartsWith("Offline: claim of map")), Is.False);
    }

    [Test]
    public void Claim_Auto_WhileInactive_DoesNothing()
    {
        server.worldData.mapData[9] = [1];
        using var detail = new DetailCapture();
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, false);
        var before = Chat(anna).Count;

        Run(ben, "offline claim 9 auto");

        Assert.That(owners.Get(9), Is.Null);
        Assert.That(Chat(anna).Count, Is.EqualTo(before));
        Assert.That(info, Is.Empty);
        Assert.That(detail.Lines, Is.Empty);

        Run(ben, "offline claim 9");
        Assert.That(owners.OwnerOf(9), Is.EqualTo(17));
    }

    [Test]
    public void Unclaim_FromAMember_IsRefused()
    {
        Run(ben, "offline unclaim 6");
        Assert.That(Chat(ben), Does.Contain(ChatCommandTestText.Permission));
        Assert.That(owners.Get(6), Is.Not.Null);
    }

    [Test]
    public void Unclaim_FromAnAdmin_RemovesWithR17()
    {
        Run(anna, "offline unclaim 6");
        Assert.That(owners.Get(6), Is.Null);
        Assert.That(Chat(anna), Does.Contain(OfflineTexts.R17(6)));
        Assert.That(info, Does.Contain("Offline: removed the claim on map 6 (anna)."));

        Run(anna, "offline unclaim 6");
        Assert.That(Chat(anna), Does.Contain(OfflineTexts.R18(6)));
    }

    [Test]
    public void Assign_ToAPlayer_Online_And_Offline()
    {
        Run(console, "offline assign 4 ben");
        Assert.That(owners.OwnerOf(4), Is.EqualTo(17));
        Assert.That(owners.Get(4)!.State, Is.EqualTo(ClaimState.Assigned));
        Assert.That(owners.Get(4)!.By, Is.EqualTo("console"));
        Assert.That(console.Messages, Does.Contain("Map 4 now belongs to ben and cid's colony."));
        Assert.That(info, Does.Contain(OfflineTexts.L414(4, 17, "console")));
        Assert.That(Of("map.claimed").Last().Data["state"], Is.EqualTo("assigned"));

        Run(anna, "offline assign 9 cid");
        Assert.That(owners.OwnerOf(9), Is.EqualTo(17));
        Assert.That(owners.Get(9)!.By, Is.EqualTo("admin:anna"));
    }

    [Test]
    public void Assign_ExactKeyWinsOverAnOnlineSubstring()
    {
        memory.AddMember("benny", "benny", 14, "test");
        Add("benny", 14);
        server.playerManager.SetDisconnected(ben.conn, MpDisconnectReason.ClientLeft);

        Run(console, "offline assign 6 ben");

        Assert.That(owners.OwnerOf(6), Is.EqualTo(17));
    }

    [Test]
    public void Assign_WithALoginInProgress_DoesNotThrow()
    {
        TestServers.AddUnauthenticated(server);
        Assert.DoesNotThrow(() => Run(console, "offline assign 6 nobody"));
        Assert.That(console.Failures, Has.Count.EqualTo(1));
    }

    [Test]
    public void Assign_ToSpectatorOrUnknownFaction_IsRefused()
    {
        var before = File.ReadAllText(Path.Combine(saved, "mapowners.toml"));
        Run(console, "offline assign 6 15");
        Run(console, "offline assign 6 99");
        Assert.That(console.Failures, Is.EqualTo(new[] { OfflineTexts.R26("15"), OfflineTexts.R26("99") }));
        Assert.That(File.ReadAllText(Path.Combine(saved, "mapowners.toml")), Is.EqualTo(before));
    }

    [Test]
    public void Assign_ToANameWithoutColony_GetsR25()
    {
        Add("dan", 17);
        Run(console, "offline assign 6 dan");
        Assert.That(console.Failures, Is.EqualTo(new[] { OfflineTexts.R25("dan") }));
    }

    [Test]
    public void Assign_ToAHeldColony_HoldsAtOnce()
    {
        server.playerManager.SetDisconnected(ben.conn, MpDisconnectReason.ClientLeft);
        Run(console, "offline assign 4 17");
        Assert.That(policy.IsHeld(4), Is.True);
        Assert.That(policy.PendingMaps, Does.Contain(4));
    }

    [Test]
    public void Release_R24_R33_R27()
    {
        server.playerManager.SetDisconnected(ben.conn, MpDisconnectReason.ClientLeft);

        Run(console, "offline release 17");
        Assert.That(console.Messages, Does.Contain(R24Colony17));
        Assert.That(policy.IsColonyHeld(17), Is.False);
        Assert.That(info, Does.Contain(OfflineTexts.L419(17, "console")));

        Run(console, "offline release 17");
        Assert.That(console.Failures, Does.Contain("ben and cid's colony is not held."));

        Run(console, "offline release 14");
        Run(console, "offline release 1");
        Assert.That(console.Failures, Does.Contain("Colony 1 (no members) has no claimed map."));
    }

    [Test]
    public void Release_ColonyWithoutMembersThatOwnsMaps_ByFactionId()
    {
        policy.Reconcile("test");
        memory.RemoveMember("anna", "anna", 14, "test");
        policy.Reconcile("test");
        Assert.That(memory.MembersOf(14), Is.Empty);
        Assert.That(policy.IsColonyHeld(14), Is.True);

        Run(console, "offline release 14");

        Assert.That(console.Messages, Does.Contain(
            "The hold on colony 14 (no members) is lifted. It stays lifted until its players play and leave again, " +
            "or the server restarts."));
        Assert.That(console.Failures, Has.None.Contains("Unknown faction id"));
        Assert.That(policy.IsColonyHeld(14), Is.False);
    }

    [Test]
    public void Resolve_FactionIdWithoutMembersAndWithoutMaps_StaysUnknown()
    {
        memory.RemoveMember("anna", "anna", 14, "test");
        owners.Remove(3, "test");

        Run(console, "offline release 14");

        Assert.That(console.Failures, Does.Contain(OfflineTexts.R26("14")));
    }

    [Test]
    public void Assign_ToColonyWithoutMembersThatOwnsMaps_ByFactionId()
    {
        memory.RemoveMember("anna", "anna", 14, "test");

        Run(console, "offline assign 4 14");

        Assert.That(owners.OwnerOf(4), Is.EqualTo(14));
    }

    [Test]
    public void Limit_TwentyAMinutePerAccount_ConsoleUnlimited()
    {
        for (var i = 0; i < 20; i++) server.worldData.mapData[20 + i] = [1];
        server.worldData.mapData[90] = [1];
        for (var i = 0; i < 20; i++) Run(ben, $"offline claim {20 + i}");
        var count = Chat(anna).Count(l => l.Contains("claimed map"));
        Assert.That(count, Is.EqualTo(8 - 2));

        var before = Chat(ben).Count;
        Run(ben, "offline claim 90");
        Assert.That(Chat(ben).Count, Is.EqualTo(before));

        Seconds(60);
        Run(ben, "offline claim 3");
        Assert.That(Chat(ben).Count, Is.GreaterThan(before));

        for (var i = 0; i < 30; i++) Run(console, $"offline assign {100 + i} 14");
        Assert.That(owners.OwnerOf(129), Is.EqualTo(14));
    }

    [Test]
    public void Limit_CountsClaimUnclaimAndAssignTogether()
    {
        for (var i = 0; i < 8; i++) server.worldData.mapData[30 + i] = [1];
        server.worldData.mapData[71] = [1];
        memory.AddMember("anna", "anna", 14, "test");
        for (var i = 0; i < 8; i++) Run(anna, $"offline claim {30 + i}");
        for (var i = 0; i < 6; i++) Run(anna, $"offline assign {50 + i} 14");
        for (var i = 0; i < 6; i++) Run(anna, $"offline unclaim {50 + i}");

        Run(anna, "offline assign 70 14");
        Assert.That(owners.Get(70), Is.Null);
        Run(anna, "offline claim 71");
        Assert.That(owners.Get(71), Is.Null);
    }

    [Test]
    public void Hosted_CanUseIsFalse()
    {
        var hosted = TestServers.Hosted("h");
        var host = TestServers.AddPlayingPlayer(hosted, "h");
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("offline", out var found), Is.True);
        Assert.That(found.CanUse(host), Is.False);
        Assert.That(found.CanUse(new PrivateRecordingChatSource()), Is.False);
    }

    [Test]
    public void PolicyNull_GetsR36()
    {
        server.offlinePolicy = null;
        Run(console, "offline");
        Assert.That(console.Failures, Is.EqualTo(new[] { OfflineTexts.R36("the server has no world loaded") }));
    }

    [Test]
    public void BadArguments_GetTheUsageLine()
    {
        Run(console, "offline frobnicate");
        Run(console, "offline claim x");
        Run(console, "offline assign 6");
        Assert.That(console.Failures, Is.EqualTo(new[] { OfflineTexts.Usage, OfflineTexts.Usage, OfflineTexts.Usage }));
    }
}

internal static class ChatCommandTestText
{
    public const string Permission = "No permission";
}
