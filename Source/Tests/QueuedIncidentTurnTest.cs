using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// The incident context bug of the dlc-day6 desync (o1 J-report section 4). Every faction's storyteller ticks in every
/// map's tick and in the world's (AsyncTimeComp.Tick, FactionRepeater.StorytellerTickPatch), and the game's queue fires an
/// entry in the first tick whose clock is past its fire tick (decompile RimWorld/IncidentQueue.cs:59-90). Colony B's
/// StrangerInBlackJoin for map 1 therefore ran in map 0's tick, on map 0's clock and random stream. A queued incident
/// for a map now runs only in that map's own tick.
///
/// The behaviour tests compile the client's IncidentQueueTurn.cs next to a stand-in IncidentQueue whose IncidentQueueTick,
/// Add and Notify_MapRemoved are the game's code as decompiled from 1.6.4871, compiled with optimizations like the game,
/// and patch it with Harmony as the mod does.
/// </summary>
[TestFixture]
public class QueuedIncidentTurnTest
{
    private const string PatchFile = "AsyncTime/IncidentQueueTurn.cs";

    // ---- The rule (Common) ----

    [TestCase(null, null, false, true, TestName = "AWorldOrCaravanEntry_OutsideAnyMap")]
    [TestCase(null, 0, false, true, TestName = "AWorldOrCaravanEntry_InAMapsTick")]
    [TestCase(null, null, true, true, TestName = "AWorldOrCaravanEntry_InTheWorldsTick")]
    [TestCase(1, 1, false, true, TestName = "AMapEntry_InItsOwnMapsTick")]
    [TestCase(1, 0, false, false, TestName = "AMapEntry_InAnotherMapsTick")]
    [TestCase(1, null, true, false, TestName = "AMapEntry_InTheWorldsTick")]
    [TestCase(1, 1, true, false, TestName = "AMapEntry_InItsMapsContextInsideTheWorldsTick")]
    [TestCase(1, null, false, false, TestName = "AMapEntry_OutsideAnyTick")]
    public void MayConsider(int? targetMap, int? tickingMap, bool tickingWorld, bool expected)
    {
        Assert.That(QueuedIncidentTurn.MayConsider(targetMap, tickingMap, tickingWorld), Is.EqualTo(expected));
    }

    [TestCase(3, 3, 1, 1, TestName = "RouteTo_TheSpectatorsEntry_ForAPlayersMap_GoesToItsOwner")]
    [TestCase(3, 3, null, null, TestName = "RouteTo_AMapWithoutAnOwner_Stays")]
    [TestCase(1, 3, 2, null, TestName = "RouteTo_APlayersQueue_Stays")]
    [TestCase(3, null, 1, null, TestName = "RouteTo_WithoutASpectator_Stays")]
    [TestCase(3, 3, 3, null, TestName = "RouteTo_AMapOfTheSpectator_Stays")]
    public void RouteTo(int queueFaction, int? spectator, int? owner, int? expected)
    {
        Assert.That(QueuedIncidentTurn.RouteTo(queueFaction, spectator, owner), Is.EqualTo(expected));
    }

    [TestCase(100, false, 150, 200, true, TestName = "IsPileUp_BothDue")]
    [TestCase(100, true, 150, 200, false, TestName = "IsPileUp_TheWaitingOneTried")]
    [TestCase(300, false, 150, 200, false, TestName = "IsPileUp_TheWaitingOneIsNotDue")]
    [TestCase(100, false, 250, 200, false, TestName = "IsPileUp_TheNewOneIsNotDue")]
    public void IsPileUp(int waitingFireTick, bool waitingTried, int newFireTick, int targetClock, bool expected)
    {
        Assert.That(QueuedIncidentTurn.IsPileUp(waitingFireTick, waitingTried, newFireTick, targetClock),
            Is.EqualTo(expected));
    }

    [Test]
    public void OnlyTheWorldsChecks_MayPileUp()
    {
        Assert.That(QueuedIncidentTurn.PileUpDefs, Is.EqualTo(new[] { "HarbingerTreeSpawn", "VoidCuriosity" }));
        Assert.That(QueuedIncidentTurn.MayPileUp("HarbingerTreeSpawn"), Is.True);
        Assert.That(QueuedIncidentTurn.MayPileUp("VoidCuriosity"), Is.True);
        Assert.That(QueuedIncidentTurn.MayPileUp("RaidEnemy"), Is.False);
        Assert.That(QueuedIncidentTurn.MayPileUp(null), Is.False);
    }

    [TestCase(0, 2, 0)]
    [TestCase(1, 2, 1)]
    [TestCase(2, 2, 0)]
    [TestCase(5, 3, 2)]
    [TestCase(3, 1, 0)]
    [TestCase(-1, 2, 1)]
    [TestCase(0, 0, -1)]
    public void NextColonyIndex(int cursor, int colonyCount, int expected)
    {
        Assert.That(QueuedIncidentTurn.NextColonyIndex(cursor, colonyCount), Is.EqualTo(expected));
    }

    [Test]
    public void TheColonyRoster_HasEachFactionsLowestMap_InIdOrder_WhateverTheInputOrder()
    {
        var maps = new List<(int, int)> { (4, 1), (2, 5), (1, 7), (2, 3), (1, 4) };
        var expected = new List<(int, int)> { (1, 4), (2, 3), (4, 1) };

        Assert.That(QueuedIncidentTurn.ColonyRoster(maps), Is.EqualTo(expected));
        maps.Reverse();
        Assert.That(QueuedIncidentTurn.ColonyRoster(maps), Is.EqualTo(expected));
        Assert.That(QueuedIncidentTurn.ColonyRoster([]), Is.Empty);
    }

    [Test]
    public void OnTargetClock_KeepsTheDelay()
    {
        // GameComponent_Anomaly queues VoidCuriosity in the world's tick at TicksGame + days (decompile
        // RimWorld/GameComponent_Anomaly.cs:500); the dlc-day6 clocks at timer 187754
        Assert.That(QueuedIncidentTurn.OnTargetClock(1469608 + 60000, 1469608, 1290029), Is.EqualTo(1290029 + 60000));
        Assert.That(QueuedIncidentTurn.OnTargetClock(1290029 + 60000, 1469608, 1290029), Is.EqualTo(1290029 + 60000 - 179579));
        Assert.That(QueuedIncidentTurn.OnTargetClock(500, 500, 500), Is.EqualTo(500), "queued in its own map's context");
        Assert.That(QueuedIncidentTurn.OnTargetClock(1000, 1000, 0), Is.EqualTo(0), "a new colony's map starts at tick 0");
    }

    // ---- The queue in each tick ----

