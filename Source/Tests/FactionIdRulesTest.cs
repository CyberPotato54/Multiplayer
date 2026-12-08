using Multiplayer.Common;

namespace Tests;

// v0.1.2 B2: the rule for the faction ids a player may move into. The server has no list of the world's factions, so an
// unknown id is a new colony only up to FactionIdRules.MaxNewIdGap above the highest id it knows.
[TestFixture]
public class FactionIdRulesTest
{
    private const int Host = 12;
    private const int Spectators = 9;
    private const int Gap = FactionIdRules.MaxNewIdGap;

    private TempDataDir dir = null!;
    private string saved = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!;
    private ServerPlayer bob = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.hostFactionId = Host;
        server.worldData.spectatorFactionId = Spectators;
        alice = Player("alice");
        bob = Player("bob");
    }

    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private ServerPlayer Player(string name)
    {
        var p = AccountTestPlayers.AddPlaying(server, name);
        p.FactionId = Spectators;
        return p;
    }

    private FactionMemory Memory()
    {
        var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        server.factionMemory = memory;
        return memory;
    }

    [TestCase(Host)]
    [TestCase(Spectators)]
    public void HostAndSpectatorIds_AreKnown(int id) =>
        Assert.That(FactionIdRules.Judge(server, alice, id), Is.EqualTo(FactionIdVerdict.Known));

    [Test]
    public void AnotherPlayersFaction_IsKnown()
    {
        bob.FactionId = 40;
        Assert.That(FactionIdRules.Judge(server, alice, 40), Is.EqualTo(FactionIdVerdict.Known));
    }

    [Test]
    public void TheMoversOwnFaction_DoesNotMakeAnIdKnown()
    {
        alice.FactionId = 40;
        Assert.That(FactionIdRules.Judge(server, alice, 40), Is.EqualTo(FactionIdVerdict.New));
    }

    [Test]
    public void AMemoryColonyWithAMember_IsKnown()
    {
        var memory = Memory();
        memory.AddMember("bob", "bob", 40, "test");
        Assert.That(FactionIdRules.Judge(server, alice, 40), Is.EqualTo(FactionIdVerdict.Known));
    }

    [Test]
    public void AMemoryColonyWithoutMembers_IsNew()
    {
        var memory = Memory();
        memory.AddMember("bob", "bob", 40, "test");
        memory.AddMember("cid", "cid", 40, "test");
        memory.RemoveMember("bob", "bob", 40, "test");
        memory.RemoveMember("cid", "cid", 40, "test");
        // The colony stays in the entry list, with no member.
        Assert.That(memory.FactionIds, Does.Contain(40));
        Assert.That(FactionIdRules.Judge(server, alice, 40), Is.EqualTo(FactionIdVerdict.New));
    }

    [Test]
    public void AnOwnedMapsFaction_IsKnown()
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);
        var owners = MapOwnership.Load(saved, () => DateTime.UtcNow, () => 8);
        Assert.That(owners.Claim(3, 55, "anna", 0), Is.EqualTo(ClaimResult.Added));
        LagFixtures.AttachOffline(server, owners, true);

        Assert.That(FactionIdRules.Judge(server, alice, 55), Is.EqualTo(FactionIdVerdict.Known));
        Assert.That(FactionIdRules.HighestKnown(server, alice), Is.EqualTo(55));
    }

    [Test]
    public void AnUnknownIdAtTheCeiling_IsNew_AndOneAboveIsTooHigh()
    {
        Assert.That(FactionIdRules.Judge(server, alice, Host + FactionIdRules.MaxNewIdGap), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, Host + FactionIdRules.MaxNewIdGap + 1),
            Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void TheCeilingFollowsAnotherPlayersFaction()
    {
        bob.FactionId = 500;
        Assert.That(FactionIdRules.Judge(server, alice, 500 + Gap), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, 500 + Gap + 1), Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void TheCeilingFollowsTheMemory()
    {
        Memory().AddMember("bob", "bob", 700, "test");
        Assert.That(FactionIdRules.Judge(server, alice, 700 + Gap), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, 700 + Gap + 1), Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void IntMaxValue_IsJudgedWithoutOverflow()
    {
        server.worldData.hostFactionId = int.MaxValue;
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue), Is.EqualTo(FactionIdVerdict.Known));
        // The highest known id is near int.MaxValue: the ceiling is above int.MaxValue and must not wrap negative.
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue - 1), Is.EqualTo(FactionIdVerdict.New));

        server.worldData.hostFactionId = 5;
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue), Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void TheCeilingOfAHighPlayerFaction_DoesNotWrap()
    {
        bob.FactionId = int.MaxValue - 5;
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, 20), Is.EqualTo(FactionIdVerdict.New));
    }

    [Test]
    public void IsUnknownFaction_OfTheLimiter_KeepsItsAnswers()
    {
        var limiter = new JoinPointRequestLimiter(server);
        bob.FactionId = 40;

        Assert.That(limiter.IsUnknownFaction(alice, -1), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, Host), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, Spectators), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, 40), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, 77), Is.True);
    }

    private void List(int next, params (int Id, bool IsPlayer)[] factions) =>
        server.worldData.factionList = new FactionList(next, factions.ToDictionary(f => f.Id, f => f.IsPlayer));

    [Test]
    public void WithAList_AListedPlayerFactionIsKnown_AndAListedNpcFactionIsNotAPlayer()
    {
        List(40, (30, true), (31, false));

        Assert.That(FactionIdRules.Judge(server, alice, 30), Is.EqualTo(FactionIdVerdict.Known));
        Assert.That(FactionIdRules.Judge(server, alice, 31), Is.EqualTo(FactionIdVerdict.NotPlayer));
    }

    [Test]
    public void WithAList_AnUnlistedIdBelowTheCounter_IsStale()
    {
        List(40, (30, true));

        Assert.That(FactionIdRules.Judge(server, alice, 39), Is.EqualTo(FactionIdVerdict.Stale));
        Assert.That(FactionIdRules.Judge(server, alice, 0), Is.EqualTo(FactionIdVerdict.Stale));
    }

    [Test]
    public void WithAList_TheCounterAndTenThousandAbove_AreNew_AndOneMoreIsTooHigh()
    {
        List(40, (30, true));

        Assert.That(FactionIdRules.Judge(server, alice, 40), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, 40 + FactionIdRules.MaxNewIdGapFromCounter),
            Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, 40 + FactionIdRules.MaxNewIdGapFromCounter + 1),
            Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void WithAList_NearIntMaxValue_DoesNotOverflow()
    {
        List(int.MaxValue - 5);

        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue - 6), Is.EqualTo(FactionIdVerdict.Stale));
        List(5);
        Assert.That(FactionIdRules.Judge(server, alice, int.MaxValue), Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void WithAList_HostAndSpectator_StayKnown_ButAnotherPlayersNpcFactionIsNot()
    {
        bob.FactionId = 33;
        List(40, (Host, false), (Spectators, false), (33, false));

        Assert.That(FactionIdRules.Judge(server, alice, Host), Is.EqualTo(FactionIdVerdict.Known));
        Assert.That(FactionIdRules.Judge(server, alice, Spectators), Is.EqualTo(FactionIdVerdict.Known));
        // The list's word comes before IsKnown (final check M2): a held player's NPC id is no colony.
        Assert.That(FactionIdRules.Judge(server, alice, 33), Is.EqualTo(FactionIdVerdict.NotPlayer));
    }

    [Test]
    public void WithoutAList_TheOldBoundIsUnchanged()
    {
        Assert.That(server.worldData.factionList, Is.Null);
        Assert.That(FactionIdRules.Judge(server, alice, 3), Is.EqualTo(FactionIdVerdict.New));
        Assert.That(FactionIdRules.Judge(server, alice, Host + Gap + 1), Is.EqualTo(FactionIdVerdict.TooHigh));
    }

    [Test]
    public void IsUnknownFaction_IsFalseForAListedPlayerFaction()
    {
        var limiter = new JoinPointRequestLimiter(server);
        List(40, (30, true), (31, false), (32, true));

        Assert.That(limiter.IsUnknownFaction(alice, 30), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, 32), Is.False);
        Assert.That(limiter.IsUnknownFaction(alice, 31), Is.True);
        Assert.That(limiter.IsUnknownFaction(alice, 41), Is.True);
    }
}
