using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Final sweep M-3 and SEC1 N1 (A266 lane B), rule G5: with factions = "Owned", an order or a designation for a map that
// was assigned to another colony is refused while that colony is held. Visitors give orders on the map they visit,
// so a colony that plays keeps its maps open, and a claimed map (a client's report) is never closed.
[TestFixture]
public class HeldMapCommandTest
{
    private static readonly DateTime Clock = new(2026, 11, 24, 10, 0, 0, DateTimeKind.Utc);
    private const int Ann = 14, Ben = 17;
    private const int AnnsMap = 3, BensAssigned = 6, BensClaimed = 7;

    private const string Refused =
        "This map belongs to ben's colony, which is held while ben is away. The server refuses orders on it until " +
        "ben plays again or an admin releases it.";

    private TempDataDir dir = null!;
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
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.worldData.spectatorFactionId = 15;
        server.SetInitData(new ServerInitData([], false, "1.6", new HashSet<int>(), new HashSet<int>(),
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), new Dictionary<string, DefInfo>()));
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);

        memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "ann", Ann, "test");
        memory.AddMember("anna", "anna", Ann, "test");
        memory.AddMember("ben", "ben", Ben, "test");
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Assign(AnnsMap, Ann, "console", 0);
        owners.Assign(BensAssigned, Ben, "console", 0);
        owners.Claim(BensClaimed, Ben, "ben", 0);
        foreach (var map in new[] { AnnsMap, BensAssigned, BensClaimed })
            server.worldData.mapData[map] = [1];
        policyField = null;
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

    private int Send(ServerPlayer p, CommandType type, int mapId)
    {
        _ = policy;
        var before = server.commands.SentCmds;
        ((ServerPlayingState)p.conn.StateObj!).HandleClientCommand(new ClientCommandPacket(type, mapId, [7, 0, 0, 0]));
        return server.commands.SentCmds - before;
    }

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    [TestCase(CommandType.Sync)]
    [TestCase(CommandType.Designator)]
    public void AnAssignedMapOfAHeldColony_RefusesAnotherColonysPlayer(CommandType type)
    {
        var ann = Add("ann", Ann);
        Assert.That(policy.IsColonyHeld(Ben), Is.True);

        Assert.That(Send(ann, type, BensAssigned), Is.Zero);
        Assert.That(info, Does.Contain(
            $"Command policy: dropped {type} from ann: map {BensAssigned} is assigned to faction {Ben}, which is held."));
        Assert.That(Chat(ann), Does.Contain(Refused));
    }

    [Test]
    public void TheRefusal_IsLoggedAndToldAtMostOncePer10Seconds()
    {
        var ann = Add("ann", Ann);

        Send(ann, CommandType.Sync, BensAssigned);
        Send(ann, CommandType.Sync, BensAssigned);

        Assert.That(Chat(ann), Has.Count.EqualTo(1));
        Assert.That(info.Count(l => l.StartsWith("Command policy: dropped Sync from ann")), Is.EqualTo(1));
    }

    [Test]
    public void TheSendersOwnMapsAndTheWorld_StayOpen()
    {
        var ann = Add("ann", Ann);

        Assert.That(Send(ann, CommandType.Sync, AnnsMap), Is.EqualTo(1));
        Assert.That(Send(ann, CommandType.Sync, ScheduledCommand.Global), Is.EqualTo(1));
    }

    // A visit: while one of ben's players is in the game their colony is not held, and ann's visitors on their map take
    // orders.
    [Test]
    public void WhileTheOwnerPlays_AVisitorsOrdersGoThrough()
    {
        var ann = Add("ann", Ann);
        Add("ben", Ben);
        Assert.That(policy.IsColonyHeld(Ben), Is.False);

        Assert.That(Send(ann, CommandType.Sync, BensAssigned), Is.EqualTo(1));
    }

    // Review of lane B: a member who comes back is in the game before the next second lifts the hold, and may sit with
    // the spectators for now. Their own colony's map stays open to them.
    [Test]
    public void AMemberOfTheHeldColony_InAnotherFaction_IsNotRefused()
    {
        Add("ann", Ann);
        _ = policy;
        var ben = Add("ben", 15);
        Assert.That(policy.IsColonyHeld(Ben), Is.True, "the hold lifts at the next second");

        Assert.That(Send(ben, CommandType.Sync, BensAssigned), Is.EqualTo(1));
    }

    [Test]
    public void AClaimedMap_IsNeverClosed()
    {
        var ann = Add("ann", Ann);

        Assert.That(Send(ann, CommandType.Sync, BensClaimed), Is.EqualTo(1));
    }

    [Test]
    public void AnAdmin_KeepsThePower()
    {
        var anna = Add("anna", Ann, admin: true);

        Assert.That(Send(anna, CommandType.Sync, BensAssigned), Is.EqualTo(1));
    }

    [Test]
    public void AfterAnAdminsRelease_OrdersGoThrough()
    {
        var ann = Add("ann", Ann);
        policy.Release(Ben, "console");

        Assert.That(Send(ann, CommandType.Sync, BensAssigned), Is.EqualTo(1));
    }

    [Test]
    public void FactionsRemember_DoesNotClose()
    {
        memory.Mode = FactionMemoryMode.Remember;
        var ann = Add("ann", Ann);

        Assert.That(Send(ann, CommandType.Sync, BensAssigned), Is.EqualTo(1));
    }

    [Test]
    public void ASpeedCommand_IsLeftToTheTimeControlPolicy()
    {
        var ann = Add("ann", Ann);

        Send(ann, CommandType.MapTimeSpeed, BensAssigned);

        Assert.That(info, Has.None.Contains("is assigned to faction"));
    }
}