    [Test]
    public void AMapEntry_FiresInItsOwnMapsTick()
    {
        var g = Fresh();
        var map1 = g.NewMap(1, 1290100);
        g.Put("StrangerInBlackJoin", map1, 1290100);

        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "StrangerInBlackJoin@1290100" }));
        Assert.That(g.Names(), Is.Empty);
    }

    [Test]
    public void AMapEntry_WaitsThroughAnotherMapsTick()
    {
        // The dlc-day6 clocks: map 0 at 1,469,597, map 1 at 1,290,029, the stranger queued on map 1's clock
        var g = Fresh();
        var map0 = g.NewMap(0, 1469597);
        var map1 = g.NewMap(1, 1290029);
        g.Put("StrangerInBlackJoin", map1, 1290029 + 600);

        Assert.That(g.TickMap(map0), Is.Empty, "map 0's clock is past the fire tick, but this is not map 1's tick");
        Assert.That(g.Names(), Is.EqualTo(new[] { "StrangerInBlackJoin" }));

        g.SetClock(map1, 1290629);
        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "StrangerInBlackJoin@1290629" }), "on map 1's clock");
        Assert.That(g.Names(), Is.Empty);
    }

    [Test]
    public void AMapEntry_WaitsThroughTheWorldsTick()
    {
        var g = Fresh();
        var map1 = g.NewMap(1, 1290029);
        g.Put("VoidCuriosity", map1, 1290100);

        Assert.That(g.TickWorld(1469608), Is.Empty);
        Assert.That(g.Names(), Is.EqualTo(new[] { "VoidCuriosity" }));
    }

    [Test]
    public void WorldAndCaravanEntries_FireInAnyTick_AsBefore()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 5000);
        g.Put("WorldEvent", g.World(), 4000);
        g.Put("CaravanEvent", g.Caravan(), 4500);
        g.Put("NoTarget", null, 4800);

        Assert.That(g.TickMap(map0), Is.EqualTo(new[] { "NoTarget@5000", "CaravanEvent@5000", "WorldEvent@5000" }));

        g.Put("WorldEvent2", g.World(), 100);
        g.Put("CaravanEvent2", g.Caravan(), 150);
        Assert.That(g.TickWorld(200), Is.EqualTo(new[] { "CaravanEvent2@200", "WorldEvent2@200" }));
        Assert.That(g.Names(), Is.Empty);
    }

    [Test]
    public void TheQueue_KeepsItsOrder()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.Put("A1", map1, 100);
        g.Put("B1", map0, 200);
        g.Put("W", g.World(), 300);
        g.Put("A2", map1, 400);
        g.Put("B2", map0, 500);
        g.Put("A3", map1, 5000);

        // The loop runs from the end, as the game's does; map 1's entries are passed over where they stand
        Assert.That(g.TickMap(map0), Is.EqualTo(new[] { "B2@1000", "W@1000", "B1@1000" }));
        Assert.That(g.Names(), Is.EqualTo(new[] { "A1", "A2", "A3" }));

        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "A2@1000", "A1@1000" }));
        Assert.That(g.Names(), Is.EqualTo(new[] { "A3" }));
    }

    [Test]
    public void APausedOrHeldMapsEntry_WaitsUntilTheMapTicksAgain()
    {
        // A paused or held map does not tick (its rate is 0, TickPatch.DoTick). Its entries are neither fired nor
        // dropped while the other maps and the world run on.
        var g = Fresh();
        var map0 = g.NewMap(0, 2000);
        var map1 = g.NewMap(1, 1000);
        g.Put("RaidEnemy", map1, 1000);

        for (var i = 0; i < 5; i++)
        {
            g.SetClock(map0, 2000 + i * 60000);
            Assert.That(g.TickMap(map0), Is.Empty);
            Assert.That(g.TickWorld(2000 + i * 60000), Is.Empty);
        }

        Assert.That(g.Names(), Is.EqualTo(new[] { "RaidEnemy" }));
        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "RaidEnemy@1000" }), "the map's first tick after it resumes");
    }

    [Test]
    public void ARetryWindow_RunsOnTheMapsOwnClock()
    {
        // A tried entry with a retry window is removed when FireTick + RetryDurationTicks <= TicksGame
        // (decompile IncidentQueue.cs:76). Another map's later clock no longer ends it.
        var g = Fresh();
        var map0 = g.NewMap(0, 900000);
        var map1 = g.NewMap(1, 250);
        g.Put("TraderCaravanArrival", map1, 100, retry: 200, tried: true);

        Assert.That(g.TickMap(map0), Is.Empty);
        Assert.That(g.TickWorld(900000), Is.Empty);
        Assert.That(g.TickMap(map1), Is.Empty);
        Assert.That(g.Names(), Is.EqualTo(new[] { "TraderCaravanArrival" }), "map 1's clock is 250, the window ends at 300");

        g.SetClock(map1, 300);
        Assert.That(g.TickMap(map1), Is.Empty);
        Assert.That(g.Names(), Is.Empty, "the window ended on map 1's clock");
    }

    [Test]
    public void AFailedFire_IsTriedAgainOnlyInItsOwnMapsTick()
    {
        // Map 0's clock is on the entry's retry phase: 5098 % 833 == RangeSeeded(0, 833, 100) with the stand-in Rand
        var g = Fresh();
        var map0 = g.NewMap(0, 5098);
        var map1 = g.NewMap(1, 100);
        g.Put("TraderCaravanArrival", map1, 100, retry: 120000);
        g.FireResult(false);

        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "TraderCaravanArrival@100" }));
        Assert.That(g.Names(), Is.EqualTo(new[] { "TraderCaravanArrival" }), "kept for its retry window");
        Assert.That(g.TickMap(map0), Is.Empty);
    }

    [Test]
    public void WithoutAClient_TheQueueIsTheGames()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1469597);
        var map1 = g.NewMap(1, 1290029);
        g.Put("StrangerInBlackJoin", map1, 1290629);
        g.RemoveClient();

        Assert.That(g.TickMap(map0), Is.EqualTo(new[] { "StrangerInBlackJoin@1469597" }));
    }

    // ---- Fire ticks: an entry queued on another clock is moved to its map's clock ----

    [Test]
    public void AnEntryQueuedInTheWorldsTick_TakesItsMapsClock()
    {
        // GameComponent_Anomaly runs in the world's tick and queues for a map at the world's TicksGame
        // (decompile GameComponent_Anomaly.cs:300, :500, :666)
        var g = Fresh();
        var map1 = g.NewMap(1, 1290029);

        g.AddInWorld("VoidCuriosity", map1, 1469608, fireTick: 1469608 + 60000);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029 + 60000 }));

        g.AddInWorld("HarbingerTreeSpawn", map1, 1469608, fireTick: 1469608);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029, 1290029 + 60000 }), "sorted as the game sorts");

        g.SetClock(map1, 1290029);
        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "HarbingerTreeSpawn@1290029" }), "now on map 1's clock");
    }

    [Test]
    public void AnEntryQueuedInAnotherMapsTick_TakesItsMapsClock()
    {
        // StorytellerComp_Triggered queues for Find.AnyPlayerHomeMap at TicksGame + delay in the tick of the map where
        // the pawn went down (decompile StorytellerComp_Triggered.cs:26-33)
        var g = Fresh();
        var map0 = g.NewMap(0, 1469597);
        var map1 = g.NewMap(1, 1290029);

        g.AddInMap("StrangerInBlackJoin", map1, map0, fireTick: 1469597 + 600);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029 + 600 }));
    }

    [Test]
    public void AnEntryQueuedInItsOwnMap_OrForTheWorld_KeepsItsFireTick()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1469597);
        var map1 = g.NewMap(1, 1290029);

        g.AddInMap("RaidEnemy", map1, map1, fireTick: 1290029 + 600);
        g.AddInMap("WorldEvent", g.World(), map0, fireTick: 1469597 + 600);
        g.AddInWorld("CaravanEvent", g.Caravan(), 1469608, fireTick: 1469608 + 600);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029 + 600, 1469597 + 600, 1469608 + 600 }));
    }

    [Test]
    public void WithoutAClient_AddKeepsTheFireTick()
    {
        var g = Fresh();
        var map1 = g.NewMap(1, 1290029);
        g.RemoveClient();

        g.AddInWorld("VoidCuriosity", map1, 1469608, fireTick: 1469608 + 60000);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1469608 + 60000 }));
    }

    // IncidentQueueAddOnMapClock.Prefix: a map without an async time comp (one in generation) takes the game's Add as it is
    [Test]
    public void AnAddForAMapWithoutAnAsyncComp_KeepsItsFireTick_AndIsQueued()
    {
        var g = Fresh();
        var map = g.NewMapWithoutComp(9);

        g.AddInWorld("VoidCuriosity", map, 1469608, fireTick: 1469608 + 60000);

        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1469608 + 60000 }));
        Assert.That(g.Names(), Is.EqualTo(new[] { "VoidCuriosity" }));
        Assert.That(g.Errors(), Is.Empty);
    }

    // A quest bracket opens a map's context inside the world's tick: both flags are set and TicksGame is the open map's clock
    [Test]
    public void ANestedAdd_ForTheOpenMap_KeepsItsFireTick()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);

        g.AddInWorldInsideMap("QuestIncident", map0, map0, fireTick: 1290029 + 600);

        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029 + 600 }));
    }

    [Test]
    public void ANestedAdd_ForAnotherMap_MovesByTheOpenMapsClock()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1469597);
        var map1 = g.NewMap(1, 1290029);

        g.AddInWorldInsideMap("QuestIncident", map1, map0, fireTick: 1469597 + 600);

        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 1290029 + 600 }));
    }

    // ---- A save from before the rule (5708) ----

    [Test]
    public void AnOldSave_MovesEachMapEntryOntoItsMapsClock_KeepingTheDistanceToTheFastestClock()
    {
        // The dlc-day6 clocks at timer 187754: world 1,469,608, map 0 1,469,608, map 1 1,290,029. Under the old rule an
        // entry fired in the first tick of any clock past it, here the fastest at 1,469,608.
        var g = Fresh();
        var map0 = g.NewMap(0, 1469608);
        var map1 = g.NewMap(1, 1290029);
        g.PutIn(1, "StrangerInBlackJoin", map1, 1469608 + 600);  // queued on map 0's clock, 600 ticks to go
        g.PutIn(1, "World", g.World(), 1469608 + 900);
        g.PutIn(1, "Due", map1, 1300000);                      // past the fastest clock: due now
        g.PutIn(2, "RaidEnemy", map0, 1469608 + 1200);
        g.PutRetry(3, "TraderCaravanArrival", map1, 1469608 - 1000, retry: 5000, tried: true);

        g.Load(marker: 0, worldClock: 1469608);

        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 1290029 - 169608, 1290029 + 600, 1469608 + 900 }),
            "the world entry stays");
        Assert.That(g.FireTicksIn(2), Is.EqualTo(new[] { 1469608 + 1200 }), "map 0 is the fastest");
        Assert.That(g.FireTicksIn(3), Is.EqualTo(new[] { 1290029 - 1000 }), "4,000 ticks of the window are left");
        Assert.That(g.Marker(), Is.EqualTo(2));

        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "Due@1290029" }), "due at map 1's next tick");
        g.SetClock(map1, 1290029 + 600);
        Assert.That(g.TickMap(map1), Is.EqualTo(new[] { "StrangerInBlackJoin@1290629" }));
    }

    [Test]
    public void AMapAheadOfTheWorld_IsTheFastestClock()
    {
        var g = Fresh();
        g.NewMap(0, 2000);
        var map1 = g.NewMap(1, 500);
        g.Put("RaidEnemy", map1, 2100);

        g.Load(marker: 0, worldClock: 1000);

        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 600 }));
    }

    [Test]
    public void ACurrentSave_OrASecondLoad_MovesNothing()
    {
        var g = Fresh();
        g.NewMap(0, 2000);
        var map1 = g.NewMap(1, 500);
        g.Put("RaidEnemy", map1, 2100);

        g.Load(marker: 1, worldClock: 2000);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 2100 }));

        g.Load(marker: 0, worldClock: 2000);
        g.Load(marker: g.Marker(), worldClock: 2000);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 600 }), "moved once");
    }

    [Test]
    public void WithoutAClient_TheLoadMovesNothing()
    {
        var g = Fresh();
        g.NewMap(0, 2000);
        var map1 = g.NewMap(1, 500);
        g.Put("RaidEnemy", map1, 2100);
        g.RemoveClient();

        g.Load(marker: 0, worldClock: 2000);
        Assert.That(g.FireTicks(), Is.EqualTo(new[] { 2100 }));
        Assert.That(g.Marker(), Is.EqualTo(0));
    }

    // ---- A removed map ----

    [Test]
    public void ARemovedMapsEntries_LeaveEveryFactionsQueue()
    {
        // MapDeiniter tells only Find.Storyteller's queue (decompile Verse/MapDeiniter.cs:129). Each faction has its own
        // storyteller and queue (FactionWorldData), and the other queues would keep the entries for a map that never
        // ticks again.
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.PutIn(1, "A-map1", map1, 100);
        g.PutIn(1, "A-map0", map0, 100);
        g.PutIn(2, "B-map1", map1, 100);
        g.PutIn(2, "B-world", g.World(), 100);
        g.PutIn(3, "Spectator-map1", map1, 100);

        g.RemoveMap(map1);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "A-map0" }));
        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "B-world" }));
        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    // IncidentQueues.All(): the storyteller installed when a map goes is one of the factions' own
    [Test]
    public void ARemovedMap_LeavesEveryQueue_WhenFactionTwoIsInstalled()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.PutIn(1, "A-map1", map1, 100);
        g.PutIn(1, "A-map0", map0, 100);
        g.PutIn(2, "B-map1", map1, 100);
        g.PutIn(2, "B-world", g.World(), 100);
        g.PutIn(3, "Spectator-map1", map1, 100);
        g.Install(2);

        g.RemoveMap(map1);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "A-map0" }));
        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "B-world" }));
        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    // IncidentQueues.All() adds the installed queue when no faction holds it; the game's own call tells that queue and
    // the postfix fans out to the factions, so both directions are checked
    [Test]
    public void ARemovedMap_LeavesEveryQueue_WhenTheInstalledStorytellerBelongsToNoFaction()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.PutIn(1, "A-map1", map1, 100);
        g.PutIn(1, "A-map0", map0, 100);
        g.PutIn(2, "B-map1", map1, 100);
        g.PutIn(2, "B-world", g.World(), 100);
        g.PutIn(3, "Spectator-map1", map1, 100);
        g.InstallStranger();
        g.PutInInstalled("Stranger-map1", map1, 100);
        g.PutInInstalled("Stranger-world", g.World(), 100);

        g.RemoveMap(map1);

        Assert.That(g.InstalledNames(), Is.EqualTo(new[] { "Stranger-world" }), "the installed queue was told by the game's call");
        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "A-map0" }), "and the faction queues by the fan-out");
        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "B-world" }));
        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    // N2: the game's predicate read x.FiringIncident.parms.target and threw on an entry without parms
    // (IncidentQueue.Add(def, fireTick) allows parms = null), so that queue kept the removed map's entries
    [Test]
    public void AnEntryWithoutParms_StaysAndTheRemovalFinishes()
    {
        var g = Fresh();
        var map1 = g.NewMap(1, 1000);
        g.PutIn(2, "B-map1", map1, 100);
        g.PutWithoutParms(2, "NoParms");
        g.PutIn(3, "Spectator-map1", map1, 100);

        g.RemoveMap(map1);

        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "NoParms" }));
        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    [Test]
    public void TheRemoval_KeepsTheOrderOfTheRest()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.PutIn(1, "A", map0, 100);
        g.PutIn(1, "B", map1, 200);
        g.PutIn(1, "C", map0, 300);
        g.PutIn(1, "D", g.World(), 400);
        g.PutIn(1, "E", map1, 500);

        g.RemoveMap(map1);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "A", "C", "D" }));
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 100, 300, 400 }));
    }

    [Test]
    public void ARemovedMapsEntry_LeftInAQueue_NeverFiresOrThrows()
    {
        // An entry that reached a queue after its map was removed waits; no tick is that map's own
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        var gone = g.NewMap(1, 1000);
        g.RemoveMap(gone);
        g.Put("Late", gone, 100);

        Assert.That(g.TickMap(map0), Is.Empty);
        Assert.That(g.TickWorld(1000), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    // N3: Add drops an entry for a map that is gone, so it never waits in a queue
    [Test]
    public void AnEntryForARemovedMap_IsNotQueued()
    {
        var g = Fresh();
        g.NewMap(0, 1000);
        var map1 = g.NewMap(1, 1000);
        g.RemoveMap(map1);

        g.AddInWorld("Late", map1, 1000, fireTick: 1000);

        Assert.That(g.Names(), Is.Empty);
        Assert.That(g.Warnings(), Has.Count.EqualTo(1));
        Assert.That(g.Warnings()[0], Does.Contain("Late").And.Contain("map 1"));
        Assert.That(g.Errors(), Is.Empty);
    }

    // ---- N5: the spectator's queue hands a colony map's entry to that colony ----

    [Test]
    public void AWorldTickEntryForAPlayersMap_GoesToThatPlayersQueue()
    {
        // GameComponent_Anomaly runs in the world's tick under the spectator, so Find.Storyteller is the spectator's
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 1);

        g.AddInWorldTo(3, "HarbingerTreeSpawn", map0, 1469608, fireTick: 1469608);

        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "HarbingerTreeSpawn" }));
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 1290029 }));
    }

    [Test]
    public void AHarbingerCheckOfTheWorld_GoesToThePickedColonysQueue()
    {
        // The game's own TrySpawnHarbingerTrees with the picker in place of Find.AnyPlayerHomeMap
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 1);

        g.SpawnHarbinger(1469608);

        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "HarbingerTreeSpawn" }));
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 1290029 }), "due at map 0's next tick");
        Assert.That(g.Errors(), Is.Empty);
    }

    [Test]
    public void ARoutedEntry_IsMovedOntoItsMapsClockOnce()
    {
        // The entry passes Add twice, in the spectator's queue and in the owner's
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 1);

        g.AddInWorldTo(3, "VoidCuriosity", map0, 1469608, fireTick: 1469608 + 60000);

        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 1290029 + 60000 }));
    }

    [Test]
    public void ARoutedEntry_FiresInItsMapsTick()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 1);
        g.AddInWorldTo(3, "HarbingerTreeSpawn", map0, 1469608, fireTick: 1469608);

        Assert.That(g.TickMap(map0), Is.EqualTo(new[] { "HarbingerTreeSpawn@1290029" }));
        Assert.That(g.NamesIn(1), Is.Empty);
    }

    [Test]
    public void AnEntryForAMapWithoutAnOwner_StaysInTheSpectatorsQueue()
    {
        // A site, an abandoned colony or a pocket map whose source has no colonist: the entry stays where the game put
        // it, on its map's clock
        var g = Fresh();
        var site = g.NewMap(0, 1290029);

        g.AddInWorldTo(3, "HarbingerTreeSpawn", site, 1469608, fireTick: 1469608);

        Assert.That(g.NamesIn(3), Is.EqualTo(new[] { "HarbingerTreeSpawn" }));
        Assert.That(g.FireTicksIn(3), Is.EqualTo(new[] { 1290029 }));
        Assert.That(g.NamesIn(1), Is.Empty);
        Assert.That(g.NamesIn(2), Is.Empty);
        Assert.That(g.Errors(), Is.Empty);
    }

    [Test]
    public void ANonAnomalyEntryOfTheSpectatorsQueue_IsRoutedToo()
    {
        // StorytellerComp_Triggered queues for Find.AnyPlayerHomeMap; added under the spectator, that is the first
        // colony map, and the entry goes to that colony like any other
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 2);

        g.AddInWorldTo(3, "StrangerInBlackJoin", map0, 1469608, fireTick: 1469608 + 600);

        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "StrangerInBlackJoin" }));
        Assert.That(g.FireTicksIn(2), Is.EqualTo(new[] { 1290029 + 600 }));
    }

    [Test]
    public void AnEntryOfAPlayersQueue_StaysThere()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);

        g.AddInWorldTo(2, "RaidEnemy", map0, 5000, fireTick: 5600);

        Assert.That(g.NamesIn(2), Is.EqualTo(new[] { "RaidEnemy" }));
        Assert.That(g.NamesIn(1), Is.Empty);
    }

    [Test]
    public void WithoutMultifaction_NothingIsRouted()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1290029);
        g.SetOwner(map0, 1);
        g.SetMultifaction(false);

        g.AddInWorldTo(3, "VoidCuriosity", map0, 1469608, fireTick: 1469608 + 60000);
        g.SpawnHarbinger(1469700);

        Assert.That(g.NamesIn(3), Is.EqualTo(new[] { "HarbingerTreeSpawn", "VoidCuriosity" }));
        Assert.That(g.NamesIn(1), Is.Empty);
        Assert.That(g.Cursor(), Is.EqualTo(0), "the picker is the game's Find.AnyPlayerHomeMap");
    }

    // ---- N4: a held or paused map's world checks do not pile up ----

    [Test]
    public void ASecondDueEntryOfTheSameKind_ForAHeldMap_IsDropped()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);
        g.Hold(map0);

        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 5000, fireTick: 5000);
        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 20000, fireTick: 20000);
        g.AddInWorldTo(3, "HarbingerTreeSpawn", map0, 35000, fireTick: 35000);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "HarbingerTreeSpawn" }));
        Assert.That(g.NamesIn(3), Is.Empty);
        Assert.That(g.TickMap(map0), Is.EqualTo(new[] { "HarbingerTreeSpawn@1000" }), "one fire after the hold");
    }

    [Test]
    public void AnEntryNotDueYet_OrOfAnotherKind_OrAfterATriedOne_IsKept()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 5000, fireTick: 5000);
        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 5000, fireTick: 5600);
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 1000, 1600 }), "the second is not due yet");

        g = Fresh();
        map0 = g.NewMap(0, 1000);
        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 5000, fireTick: 5000);
        g.AddInWorldTo(1, "VoidCuriosity", map0, 5000, fireTick: 5000);
        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "HarbingerTreeSpawn", "VoidCuriosity" }), "another kind");

        g = Fresh();
        map0 = g.NewMap(0, 1000);
        g.PutRetry(1, "HarbingerTreeSpawn", map0, 900, retry: 5000, tried: true);
        g.AddInWorldTo(1, "HarbingerTreeSpawn", map0, 5000, fireTick: 5000);
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 900, 1000 }), "the first tried and waits for its retry");
    }

    [Test]
    public void TwoDueRaids_ForAHeldMap_AreBothKept()
    {
        // Only the world's checks are deduplicated; other incidents keep every entry, as in the game
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);
        g.Hold(map0);

        g.AddInWorldTo(1, "RaidEnemy", map0, 5000, fireTick: 5000);
        g.AddInWorldTo(1, "RaidEnemy", map0, 6000, fireTick: 6000);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "RaidEnemy", "RaidEnemy" }));
    }

    // ---- The harbinger picker: the world's harbinger checks take the colonies in turn ----

    // Spawns one harbinger check in the world's tick, takes the entry it queued out of every queue (as a fire would)
    // and says where it was: faction@map
    private static string Spawn(Probe g, int worldClock)
    {
        g.SpawnHarbinger(worldClock);
        var found = g.TakeAll("HarbingerTreeSpawn");
        Assert.That(found, Has.Count.EqualTo(1), string.Join(", ", found));
        return found[0];
    }

    [Test]
    public void TheHarbingerPicker_RotatesOverTheColonies_InIdOrder()
    {
        // Faction 1 has two colonies (maps 5 and 2), faction 2 one (map 0), faction 4 one (map 1); the list order is
        // the maps' creation order, which the picker does not follow
        var g = Fresh();
        g.SetOwner(g.NewMap(5, 1000), 1);
        g.SetOwner(g.NewMap(0, 2000), 2);
        g.SetOwner(g.NewMap(1, 3000), 4);
        g.SetOwner(g.NewMap(2, 4000), 1);

        var picks = Enumerable.Range(0, 4).Select(i => Spawn(g, 9000 + i * 100)).ToList();

        Assert.That(picks, Is.EqualTo(new[] { "1@2", "2@0", "4@1", "1@2" }), "each faction's lowest colony map");
        Assert.That(g.Cursor(), Is.EqualTo(1));
    }

    [Test]
    public void TwoColonies_BothReceiveEntriesOverARun()
    {
        var g = Fresh();
        g.SetOwner(g.NewMap(0, 5000), 1);
        g.SetOwner(g.NewMap(1, 3000), 2);

        var picks = Enumerable.Range(0, 6).Select(i => Spawn(g, 9000 + i * 2500)).ToList();

        Assert.That(picks.Count(p => p == "1@0"), Is.GreaterThanOrEqualTo(2));
        Assert.That(picks.Count(p => p == "2@1"), Is.GreaterThanOrEqualTo(2));
        Assert.That(picks, Is.EqualTo(new[] { "1@0", "2@1", "1@0", "2@1", "1@0", "2@1" }));
    }

    [Test]
    public void TheCursor_SurvivesAJoinPoint()
    {
        var g = Fresh();
        g.SetOwner(g.NewMap(0, 5000), 1);
        g.SetOwner(g.NewMap(1, 3000), 2);
        Assert.That(Spawn(g, 9000), Is.EqualTo("1@0"));
        var joinPoint = g.Snapshot();
        var played = new[] { Spawn(g, 9100), Spawn(g, 9200), Spawn(g, 9300) };

        g.Reset();
        g.Restore(joinPoint);
        g.Load(marker: 2, worldClock: 9000);
        Assert.That(g.Cursor(), Is.EqualTo(1));
        var joined = new[] { Spawn(g, 9100), Spawn(g, 9200), Spawn(g, 9300) };

        Assert.That(joined, Is.EqualTo(played));
        Assert.That(played, Is.EqualTo(new[] { "2@1", "1@0", "2@1" }));
    }

    [Test]
    public void ADifferentFactionDataInsertionOrder_GivesTheSamePicks()
    {
        List<string> Run(params int[] order)
        {
            var g = Fresh();
            g.Reset(order);
            var maps = new[] { g.NewMap(0, 5000), g.NewMap(1, 3000), g.NewMap(2, 4000) };
            foreach (var faction in order.Where(f => f != 3))
                g.SetOwner(maps[faction == 4 ? 2 : faction - 1], faction);
            return Enumerable.Range(0, 5).Select(i => Spawn(g, 9000 + i * 100)).ToList();
        }

        var ordered = Run(1, 2, 3, 4);
        Assert.That(Run(4, 3, 2, 1), Is.EqualTo(ordered));
        Assert.That(Run(2, 4, 1, 3), Is.EqualTo(ordered));
        Assert.That(ordered, Is.EqualTo(new[] { "1@0", "2@1", "4@2", "1@0", "2@1" }));
    }

    [Test]
    public void AHeldColony_IsSkipped()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 5000);
        g.SetOwner(map0, 1);
        g.SetOwner(g.NewMap(1, 3000), 2);
        g.Hold(map0);

        var picks = Enumerable.Range(0, 3).Select(i => Spawn(g, 9000 + i * 100)).ToList();

        Assert.That(picks, Is.EqualTo(new[] { "2@1", "2@1", "2@1" }));
    }

    [Test]
    public void NoColonies_FallsBackToAnyPlayerHomeMap()
    {
        // No real player has a colony map: the game's own pick, which under the spectator is the first map. It has no
        // owner, so the entry stays in the spectator's queue.
        var g = Fresh();
        g.NewMap(0, 5000);
        g.NewMap(1, 3000);

        Assert.That(Spawn(g, 9000), Is.EqualTo("3@0"));
        Assert.That(g.Cursor(), Is.EqualTo(0));
        Assert.That(g.Errors(), Is.Empty);
    }

    // ---- A save from before 0.1.1 (marker 1) and before the own map tick rule (marker 0) ----

    [Test]
    public void AV010Save_DropsTheSpectatorsMapEntries_Once()
    {
        // 0.1.0 queued a harbinger check every 6 to 18 hours into the spectator's queue, which never ran
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);
        for (var i = 0; i < 300; i++)
            g.PutIn(3, "HarbingerTreeSpawn", map0, 100 + i);
        g.PutIn(3, "World", g.World(), 500);

        g.Load(marker: 1, worldClock: 1000);

        Assert.That(g.NamesIn(3), Is.EqualTo(new[] { "World" }));
        Assert.That(g.NamesIn(1), Is.Empty, "dropped, never routed");
        Assert.That(g.Marker(), Is.EqualTo(2));
        Assert.That(g.Messages(), Has.Count.EqualTo(1));
        Assert.That(g.Messages()[0], Does.Contain("dropped 300"));
        Assert.That(g.Fired(), Is.Empty);

        var after = g.QueueTexts();
        g.Load(marker: g.Marker(), worldClock: 1000);
        Assert.That(g.QueueTexts(), Is.EqualTo(after));
        Assert.That(g.Messages(), Has.Count.EqualTo(1));
    }

    [Test]
    public void AV010Save_KeepsTheSpectatorsEntriesForAMapWithoutAnOwner()
    {
        var g = Fresh();
        var site = g.NewMap(4, 1000);
        g.PutIn(3, "RaidEnemy", site, 900);

        g.Load(marker: 1, worldClock: 1000);

        Assert.That(g.NamesIn(3), Is.EqualTo(new[] { "RaidEnemy" }));
        Assert.That(g.Messages(), Is.Empty);
    }

    [Test]
    public void AV010Save_KeepsOneDueEntryPerKindAndMap()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);
        g.PutIn(1, "HarbingerTreeSpawn", map0, 100);
        g.PutIn(1, "RaidEnemy", map0, 150);
        g.PutIn(1, "HarbingerTreeSpawn", map0, 200);
        g.PutIn(1, "HarbingerTreeSpawn", map0, 300);

        g.Load(marker: 1, worldClock: 1000);

        Assert.That(g.NamesIn(1), Is.EqualTo(new[] { "HarbingerTreeSpawn", "RaidEnemy" }));
        Assert.That(g.FireTicksIn(1), Is.EqualTo(new[] { 100, 150 }), "the first harbinger check is kept");
        Assert.That(g.Messages(), Has.Count.EqualTo(1));
        Assert.That(g.Messages()[0], Does.Contain("dropped 2 repeated"));
    }

    [Test]
    public void A5708Save_IsMovedThenCleaned()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1469608);
        var map1 = g.NewMap(1, 1290029);
        g.SetOwner(map0, 1);
        g.SetOwner(map1, 2);
        g.PutIn(2, "StrangerInBlackJoin", map1, 1469608 + 600);
        g.PutIn(3, "HarbingerTreeSpawn", map0, 1469000);
        g.PutIn(3, "World", g.World(), 1469608 + 900);

        g.Load(marker: 0, worldClock: 1469608);

        Assert.That(g.FireTicksIn(2), Is.EqualTo(new[] { 1290029 + 600 }), "moved as before");
        Assert.That(g.NamesIn(3), Is.EqualTo(new[] { "World" }));
        Assert.That(g.Marker(), Is.EqualTo(2));
        Assert.That(g.Messages(), Has.Count.EqualTo(2));
    }

    [Test]
    public void ACurrentSave_OrASecondLoad_ChangesNothing()
    {
        var g = Fresh();
        var map0 = g.NewMap(0, 1000);
        g.SetOwner(map0, 1);
        g.PutIn(3, "HarbingerTreeSpawn", map0, 100);
        g.PutIn(1, "HarbingerTreeSpawn", map0, 100);
        g.PutIn(1, "HarbingerTreeSpawn", map0, 200);
        var before = g.QueueTexts();

        g.Load(marker: 2, worldClock: 1000);
        g.Load(marker: g.Marker(), worldClock: 1000);

        Assert.That(g.QueueTexts(), Is.EqualTo(before));
        Assert.That(g.Messages(), Is.Empty);
    }

    // ---- Determinism: two clients, and a joiner from a join point ----

    // The first half: an older save's spectator entries, its load, world-tick adds while map 1 is held, a map tick
    private static List<string> FirstHalf(Probe g)
    {
        var fired = new List<string>();
        var map0 = g.NewMap(0, 5000);
        var map1 = g.NewMap(1, 3000);
        var site = g.NewMap(2, 4000);
        g.SetOwner(map0, 1);
        g.SetOwner(map1, 2);
        g.PutIn(3, "HarbingerTreeSpawn", map1, 2000);
        g.PutIn(3, "HarbingerTreeSpawn", map1, 2500);
        g.PutIn(3, "RaidEnemy", site, 3900);
        g.Load(marker: 1, worldClock: 8000);

        g.Hold(map1);
        g.SpawnHarbinger(9000);
        g.AddInWorldTo(3, "HarbingerTreeSpawn", map1, 9000, fireTick: 9000);
        g.AddInWorldTo(3, "HarbingerTreeSpawn", map1, 9100, fireTick: 9100);
        g.AddInWorldTo(3, "VoidCuriosity", map1, 9100, fireTick: 9100 + 60000);
        g.AddInWorldTo(3, "RaidEnemy", site, 9200, fireTick: 9300);
        g.AddInWorldTo(1, "RaidEnemy", map0, 9200, fireTick: 9400);
        fired.AddRange(g.TickMapIn(1, map0));
        g.SetClock(map0, 5200);
        fired.AddRange(g.TickMapIn(1, map0));
        return fired;
    }

    // The second half: more checks while map 1 is held, its release, a removal and the maps' ticks
    private static List<string> SecondHalf(Probe g)
    {
        var fired = new List<string>();
        var map0 = g.MapById(0);
        var map1 = g.MapById(1);
        g.SpawnHarbinger(9600);
        g.Release(map1);
        g.SpawnHarbinger(9700);
        g.SpawnHarbinger(9800);
        g.RemoveMap(g.MapById(2));
        fired.AddRange(g.TickMapIn(1, map0));
        fired.AddRange(g.TickMapIn(2, map1));
        g.SetClock(map1, 3000 + 60000);
        fired.AddRange(g.TickMapIn(2, map1));
        return fired;
    }

    [Test]
    public void TheSameSteps_GiveTheSameQueues_OnTwoClients()
    {
        (string, List<string>) Client(params int[] order)
        {
            var g = Fresh();
            g.Reset(order);
            var fired = FirstHalf(g);
            fired.AddRange(SecondHalf(g));
            return (g.QueueTexts(), fired);
        }

        var one = Client(1, 2, 3, 4);
        var two = Client(4, 2, 3, 1);

        Assert.That(two.Item1, Is.EqualTo(one.Item1));
        Assert.That(two.Item2, Is.EqualTo(one.Item2));
        Assert.That(one.Item2, Does.Contain("HarbingerTreeSpawn@3000"), "map 1's checks fire once it runs again");
        Assert.That(one.Item2.Count(f => f == "HarbingerTreeSpawn@3000"), Is.EqualTo(1), "and only once");
        Assert.That(one.Item2, Does.Contain("VoidCuriosity@63000"));
    }

    [Test]
    public void AJoinerFromAJoinPoint_HasTheSameQueues()
    {
        var g = Fresh();
        FirstHalf(g);
        var joinPoint = g.Snapshot();
        var played = SecondHalf(g);
        var texts = g.QueueTexts();

        g.Reset(3, 1, 4, 2);
        g.Restore(joinPoint);
        g.Load(marker: 2, worldClock: 9200);
        var joined = SecondHalf(g);

        Assert.That(g.QueueTexts(), Is.EqualTo(texts));
        Assert.That(joined, Is.EqualTo(played));
    }

    // ---- What a join point carries ----

    [Test]
    public void TheQueues_AreSavedWithEachFactionsStoryteller()
    {
        var text = File.ReadAllText(ClientSource.File("Comp/World/FactionWorldData.cs"));
        Assert.That(text, Does.Contain("Scribe_Deep.Look(ref storyteller, \"storyteller\");"));
    }

    [Test]
    public void TheMarker_LoadsAsZeroWhenMissing_AndIsNowTwo()
    {
        var text = File.ReadAllText(ClientSource.File("Comp/Game/MultiplayerGameComp.cs"));
        Assert.That(text, Does.Contain("public const int IncidentQueueClocksNow = 2;"));
        Assert.That(text, Does.Contain("Scribe_Values.Look(ref incidentQueueClocks, \"incidentQueueClocks\", 0, true);"));
    }

    [Test]
    public void TheRouteCursor_IsSavedNextToTheMarker()
    {
        var text = File.ReadAllText(ClientSource.File("Comp/Game/MultiplayerGameComp.cs"));
        Assert.That(text, Does.Contain("public int incidentRouteCursor;"));
        var marker = text.IndexOf("Scribe_Values.Look(ref incidentQueueClocks,", StringComparison.Ordinal);
        var cursor = text.IndexOf("Scribe_Values.Look(ref incidentRouteCursor, \"incidentRouteCursor\", 0);",
            StringComparison.Ordinal);
        Assert.That(cursor, Is.GreaterThan(marker).And.GreaterThan(-1));
    }

    // ---- The harbinger transpiler on the game's IL ----

    // GameComponent_Anomaly.TrySpawnHarbingerTrees in the game's Assembly-CSharp 1.6.4871 (ilspycmd -il, RVA 0x5e5d48,
    // code size 58): one Find.AnyPlayerHomeMap read at IL_0006, stored into the parms' target. The tests cannot load the
    // game's IL, so this is a transcription: it pins the transpiler against the 1.6.4871 IL. A game update that moves
    // or adds a read is caught at run time by the transpiler's error, which the run's verdict reports. The stand-in's Storyteller and TickManager are fields where the game has getters (IL_0018, IL_0027, IL_002c); those
    // instructions do not take part in the match.
    [Test]
    public void TheHarbingerTranspiler_OnTheGamesIl_ReplacesTheOneHomeMapRead()
    {
        var g = Fresh();
        Type T(string name) => g.Asm.GetType(name)!;
        var find = T("Verse.Find");
        var parms = T("RimWorld.IncidentParms");
        var queue = T("RimWorld.IncidentQueue");
        var def = T("RimWorld.IncidentDef");

        var read = new CodeInstruction(OpCodes.Call, find.GetProperty("AnyPlayerHomeMap")!.GetGetMethod());
        var input = new List<CodeInstruction>
        {
            new(OpCodes.Newobj, parms.GetConstructor(Type.EmptyTypes)),                                 // IL_0000
            new(OpCodes.Dup),                                                                            // IL_0005
            read,                                                                                        // IL_0006
            new(OpCodes.Stfld, parms.GetField("target")),                                               // IL_000b
            new(OpCodes.Dup),                                                                            // IL_0010
            new(OpCodes.Ldc_I4_1),                                                                       // IL_0011
            new(OpCodes.Stfld, parms.GetField("forced")),                                               // IL_0012
            new(OpCodes.Stloc_0),                                                                        // IL_0017
            new(OpCodes.Ldsfld, find.GetField("Storyteller")),                                          // IL_0018
            new(OpCodes.Ldfld, T("RimWorld.Storyteller").GetField("incidentQueue")),                    // IL_001d
            new(OpCodes.Ldsfld, T("RimWorld.IncidentDefOf").GetField("HarbingerTreeSpawn")),           // IL_0022
            new(OpCodes.Ldsfld, find.GetField("TickManager")),                                          // IL_0027
            new(OpCodes.Ldfld, T("Verse.TickManager").GetField("TicksGame")),                           // IL_002c
            new(OpCodes.Ldloc_0),                                                                        // IL_0031
            new(OpCodes.Ldc_I4_0),                                                                       // IL_0032
            new(OpCodes.Callvirt, queue.GetMethod("Add", [def, typeof(int), parms, typeof(int)])),      // IL_0033
            new(OpCodes.Pop),                                                                            // IL_0038
            new(OpCodes.Ret),                                                                            // IL_0039
        };
        var before = input.Select(i => (i.opcode, i.operand)).ToList();

        var transpiler = T("Multiplayer.Client.AsyncTime.HarbingerTreeColony")
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList()])!).ToList();

        Assert.That(output, Has.Count.EqualTo(input.Count));
        Assert.That(output[2], Is.SameAs(read), "the read is replaced in place, so its labels stay");
        Assert.That(output[2].opcode, Is.EqualTo(OpCodes.Call));
        var pick = (MethodInfo)output[2].operand;
        Assert.That(pick.Name, Is.EqualTo("Pick"));
        Assert.That(pick.DeclaringType!.Name, Is.EqualTo("HarbingerTreeColony"));
        Assert.That(pick.GetParameters(), Is.Empty, "the stack stays as the game's");
        Assert.That(pick.ReturnType, Is.EqualTo(T("Verse.Map")));
        for (var i = 0; i < output.Count; i++)
            if (i != 2)
                Assert.That((output[i].opcode, output[i].operand), Is.EqualTo(before[i]), $"instruction {i}");
        Assert.That(g.Errors(), Is.Empty);
    }

    // ---- The harbinger transpiler on IL it does not expect ----

    [Test]
    public void TheHarbingerTranspiler_LeavesUnknownIl_AndLogsOneError()
    {
        var g = Fresh();
        var input = new List<CodeInstruction> { new(OpCodes.Ldnull), new(OpCodes.Pop), new(OpCodes.Ret) };

        var transpiler = g.Asm.GetType("Multiplayer.Client.AsyncTime.HarbingerTreeColony")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input])!).ToList();

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Ldnull, OpCodes.Pop, OpCodes.Ret }));
        Assert.That(g.Errors(), Has.Count.EqualTo(1));
        Assert.That(g.Errors()[0], Does.Contain("HarbingerTreeColony").And.Contain("found 0"));
    }

    // ---- The transpiler on the game's IL ----

    // The loop frame of IncidentQueue.IncidentQueueTick in the game's Assembly-CSharp 1.6.4871 (ilspycmd -il): the count
    // step at IL_0006-000d, the read at IL_0013-001f, one body branch to the step at IL_0038, the step at IL_00e1-00e4
    // and the condition at IL_00e5-00e7. The body's other instructions do not take part in the match.
    [Test]
    public void TheTranspiler_OnTheGamesIl_SkipsToTheIndexStep()
    {
        var g = Fresh();
        var queue = g.Asm.GetType("RimWorld.IncidentQueue")!;
        var entryType = g.Asm.GetType("RimWorld.QueuedIncident")!;
        var listType = typeof(List<>).MakeGenericType(entryType);
        var field = queue.GetField("queuedIncidents", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var labels = new DynamicMethod("Labels", null, null).GetILGenerator();
        var step = labels.DefineLabel();
        var body = labels.DefineLabel();
        var cond = labels.DefineLabel();

        var read = new CodeInstruction(OpCodes.Callvirt, listType.GetProperty("Item")!.GetGetMethod());
        var store = new CodeInstruction(OpCodes.Stloc_1);
        var stepLoad = new CodeInstruction(OpCodes.Ldloc_0) { labels = { step } };
        var input = new List<CodeInstruction>
        {
            new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, field),
            new(OpCodes.Callvirt, listType.GetProperty("Count")!.GetGetMethod()),
            new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Stloc_0), new(OpCodes.Br, cond),
            new(OpCodes.Ldarg_0) { labels = { body } }, new(OpCodes.Ldfld, field), new(OpCodes.Ldloc_0), read, store,
            new(OpCodes.Ldloc_1), new(OpCodes.Callvirt, entryType.GetProperty("FireTick")!.GetGetMethod()),
            new(OpCodes.Ldc_I4_0), new(OpCodes.Bgt, step),
            stepLoad, new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Stloc_0),
            new(OpCodes.Ldloc_0) { labels = { cond } }, new(OpCodes.Ldc_I4_0), new(OpCodes.Bge, body),
            new(OpCodes.Ret),
        };

        var transpiler = g.Asm.GetType("Multiplayer.Client.AsyncTime.IncidentQueueOwnMapTick")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList(), null])!).ToList();

        var at = output.IndexOf(read);
        Assert.That(output, Has.Count.EqualTo(input.Count + 3));
        Assert.That(output[at + 1].opcode, Is.EqualTo(OpCodes.Dup));
        Assert.That(output[at + 2], Is.SameAs(store));
        Assert.That(output[at + 3].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(((MethodInfo)output[at + 3].operand).Name, Is.EqualTo("Skips"));
        Assert.That(output[at + 4].opcode, Is.EqualTo(OpCodes.Brtrue));
        Assert.That(output[at + 4].operand, Is.EqualTo(step), "a skipped entry goes to num--");
        Assert.That(output.Where(i => i.labels.Contains(step)).Single(), Is.SameAs(stepLoad));
        Assert.That(g.Errors(), Is.Empty);
    }

    // IncidentQueueOwnMapTick.Transpiler: when no instruction branches to the index step it has no label, and the
    // transpiler defines one from the generator
    [Test]
    public void TheTranspiler_GivesTheIndexStepALabel_WhenItHasNone()
    {
        var g = Fresh();
        var queue = g.Asm.GetType("RimWorld.IncidentQueue")!;
        var entryType = g.Asm.GetType("RimWorld.QueuedIncident")!;
        var listType = typeof(List<>).MakeGenericType(entryType);
        var field = queue.GetField("queuedIncidents", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var labels = new DynamicMethod("Labels", null, null).GetILGenerator();
        var body = labels.DefineLabel();
        var cond = labels.DefineLabel();

        var read = new CodeInstruction(OpCodes.Callvirt, listType.GetProperty("Item")!.GetGetMethod());
        var store = new CodeInstruction(OpCodes.Stloc_1);
        var stepLoad = new CodeInstruction(OpCodes.Ldloc_0);
        var input = new List<CodeInstruction>
        {
            new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, field),
            new(OpCodes.Callvirt, listType.GetProperty("Count")!.GetGetMethod()),
            new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Stloc_0), new(OpCodes.Br, cond),
            new(OpCodes.Ldarg_0) { labels = { body } }, new(OpCodes.Ldfld, field), new(OpCodes.Ldloc_0), read, store,
            stepLoad, new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Stloc_0),
            new(OpCodes.Ldloc_0) { labels = { cond } }, new(OpCodes.Ldc_I4_0), new(OpCodes.Bge, body),
            new(OpCodes.Ret),
        };

        var transpiler = g.Asm.GetType("Multiplayer.Client.AsyncTime.IncidentQueueOwnMapTick")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList(), labels])!).ToList();

        var at = output.IndexOf(read);
        Assert.That(output, Has.Count.EqualTo(input.Count + 3));
        Assert.That(output[at + 4].opcode, Is.EqualTo(OpCodes.Brtrue));
        Assert.That(output[at + 4].operand, Is.TypeOf<Label>());
        Assert.That(stepLoad.labels, Has.Count.EqualTo(1));
        Assert.That(output[at + 4].operand, Is.EqualTo(stepLoad.labels[0]), "the skip goes to the new label");
        Assert.That(g.Errors(), Is.Empty);
    }

    // ---- The transpiler on IL it does not expect ----

    [Test]
    public void TheTranspiler_LeavesUnknownIl_AndLogsOneError()
    {
        var g = Fresh();
        var input = new List<CodeInstruction> { new(OpCodes.Ldc_I4_0), new(OpCodes.Pop), new(OpCodes.Ret) };

        var transpiler = g.Asm.GetType("Multiplayer.Client.AsyncTime.IncidentQueueOwnMapTick")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input, null])!).ToList();

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Ldc_I4_0, OpCodes.Pop, OpCodes.Ret }));
        Assert.That(g.Errors(), Has.Count.EqualTo(1));
        Assert.That(g.Errors()[0], Does.Contain("IncidentQueueOwnMapTick").And.Contain("found 0"));
    }

    // The read's index load can change in a game update. A load that is not a local (here an argument) must take the
    // same path as any other unknown IL: one error and the method unchanged, with no exception from the patch.
    [Test]
    public void TheTranspiler_LeavesAnIndexThatIsNotALocal_AndLogsOneError()
    {
        var g = Fresh();
        var queue = g.Asm.GetType("RimWorld.IncidentQueue")!;
        var entryType = g.Asm.GetType("RimWorld.QueuedIncident")!;
        var listType = typeof(List<>).MakeGenericType(entryType);
        var field = queue.GetField("queuedIncidents", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var input = new List<CodeInstruction>
        {
            new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, field), new(OpCodes.Ldarg_1),
            new(OpCodes.Callvirt, listType.GetProperty("Item")!.GetGetMethod()), new(OpCodes.Stloc_1),
            new(OpCodes.Ldarg_1), new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Starg_S, (byte)1),
            new(OpCodes.Ldarg_1), new(OpCodes.Ldc_I4_1), new(OpCodes.Sub), new(OpCodes.Stloc_0), new(OpCodes.Ret),
        };

        var transpiler = g.Asm.GetType("Multiplayer.Client.AsyncTime.IncidentQueueOwnMapTick")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList(), null])!).ToList();

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(input.Select(i => i.opcode)));
        Assert.That(g.Errors(), Has.Count.EqualTo(1));
        Assert.That(g.Errors()[0], Does.Contain("IncidentQueueOwnMapTick"));
    }

    // ---- Driving the compiled code ----

    private static Assembly? compiled;

    // Compiled and patched once; Harmony patches the stand-in's methods for the whole run
    private static Assembly Asm
    {
        get
        {
            if (compiled != null) return compiled;
            var asm = Compile();
            new Harmony("tests.queued-incident-turn").PatchAll(asm);
            return compiled = asm;
        }
    }

    private static Probe Fresh()
    {
        var probe = new Probe(Asm);
        probe.Call("Reset");
        return probe;
    }

    private sealed class Probe(Assembly asm)
    {
        public Assembly Asm => asm;

        public object? Call(string method, params object?[] args) =>
            asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

        public object NewMap(int id, int clock) => Call("NewMap", id, clock)!;
        public object World() => Call("NewWorld")!;
        public object Caravan() => Call("NewCaravan")!;
        public void SetClock(object map, int clock) => Call("SetClock", map, clock);
        public void Put(string name, object? target, int fireTick, int retry = 0, bool tried = false) =>
            Call("Put", 1, name, target, fireTick, retry, tried);
        public void PutIn(int faction, string name, object? target, int fireTick) =>
            Call("Put", faction, name, target, fireTick, 0, false);
        public void AddInWorld(string name, object target, int worldClock, int fireTick) =>
            Call("AddInWorld", name, target, worldClock, fireTick);
        public void AddInMap(string name, object target, object map, int fireTick) =>
            Call("AddInMap", name, target, map, fireTick);
        public object NewMapWithoutComp(int id) => Call("NewMapWithoutComp", id)!;
        public void AddInWorldInsideMap(string name, object target, object open, int fireTick) =>
            Call("AddInWorldInsideMap", name, target, open, fireTick);
        public void Install(int faction) => Call("Install", faction);
        public void InstallStranger() => Call("InstallStranger");
        public void PutInInstalled(string name, object target, int fireTick) => Call("PutInInstalled", name, target, fireTick);
        public List<string> InstalledNames() => (List<string>)Call("InstalledNames")!;
        public List<string> TickMap(object map) => (List<string>)Call("TickMap", map)!;
        public List<string> TickWorld(int clock) => (List<string>)Call("TickWorld", clock)!;
        public List<string> Names() => NamesIn(1);
        public List<string> NamesIn(int faction) => (List<string>)Call("Names", faction)!;
        public List<int> FireTicks() => (List<int>)Call("FireTicks")!;
        public List<int> FireTicksIn(int faction) => (List<int>)Call("FireTicksIn", faction)!;
        public void Load(int marker, int worldClock) => Call("Load", marker, worldClock);
        public int Marker() => (int)Call("Marker")!;
        public void PutRetry(int faction, string name, object target, int fireTick, int retry, bool tried) =>
            Call("Put", faction, name, target, fireTick, retry, tried);
        public void FireResult(bool result) => Call("FireResult", result);
        public void RemoveMap(object map) => Call("RemoveMap", map);
        public void RemoveClient() => Call("RemoveClient");
        public List<string> Errors() => (List<string>)Call("Errors")!;
        public void PutWithoutParms(int faction, string name) => Call("PutWithoutParms", faction, name);

        // Factions 1, 2 and 4 are real players, 3 the spectator; the order is the order the probe makes them in
        public void Reset(params int[] order) => Call("ResetInOrder", order.Length == 0 ? new[] { 1, 2, 3, 4 } : order);
        public void SetOwner(object map, int faction) => Call("SetOwner", map, faction);
        public void Hold(object map) => Call("Hold", map);
        public void Release(object map) => Call("Release", map);
        public void SetMultifaction(bool on) => Call("SetMultifaction", on);
        public void AddInWorldTo(int faction, string name, object target, int worldClock, int fireTick) =>
            Call("AddInWorldTo", faction, name, target, worldClock, fireTick);
        public void SpawnHarbinger(int worldClock) => Call("SpawnHarbinger", worldClock);
        public List<string> TickMapIn(int faction, object map) => (List<string>)Call("TickMapIn", faction, map)!;
        public List<string> TakeAll(string name) => (List<string>)Call("TakeAll", name)!;
        public object MapById(int id) => Call("MapById", id)!;
        public int Cursor() => (int)Call("Cursor")!;
        public string QueueTexts() => (string)Call("QueueTexts")!;
        public object Snapshot() => Call("Snapshot")!;
        public void Restore(object snapshot) => Call("Restore", snapshot);
        public List<string> Warnings() => (List<string>)Call("Warnings")!;
        public List<string> Messages() => (List<string>)Call("Messages")!;
        public List<string> Fired() => (List<string>)Call("Fired")!;
    }

    // Optimized like the game's assembly, so the transpiler sees the same loop shape (a get_Item, a stloc and the
    // index step ldloc, ldc.i4.1, sub, stloc as in the game's IL of IncidentQueueTick).
    private static Assembly Compile()
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new[] { File.ReadAllText(ClientSource.File(PatchFile)), StandIns }
            .Select(text => CSharpSyntaxTree.ParseText(text, parse));

        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[]
            {
                "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll",
                "netstandard.dll", "mscorlib.dll", "System.dll", "System.Reflection.Emit.ILGeneration.dll",
                "System.Reflection.Primitives.dll",
            }
            .Select(f => Path.Combine(frameworkDir, f)).Where(File.Exists)
            .Append(typeof(Harmony).Assembly.Location)
            .Append(typeof(QueuedIncidentTurn).Assembly.Location)
            .Select(p => MetadataReference.CreateFromFile(p));

        var compilation = CSharpCompilation.Create("QueuedIncidentTurnUnderTest", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString());
        Assert.That(emit.Success, Is.True, string.Join("\n", errors));

        return Assembly.Load(image.ToArray());
    }

    // IncidentQueue.IncidentQueueTick, both Adds and Notify_MapRemoved are the game's (decompile 1.6.4871
    // RimWorld/IncidentQueue.cs:45-57, :59-90, :92-95), and so is GameComponent_Anomaly.TrySpawnHarbingerTrees
    // (RimWorld/GameComponent_Anomaly.cs:659-667). The rest are the members IncidentQueueTurn.cs reads.
    private const string StandIns =
        """
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;

        namespace Verse
        {
            public class Map : RimWorld.IIncidentTarget { public int uniqueID; }
            public class TickManager { public int TicksGame; }

            // Game.LoadGame's body does not matter here; the patch is a postfix
            public class Game { public void LoadGame() { } }

            public static class Find
            {
                public static TickManager TickManager = new TickManager();
                public static RimWorld.Storyteller Storyteller;
                public static List<Map> Maps = new List<Map>();

                // Under the spectator every colony map is a player home (Map_IsPlayerHome_Spectator_Patch), and the
                // game's AnyPlayerHomeMap is the first one in Find.Maps; the probe's maps are all colonies for it
                public static Map AnyPlayerHomeMap => Maps.Count > 0 ? Maps[0] : null;
            }

            public static class Rand
            {
                public static int RangeSeeded(int min, int max, int seed) => min + (int)((uint)seed % (uint)(max - min));
            }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) => errors.Add(text);
                public static List<string> warnings = new List<string>();
                public static void Warning(string text) => warnings.Add(text);
                public static List<string> messages = new List<string>();
                public static void Message(string text) => messages.Add(text);
            }
        }

        namespace RimWorld
        {
            public interface IIncidentTarget { }
            public class IncidentDef { public string defName; }
            public static class IncidentDefOf
            {
                public static IncidentDef HarbingerTreeSpawn = new IncidentDef { defName = "HarbingerTreeSpawn" };
            }

            public class IncidentParms { public IIncidentTarget target; public bool forced; }

            public class FiringIncident
            {
                public IncidentDef def;
                public IncidentParms parms;

                public FiringIncident() { }

                public FiringIncident(IncidentDef def, object source, IncidentParms parms = null)
                {
                    this.def = def;
                    this.parms = parms;
                }
            }

            public class Faction { public int loadID; }

            public class QueuedIncident
            {
                public FiringIncident firingInc;
                public int fireTick = -1;
                public int retryDurationTicks;
                public bool triedToFire;

                public QueuedIncident() { }

                public QueuedIncident(FiringIncident firingInc, int fireTick, int retryDurationTicks = 0)
                {
                    this.firingInc = firingInc;
                    this.fireTick = fireTick;
                    this.retryDurationTicks = retryDurationTicks;
                }

                public int FireTick => fireTick;
                public FiringIncident FiringIncident => firingInc;
                public int RetryDurationTicks => retryDurationTicks;
                public bool TriedToFire => triedToFire;
                public void Notify_TriedToFire() { triedToFire = true; }
            }

            public class Storyteller
            {
                public IncidentQueue incidentQueue = new IncidentQueue();
                public static List<string> fired = new List<string>();
                public static bool result = true;

                public bool TryFire(FiringIncident fi, bool queued = false)
                {
                    fired.Add(fi.def.defName + "@" + Verse.Find.TickManager.TicksGame);
                    return result;
                }
            }

            public class IncidentQueue
            {
                // Public as in the publicized assembly the client compiles against
                public List<QueuedIncident> queuedIncidents = new List<QueuedIncident>();

                public List<QueuedIncident> Entries => queuedIncidents;

                public bool Add(QueuedIncident qi)
                {
                    queuedIncidents.Add(qi);
                    queuedIncidents.Sort((QueuedIncident a, QueuedIncident b) => a.FireTick.CompareTo(b.FireTick));
                    return true;
                }

                public bool Add(IncidentDef def, int fireTick, IncidentParms parms = null, int retryDurationTicks = 0)
                {
                    QueuedIncident qi = new QueuedIncident(new FiringIncident(def, null, parms), fireTick, retryDurationTicks);
                    Add(qi);
                    return true;
                }

                public void IncidentQueueTick()
                {
                    for (int num = queuedIncidents.Count - 1; num >= 0; num--)
                    {
                        QueuedIncident queuedIncident = queuedIncidents[num];
                        if (!queuedIncident.TriedToFire)
                        {
                            if (queuedIncident.FireTick <= Verse.Find.TickManager.TicksGame)
                            {
                                bool flag = Verse.Find.Storyteller.TryFire(queuedIncident.FiringIncident, queued: true);
                                queuedIncident.Notify_TriedToFire();
                                if (flag || queuedIncident.RetryDurationTicks == 0)
                                {
                                    queuedIncidents.Remove(queuedIncident);
                                }
                            }
                        }
                        else if (queuedIncident.FireTick + queuedIncident.RetryDurationTicks <= Verse.Find.TickManager.TicksGame)
                        {
                            queuedIncidents.Remove(queuedIncident);
                        }
                        else if (Verse.Find.TickManager.TicksGame % 833 == Verse.Rand.RangeSeeded(0, 833, queuedIncident.FireTick))
                        {
                            bool flag2 = Verse.Find.Storyteller.TryFire(queuedIncident.FiringIncident, queued: true);
                            queuedIncident.Notify_TriedToFire();
                            if (flag2)
                            {
                                queuedIncidents.Remove(queuedIncident);
                            }
                        }
                    }
                }

                public void Notify_MapRemoved(Verse.Map map)
                {
                    queuedIncidents.RemoveAll((QueuedIncident x) => x.FiringIncident.parms.target == map);
                }
            }

            public class GameComponent_Anomaly
            {
                // Not inlined into the probe, so the patched body runs
                [MethodImpl(MethodImplOptions.NoInlining)]
                public void TrySpawnHarbingerTrees()
                {
                    IncidentParms parms = new IncidentParms
                    {
                        target = Verse.Find.AnyPlayerHomeMap,
                        forced = true
                    };
                    Verse.Find.Storyteller.incidentQueue.Add(IncidentDefOf.HarbingerTreeSpawn, Verse.Find.TickManager.TicksGame, parms);
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static MultiplayerGame game;
            }

            public class MultiplayerGame
            {
                public MultiplayerWorldComp worldComp = new MultiplayerWorldComp();
                public Comp.MultiplayerGameComp gameComp = new Comp.MultiplayerGameComp();
                public AsyncTime.AsyncWorldTimeComp asyncWorldTimeComp = new AsyncTime.AsyncWorldTimeComp();
            }

            public class MultiplayerWorldComp
            {
                public SortedDictionary<int, FactionWorldData> factionData = new SortedDictionary<int, FactionWorldData>();
                public RimWorld.Faction spectatorFaction;
            }

            public class FactionWorldData { public int factionId; public RimWorld.Storyteller storyteller; }

            public class AsyncTimeComp
            {
                public static Verse.Map tickingMap;
                public Verse.Map map;
                public int mapTicks;
            }

            public static class Extensions
            {
                public static List<AsyncTimeComp> comps = new List<AsyncTimeComp>();

                public static AsyncTimeComp AsyncTime(this Verse.Map map)
                {
                    foreach (var comp in comps)
                        if (comp.map == map) return comp;
                    return null;
                }
            }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp
            {
                public bool multifaction;
                public const int IncidentQueueClocksNow = 2;
                public int incidentQueueClocks = IncidentQueueClocksNow;
                public int incidentRouteCursor;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            // The probe sets each map's owner. A map of the probe is a colony of its owner and of no one else.
            public static class MapRouting
            {
                public static Dictionary<Verse.Map, RimWorld.Faction> owners = new Dictionary<Verse.Map, RimWorld.Faction>();

                public static RimWorld.Faction OwnerOf(Verse.Map map) =>
                    map != null && owners.TryGetValue(map, out var owner) ? owner : null;

                public static bool IsHomeOf(Verse.Map map, RimWorld.Faction faction) =>
                    map != null && faction != null && OwnerOf(map) == faction;
            }

            // The real players in the order the probe made them. The game's AllReal sorts by loadID; the picker must
            // not rely on any order.
            public static class PlayerFactions
            {
                public static List<RimWorld.Faction> real = new List<RimWorld.Faction>();
                public static IEnumerable<RimWorld.Faction> AllReal() => real;
            }

            public static class HeldMaps
            {
                public static HashSet<int> held = new HashSet<int>();
                public static bool IsHeld(Verse.Map map) => map != null && held.Contains(map.uniqueID);
            }
        }

        namespace Multiplayer.Client.AsyncTime
        {
            public class AsyncWorldTimeComp { public static bool tickingWorld; public int worldTicks; }
        }

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.AsyncTime;
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using Verse;

            public class World : IIncidentTarget { }
            public class Caravan : IIncidentTarget { }

            // A join point: the maps, the owners, the holds, every queue's entries, the marker and the cursor, as
            // plain values a fresh game is rebuilt from
            public class Snap
            {
                public List<int[]> maps = new List<int[]>();
                public List<int[]> owners = new List<int[]>();
                public List<int> held = new List<int>();
                public List<object[]> entries = new List<object[]>();
                public int marker, cursor, worldTicks;
                public bool multifaction;
            }

            public static class Game
            {
                private static readonly Dictionary<int, Faction> factions = new Dictionary<int, Faction>();
                private static readonly Dictionary<string, IncidentDef> defs = new Dictionary<string, IncidentDef>();

                private static MultiplayerGame G => global::Multiplayer.Client.Multiplayer.game;

                public static void Reset() => ResetInOrder(new[] { 1, 2, 3, 4 });

                // Factions 1, 2 and 4 are real players and 3 the spectator, made in the given order; faction 1 is
                // installed (Find.Storyteller). Multifaction is on.
                public static void ResetInOrder(int[] order)
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame();
                    G.gameComp.multifaction = true;
                    factions.Clear();
                    PlayerFactions.real.Clear();
                    foreach (var id in order)
                    {
                        var faction = new Faction { loadID = id };
                        factions[id] = faction;
                        G.worldComp.factionData[id] = new FactionWorldData { factionId = id, storyteller = new Storyteller() };
                        if (id != 3) PlayerFactions.real.Add(faction);
                    }
                    G.worldComp.spectatorFaction = factions[3];
                    Find.Storyteller = G.worldComp.factionData[1].storyteller;
                    Find.TickManager.TicksGame = 0;
                    AsyncTimeComp.tickingMap = null;
                    AsyncWorldTimeComp.tickingWorld = false;
                    Extensions.comps.Clear();
                    Find.Maps.Clear();
                    MapRouting.owners.Clear();
                    HeldMaps.held.Clear();
                    Storyteller.fired.Clear();
                    Storyteller.result = true;
                    Log.errors.Clear();
                    Log.warnings.Clear();
                    Log.messages.Clear();
                }

                private static IncidentQueue Queue(int faction) => G.worldComp.factionData[faction].storyteller.incidentQueue;

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void FireResult(bool result) => Storyteller.result = result;
                public static void SetMultifaction(bool on) => G.gameComp.multifaction = on;
                public static void SetOwner(Map map, int faction) => MapRouting.owners[map] = factions[faction];
                public static void Hold(Map map) => HeldMaps.held.Add(map.uniqueID);
                public static void Release(Map map) => HeldMaps.held.Remove(map.uniqueID);
                public static int Cursor() => G.gameComp.incidentRouteCursor;

                public static Map NewMap(int id, int clock)
                {
                    var map = new Map { uniqueID = id };
                    Extensions.comps.Add(new AsyncTimeComp { map = map, mapTicks = clock });
                    Find.Maps.Add(map);
                    return map;
                }

                // A map that is in Find.Maps without an async time comp, as one in generation is
                public static Map NewMapWithoutComp(int id)
                {
                    var map = new Map { uniqueID = id };
                    Find.Maps.Add(map);
                    return map;
                }

                public static Map MapById(int id)
                {
                    foreach (var map in Find.Maps)
                        if (map.uniqueID == id) return map;
                    return null;
                }

                public static void SetClock(Map map, int clock) => map.AsyncTime().mapTicks = clock;
                public static World NewWorld() => new World();
                public static Caravan NewCaravan() => new Caravan();

                private static IncidentDef Def(string name)
                {
                    if (name == IncidentDefOf.HarbingerTreeSpawn.defName) return IncidentDefOf.HarbingerTreeSpawn;
                    if (!defs.TryGetValue(name, out var def))
                        defs[name] = def = new IncidentDef { defName = name };
                    return def;
                }

                private static QueuedIncident Entry(string name, IIncidentTarget target, int fireTick) =>
                    new QueuedIncident
                    {
                        firingInc = new FiringIncident { def = Def(name), parms = new IncidentParms { target = target } },
                        fireTick = fireTick,
                    };

                // Straight into the list, past Add: the entry as a save holds it
                public static void Put(int faction, string name, IIncidentTarget target, int fireTick, int retry, bool tried)
                {
                    var entry = Entry(name, target, fireTick);
                    entry.retryDurationTicks = retry;
                    entry.triedToFire = tried;
                    var list = Queue(faction).Entries;
                    list.Add(entry);
                    list.Sort((a, b) => a.FireTick.CompareTo(b.FireTick));
                }

                public static void AddInWorld(string name, IIncidentTarget target, int worldClock, int fireTick)
                {
                    AsyncWorldTimeComp.tickingWorld = true;
                    Find.TickManager.TicksGame = worldClock;
                    try { Find.Storyteller.incidentQueue.Add(Entry(name, target, fireTick)); }
                    finally { AsyncWorldTimeComp.tickingWorld = false; }
                }

                // An Add in the world's tick to one faction's queue: the spectator's, as GameComponent_Anomaly's
                public static void AddInWorldTo(int faction, string name, IIncidentTarget target, int worldClock, int fireTick)
                {
                    AsyncWorldTimeComp.tickingWorld = true;
                    Find.TickManager.TicksGame = worldClock;
                    try { Queue(faction).Add(Entry(name, target, fireTick)); }
                    finally { AsyncWorldTimeComp.tickingWorld = false; }
                }

                // GameComponent_Anomaly's harbinger check in the world's tick, which runs under the spectator
                public static void SpawnHarbinger(int worldClock)
                {
                    var installed = Find.Storyteller;
                    AsyncWorldTimeComp.tickingWorld = true;
                    Find.TickManager.TicksGame = worldClock;
                    Find.Storyteller = G.worldComp.factionData[3].storyteller;
                    try { new GameComponent_Anomaly().TrySpawnHarbingerTrees(); }
                    finally
                    {
                        Find.Storyteller = installed;
                        AsyncWorldTimeComp.tickingWorld = false;
                    }
                }

                // A world-tick Add made while a map's context is also open, as a quest bracket opens one inside the
                // world's tick: both flags are set and TicksGame is the open map's clock
                public static void AddInWorldInsideMap(string name, IIncidentTarget target, Map open, int fireTick)
                {
                    AsyncWorldTimeComp.tickingWorld = true;
                    AsyncTimeComp.tickingMap = open;
                    Find.TickManager.TicksGame = open.AsyncTime().mapTicks;
                    try { Find.Storyteller.incidentQueue.Add(Entry(name, target, fireTick)); }
                    finally { AsyncTimeComp.tickingMap = null; AsyncWorldTimeComp.tickingWorld = false; }
                }

                // The installed storyteller (Find.Storyteller) at the time a map goes: a faction's own, or one that no
                // faction holds
                public static void Install(int faction) => Find.Storyteller = G.worldComp.factionData[faction].storyteller;
                public static void InstallStranger() => Find.Storyteller = new Storyteller();

                public static void PutInInstalled(string name, IIncidentTarget target, int fireTick)
                {
                    var list = Find.Storyteller.incidentQueue.Entries;
                    list.Add(Entry(name, target, fireTick));
                    list.Sort((a, b) => a.FireTick.CompareTo(b.FireTick));
                }

                public static List<string> InstalledNames()
                {
                    var names = new List<string>();
                    foreach (var entry in Find.Storyteller.incidentQueue.Entries) names.Add(entry.FiringIncident.def.defName);
                    return names;
                }

                public static void AddInMap(string name, IIncidentTarget target, Map ticking, int fireTick)
                {
                    AsyncTimeComp.tickingMap = ticking;
                    Find.TickManager.TicksGame = ticking.AsyncTime().mapTicks;
                    try { Find.Storyteller.incidentQueue.Add(Entry(name, target, fireTick)); }
                    finally { AsyncTimeComp.tickingMap = null; }
                }

                public static List<string> TickMap(Map map)
                {
                    Storyteller.fired.Clear();
                    AsyncTimeComp.tickingMap = map;
                    Find.TickManager.TicksGame = map.AsyncTime().mapTicks;
                    try { Find.Storyteller.incidentQueue.IncidentQueueTick(); }
                    finally { AsyncTimeComp.tickingMap = null; }
                    return new List<string>(Storyteller.fired);
                }

                // One faction's queue in the map's tick (FactionRepeater ticks every faction's storyteller there)
                public static List<string> TickMapIn(int faction, Map map)
                {
                    Storyteller.fired.Clear();
                    AsyncTimeComp.tickingMap = map;
                    Find.TickManager.TicksGame = map.AsyncTime().mapTicks;
                    try { Queue(faction).IncidentQueueTick(); }
                    finally { AsyncTimeComp.tickingMap = null; }
                    return new List<string>(Storyteller.fired);
                }

                public static List<string> TickWorld(int clock)
                {
                    Storyteller.fired.Clear();
                    AsyncWorldTimeComp.tickingWorld = true;
                    Find.TickManager.TicksGame = clock;
                    try { Find.Storyteller.incidentQueue.IncidentQueueTick(); }
                    finally { AsyncWorldTimeComp.tickingWorld = false; }
                    return new List<string>(Storyteller.fired);
                }

                // As MapDeiniter does: the installed storyteller's queue is told, then the map's time comp goes
                public static void RemoveMap(Map map)
                {
                    Find.Storyteller.incidentQueue.Notify_MapRemoved(map);
                    Extensions.comps.RemoveAll(c => c.map == map);
                    Find.Maps.Remove(map);
                }

                // A load: the saved marker and world clock as Scribe left them, then Game.LoadGame and its postfix
                public static void Load(int marker, int worldClock)
                {
                    G.gameComp.incidentQueueClocks = marker;
                    G.asyncWorldTimeComp.worldTicks = worldClock;
                    new Verse.Game().LoadGame();
                }

                public static int Marker() => G.gameComp.incidentQueueClocks;

                public static List<int> FireTicksIn(int faction)
                {
                    var ticks = new List<int>();
                    foreach (var entry in Queue(faction).Entries) ticks.Add(entry.FireTick);
                    return ticks;
                }

                // Add(def, fireTick) allows parms = null (decompile IncidentQueue.cs:52-57)
                public static void PutWithoutParms(int faction, string name)
                {
                    var entry = new QueuedIncident { firingInc = new FiringIncident { def = Def(name) }, fireTick = 100 };
                    Queue(faction).Entries.Add(entry);
                }

                public static List<string> Names(int faction)
                {
                    var names = new List<string>();
                    foreach (var entry in Queue(faction).Entries) names.Add(entry.FiringIncident.def.defName);
                    return names;
                }

                public static List<int> FireTicks()
                {
                    var ticks = new List<int>();
                    foreach (var entry in Find.Storyteller.incidentQueue.Entries) ticks.Add(entry.FireTick);
                    return ticks;
                }

                private static string TargetText(IIncidentTarget target) =>
                    target is Map map ? map.uniqueID.ToString() : target is World ? "world" : target is Caravan ? "caravan" : "none";

                // Takes every entry of the def out of every queue, as a fire would, and says where each was: faction@target
                public static List<string> TakeAll(string name)
                {
                    var found = new List<string>();
                    foreach (var pair in G.worldComp.factionData)
                        pair.Value.storyteller.incidentQueue.Entries.RemoveAll(e =>
                        {
                            if (e.FiringIncident.def.defName != name) return false;
                            found.Add(pair.Key + "@" + TargetText(e.FiringIncident.parms?.target));
                            return true;
                        });
                    return found;
                }

                // Every faction's queue as name@target@fireTick[@tried], in faction id order
                public static string QueueTexts()
                {
                    var parts = new List<string>();
                    foreach (var pair in G.worldComp.factionData)
                    {
                        var entries = new List<string>();
                        foreach (var e in pair.Value.storyteller.incidentQueue.Entries)
                            entries.Add(e.FiringIncident.def.defName + "@" + TargetText(e.FiringIncident.parms?.target) + "@" +
                                        e.FireTick + (e.TriedToFire ? "@tried" : ""));
                        parts.Add(pair.Key + ":" + string.Join(",", entries));
                    }
                    return string.Join(" | ", parts) + " | cursor " + G.gameComp.incidentRouteCursor +
                           " | marker " + G.gameComp.incidentQueueClocks;
                }

                public static Snap Snapshot()
                {
                    var snap = new Snap
                    {
                        marker = G.gameComp.incidentQueueClocks,
                        cursor = G.gameComp.incidentRouteCursor,
                        worldTicks = G.asyncWorldTimeComp.worldTicks,
                        multifaction = G.gameComp.multifaction,
                    };
                    foreach (var map in Find.Maps)
                    {
                        snap.maps.Add(new[] { map.uniqueID, map.AsyncTime().mapTicks });
                        if (MapRouting.OwnerOf(map) is { } owner) snap.owners.Add(new[] { map.uniqueID, owner.loadID });
                    }
                    snap.held.AddRange(HeldMaps.held);
                    foreach (var pair in G.worldComp.factionData)
                        foreach (var e in pair.Value.storyteller.incidentQueue.Entries)
                            snap.entries.Add(new object[]
                            {
                                pair.Key, e.FiringIncident.def.defName, e.FiringIncident.parms == null ? null :
                                    TargetText(e.FiringIncident.parms.target), e.FireTick, e.RetryDurationTicks, e.TriedToFire,
                            });
                    return snap;
                }

                // Into a game after Reset, as a join point's load fills it; the list order is the saved order
                public static void Restore(Snap snap)
                {
                    foreach (var m in snap.maps) NewMap(m[0], m[1]);
                    foreach (var o in snap.owners) SetOwner(MapById(o[0]), o[1]);
                    foreach (var id in snap.held) HeldMaps.held.Add(id);
                    foreach (var e in snap.entries)
                    {
                        var target = (string)e[2];
                        var entry = new QueuedIncident
                        {
                            firingInc = new FiringIncident { def = Def((string)e[1]) },
                            fireTick = (int)e[3],
                            retryDurationTicks = (int)e[4],
                            triedToFire = (bool)e[5],
                        };
                        if (target != null)
                            entry.firingInc.parms = new IncidentParms
                            {
                                target = target == "world" ? new World() : target == "caravan" ? new Caravan() :
                                    target == "none" ? null : (IIncidentTarget)MapById(int.Parse(target)),
                            };
                        Queue((int)e[0]).Entries.Add(entry);
                    }
                    G.gameComp.incidentQueueClocks = snap.marker;
                    G.gameComp.incidentRouteCursor = snap.cursor;
                    G.gameComp.multifaction = snap.multifaction;
                    G.asyncWorldTimeComp.worldTicks = snap.worldTicks;
                }

                public static List<string> Errors() => new List<string>(Log.errors);
                public static List<string> Warnings() => new List<string>(Log.warnings);
                public static List<string> Messages() => new List<string>(Log.messages);
                public static List<string> Fired() => new List<string>(Storyteller.fired);
            }
        }
        """;
}
