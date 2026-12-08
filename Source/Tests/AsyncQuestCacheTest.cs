using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// With async time on, MultiplayerAsyncQuest keeps the quests in a world list and in one list per map, and every entry is
/// one QuestTick per world or map tick. Three paths add a quest: QuestGen.Generate's postfix (every client, at
/// generation), Quest.Accept's prefix and Game.FinalizeInit's postfix (a load). Quest.Accept is a sync method, so a
/// click in the quest tab runs the prefix on the clicking client and sends a command, and the command runs Accept, with
/// the prefix again, on every client. The client cannot be referenced from this project, so the fixture compiles the
/// client's MultiplayerAsyncQuest.cs with small stand-ins for the game types and runs its patch bodies in the order
/// Harmony and the sync transpiler run them. The wiring tests at the end pin that order in the client's source.
/// </summary>
[TestFixture]
public class AsyncQuestCacheTest
{
    private const string QuestSource = "AsyncTime/MultiplayerAsyncQuest.cs";
    private const string Comp = "Multiplayer.Client.Comp.";

    private Assembly asm = null!;
    private Harmony? harmony;

    [OneTimeSetUp]
    public void CompileTheClientsQuestCache()
    {
        asm = ClientCompile.Compile("AsyncQuestCacheUnderTest", [QuestSource], GameStandIns);

        // The expiry prefix patches the stand-in Quest.TicksUntilExpiry getter through its own attributes, as the
        // client's PatchAll does, so State, Accept and the cache's prefixes read the getter as patched.
        if (asm.GetType(Comp + ExpiryPatch) is { } expiry)
        {
            harmony = new Harmony("tests.async-quest-expiry." + Guid.NewGuid().ToString("N"));
            harmony.CreateClassProcessor(expiry).Patch();
        }
    }

    [OneTimeTearDown]
    public void Unpatch() => harmony?.UnpatchAll(harmony.Id);

    private const string ExpiryPatch = "QuestExpiryOnMapClock";

