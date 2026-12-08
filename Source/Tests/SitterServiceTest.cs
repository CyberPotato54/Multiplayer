using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// The sitter service on a standalone server: grants, takes, the end of a sit, the presence seam and the moves of a sitter.
/// Colonies: 14 is ann's, 17 is ben's and cid's, 20 is sam's. Sam is the friend who sits.
/// </summary>
[TestFixture]
public class SitterServiceTest
{
    private const int Host = 12, Spec = 9;
    private static readonly DateTime T0 = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private MultiplayerServer server = null!;
    private FactionMemory memory = null!;
    private MapOwnership owners = null!;
    private EventRecorder events = null!;
    private SitterService service = null!;
    private OfflinePolicy policy = null!;
    private DateTime now;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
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
        events = new EventRecorder(server);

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

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private static string LastChat(ServerPlayer p) => Chat(p)[^1];

    private List<ServerEvent> Of(string kind) => events.Events.Where(e => e.Kind == kind).ToList();

    private List<ScheduledCommand> Sitters() =>
        server.worldData.mapCmds[ScheduledCommand.Global].Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.type == CommandType.Sitters).ToList();

    private static void Move(ServerPlayer mover, int who, int faction) =>
        ((ServerPlayingState)mover.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(who, faction));

    private const string Colony17 = "ben and cid's colony";

    /// A grant of colony 17 to sam, made by ben, with ben and cid gone, and sam still in his own colony.
    private (ServerPlayer Sam, ServerPlayer Dan) AwayWithGrant(int hours = 12)
    {
        var ben = Add("ben", 17);
        var cid = Add("cid", 17);
        var sam = Add("sam", 20);
        var dan = Add("dan", Spec);
        Seconds(1);   // the policy sees them present, as it does when they have played for a moment
        Run(ben, $"sitter sam {hours}");
        Leave(ben);
        Leave(cid);
        Assert.That(policy.IsColonyHeld(17), Is.True, "the colony is away and held");
        return (sam, dan);
    }

    // ---- Grant ----

    [Test]
    public void Grant_ByAMember_AnswersBothSides_AndWritesTheFile()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);

        Run(ben, "sitter sam 12");

        var until = T0.AddHours(12);
        Assert.That(Chat(ben), Does.Contain(SitterTexts.GrantedToOwner("sam", Colony17, 12, until)));
        Assert.That(Chat(sam), Does.Contain(SitterTexts.GrantedToSitter("ben", Colony17, until)));
        var grant = service.Table.ForFaction(17)!;
        Assert.That((grant.Sitter, grant.By, grant.GrantedUtc, grant.UntilUtc), Is.EqualTo(("sam", "ben", T0, until)));
        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml")), Is.True);
        Assert.That(SitterTable.Parse(File.ReadAllText(Path.Combine(saved, "sitters.toml"))).ForFaction(17)!.Sitter,
            Is.EqualTo("sam"));
        Assert.That(info, Has.Some.EqualTo(SitterTexts.GrantLog("ben", "sam", 17, until)));
        Assert.That(Sitters(), Is.Empty, "a grant changes nothing the simulation holds");
    }

    [Test]
    public void Grant_WithoutHours_Is24Hours_AndMoreThanTheCapIsCutAndSaid()
    {
        var ben = Add("ben", 17);
        Add("sam", 20);
        Add("tom", Spec);

        Run(ben, "sitter sam");
        Assert.That(service.Table.ForFaction(17)!.UntilUtc, Is.EqualTo(T0.AddHours(24)));
        service.Table.Remove(17);

        Run(ben, "sitter sam 999");
        Assert.That(service.Table.ForFaction(17)!.UntilUtc, Is.EqualTo(T0.AddHours(48)));
        Assert.That(Chat(ben), Does.Contain(SitterTexts.Clamped(48)));
        service.Table.Remove(17);

        Run(ben, "sitter sam 0");
        Assert.That(service.Table.ForFaction(17)!.UntilUtc, Is.EqualTo(T0.AddHours(1)));
    }

    [Test]
    public void Grant_TheCapIsTheSettings_AndADefaultAboveItIsCut()
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, SitterMaxHours = 10 });
        var ben = Add("ben", 17);
        Add("sam", 20);

        Run(ben, "sitter sam");

        Assert.That(service.Table.ForFaction(17)!.UntilUtc, Is.EqualTo(T0.AddHours(10)));
    }

    [Test]
    public void Grant_OneGrantPerColony_AndPerSitter()
    {
        var ben = Add("ben", 17);
        var ann = Add("ann", 14);
        Add("sam", 20);
        Add("tom", Spec);

        Run(ben, "sitter sam 5");
        Run(ben, "sitter tom 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.ColonyHasSitter));

        Run(ann, "sitter sam 5");
        Assert.That(LastChat(ann), Is.EqualTo(SitterTexts.SitterBusy("sam")));
        Assert.That(service.Table.Count, Is.EqualTo(1));
    }

    [Test]
    public void Grant_RefusalsHaveTheirTexts()
    {
        var ben = Add("ben", 17);
        var dan = Add("dan", Spec);
        Add("sam", 20);

        Run(dan, "sitter sam 5");
        Assert.That(LastChat(dan), Is.EqualTo(SitterTexts.Spectators));

        Run(ben, "sitter ben 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.SelfRefusal));

        Add("cid", 17);
        Run(ben, "sitter cid 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.AlreadyMember("cid")));

        Run(ben, "sitter nobody 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.UnknownPlayer("nobody")));

        Run(ben, "sitter sam 5 14");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.NotMemberRefusal), "a member of another colony");

        owners.Remove(6, "test");
        owners.Remove(7, "test");
        Run(ben, "sitter sam 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.NoMaps(Colony17)));
        Assert.That(service.Table.Count, Is.Zero);
    }

    [Test]
    public void Grant_NeedsHoldsAndOwned_AndSittersOffRefuses()
    {
        var ben = Add("ben", 17);
        Add("sam", 20);

        LagFixtures.SetLag(server, new LagSettings());
        Run(ben, "sitter sam 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.NeedsHold));

        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        memory.Mode = FactionMemoryMode.Remember;
        Run(ben, "sitter sam 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.NeedsHold));

        memory.Mode = FactionMemoryMode.Owned;
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, SitterMaxHours = 0 });
        Run(ben, "sitter sam 5");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.Off));
        Assert.That(service.Table.Count, Is.Zero);
    }

    [Test]
    public void Grant_ByAnAdmin_NamesTheColonyWithAThirdWord()
    {
        var root = Add("root", Spec, admin: true);
        Add("sam", 20);

        Run(root, "sitter sam 5");
        Assert.That(LastChat(root), Is.EqualTo(SitterTexts.NeedsColonyId));

        Run(root, "sitter sam 5 17");
        Assert.That(service.Table.ForFaction(17)!.By, Is.EqualTo("root"));

        Run(root, "sitter tom 5 99");
        Assert.That(LastChat(root), Is.Not.EqualTo(SitterTexts.NeedsColonyId));
        Assert.That(service.Table.Count, Is.EqualTo(1));
    }

    [Test]
    public void Grant_ByTheConsole_NeedsAnId_AndIsAdmin()
    {
        Add("sam", 20);
        var console = new PrivateRecordingChatSource();

        Run(console, "sitter sam 5");
        Assert.That(console.Messages[^1], Is.EqualTo(SitterTexts.NeedsColonyId));

        Run(console, "sitter sam 5 17");
        Assert.That(service.Table.ForFaction(17)!.By, Is.EqualTo("console"));
        Assert.That(SitterTable.Parse(service.Table.ToText()).Count, Is.EqualTo(1), "the file reads back");
    }

    [Test]
    public void Grant_AnUnknownColonyIdOfAnAdmin_IsRefused()
    {
        var root = Add("root", Spec, admin: true);
        Add("sam", 20);

        Run(root, "sitter sam 5 55");

        Assert.That(LastChat(root), Is.EqualTo(SitterTexts.NoMaps("colony 55 (no members)")));
        Assert.That(service.Table.Count, Is.Zero);
    }

    [Test]
    public void Grant_AccountsOff_AddsTheWarningLine()
    {
        var ben = Add("ben", 17);
        Add("sam", 20);

        Run(ben, "sitter sam 5");

        Assert.That(Chat(ben), Does.Contain(SitterTexts.AccountsOff("sam")));
    }

    [Test]
    public void Grant_TheTableStopsAtSixtyFour()
    {
        var root = new PrivateRecordingChatSource();
        for (var i = 0; i < 64; i++)
            service.Table.Add(new SitterGrant
            {
                Faction = 1000 + i, Sitter = "p" + i.ToString("D3"), SitterName = "p", By = "ann", ByName = "ann",
                GrantedUtc = T0, UntilUtc = T0.AddHours(5)
            });
        Add("sam", 20);

        Run(root, "sitter sam 5 17");

        Assert.That(root.Messages[^1], Is.EqualTo(SitterTexts.TableFull));
        Assert.That(service.Table.Count, Is.EqualTo(64));
    }

    // ---- Words of the command ----

    [Test]
    public void ASitterNamedLikeAWord_IsLetInWithGrant()
    {
        var ben = Add("ben", 17);
        var end = Add("end", 20);
        Member("end", 20);

        Run(ben, "sitter grant end 3");
        Assert.That(service.Table.ForFaction(17)!.Sitter, Is.EqualTo("end"));
        Assert.That(Chat(end), Has.Some.Contains("lets you run"));

        Run(ben, "sitter end");
        Assert.That(service.Table.Count, Is.Zero, "the word still ends");
    }

    [TestCase("sitter sam abc")]
    [TestCase("sitter sam 12345")]
    [TestCase("sitter sam 5 x")]
    [TestCase("sitter sam 5 17 3")]
    [TestCase("sitter list now")]
    [TestCase("sitter take 1 2")]
    [TestCase("sitter back 4")]
    [TestCase("sitter grant")]
    [TestCase("sitter end x")]
    public void BadWords_GetTheUsageLine(string line)
    {
        var ben = Add("ben", 17);
        Add("sam", 20);

        Run(ben, line);

        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.Usage));
        Assert.That(service.Table.Count, Is.Zero);
    }

    [Test]
    public void TheCommand_IsStandaloneOnly()
    {
        var hosted = TestServers.Hosted("host");
        var player = TestServers.AddPlayingPlayer(hosted, "guest");

        Assert.That(new SitterCommand().CanUse(player), Is.False);
        MultiplayerServer.instance = server;
        Assert.That(new SitterCommand().CanUse(player), Is.True);
    }

    // ---- Take ----

    [Test]
    public void Take_RefusedWhileAMemberIsInTheGame()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);
        Run(ben, "sitter sam 12");

        Run(sam, "sitter take");

        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.OwnerHere(Colony17)));
        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(service.Table.ForFaction(17)!.TakenUtc, Is.Null);
        Assert.That(Sitters(), Is.Empty);
    }

    [Test]
    public void Take_AllowedWhenTheColonyIsAway_MovesTheSitterAndSendsTheTable()
    {
        var (sam, _) = AwayWithGrant();
        var cmds = server.commands.SentCmds;

        Run(sam, "sitter take");

        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(AccountTestPlayers.Conn(sam).FactionPackets, Does.Contain((sam.id, 17)));
        var table = Sitters().Last();
        Assert.That(SittersPayload.TryRead(table.data), Is.EqualTo(new[] { (sam.id, 17) }));
        Assert.That(table.factionId, Is.EqualTo(ScheduledCommand.NoFaction));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Take(Colony17, T0.AddHours(12))));
        Assert.That(service.Table.ForFaction(17)!.TakenUtc, Is.EqualTo(T0));
        Assert.That(server.commands.SentCmds - cmds, Is.EqualTo(1), "the table is the only command of a take");
        Assert.That(Of("colony.sitter_started"), Has.Count.EqualTo(1));
        Assert.That(Of("colony.sitter_started")[0].Data["faction"], Is.EqualTo("17"));
        Assert.That(info, Has.Some.EqualTo(SitterTexts.TakeLog("sam", 17)));
    }

    [Test]
    public void Take_TheMemoryIsNeverTouched()
    {
        var (sam, _) = AwayWithGrant();

        Run(sam, "sitter take");

        Assert.That(memory.IsMember("sam", 17), Is.False);
        Assert.That(memory.FactionOf("sam"), Is.EqualTo(20));
        Assert.That(memory.MembersOf(17), Is.EquivalentTo(new[] { "ben", "cid" }));
    }

    [Test]
    public void Take_WithoutAGrant_Anywhere_IsRefusedAndMovesNobody()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);
        Leave(ben);

        Run(sam, "sitter take");
        Run(sam, "sitter take 17");

        Assert.That(Chat(sam), Does.Contain(SitterTexts.NoGrant));
        Assert.That(Chat(sam), Has.None.Contains("is in the game"));
        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(Sitters(), Is.Empty);
    }

    [Test]
    public void Take_OfAnotherColonyThanTheGrantNames_IsRefused()
    {
        var (sam, _) = AwayWithGrant();

        Run(sam, "sitter take 14");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.NoGrant));
    }

    [Test]
    public void Take_ExpiredGrant_IsRefused()
    {
        var (sam, _) = AwayWithGrant(hours: 2);
        now = now.AddHours(3);

        Run(sam, "sitter take");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Expired(Colony17)));
    }

    [Test]
    public void Take_ColonyWithNoMap_IsRefused()
    {
        var (sam, _) = AwayWithGrant();
        owners.Remove(6, "test");
        owners.Remove(7, "test");

        Run(sam, "sitter take");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.NoMaps(Colony17)));
    }

    [Test]
    public void Take_NoAccountLogin_IsRefused_WhenAccountsAreOn()
    {
        var (sam, _) = AwayWithGrant();
        sam.Identity = new PlayerIdentity("sam", verified: false, admin: false);
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
            [new Account("sam", "Sam", Created: "2026-11-01"), new Account("ben", "Ben", Created: "2026-11-01")]));
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;

        Run(sam, "sitter take");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.NotLoggedIn));
    }

    // ---- The seam ----

    [Test]
    public void WhileTheSitterPlays_TheColonyIsAttended_AndTheSittersOwnColonyIsHeld()
    {
        var (sam, _) = AwayWithGrant();
        Assert.That(policy.IsColonyHeld(20), Is.False, "sam is home before the take");
        var before = Chat(sam).Count;

        Run(sam, "sitter take");

        Assert.That(policy.IsAttended(17), Is.True);
        Assert.That(policy.IsColonyHeld(17), Is.False);
        Assert.That(policy.IsPresent(20), Is.False, "he is not in his own colony now");
        Assert.That(policy.IsColonyHeld(20), Is.True);
        Assert.That(policy.PendingMaps, Does.Contain(9));
        Assert.That(policy.PendingMaps, Has.None.EqualTo(6).Or.EqualTo(7), "the sat colony is not paused");
        Assert.That(policy.PendingReason(9), Is.EqualTo("hold"));
        Assert.That(Chat(sam).Skip(before), Has.None.Contains("Welcome back"), "a sitter was not away");
    }

    [Test]
    public void WhenTheSitterDisconnects_TheColonyIsHeldAgain_AndTheGrantStays()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        var cmds = Sitters().Count;

        Leave(sam);

        Assert.That(policy.IsColonyHeld(17), Is.True);
        Assert.That(policy.PendingMaps, Is.EquivalentTo(new[] { 3, 6, 7, 9 }), "ann's colony is away too");
        Assert.That(policy.PendingReason(6), Is.EqualTo("hold"));
        Assert.That(service.Table.ForFaction(17), Is.Not.Null, "the grant lives until its end");
        Assert.That(Sitters(), Has.Count.EqualTo(cmds + 1));
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty, "the table without his id");
    }

    [Test]
    public void AtTheEnd_TheSittersOwnColonyIsAttendedAgain()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Assert.That(policy.IsColonyHeld(20), Is.True);

        Run(sam, "sitter back");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(policy.IsColonyHeld(20), Is.False);
        Assert.That(policy.IsAttended(20), Is.True);
        Assert.That(policy.IsColonyHeld(17), Is.True, "nobody of 17 plays");
    }

    [Test]
    public void ARejoiningSitter_IsInHisOwnColony_AndMustTakeAgain()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Leave(sam);

        var again = Add("sam", Spec);
        server.playerManager.OnJoin(again);

        Assert.That(again.FactionId, Is.EqualTo(20), "the memory's home, not the colony he sat");
        Assert.That(service.IsSitting(again), Is.False);
        Assert.That(policy.IsColonyHeld(17), Is.True);

        Run(again, "sitter take");

        Assert.That(again.FactionId, Is.EqualTo(17));
        Assert.That(policy.IsColonyHeld(17), Is.False);
    }

    // ---- The end of a sit ----

    [Test]
    public void OwnerReturn_EndsTheSitWithinOneSecond()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Seconds(5);

        var ben = Add("ben", 17);
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
        var ended = Of("colony.sitter_ended").Single();
        Assert.That(ended.Data["reason"], Is.EqualTo("owner_back"));
        Assert.That(ended.Data["taken"], Is.EqualTo("1"));
        Assert.That(ended.Data["minutes"], Is.EqualTo("0"));
        Assert.That(ended.Data["faction"], Is.EqualTo("17"));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Ended(Colony17, "the owner was back")));
        Assert.That(policy.IsColonyHeld(17), Is.False, "the owner is here");
        Assert.That(policy.IsColonyHeld(20), Is.False);
        Assert.That(ben.FactionId, Is.EqualTo(17));
    }

    [Test]
    public void OwnerReturn_WithTheSitterAway_LeavesTheGrantForLater()
    {
        var (sam, _) = AwayWithGrant();

        Add("ben", 17);
        Seconds(3);

        Assert.That(service.Table.ForFaction(17), Is.Not.Null, "an unused grant waits for the owner to leave");
        Assert.That(Of("colony.sitter_ended"), Is.Empty);
        Assert.That(sam.FactionId, Is.EqualTo(20));
    }

    // Two grants that run out in the same turn end together and the table goes out once, after both sitters have moved.
    [Test]
    public void TwoGrantsDueInOneCall_EndTogether_AndTheTableIsSentOnce()
    {
        var (sam, dan) = AwayWithGrant(hours: 2);
        var ann = Add("ann", 14);
        var eve = Add("eve", Spec);
        Seconds(1);
        Run(ann, "sitter eve 2");
        Leave(ann);
        Run(sam, "sitter take");
        Run(eve, "sitter take");
        Assert.That((sam.FactionId, eve.FactionId), Is.EqualTo((17, 14)));
        var sent = Sitters().Count;
        var seen = AccountTestPlayers.Conn(dan).Sent.Count;

        now = now.AddHours(2);
        service.SendTableIfChanged();

        // What an observer receives: every move of a sitter comes before the first table, so no client ever holds a
        // table without a sitter whom the server still has in the colony.
        var slice = AccountTestPlayers.Conn(dan).Sent.Skip(seen).ToList();
        var lastMove = slice.FindLastIndex(p => p.Id == Packets.Server_SetFaction);
        var firstTable = slice.FindIndex(p =>
        {
            if (p.Id != Packets.Server_Command) return false;
            var cmd = new ServerCommandPacket();
            cmd.Bind(new PacketReader(new ByteReader(p.Data)));
            return cmd.type == CommandType.Sitters;
        });
        Assert.That(lastMove, Is.GreaterThanOrEqualTo(0));
        Assert.That(firstTable, Is.GreaterThan(lastMove), "a table went out before every due sitter was moved");

        Assert.That((sam.FactionId, eve.FactionId), Is.EqualTo((20, Spec)));
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(Sitters(), Has.Count.EqualTo(sent + 1), "one table for both ends");
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
        Assert.That(Of("colony.sitter_ended"), Has.Count.EqualTo(2));
    }

    // The join path sends the table too (PlayerManager.SendInitDataCommand): a due grant ends before its pairs are read.
    [Test]
    public void TheJoinPathsTable_EndsADueGrantFirst()
    {
        var (sam, _) = AwayWithGrant(hours: 2);
        Run(sam, "sitter take");

        now = now.AddHours(2);
        server.playerManager.SendSittersCommand();

        Assert.That(sam.FactionId, Is.EqualTo(20), "moved out before the table was written");
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
        Assert.That(Of("colony.sitter_ended"), Has.Count.EqualTo(1));
    }

    // A send that throws while a due grant ends must not leave the pass marked as running: the next table still goes out.
    [Test]
    public void AThrowWhileADueGrantEnds_LeavesLaterTableSendsWorking()
    {
        var (sam, _) = AwayWithGrant(hours: 2);
        Run(sam, "sitter take");
        AccountTestPlayers.Conn(sam).ThrowOnSend = true;

        now = now.AddHours(2);
        Assert.Throws<InvalidOperationException>(() => service.SendTableIfChanged());

        AccountTestPlayers.Conn(sam).ThrowOnSend = false;
        var sent = Sitters().Count;
        service.SendTableIfChanged();

        Assert.That(Sitters(), Has.Count.EqualTo(sent + 1), "the table of the failed turn goes out now");
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
    }

    // Audit F4: between the end of the grant's time and the next second, another event (a join, a faction change) sends the
    // table. It must not drop the sitter while the server still holds him in the colony: the grant ends first.
    [Test]
    public void ATableSentAfterTheTimeIsUp_EndsTheGrantFirst_SoNoSitterIsInTheColonyWithoutTheTable()
    {
        var (sam, _) = AwayWithGrant(hours: 2);
        Run(sam, "sitter take");
        Assert.That(sam.FactionId, Is.EqualTo(17));
        var sent = Sitters().Count;

        now = now.AddHours(2);
        service.SendTableIfChanged();

        Assert.That(sam.FactionId, Is.EqualTo(20), "moved out in the same turn the table dropped him");
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(Sitters(), Has.Count.EqualTo(sent + 1), "one table, sent after the move");
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("expired"));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Ended(Colony17, "time ran out")));
    }

    [Test]
    public void TheClock_EndsTheSit_AtTheUntilTime()
    {
        var (sam, _) = AwayWithGrant(hours: 2);
        Run(sam, "sitter take");
        now = now.AddHours(2).AddTicks(-1);
        Seconds(1);
        Assert.That(sam.FactionId, Is.EqualTo(17), "not yet");

        now = now.AddTicks(1);
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("expired"));
        Assert.That(policy.IsColonyHeld(17), Is.True, "nobody plays 17 again");
        Assert.That(policy.PendingReason(6), Is.EqualTo("hold"));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Ended(Colony17, "time ran out")));
    }

    [Test]
    public void AnUnusedGrant_EndsByItself_AndTheTableStaysSmall()
    {
        var (_, _) = AwayWithGrant(hours: 1);
        now = now.AddHours(1);

        Seconds(1);

        Assert.That(service.Table.Count, Is.Zero);
        var ended = Of("colony.sitter_ended").Single();
        Assert.That((ended.Data["taken"], ended.Data["reason"]), Is.EqualTo(("0", "expired")));
        Assert.That(Sitters(), Is.Empty, "nobody sat, so the table never changed");
    }

    [Test]
    public void TheSeconds_AreCountedWhileTheSitterIsInside()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        Seconds(125);
        Run(sam, "sitter back");

        Assert.That(Of("colony.sitter_ended").Single().Data["minutes"], Is.EqualTo("2"));
    }

    [Test]
    public void EndByAMember_MovesTheSitterOut_AndNamesWhoDidIt()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        var ben = Add("ben", 17);
        // ben is back in the game, but this second has not run: the member ends it first
        Run(ben, "sitter end");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(service.Table.Count, Is.Zero);
        var ended = Of("colony.sitter_ended").Single();
        Assert.That((ended.Data["reason"], ended.Data["by"]), Is.EqualTo(("member", "ben")));
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.EndedToOwner("sam", Colony17)));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Ended(Colony17, "ben ended it")));
    }

    [Test]
    public void EndByAnAdmin_WithTheColonyId()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        var root = Add("root", Spec, admin: true);

        Run(root, "sitter end");
        Assert.That(LastChat(root), Is.EqualTo(SitterTexts.NeedsColonyId));
        Run(root, "sitter end 17");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("admin"));
    }

    [Test]
    public void End_ByAStranger_AndByTheSitter_IsRefused()
    {
        var (sam, dan) = AwayWithGrant();
        Run(sam, "sitter take");

        Run(dan, "sitter end 17");
        Assert.That(LastChat(dan), Is.EqualTo(SitterTexts.NotMemberRefusal));
        Run(sam, "sitter end");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Spectators));
        Run(sam, "sitter end 17");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.SitterCannotGrant));

        Assert.That(service.Table.ForFaction(17), Is.Not.Null);
        Assert.That(sam.FactionId, Is.EqualTo(17));
    }

    [Test]
    public void Back_EndsTheGrant_AndATakeAfterwardsHasNoGrant()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        Run(sam, "sitter back");

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Back(Colony17)));
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("sitter"));
        Run(sam, "sitter take");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.NoGrant));
        Run(sam, "sitter back");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.NoGrant));
    }

    [Test]
    public void TheSitterGrantRow_ExpectsTheTextsThatTheServiceReallyAnswers()
    {
        // R-SIT4 (sitter-grant): while B sits, `/sitter <name> 2 <colony id>` is answered with SitterCannotGrant, the plain
        // `/sitter <name> 2` and `/faction invite` with the Spectators text.
        string Row(string text) => text.Replace('_', ' ');
        var (sam, _) = AwayWithGrant();
        Add("tom", Spec);
        Run(sam, "sitter take");

        Run(sam, "sitter tom 2 17");
        Assert.That(LastChat(sam), Is.EqualTo(Row(Multiplayer.Harness.SitterScenarios.SitterCannotGrantText)));
        Run(sam, "faction invite tom");
        Assert.That(LastChat(sam), Is.EqualTo(Row(Multiplayer.Harness.SitterScenarios.NotInColonyText)));
        Run(sam, "sitter tom 2");
        Assert.That(LastChat(sam), Is.EqualTo(Row(Multiplayer.Harness.SitterScenarios.NotInColonyText)));
        Assert.That(Chat(sam).Count(l => l.Contains(Row(Multiplayer.Harness.SitterScenarios.NotInColonyText))), Is.EqualTo(2));
    }

    [Test]
    public void ASitter_CannotGrant_InviteOrLeave()
    {
        var (sam, _) = AwayWithGrant();
        Add("tom", Spec);
        Run(sam, "sitter take");

        Run(sam, "sitter tom 5");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.Spectators), "he is in no colony of his own");
        Run(sam, "sitter tom 5 17");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.SitterCannotGrant));
        Run(sam, "faction invite tom");
        Assert.That(LastChat(sam), Is.EqualTo("You are not in a colony of your own."));
        Run(sam, "faction leave");
        Assert.That(LastChat(sam), Is.EqualTo("You are not in a colony of your own."));
        Assert.That(memory.IsMember("sam", 17), Is.False);
    }

    [Test]
    public void ASitterWhoBecomesAMember_StaysAndIsNoSitterAnyMore()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        memory.AddMember("sam", "sam", 17, "admin");
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.Empty);
        Assert.That(Of("colony.sitter_ended"), Is.Empty, "a person did it; no summary");
        Assert.That(policy.IsPresent(17), Is.True, "as a member now");
    }

    [Test]
    public void NoMembersLeft_EndsTheSit()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        memory.RemoveMember("ben", "ben", 17, "admin");
        memory.RemoveMember("cid", "cid", 17, "admin");
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("no_members"));
    }

    [Test]
    public void NoMapLeft_EndsTheSit()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        owners.Remove(6, "test");
        owners.Remove(7, "test");
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("no_members"));
    }

    [Test]
    public void SittersTurnedOff_EndsEveryGrantAtTheNextSecond()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, SitterMaxHours = 0 });
        Seconds(1);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(Of("colony.sitter_ended").Single().Data["reason"], Is.EqualTo("disabled"));
    }

    [Test]
    public void HoldsTurnedOff_OrOwnedLeft_EndsTheGrantsToo()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        memory.Mode = FactionMemoryMode.Remember;
        Seconds(1);

        Assert.That(service.Table.Count, Is.Zero);
        Assert.That(sam.FactionId, Is.EqualTo(20));
    }

    [Test]
    public void TheSitter_MovedElsewhereByAnAdmin_IsNoSitterAndTheSeamFollows()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Assert.That(policy.IsColonyHeld(17), Is.False);

        sam.FactionId = Spec;   // what an admin's move does
        Seconds(1);

        Assert.That(service.IsSitting(sam), Is.False);
        Assert.That(policy.IsColonyHeld(17), Is.True, "nobody is in it");
        Assert.That(service.Table.ForFaction(17), Is.Not.Null, "the grant is still his until its end");
    }

    // ---- The window ----

    [Test]
    public void TheFactionWindow_TakesTheGrantedColony_ThroughTheSamePath()
    {
        var (sam, _) = AwayWithGrant();

        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(service.IsSitting(sam), Is.True);
        Assert.That(SittersPayload.TryRead(Sitters().Last().data), Is.EqualTo(new[] { (sam.id, 17) }));
        Assert.That(memory.IsMember("sam", 17), Is.False);
    }

    [Test]
    public void TheFactionWindow_WithoutAGrant_IsRefusedAsBefore()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);
        Leave(ben);

        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(FactionTexts.NotMember));
        Assert.That(AccountTestPlayers.Conn(sam).FactionPackets.Last(), Is.EqualTo((sam.id, 20)));
        Assert.That(Sitters(), Is.Empty);
    }

    [Test]
    public void TheFactionWindow_WhileAMemberIsHere_IsRefused_AndTheClientIsPutBack()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);
        Run(ben, "sitter sam 5");

        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.OwnerHere(Colony17)));
        Assert.That(AccountTestPlayers.Conn(sam).FactionPackets.Last(), Is.EqualTo((sam.id, 20)));
    }

    [Test]
    public void TheFactionWindow_AfterTheGrantExpired_IsRefused()
    {
        var (sam, _) = AwayWithGrant(hours: 1);
        now = now.AddHours(2);

        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(20));
    }

    [Test]
    public void AForgedMove_OfSomeoneElse_OrByAStranger_DoesNothing()
    {
        var (sam, dan) = AwayWithGrant();

        Move(dan, sam.id, 17);   // dan is no admin: he may move himself only
        Move(dan, dan.id, 17);   // dan has no grant

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(dan.FactionId, Is.EqualTo(Spec));
        Assert.That(Sitters(), Is.Empty);
    }

    [Test]
    public void ASitterCannotKeepTheSeat_AfterTheEnd_ByMovingBackIn()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Run(sam, "sitter back");

        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(memory.IsMember("sam", 17), Is.False);
    }

    [Test]
    public void TheSitter_MayMoveHimselfHome_AndInAgain_WhileTheGrantRuns()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");

        Move(sam, sam.id, 20);
        Assert.That(sam.FactionId, Is.EqualTo(20));
        Seconds(1);
        Assert.That(policy.IsColonyHeld(17), Is.True);
        Move(sam, sam.id, 17);

        Assert.That(sam.FactionId, Is.EqualTo(17));
        Assert.That(service.Table.ForFaction(17)!.UntilUtc, Is.EqualTo(T0.AddHours(12)), "no extension");
    }

    [Test]
    public void ARepeatedRefusedTake_AnswersAndLogsOncePerTenSeconds()
    {
        var ben = Add("ben", 17);
        var sam = Add("sam", 20);
        Run(ben, "sitter sam 5");
        Seconds(1);
        info.Clear();
        var chat = Chat(sam).Count;

        for (var i = 0; i < 50; i++) Move(sam, sam.id, 17);

        Assert.That(Chat(sam).Count - chat, Is.EqualTo(1));
        Assert.That(info.Count(l => l.StartsWith("Sitter: sam could not take")), Is.EqualTo(1));
        Seconds(10);
        Move(sam, sam.id, 17);
        Assert.That(Chat(sam).Skip(chat), Is.EqualTo(new[] { SitterTexts.OwnerHere(Colony17), SitterTexts.RateLimited }), "one more after ten seconds");
    }

    // ---- The list ----

    [Test]
    public void List_ShowsWhatYouGaveAndWhatYouReceived()
    {
        var (sam, dan) = AwayWithGrant();
        var ben = Add("ben", 17);
        now = now.AddMinutes(30);

        Run(ben, "sitter");
        Assert.That(LastChat(ben), Is.EqualTo(SitterTexts.ListGiven("sam", Colony17, 11 * 3600 + 30 * 60, false)));
        Run(sam, "sitter list");
        Assert.That(LastChat(sam), Is.EqualTo(SitterTexts.ListReceived(Colony17, 11 * 3600 + 30 * 60, false)));
        Run(dan, "sitter list");
        Assert.That(LastChat(dan), Is.EqualTo(SitterTexts.NoGrantsListed));
    }

    // ---- The file, restarts ----

    [Test]
    public void AGrant_SurvivesAServiceRebuiltFromTheFile_AndTheSitterMustTakeAgain()
    {
        var (sam, _) = AwayWithGrant();
        Run(sam, "sitter take");
        Seconds(70);
        service.Flush();
        Leave(sam);

        server.EverySecond -= service.OnSecond;
        service = SitterService.Load(server, saved, () => now);
        server.sitters = service;
        server.EverySecond += service.OnSecond;
        var again = Add("sam", 20);

        var grant = service.Table.ForFaction(17)!;
        Assert.That((grant.Sitter, grant.TakenUtc, grant.Seconds >= 60), Is.EqualTo(("sam", (DateTime?)T0, true)));
        Assert.That(service.IsSitting(again), Is.False, "the connection is new and he is home");
        Run(again, "sitter take");
        Assert.That(again.FactionId, Is.EqualTo(17));
    }

    [Test]
    public void AGrantThatRanOutBeforeTheRestart_EndsAtTheFirstSecond_WithItsCounts()
    {
        var (sam, _) = AwayWithGrant(hours: 3);
        Run(sam, "sitter take");
        Seconds(120);
        service.Flush();
        Leave(sam);
        server.EverySecond -= service.OnSecond;
        service = SitterService.Load(server, saved, () => now);
        server.sitters = service;
        server.EverySecond += service.OnSecond;
        events.Events.Clear();
        now = now.AddHours(10);

        Seconds(1);

        Assert.That(service.Table.Count, Is.Zero);
        var ended = Of("colony.sitter_ended").Single();
        Assert.That((ended.Data["reason"], ended.Data["taken"], ended.Data["minutes"]), Is.EqualTo(("expired", "1", "2")));
    }

    [Test]
    public void AFileThatDoesNotParse_IsSetAside_AndTheTableStartsEmpty()
    {
        File.WriteAllText(Path.Combine(saved, "sitters.toml"), "version = 1\n[[sitter]]\nfaction = -4\n");

        var loaded = SitterService.Load(server, saved, () => now);

        Assert.That(loaded.Table.Count, Is.Zero);
        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml")), Is.False);
        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml.bad")), Is.True);
        Assert.That(error, Has.Some.Contains("sitters.toml is unreadable"));
        error.Clear();
    }

    [Test]
    public void AGrantTimeAtTheEndOfTheCalendar_IsSetAside_AndDoesNotStopTheServerFromStarting()
    {
        File.WriteAllText(Path.Combine(saved, "sitters.toml"),
            "version = 1\n[[sitter]]\nfaction = 17\nsitter = \"sam\"\nsitterName = \"Sam\"\nby = \"ann\"\nbyName = \"Ann\"\n" +
            "grantedUtc = 253402300799\nuntilUtc = 253402300799\nthreats = 0\nfallen = 0\nseconds = 0\n");

        var loaded = SitterService.Load(server, saved, () => now);

        Assert.That(loaded.Table.Count, Is.Zero);
        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml.bad")), Is.True);
        Assert.That(error, Has.Some.Contains("sitters.toml is unreadable"));
        error.Clear();
    }

    [Test]
    public void ANotTomlFile_IsSetAsideToo()
    {
        File.WriteAllText(Path.Combine(saved, "sitters.toml"), "[[sitter\n");

        var loaded = SitterService.Load(server, saved, () => now);

        Assert.That(loaded.Table.Count, Is.Zero);
        Assert.That(File.Exists(Path.Combine(saved, "sitters.toml.bad")), Is.True);
        error.Clear();
    }

    // ---- The reports ----

    [Test]
    public void TheCountsOfTheSit_AreTheReportsWhileItRuns()
    {
        var (sam, _) = AwayWithGrant();
        service.NoteReport(17, Multiplayer.Common.Social.ColonyReportKind.Raid);
        Assert.That(service.Table.ForFaction(17)!.Threats, Is.Zero, "not taken yet");
        Run(sam, "sitter take");

        service.NoteReport(17, Multiplayer.Common.Social.ColonyReportKind.Raid);
        service.NoteReport(17, Multiplayer.Common.Social.ColonyReportKind.Death);
        service.NoteReport(99, Multiplayer.Common.Social.ColonyReportKind.Raid);
        Run(sam, "sitter back");

        var ended = Of("colony.sitter_ended").Single();
        Assert.That((ended.Data["threats"], ended.Data["fallen"]), Is.EqualTo(("1", "1")));
    }
}