    [SetUp]
    public void FreshGame()
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "Reset");
        CallStatic("Probe.Game", "Reset");
    }

    // ---- The paths that add a quest ----

    [Test]
    public void AWorldQuestAcceptedFromTheQuestTabTicksOnceOnTheClickingClient()
    {
        var quest = NewQuest("q");
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
    }

    [Test]
    public void AWorldQuestAcceptedFromTheQuestTabTicksOnceOnTheOtherClients()
    {
        var quest = NewQuest("q");
        Generate(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
    }

    [Test]
    public void TheClickingClientTicksTheWorldQuestsLikeTheOthersBeforeAndAfterTheCommand()
    {
        // Between the click and its command the clicking client keeps ticking; any entry it adds or moves there changes
        // the QuestTick calls and their order on that client only.
        string Run(bool clicks)
        {
            FreshGame();
            var first = NewQuest("q1");
            var second = NewQuest("q2");
            Generate(first);
            Generate(second);
            if (clicks) Click(first);
            var beforeCommand = TickWorld();
            RunAcceptCommand(first);
            return beforeCommand + " | " + TickWorld();
        }

        var clicker = Run(clicks: true);
        var other = Run(clicks: false);

        Assert.That(other, Is.EqualTo("q1,q2 | q1,q2"));
        Assert.That(clicker, Is.EqualTo(other));
    }

    [Test]
    public void TheClickRunsNoQuestContextOnTheClickingClient()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(AcceptPrefixState(quest, shouldSync: true), Is.Null);
    }

    [Test]
    public void AQuestAcceptedOnItsHomeMapTicksOnceWithThatMap()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void AQuestWhoseHomeMapAppearsBeforeItsAcceptMovesFromTheWorldListToTheMapList()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        Generate(quest);
        PutOn(quest, map);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void CachingAQuestAgainKeepsItsPlaceInItsList()
    {
        var map = NewHomeMap();
        var quests = new[] { "q1", "q2", "q3" }.Select(NewQuest).ToList();
        foreach (var quest in quests)
        {
            PutOn(quest, map);
            Generate(quest);
        }

        RunAcceptCommand(quests[0]);

        Assert.That(TickMap(map), Is.EqualTo("q1,q2,q3"));
    }

    [Test]
    public void ALoadCachesEachQuestOnce()
    {
        var map = NewHomeMap();
        var world = NewQuest("w");
        var home = NewQuest("h");
        PutOn(home, map);
        CallStatic("Probe.Game", "AddToQuestManager", world);
        CallStatic("Probe.Game", "AddToQuestManager", home);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickWorld(), Is.EqualTo("w"));
        Assert.That(TickMap(map), Is.EqualTo("h"));
    }

    [Test]
    public void AbandoningAMapMovesItsQuestsToTheWorldListOnce()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        CallPatch("RemoveMapCacheOnAbandon", "Prefix", CallStatic("Probe.Game", "ParentOf", map));

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    // ---- A map removed by a path other than the abandon ----

    private void RemoveMap(object map) => CallPatch("RemoveMapCacheOnMapRemoval", "Prefix", CallStatic("Probe.Game", "MapOf", map));

    [Test]
    public void AMapRemovedByAnyPath_MovesItsQuestsToTheWorldListOnce()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);

        RemoveMap(map);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
        Assert.That(QuestMapIndex().Count, Is.EqualTo(0));
        Assert.That(CallStatic(Comp + "MultiplayerAsyncQuest", "TryGetCachedQuestMap", quest), Is.Null);
    }

    // A map at 200_000 ticks with an offer that has 50_000 left, moved to a world clock of 100_000 (the world behind the
    // map) or 300_000 (the world ahead): the stamp goes from 250_000 to 150_000 or 350_000, and 50_000 are left.
    [TestCase(200_000, 100_000)]
    [TestCase(100_000, 300_000)]
    public void ARemovedMapsOpenOffer_KeepsItsRemainingTimeOnTheWorldClock(int mapTicks, int worldTicks)
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, mapTicks);
        SetWorldTicks(worldTicks);
        SetTicksGame(worldTicks);
        SetExpireTick(quest, mapTicks + 50_000);
        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(50_000), "on the colony's clock");

        RemoveMap(map);

        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(worldTicks + 50_000));
        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(50_000), "on the world clock, as for any world quest");
    }

    [Test]
    public void ARemovedMapsQuest_KeepsItsUnsetStampsUnset()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetWorldTicks(100_000);
        SetExpireTick(quest, -1);
        SetQuestField(quest, "acceptanceTick", -1);

        RemoveMap(map);

        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(-1));
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(-1));
    }

    [Test]
    public void ARemovedMapsLongOverOffer_NeverReadsAsNoExpiry()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetWorldTicks(0);
        SetExpireTick(quest, 199_999);   // moves to -1 on a world clock of 0

        RemoveMap(map);

        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.Not.EqualTo(-1));
        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(0));
    }

    // ---- Q1d: a rebased stamp never goes below zero, and an old negative acceptance is repaired at the quest's tick ----

    [Test]
    public void AnAcceptedQuestMovedToTheWorldClock_WhenTheMapLedByMoreThanItsAcceptanceTick_StaysAccepted()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 700_000);
        SetWorldTicks(100_000);
        SetTicksGame(100_000);
        SetQuestField(quest, "acceptanceTick", 500_000);

        RemoveMap(map);

        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(0), "old result: -100,000");
        Assert.That(StateOf(quest), Is.EqualTo("Ongoing"));
    }

    [Test]
    public void ARebaseThatLandsOnMinusOne_GivesZero()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 41);
        SetWorldTicks(0);
        SetQuestField(quest, "appearanceTick", 40);
        SetQuestField(quest, "acceptanceTick", 40);
        SetExpireTick(quest, 40);

        RemoveMap(map);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(0), "old result: -2");
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(0), "old result: -2");
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(0), "old result: -2");
    }

    [Test]
    public void AnUnsetStamp_StaysUnset_AndAnExpiredOfferStaysExpired()
    {
        var map = NewHomeMap();
        var unset = CachedQuestOn(map);
        var overdue = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetWorldTicks(0);
        SetTicksGame(0);
        SetExpireTick(unset, -1);
        SetExpireTick(overdue, 150_000);   // moves below zero on a world clock of 0

        RemoveMap(map);

        Assert.That(QuestField(unset, "acceptanceExpireTick"), Is.EqualTo(-1));
        Assert.That(QuestField(overdue, "acceptanceExpireTick"), Is.GreaterThanOrEqualTo(0));
        Assert.That(TicksUntilExpiry(overdue), Is.EqualTo(0));
    }

    [Test]
    public void AStampThatStaysPositive_IsUnchangedByTheClamp()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetWorldTicks(100_000);
        SetQuestField(quest, "acceptanceTick", 150_000);

        RemoveMap(map);

        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(50_000));
    }

    [Test]
    public void TickingACachedQuestWithANegativeAcceptance_RepairsItToZero()
    {
        var old = NewQuest("old");
        var offer = NewQuest("offer");
        SetQuestField(old, "acceptanceTick", -5_000);
        SetQuestField(offer, "acceptanceTick", -1);
        CallStatic(Comp + "MultiplayerAsyncQuest", "CacheQuest", old);
        CallStatic(Comp + "MultiplayerAsyncQuest", "CacheQuest", offer);

        TickWorld();

        Assert.That(QuestField(old, "acceptanceTick"), Is.EqualTo(0));
        Assert.That(StateOf(old), Is.EqualTo("Ongoing"));
        Assert.That(QuestField(offer, "acceptanceTick"), Is.EqualTo(-1));
        Assert.That(StateOf(offer), Is.EqualTo("NotYetAccepted"));
    }

    [Test]
    public void TheRepair_RunsOnlyInTheQuestTickLoop_NeverAtLoad()
    {
        var load = ClientSource.Method(QuestSource, "SetupAsyncTimeLookupForQuests", "Postfix");
        Assert.That(load.ToString(), Does.Not.Contain("RepairStamps"));
        var loop = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "TickQuests");
        Assert.That(ClientSource.Calls(loop), Does.Contain("RepairStamps"));
    }

    // Every client runs the same loop on the same quests, so the repair is the same write at the same point of the same
    // tick when it happens at the start of the quest's own tick, once, and reads nothing but the quest.
    [Test]
    public void TheRepair_LandsBeforeTheQuestsOwnTick_AndWritesOnce()
    {
        var quest = NewQuest("q");
        SetQuestField(quest, "acceptanceTick", -2);
        CallStatic(Comp + "MultiplayerAsyncQuest", "CacheQuest", quest);

        TickWorld();
        TickWorld();

        var seen = (List<(string name, int stamp)>)CallStatic("Probe.Game", "StampsAtTick")!;
        Assert.That(seen.Select(x => x.stamp), Is.EqualTo(new[] { 0, 0 }), "the first QuestTick already reads the repaired stamp");
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(0), "the second tick leaves it where the first put it");
    }

    [Test]
    public void TheRepair_GivesTheSameResultOnAnyClockReading()
    {
        var results = new List<int>();
        foreach (var clock in new[] { 0, 1_000, 9_999_999 })
        {
            var quest = NewQuest("q");
            SetQuestField(quest, "acceptanceTick", -5_000);
            SetTicksGame(clock);
            CallStatic(Comp + "MultiplayerAsyncQuest", "RepairStamps", quest);
            results.Add(QuestField(quest, "acceptanceTick"));
        }

        Assert.That(results, Is.EqualTo(new[] { 0, 0, 0 }));
    }

    // 0.1.2 left an accepted quest at a negative stamp with its offer expiry in the past: State read EndedOfferExpired and
    // the first tick cleaned the quest up (cleanedUp set, ended still false). Writing 0 then would make State Ongoing and
    // tick the cleaned parts again.
    [Test]
    public void ACleanedUpQuestWithANegativeStamp_KeepsItsStampAndItsState()
    {
        var quest = NewQuest("done");
        SetQuestField(quest, "acceptanceTick", -5_000);
        SetExpireTick(quest, 500);
        SetTicksGame(1_000);
        SetQuestFlag(quest, "cleanedUp", true);
        SetQuestField(quest, "cleanupTick", 400);
        CallStatic(Comp + "MultiplayerAsyncQuest", "CacheQuest", quest);
        var before = StateOf(quest);

        TickWorld();

        Assert.That(before, Is.EqualTo("EndedOfferExpired"));
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(-5_000));
        Assert.That(StateOf(quest), Is.EqualTo("EndedOfferExpired"));
    }

    [Test]
    public void AnEndedQuestWithANegativeStamp_IsNotTouched()
    {
        var quest = NewQuest("over");
        SetQuestField(quest, "acceptanceTick", -2);
        SetQuestFlag(quest, "ended", true);

        CallStatic(Comp + "MultiplayerAsyncQuest", "RepairStamps", quest);

        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(-2));
        Assert.That(StateOf(quest), Is.EqualTo("EndedSuccess"));
    }

    // The quest the repair is for: still live (not cleaned up, not ended), so its next tick would clean it up for good.
    [Test]
    public void ALiveQuestWithANegativeStampAndAPassedExpiry_IsRepairedBeforeItIsCleanedUp()
    {
        var quest = NewQuest("live");
        SetQuestField(quest, "acceptanceTick", -5_000);
        SetExpireTick(quest, 500);
        SetTicksGame(1_000);
        CallStatic(Comp + "MultiplayerAsyncQuest", "CacheQuest", quest);

        TickWorld();

        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(0));
        Assert.That(StateOf(quest), Is.EqualTo("Ongoing"));
        Assert.That(QuestFlag(quest, "cleanedUp"), Is.False, "the repair came first, so the tick did not clean it up");
    }

    [Test]
    public void ALiveQuestOnAMapList_IsRepairedByTheMapTick()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetQuestField(quest, "acceptanceTick", -3);

        TickMap(map);

        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(0));
    }

    [Test]
    public void TheRepairGuard_ReadsOnlyTheQuestItself()
    {
        var repair = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "RepairStamps").ToString();

        Assert.That(repair, Does.Not.Contain("TicksGame"));
        Assert.That(repair, Does.Not.Contain("TicksSinceCleanup"), "that getter reads the game clock");
        Assert.That(repair, Does.Not.Contain("Find."));
        Assert.That(repair, Does.Not.Contain("Multiplayer."));
        Assert.That(repair, Does.Contain("cleanedUp").Or.Contain("CleanedUp"));
    }

    [Test]
    public void TheRemovalPrefix_DoesNothingWhileTheGameIsNull()
    {
        var map = NewHomeMap();
        CachedQuestOn(map);
        CallStatic("Probe.Game", "SetGameNull", true);

        RemoveMap(map);

        CallStatic("Probe.Game", "SetGameNull", false);
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void AnAbandonFollowedByTheRemoval_LeavesOneEntryInTheWorldList()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 200_000);
        SetWorldTicks(100_000);
        var quest = CachedQuestOn(map);
        SetExpireTick(quest, 250_000);

        CallPatch("RemoveMapCacheOnAbandon", "Prefix", CallStatic("Probe.Game", "ParentOf", map));
        RemoveMap(map);

        Assert.That(TickWorld(), Is.EqualTo("q"), "one entry, one QuestTick");
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(150_000), "rebased once, not twice");
    }

    [Test]
    public void ARemovedMapWithoutAnAsyncTimeComp_ChangesNothing()
    {
        var map = NewHomeMap();
        CachedQuestOn(map);

        CallPatch("RemoveMapCacheOnMapRemoval", "Prefix", CallStatic("Probe.Game", "NewBareMap"));

        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void WithoutAsyncTime_AMapRemovalLeavesTheCacheAlone()
    {
        var map = NewHomeMap();
        CachedQuestOn(map);
        CallStatic("Probe.Game", "SetAsyncTime", false);

        RemoveMap(map);

        CallStatic("Probe.Game", "SetAsyncTime", true);
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void TheMapRemovalPatch_TargetsMapDeinit()
    {
        var attributes = ClientSource.Root(QuestSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "RemoveMapCacheOnMapRemoval").AttributeLists.ToString();

        Assert.That(Squash(attributes), Does.Contain("typeof(MapDeiniter),nameof(MapDeiniter.Deinit)"));
    }

    // ---- Removal ----

    [Test]
    public void AnEndedQuestLeavesTheCacheAfterItsAccept()
    {
        var quest = NewQuest("q");
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        End(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
    }

    [Test]
    public void RemovalClearsTheWorldListWhenAMapListAlsoHoldsTheQuest()
    {
        // `X?.Remove(quest) ?? false | worldQuestsCache.Remove(quest)` parses as `X?.Remove(quest) ?? (false | ...)`:
        // the world list is read only when no map list holds the quest.
        var map = NewHomeMap();
        var quest = NewQuest("q");
        WorldList().Add(quest);
        MapLists()[map] = NewQuestList(quest);

        var removed = (bool)CallStatic(Comp + "MultiplayerAsyncQuest", "TryRemoveCachedQuest", quest)!;

        Assert.That(removed, Is.True);
        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void RemovalOfAQuestNoListHoldsReportsFalse()
    {
        var quest = NewQuest("q");

        Assert.That((bool)CallStatic(Comp + "MultiplayerAsyncQuest", "TryRemoveCachedQuest", quest)!, Is.False);
    }

    // ---- The quest's map context when that map's context is already installed ----

    // QuestManager.Add sorts by TicksSinceAppeared and Quest.End runs CleanupQuestParts. Both run inside the tick of the
    // map that generated or ends the quest, so the quest patches must not open that map's bracket a second time (the
    // A219 WMD report: the nested bracket left the map's clock in the world clock).
    [TestCase("get_TicksSinceAppeared")]
    [TestCase("get_TicksSinceAccepted")]
    [TestCase("get_TicksSinceCleanup")]
    [TestCase("SetInitiallyAccepted")]
    [TestCase("CleanupQuestParts")]
    public void TheQuestContextDoesNotSwitchInsideItsOwnMapsContext(string target)
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(map);

        var targets = ((IEnumerable<MethodInfo>)Patch("SetContextForQuest", "TargetMethods").Invoke(null, null)!)
            .Select(m => m.Name);
        Assert.That(targets, Does.Contain(target));
        Assert.That(QuestPrefixState(quest), Is.Null, target);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void TheQuestContextSwitchesInsideAnotherMapsContext()
    {
        var map = NewHomeMap();
        var other = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(other);

        var state = QuestPrefixState(quest);
        Assert.That(state, Is.SameAs(map));
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(1));

        CallPatch("SetContextForQuest", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void TheQuestContextSwitchesOutsideEveryMapContext()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        var state = QuestPrefixState(quest);
        Assert.That(state, Is.SameAs(map));

        CallPatch("SetContextForQuest", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void AnAcceptInsideItsOwnMapsContextCachesTheQuestWithoutASecondContext()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(map);

        Assert.That(AcceptPrefixState(quest, shouldSync: false), Is.Null);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));

        SetMapContext(null);
        Assert.That(TickMap(map), Is.EqualTo("q"), "the quest stays with its map");
    }

    [Test]
    public void AnAcceptInsideAnotherMapsContextSwitchesToTheQuestsMap()
    {
        var map = NewHomeMap();
        var other = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(other);

        var state = AcceptPrefixState(quest, shouldSync: false);
        Assert.That(state, Is.SameAs(map));

        CallPatch("SetContextForAccept", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    // ---- HELD-a: a colony quest lives with its colony (design 6.2 rule 1, 6.3) ----

    // Map.IsPlayerHome answers for Faction.OfPlayer. A load caches every quest at Game.FinalizeInit under whatever
    // faction is current then, so another colony's faction used to world-cache this colony's quest, which then ticked
    // while the colony was held. In multifaction the cache reads MapRouting's colony rule, which reads no local faction.
    [Test]
    public void AColonyQuest_StaysOnItsMap_AfterALoadUnderAnotherFaction()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        PutOn(quest, map);
        CallStatic("Probe.Game", "AddToQuestManager", quest);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void AColonyQuest_IsCachedToItsMapAtGeneration_UnderAnyFaction()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    // A site, or another faction's map: no colony, so the quest ticks with the world.
    [Test]
    public void AQuestNamingOnlyANonColonyMap_IsWorldCached()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: true, colony: false, hasOwner: false);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void AColonyMapWithoutAnOwner_IsNotAQuestHome()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: true, colony: true, hasOwner: false);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    // Without multifaction there is one player faction, so IsPlayerHome was already stable; the cache keeps it.
    [Test]
    public void WithoutMultifaction_IsPlayerHomeStillDecides()
    {
        var away = NewHomeMap();
        SetHome(away, isPlayerHome: false, colony: true, hasOwner: true);
        var first = NewQuest("q1");
        PutOn(first, away);
        Generate(first);

        var home = NewHomeMap();
        SetHome(home, isPlayerHome: true, colony: true, hasOwner: true);
        var second = NewQuest("q2");
        PutOn(second, home);
        Generate(second);

        Assert.That(TickWorld(), Is.EqualTo("q1"));
        Assert.That(TickMap(away), Is.EqualTo(""));
        Assert.That(TickMap(home), Is.EqualTo("q2"));
    }

    // Keyed on ownership, not on hold (design 6.3): holding a colony never moves its quests.
    [Test]
    public void TheCacheRule_NeverReadsTheHold()
    {
        var questMap = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "TryGetQuestMap");
        var questHome = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "IsQuestHome");

        Assert.That(ClientSource.Calls(questMap), Does.Contain("IsQuestHome"));
        Assert.That(questMap.ToString(), Does.Not.Contain("IsPlayerHome"));
        Assert.That(Squash(questHome.ToString()),
            Does.Contain("Multiplayer.GameComp.multifaction?MapRouting.IsColonyMap(map)&&MapRouting.OwnerOf(map)!=null:map.IsPlayerHome"));
        Assert.That(questMap.ToString(), Does.Not.Contain("HeldMaps"));
        Assert.That(questHome.ToString(), Does.Not.Contain("HeldMaps"));
    }

    // ---- HELD-d: parts that act on a map without an incident (owner answer A233 (4)) ----

    // A skyfaller, a bossgroup or a surprise reinforcement lands on its part's map parent. Listed, the part makes its
    // quest a colony quest, so the quest waits with a held colony.
    [TestCase("QuestPart_Skyfaller")]
    [TestCase("QuestPart_BossgroupArrives")]
    [TestCase("QuestPart_SurpriseReinforcement")]
    public void TheThreeHeldDParts_MakeAColonyQuest(string part)
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        CallStatic("Probe.Game", "PutOnWith", part, quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    // Holds exist only in multifaction. A single faction async game keeps these quests on the world clock, as before.
    [TestCase("QuestPart_Skyfaller")]
    [TestCase("QuestPart_BossgroupArrives")]
    [TestCase("QuestPart_SurpriseReinforcement")]
    public void WithoutMultifaction_TheThreeHeldDParts_StayWorldQuests(string part)
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        CallStatic("Probe.Game", "PutOnWith", part, quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void QuestPartsToCheck_ListsSeventeenTypes()
    {
        var field = ClientSource.Root(QuestSource).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "questPartsToCheck"));
        var types = field.DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(t => t.Type.ToString()).ToList();

        Assert.That(types, Has.Count.EqualTo(17));
        Assert.That(types.Distinct().Count(), Is.EqualTo(17));
        Assert.That(types.Skip(14), Is.EqualTo(new[]
        {
            "QuestPart_Skyfaller", "QuestPart_BossgroupArrives", "QuestPart_SurpriseReinforcement",
        }));
    }

    // ---- Q1: an offer expires by the clock of its quest's map ----

    // Vanilla's TicksUntilExpiry reads the clock in force, and State, Historical, the Quests tab and the Accept command
    // read it outside the quest's map tick on the world clock. The cleanup itself runs in the map's tick, on the map's
    // clock, so a colony whose clock differs from the world's showed an offer that the cleanup judged otherwise.

    [Test]
    public void AnOfferOnAMapBehindTheWorld_IsOpenOnTheWorldClock()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 100_000);
        SetTicksGame(200_000);
        SetExpireTick(quest, 150_000);

        Assert.That(asm.GetType(Comp + ExpiryPatch), Is.Not.Null, "the expiry prefix exists");
        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(50_000));
        Assert.That(StateOf(quest), Is.EqualTo("NotYetAccepted"));
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0), "the read opens no context");
    }

    [Test]
    public void AnOfferOnAMapBehindTheWorld_IsAcceptedByTheGlobalAcceptCommand()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 100_000);
        SetTicksGame(200_000);
        SetExpireTick(quest, 150_000);

        RunAcceptCommand(quest);

        Assert.That(StateOf(quest), Is.EqualTo("Ongoing"));
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(100_000), "accepted on the map's clock");
        Assert.That(CallStatic("Probe.Game", "TicksGame"), Is.EqualTo(200_000), "the world clock is back");
    }

    [Test]
    public void AnOfferOnAMapAheadOfTheWorld_IsExpiredOnTheWorldClock()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetTicksGame(100_000);
        SetExpireTick(quest, 150_000);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(0));
        Assert.That(StateOf(quest), Is.EqualTo("EndedOfferExpired"));

        RunAcceptCommand(quest);
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(-1), "an expired offer is not accepted");
    }

    [Test]
    public void InsideItsOwnMapsTick_TheOfferReadsTheSameClock()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 120_000);
        SetTicksGame(120_000);
        SetMapContext(map);
        SetExpireTick(quest, 150_000);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(30_000));
    }

    [Test]
    public void AnOfferWithoutExpiry_StaysWithoutExpiryOnItsMap()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 100_000);
        SetTicksGame(200_000);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(-1));
        Assert.That(StateOf(quest), Is.EqualTo("NotYetAccepted"));
    }

    [Test]
    public void AWorldQuest_KeepsVanillasWorldClock()
    {
        var quest = NewQuest("q");
        Generate(quest);
        SetTicksGame(200_000);
        SetExpireTick(quest, 150_000);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(0));
        Assert.That(StateOf(quest), Is.EqualTo("EndedOfferExpired"));
    }

    [Test]
    public void WithoutMultiplayer_TheOfferKeepsVanillasClock()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 100_000);
        SetTicksGame(200_000);
        SetExpireTick(quest, 150_000);
        CallStatic("Probe.Game", "SetClient", false);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(0));
    }

    [Test]
    public void WithoutAsyncTime_TheOfferKeepsVanillasClock()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 100_000);
        SetTicksGame(200_000);
        SetExpireTick(quest, 150_000);
        CallStatic("Probe.Game", "SetAsyncTime", false);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(0));
    }

    // Quest.End's postfix drops the quest from the cache on the running PCs, and a joiner's Game.FinalizeInit caches every
    // quest again, ended ones included. State checks the expiry before ended, so an ended quest must read vanilla's
    // value whether or not a PC still has it cached.
    [Test]
    public void AnEndedNeverAcceptedQuestStillCached_ReadsVanillasValue()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetTicksGame(100_000);
        SetExpireTick(quest, 150_000);
        quest.GetType().GetField("ended")!.SetValue(quest, true);

        Assert.That(TicksUntilExpiry(quest), Is.EqualTo(50_000), "the world clock, as on a PC that dropped it");
        Assert.That(StateOf(quest), Is.EqualTo("EndedSuccess"));
    }

    [Test]
    public void AnEndedQuest_ReadsTheSameOnARunningPcAndAJoiner()
    {
        var map = NewHomeMap();
        var quest = CachedQuestOn(map);
        SetMapTicks(map, 200_000);
        SetTicksGame(100_000);
        SetExpireTick(quest, 150_000);
        CallStatic("Probe.Game", "AddToQuestManager", quest);
        End(quest);
        var running = (TicksUntilExpiry(quest), StateOf(quest));

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");
        var joiner = (TicksUntilExpiry(quest), StateOf(quest));

        Assert.That(TickMap(map), Is.EqualTo(""), "the joiner leaves the ended quest uncached, as the running PC does");
        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(joiner, Is.EqualTo(running));
    }

    [Test]
    public void ALoad_CachesTheLiveQuestsAndSkipsTheEndedOnes()
    {
        var map = NewHomeMap();
        var live = NewQuest("live");
        var ended = NewQuest("ended");
        var endedWorld = NewQuest("endedWorld");
        PutOn(live, map);
        PutOn(ended, map);
        foreach (var quest in new[] { live, ended, endedWorld })
        {
            Generate(quest);
            CallStatic("Probe.Game", "AddToQuestManager", quest);
        }
        End(ended);
        End(endedWorld);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickMap(map), Is.EqualTo("live"));
        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(QuestMapIndex().Count, Is.EqualTo(1));
    }

    [Test]
    public void ALoad_StillCachesAQuestWhoseOfferExpired()
    {
        // An expired offer is not an ended quest (State reads the expiry, the ended flag stays false): the load keeps
        // caching it, as a running PC keeps it.
        var map = NewHomeMap();
        var quest = NewQuest("expired");
        PutOn(quest, map);
        SetMapTicks(map, 200_000);
        SetTicksGame(100_000);
        SetExpireTick(quest, 150_000);
        CallStatic("Probe.Game", "AddToQuestManager", quest);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickMap(map), Is.EqualTo("expired"));
    }

    // The reverse index answers TryGetCachedQuestMap without a scan. It is derived per PC and must give the answer the
    // lists give after every change to them.
    [Test]
    public void TheQuestMapIndex_AgreesWithTheListsAfterEveryChange()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var m1 = NewHomeMap();
        var m2 = NewHomeMap();
        SetHome(m1, isPlayerHome: true, colony: true, hasOwner: true);
        SetHome(m2, isPlayerHome: true, colony: true, hasOwner: true);
        var onM1 = NewQuest("a");
        var onM2 = NewQuest("b");
        var world = NewQuest("c");
        var late = NewQuest("d");
        var leaving = NewQuest("e");
        var all = new[] { onM1, onM2, world, late, leaving };

        PutOn(onM1, m1);
        PutOn(onM2, m2);
        PutOn(leaving, m2);
        foreach (var quest in all) Generate(quest);
        AssertIndexAgrees(all, "after generation");
        Assert.That(QuestMapIndex().Count, Is.EqualTo(3), "a, b and e are map quests");

        PutOn(late, m1);
        RunAcceptCommand(late);
        AssertIndexAgrees(all, "after an accept moved a world quest to its map");

        RunAcceptCommand(onM1);
        AssertIndexAgrees(all, "after an accept on its own map");

        SetHome(m2, isPlayerHome: true, colony: false, hasOwner: false);
        RunAcceptCommand(leaving);
        AssertIndexAgrees(all, "after an accept moved a map quest to the world");

        End(onM2);
        AssertIndexAgrees(all, "after an end");

        CallPatch("RemoveMapCacheOnAbandon", "Prefix", CallStatic("Probe.Game", "ParentOf", m1));
        AssertIndexAgrees(all, "after a map removal");
        Assert.That(TickWorld(), Is.EqualTo("c,e,a,d"));

        CallStatic(Comp + "MultiplayerAsyncQuest", "Reset");
        AssertIndexAgrees(all, "after a reset");
        Assert.That(QuestMapIndex().Count, Is.EqualTo(0));

        CallStatic("Probe.Game", "AddToQuestManager", onM2);
        CallStatic("Probe.Game", "AddToQuestManager", world);
        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");
        SetHome(m2, isPlayerHome: true, colony: true, hasOwner: true);
        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");
        AssertIndexAgrees(all, "after a load");
    }

    [Test]
    public void TheQuestMapLookup_ReadsTheIndexAlone()
    {
        var lookup = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "TryGetCachedQuestMap");
        Assert.That(lookup.ToString(), Does.Contain("questMaps.TryGetValue"));
        Assert.That(lookup.ToString(), Does.Not.Contain("mapQuestsCache"));
    }

    [TestCase(-1, 500, -1)]
    [TestCase(1_000, 400, 600)]
    [TestCase(1_000, 1_000, 0)]
    [TestCase(1_000, 1_600, 0)]
    public void UntilExpiry_IsVanillasRuleOnTheGivenClock(int expireTick, int mapTicks, int expected)
    {
        Assert.That(CallStatic(Comp + "MultiplayerAsyncQuest", "UntilExpiry", expireTick, mapTicks), Is.EqualTo(expected));
    }

    // The getter runs every frame from the Quests tab. It reads synced state only, so it may not run a map's PreContext
    // (a Rand push, a faction push, a sky reset).
    [Test]
    public void TheExpiryPrefix_OpensNoContext()
    {
        var prefix = ClientSource.Method(QuestSource, ExpiryPatch, "Prefix");
        Assert.That(prefix.ToString(), Does.Not.Contain("PreContext"));
        Assert.That(prefix.ToString(), Does.Not.Contain("ContextToSwitchTo"));
        Assert.That(ClientSource.Calls(prefix), Does.Contain("MultiplayerAsyncQuest.TryGetCachedQuestMap"));
    }

    // ---- Q1b: a quest generated outside its map's context takes its stamps on its map's clock ----

    // Quest.MakeRaw stamps appearanceTick and QuestGen stamps acceptanceExpireTick (and acceptanceTick for an
    // auto-accepted quest) from the clock in force. In the world tick that is the world clock, while the quest then
    // ticks and expires on its map's clock. The generation postfix moves the stamps to the map's clock.

    [Test]
    public void AQuestGeneratedInTheWorldTick_ForAMapBehind_GetsItsFullWindowOnThatMap()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 350_000);
        SetTicksGame(400_000);
        var quest = StampedQuestOn(map, appearance: 400_000, expire: 473_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(350_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick") - 350_000, Is.EqualTo(73_833), "the window on the map's clock");
    }

    [Test]
    public void AQuestGeneratedInTheWorldTick_ForAMapAhead_GetsItsFullWindowOnThatMap()
    {
        // R-HOLD2: the world at 351,961, the map at 408,888, a 73,833 tick window.
        var map = NewHomeMap();
        SetMapTicks(map, 408_888);
        SetTicksGame(351_961);
        var quest = StampedQuestOn(map, appearance: 351_961, expire: 425_794);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(408_888));
        Assert.That(QuestField(quest, "acceptanceExpireTick") - 408_888, Is.EqualTo(73_833), "the window on the map's clock");
    }

    [Test]
    public void AQuestGeneratedInItsOwnMapsContext_KeepsItsStamps()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 350_000);
        SetTicksGame(350_000);
        SetMapContext(map);
        var quest = StampedQuestOn(map, appearance: 350_000, expire: 423_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(350_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(423_833));
    }

    [Test]
    public void AQuestGeneratedInAnotherMapsContext_TakesItsOwnMapsClock()
    {
        var other = NewHomeMap();
        var map = NewHomeMap();
        SetMapTicks(other, 300_000);
        SetMapTicks(map, 350_000);
        SetTicksGame(300_000);
        SetMapContext(other);
        var quest = StampedQuestOn(map, appearance: 300_000, expire: 373_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(350_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(423_833));
    }

    [Test]
    public void AnAutoAcceptedQuestGeneratedInTheWorldTick_IsAcceptedOnItsMapsClock()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 350_000);
        SetTicksGame(400_000);
        var quest = StampedQuestOn(map, appearance: 400_000, expire: -1);
        SetQuestField(quest, "acceptanceTick", 400_000);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(350_000));
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(350_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(-1), "no expiry stays no expiry");
    }

    // The mirror of the cases above: a quest that no map holds, generated in a map's tick or command, is stamped from
    // that map's clock and then ticks and expires on the world clock.

    [TestCase(300_000, 250_000)]   // the map ahead of the world
    [TestCase(250_000, 300_000)]   // the map behind the world
    public void AWorldQuestGeneratedInAMapsTick_GetsItsFullWindowOnTheWorldClock(int mapTicks, int worldTicks)
    {
        var map = NewHomeMap();
        SetMapTicks(map, mapTicks);
        SetTicksGame(mapTicks);        // inside the map's tick the clock in force is the map's
        SetWorldTicks(worldTicks);
        SetMapContext(map);
        var quest = NewQuest("q");
        SetQuestField(quest, "appearanceTick", mapTicks);
        SetQuestField(quest, "acceptanceExpireTick", mapTicks + 73_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(worldTicks));
        Assert.That(QuestField(quest, "acceptanceExpireTick") - worldTicks, Is.EqualTo(73_833), "the window on the world clock");
    }

    [Test]
    public void AnAutoAcceptedWorldQuestGeneratedInAMapsTick_IsAcceptedOnTheWorldClock()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 300_000);
        SetTicksGame(300_000);
        SetWorldTicks(250_000);
        SetMapContext(map);
        var quest = NewQuest("q");
        SetQuestField(quest, "appearanceTick", 300_000);
        SetQuestField(quest, "acceptanceTick", 300_000);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(250_000));
        Assert.That(QuestField(quest, "acceptanceTick"), Is.EqualTo(250_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(-1), "no expiry stays no expiry");
    }

    [Test]
    public void AWorldQuestGeneratedInAMapsTick_WhenTheClocksAgree_KeepsItsStamps()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 300_000);
        SetTicksGame(300_000);
        SetWorldTicks(300_000);
        SetMapContext(map);
        var quest = NewQuest("q");
        SetQuestField(quest, "appearanceTick", 300_000);
        SetQuestField(quest, "acceptanceExpireTick", 373_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(300_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(373_833));
    }

    [Test]
    public void WithoutAsyncTime_AWorldQuestGeneratedInAMapsTick_KeepsItsStamps()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 300_000);
        SetTicksGame(300_000);
        SetWorldTicks(250_000);
        SetMapContext(map);
        CallStatic("Probe.Game", "SetAsyncTime", false);
        var quest = NewQuest("q");
        SetQuestField(quest, "appearanceTick", 300_000);
        SetQuestField(quest, "acceptanceExpireTick", 373_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(300_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(373_833));
    }

    [Test]
    public void AWorldQuest_KeepsItsWorldStamps()
    {
        SetTicksGame(400_000);
        var quest = NewQuest("q");
        SetQuestField(quest, "appearanceTick", 400_000);
        SetQuestField(quest, "acceptanceExpireTick", 473_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(400_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(473_833));
    }

    [Test]
    public void WithoutAsyncTime_GenerationKeepsTheStamps()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 350_000);
        SetTicksGame(400_000);
        CallStatic("Probe.Game", "SetAsyncTime", false);
        var quest = StampedQuestOn(map, appearance: 400_000, expire: 473_833);

        Generate(quest);

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(400_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(473_833));
    }

    // A load caches every quest again (Game.FinalizeInit): saved stamps stay as they are.
    [Test]
    public void ALoad_KeepsTheSavedStamps()
    {
        var map = NewHomeMap();
        SetMapTicks(map, 350_000);
        SetTicksGame(400_000);
        var quest = StampedQuestOn(map, appearance: 400_000, expire: 473_833);
        CallStatic("Probe.Game", "AddToQuestManager", quest);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(QuestField(quest, "appearanceTick"), Is.EqualTo(400_000));
        Assert.That(QuestField(quest, "acceptanceExpireTick"), Is.EqualTo(473_833));
    }

    // ---- Wiring: the click order the fixture replays ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void QuestAcceptIsRegisteredAsASyncMethod()
    {
        var registrations = ClientSource.Root("Syncing/Game/SyncMethods.cs").DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Select(i => Squash(i.ToString()))
            .Count(s => s == "SyncMethod.Register(typeof(Quest),nameof(Quest.Accept))");

        Assert.That(registrations, Is.EqualTo(1));
    }

    [Test]
    public void TheSyncTranspilerSkipsTheBodyExactlyWhenShouldSync()
    {
        // A sync method is patched with a transpiler (the body's head), so Harmony prefixes run before it decides.
        var install = ClientSource.Method("Syncing/SyncUtil.cs", "SyncUtil", "PatchMethodForSync");
        Assert.That(Squash(install.Body!.ToString()),
            Is.EqualTo("{Multiplayer.harmony.PatchMeasure(method,transpiler:SyncTemplates.CreateTranspiler());}"));

        var general = ClientSource.Method("Syncing/SyncTemplates.cs", "SyncTemplates", "General");
        var first = general.Body!.Statements.First() as IfStatementSyntax;
        Assert.That(first, Is.Not.Null);
        Assert.That(Squash(first!.Condition.ToString()), Is.EqualTo("Multiplayer.ShouldSync"));
        Assert.That(Squash(first.Statement.ToString()), Does.EndWith("returnfalse;}"));
        Assert.That(Squash(general.Body.Statements.Last().ToString()), Is.EqualTo("returntrue;"));
    }

    [Test]
    public void ACommandRunsWithShouldSyncOff()
    {
        var root = ClientSource.Root("Multiplayer.cs");
        string Property(string name) => Squash(root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == name).ExpressionBody!.Expression.ToString());

        Assert.That(Property("ShouldSync"), Is.EqualTo("InInterface&&!dontSync"));
        Assert.That(Property("InInterface"), Does.Contain("&&!ExecutingCmds&&"));
    }

    // ---- Driving the compiled cache ----

    // QuestGen.Generate's postfix, on every client.
    private void Generate(object quest) => CallPatch("CacheQuestAfterGeneration", "Postfix", quest);

    // The quest tab's button on the clicking client: ShouldSync is on, so the sync transpiler sends the command and
    // skips Accept's body.
    private void Click(object quest) => CallAccept(quest, shouldSync: true);

    // The command, on every client: ShouldSync is off while commands execute.
    private void RunAcceptCommand(object quest) => CallAccept(quest, shouldSync: false);

    // Harmony runs SetContextForAccept's prefix, then Accept's transpiled body, then the postfix.
    private void CallAccept(object quest, bool shouldSync)
    {
        var state = AcceptPrefixState(quest, shouldSync);
        if (!shouldSync) quest.GetType().GetMethod("Accept")!.Invoke(quest, [null]);
        CallPatch("SetContextForAccept", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0), "every PreContext has its PostContext");
    }

    private object? AcceptPrefixState(object quest, bool shouldSync)
    {
        CallStatic("Probe.Game", "SetShouldSync", shouldSync);
        var args = new[] { quest, null };
        Patch("SetContextForAccept", "Prefix").Invoke(null, args);
        return args[1];
    }

    // SetContextForQuest's prefix, as Harmony runs it before a patched Quest getter or method.
    private object? QuestPrefixState(object quest)
    {
        var args = new[] { quest, null };
        Patch("SetContextForQuest", "Prefix").Invoke(null, args);
        return args[1];
    }

    // The map whose context is in force (Multiplayer.MapContext: the ticking map, else the command's map), or none.
    private void SetMapContext(object? map) => CallStatic("Probe.Game", "SetMapContext", map);

    private void End(object quest)
    {
        CallStatic("Probe.Game", "End", quest);
        CallPatch("RemoveQuestFromCacheOnQuestEnd", "Postfix", quest);
    }

    private object CachedQuestOn(object map)
    {
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        return quest;
    }

    private System.Collections.IDictionary QuestMapIndex() =>
        (System.Collections.IDictionary)CacheField("questMaps");

    // Every quest's map by the index and by the lists (the map whose list holds it, else none), and one index entry per
    // map-list entry.
    private void AssertIndexAgrees(IEnumerable<object> quests, string when)
    {
        var index = QuestMapIndex();
        var lists = MapLists();
        var entries = lists.Values.Cast<System.Collections.IList>().Sum(l => l.Count);
        Assert.That(index.Count, Is.EqualTo(entries), when + ": one index entry per map-list entry");

        foreach (var quest in quests)
        {
            object? fromLists = null;
            foreach (System.Collections.DictionaryEntry e in lists)
                if (((System.Collections.IList)e.Value!).Contains(quest)) { fromLists = e.Key; break; }

            Assert.That(index.Contains(quest) ? index[quest] : null, Is.SameAs(fromLists), when);
            Assert.That(CallStatic(Comp + "MultiplayerAsyncQuest", "TryGetCachedQuestMap", quest), Is.SameAs(fromLists), when);
        }
    }

    // A quest on the map with the stamps generation made on the clock in force, before QuestGen.Generate's postfix.
    private object StampedQuestOn(object map, int appearance, int expire)
    {
        var quest = NewQuest("q");
        PutOn(quest, map);
        SetQuestField(quest, "appearanceTick", appearance);
        SetQuestField(quest, "acceptanceExpireTick", expire);
        return quest;
    }

    private void SetTicksGame(int ticks) => CallStatic("Probe.Game", "SetTicksGame", ticks);
    private void SetWorldTicks(int ticks) => CallStatic("Probe.Game", "SetWorldTicks", ticks);
    private void SetMapTicks(object map, int ticks) => CallStatic("Probe.Game", "SetMapTicks", map, ticks);
    private static void SetExpireTick(object quest, int tick) => SetQuestField(quest, "acceptanceExpireTick", tick);

    private static void SetQuestField(object quest, string name, int value) =>
        quest.GetType().GetField(name)!.SetValue(quest, value);

    private static int QuestField(object quest, string name) => (int)quest.GetType().GetField(name)!.GetValue(quest)!;
    private static int TicksUntilExpiry(object quest) => (int)quest.GetType().GetProperty("TicksUntilExpiry")!.GetValue(quest)!;
    private static void SetQuestFlag(object quest, string name, bool value) => quest.GetType().GetField(name)!.SetValue(quest, value);

    private static bool QuestFlag(object quest, string name) => (bool)quest.GetType().GetField(name)!.GetValue(quest)!;

    private static string StateOf(object quest) => quest.GetType().GetProperty("State")!.GetValue(quest)!.ToString()!;

    private object NewQuest(string name) => CallStatic("Probe.Game", "NewQuest", name)!;
    private object NewHomeMap() => CallStatic("Probe.Game", "NewHomeMap")!;
    private void PutOn(object quest, object map) => CallStatic("Probe.Game", "PutOn", quest, map);

    private void SetHome(object map, bool isPlayerHome, bool colony, bool hasOwner) =>
        CallStatic("Probe.Game", "SetHome", map, isPlayerHome, colony, hasOwner);

    private string TickWorld()
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "TickWorldQuests");
        return (string)CallStatic("Probe.Game", "TakeTicked")!;
    }

    private string TickMap(object map)
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "TickMapQuests", map);
        return (string)CallStatic("Probe.Game", "TakeTicked")!;
    }

    private System.Collections.IList WorldList() =>
        (System.Collections.IList)CacheField("worldQuestsCache");

    private System.Collections.IDictionary MapLists() =>
        (System.Collections.IDictionary)CacheField("mapQuestsCache");

    private object NewQuestList(object quest)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(quest.GetType()))!;
        list.Add(quest);
        return list;
    }

    private object CacheField(string name) =>
        asm.GetType(Comp + "MultiplayerAsyncQuest")!.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

    private MethodInfo Patch(string type, string method) =>
        asm.GetType(Comp + type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private void CallPatch(string type, string method, params object?[] args) => Patch(type, method).Invoke(null, args);

    private object? CallStatic(string type, string method, params object?[] args) =>
        asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, args);

    // Stand-ins for the game and client types MultiplayerAsyncQuest.cs reads, with the members it uses, and a probe.
    private const string GameStandIns =
        """
        using System.Collections.Generic;

        namespace Verse
        {
            public class Pawn { }
            public class Game { public void FinalizeInit() { } }
            public static class Log { public static void Message(string text) { } }
            public static class Find
            {
                public static RimWorld.QuestManager QuestManager = new RimWorld.QuestManager();
                public static TickManager TickManager = new TickManager();
            }

            public class TickManager
            {
                public int ticksGameInt;
                public int TicksGame => ticksGameInt;
            }

            public static class MapDeiniter { public static void Deinit(Map map, bool notifyPlayer) { } }

            public class Map
            {
                public bool IsPlayerHome = true;
                public bool colony = true;
                public RimWorld.Faction owner;
                public RimWorld.Planet.MapParent Parent;
                public global::Multiplayer.Client.AsyncTimeComp asyncTime;
            }
        }

        namespace RimWorld.Planet
        {
            public class MapParent
            {
                public Verse.Map Map { get; set; }
                public string Label => "home";
            }

            public static class SettlementAbandonUtility { public static void Abandon(MapParent settlement) { } }
        }

        namespace RimWorld.QuestGen
        {
            public static class QuestGen { public static RimWorld.Quest Generate() => null; }
        }

        namespace RimWorld
        {
            public class Faction { }
            public enum QuestState { NotYetAccepted, Ongoing, EndedSuccess, EndedOfferExpired }
            public enum QuestEndOutcome { Unknown, Success }

            public class QuestPart { }
            public class QuestPart_DropPods : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_SpawnThing : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_PawnsArrive : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Incident : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_RandomRaid : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_ThreatsGenerator : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Infestation : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_GameCondition : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_JoinPlayer : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_TrackWhenExitMentalState : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_RequirementsToAcceptBedroom : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_MechCluster : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_DropMonumentMarkerCopy : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_PawnsAvailable : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Skyfaller : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_BossgroupArrives : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_SurpriseReinforcement : QuestPart { public Planet.MapParent mapParent; }

            public class Quest
            {
                public int id;
                public string name;
                public List<QuestPart> parts = new List<QuestPart>();
                public int appearanceTick = -1;
                public int acceptanceTick = -1;
                public int acceptanceExpireTick = -1;
                public bool ended;
                public bool cleanedUp;
                public int cleanupTick = -1;

                // Vanilla's getter (decompile Quest.cs:97-106) and the part of State that reads it (:154-161).
                public int TicksUntilExpiry
                {
                    get
                    {
                        if (acceptanceExpireTick == -1) return -1;
                        return System.Math.Max(acceptanceExpireTick - Verse.Find.TickManager.TicksGame, 0);
                    }
                }

                // Vanilla's order: the expiry check comes before ended.
                public QuestState State
                {
                    get
                    {
                        if (TicksUntilExpiry == 0 && acceptanceTick < 0) return QuestState.EndedOfferExpired;
                        if (ended) return QuestState.EndedSuccess;
                        if (acceptanceTick < 0) return QuestState.NotYetAccepted;
                        return QuestState.Ongoing;
                    }
                }

                public int TicksSinceAppeared => 0;
                public int TicksSinceAccepted => 0;
                public int TicksSinceCleanup => 0;
                public void SetInitiallyAccepted() { }
                public void CleanupQuestParts() { }

                public void Accept(Verse.Pawn by)
                {
                    if (State == QuestState.NotYetAccepted) acceptanceTick = Verse.Find.TickManager.TicksGame;
                }

                public void End(QuestEndOutcome outcome, bool sendLetter = true, bool playSound = true) => ended = true;

                // The stamp this quest reads when its own tick starts, and vanilla's first step (Quest.cs:252-257): a quest that
                // reads as ended is cleaned up once, which sets cleanedUp and cleanupTick.
                public void QuestTick()
                {
                    Probe.Game.ticked.Add(name);
                    Probe.Game.stampAtTick.Add((name, acceptanceTick));
                    var historical = State != QuestState.NotYetAccepted && State != QuestState.Ongoing;
                    if (historical && !cleanedUp)
                    {
                        cleanedUp = true;
                        cleanupTick = Verse.Find.TickManager.TicksGame;
                    }
                }
            }

            public class QuestManager
            {
                public List<Quest> QuestsListForReading = new List<Quest>();
                public void QuestManagerTick() { }
            }
        }

        namespace Multiplayer.Common
        {
            public static class MpVersion { public static bool IsDebug => false; }
        }

        // The pure order rule of the hand-off (Common, tested by QuestCacheOrderTest): the cached ids in manager order,
        // stable, ids the manager lacks last.
        namespace Multiplayer.Common.Multifaction
        {
            public static class QuestCacheOrder
            {
                public static List<int> Sorted(IReadOnlyList<int> cachedIds, IReadOnlyList<int> managerOrderIds)
                {
                    var cached = new List<int>(cachedIds);
                    var result = new List<int>();
                    foreach (var id in managerOrderIds)
                        if (cached.Contains(id) && !result.Contains(id)) result.Add(id);
                    foreach (var id in cachedIds)
                        if (!result.Contains(id)) result.Add(id);
                    return result;
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client = new object();
                public static bool ShouldSync;
                public static Verse.Map MapContext;
                public static GameComp GameComp = new GameComp();
                public static object game = new object();
                public static AsyncWorldTimeComp AsyncWorldTime = new AsyncWorldTimeComp();
            }

            public class GameComp { public bool asyncTime = true; public bool multifaction; }

            public class AsyncWorldTimeComp { public int worldTicks; }

            // PreContext puts the map's clock in TicksGame and PostContext puts the saved clock back (AsyncTimeComp.cs).
            public class AsyncTimeComp
            {
                public Verse.Map map;
                public int mapTicks;

                public void PreContext()
                {
                    Probe.Game.openContexts++;
                    Probe.Game.savedClocks.Push(Verse.Find.TickManager.ticksGameInt);
                    Verse.Find.TickManager.ticksGameInt = mapTicks;
                }

                public void PostContext()
                {
                    Probe.Game.openContexts--;
                    Verse.Find.TickManager.ticksGameInt = Probe.Game.savedClocks.Pop();
                }
            }

            public static class MapExtensions
            {
                public static AsyncTimeComp AsyncTime(this Verse.Map map) => map.asyncTime;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting
            {
                public static bool IsColonyMap(Verse.Map m) => m.colony;
                public static RimWorld.Faction OwnerOf(Verse.Map m) => m.owner;
            }
        }

        namespace Probe
        {
            public static class Game
            {
                public static List<string> ticked = new List<string>();
                public static List<(string name, int stamp)> stampAtTick = new List<(string name, int stamp)>();
                public static int openContexts;
                public static Stack<int> savedClocks = new Stack<int>();

                public static void Reset()
                {
                    ticked.Clear();
                    stampAtTick.Clear();
                    openContexts = 0;
                    savedClocks.Clear();
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.ShouldSync = false;
                    global::Multiplayer.Client.Multiplayer.game = new object();
                    global::Multiplayer.Client.Multiplayer.MapContext = null;
                    global::Multiplayer.Client.Multiplayer.GameComp.multifaction = false;
                    global::Multiplayer.Client.Multiplayer.GameComp.asyncTime = true;
                    global::Multiplayer.Client.Multiplayer.AsyncWorldTime.worldTicks = 0;
                    Verse.Find.QuestManager.QuestsListForReading.Clear();
                    Verse.Find.TickManager.ticksGameInt = 0;
                }

                public static List<(string name, int stamp)> StampsAtTick() => stampAtTick;

                public static void SetClient(bool on) => global::Multiplayer.Client.Multiplayer.Client = on ? new object() : null;
                public static void SetGameNull(bool on) => global::Multiplayer.Client.Multiplayer.game = on ? null : new object();
                public static void SetAsyncTime(bool on) => global::Multiplayer.Client.Multiplayer.GameComp.asyncTime = on;

                // The clock in force (Find.TickManager.TicksGame): the world clock outside every map context.
                public static void SetTicksGame(int ticks) => Verse.Find.TickManager.ticksGameInt = ticks;
                public static void SetWorldTicks(int ticks) => global::Multiplayer.Client.Multiplayer.AsyncWorldTime.worldTicks = ticks;
                public static int TicksGame() => Verse.Find.TickManager.ticksGameInt;
                public static void SetMapTicks(global::Multiplayer.Client.AsyncTimeComp comp, int ticks) => comp.mapTicks = ticks;

                public static void SetShouldSync(bool value) => global::Multiplayer.Client.Multiplayer.ShouldSync = value;

                public static void SetMapContext(global::Multiplayer.Client.AsyncTimeComp comp) =>
                    global::Multiplayer.Client.Multiplayer.MapContext = comp?.map;
                public static int OpenContexts() => openContexts;

                public static void SetMultifaction(bool value) => global::Multiplayer.Client.Multiplayer.GameComp.multifaction = value;

                // Map.IsPlayerHome as Faction.OfPlayer answers it, the faction-free colony rule and the routing owner.
                public static void SetHome(global::Multiplayer.Client.AsyncTimeComp comp, bool isPlayerHome, bool colony, bool hasOwner)
                {
                    comp.map.IsPlayerHome = isPlayerHome;
                    comp.map.colony = colony;
                    comp.map.owner = hasOwner ? new RimWorld.Faction() : null;
                }

                public static RimWorld.Quest NewQuest(string name) => new RimWorld.Quest { name = name };

                public static global::Multiplayer.Client.AsyncTimeComp NewHomeMap()
                {
                    var map = new Verse.Map();
                    map.Parent = new RimWorld.Planet.MapParent { Map = map };
                    map.asyncTime = new global::Multiplayer.Client.AsyncTimeComp { map = map };
                    return map.asyncTime;
                }

                public static Verse.Map MapOf(global::Multiplayer.Client.AsyncTimeComp comp) => comp.map;
                public static Verse.Map NewBareMap() => new Verse.Map();

                public static RimWorld.Planet.MapParent ParentOf(global::Multiplayer.Client.AsyncTimeComp comp) =>
                    comp.map.Parent;

                public static void PutOn(RimWorld.Quest quest, global::Multiplayer.Client.AsyncTimeComp comp) =>
                    quest.parts.Add(new RimWorld.QuestPart_PawnsArrive { mapParent = comp.map.Parent });

                // A part of the named listed type that names the map's parent.
                public static void PutOnWith(string partType, RimWorld.Quest quest, global::Multiplayer.Client.AsyncTimeComp comp)
                {
                    var type = typeof(RimWorld.QuestPart).Assembly.GetType("RimWorld." + partType);
                    var part = (RimWorld.QuestPart)System.Activator.CreateInstance(type);
                    type.GetField("mapParent").SetValue(part, comp.map.Parent);
                    quest.parts.Add(part);
                }

                public static void AddToQuestManager(RimWorld.Quest quest) =>
                    Verse.Find.QuestManager.QuestsListForReading.Add(quest);

                public static void End(RimWorld.Quest quest) => quest.End(RimWorld.QuestEndOutcome.Success);

                public static string TakeTicked()
                {
                    var text = string.Join(",", ticked);
                    ticked.Clear();
                    return text;
                }
            }
        }
        """;
}
