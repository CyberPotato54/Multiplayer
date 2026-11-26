using Multiplayer.Common;

namespace Tests;

// How a client fills its command queues from the commands it holds (GameDataSnapshot.MapCmds). The held lists and the
// queues are modelled here the way the client keeps them: MultiplayerSession.ScheduleCommand numbers every command it
// receives in arrival order, appends it to the held list of its map id and, once the game is playing, also to the world
// queue (consistentCommandOrder); TickPatch.RunCmds runs every queue in order and executes each command on the
// tickable of its map id, so a command that sits in two queues runs twice.
[TestFixture]
public class CommandQueuesTest
{
    private const int World = ScheduledCommand.Global;

    private static ScheduledCommand Cmd(int mapId, int ticks, CommandType type = CommandType.MapTimeSpeed,
        long order = ScheduledCommand.NoOrder) =>
        new(type, ticks, ScheduledCommand.NoFaction, mapId, 1, [(byte)ticks]) { order = order };

    // ---- A194: a loaded client runs a Timer value's commands in the live order ----

    // VL14's d5: map 0's command, then map 1's, then a world command, all on Timer 100. A live client queues them in
    // arrival order in its world queue. The server stamps each with its send position, and Server_WorldData carries
    // them in one list per tickable id. The loading client must run them in the live order.
    [Test]
    public void LoadedQueues_RunATimersCommandsInArrivalOrderAcrossTickables()
    {
        var m0 = Cmd(0, 100, order: 0);
        var m1 = Cmd(1, 100, order: 1);
        var w = Cmd(World, 100, CommandType.Sync, order: 2);

        var live = ClientCommandModel.RunOrder(new Queue<ScheduledCommand>([m0, m1, w]),
            new Queue<ScheduledCommand>(), new Queue<ScheduledCommand>());

        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [w], [0] = [m0], [1] = [m1] };
        CommandQueues.NumberInSendOrder(held, 0);
        var loaded = ClientCommandModel.LoadedRunOrder(held, [0, 1], 100);

        Assert.That(live, Is.EqualTo(new[] { m0, m1, w }));
        Assert.That(loaded, Is.EqualTo(live));
    }

    // Commands that arrive while the world loads come after the whole log, in arrival order, also when they carry a
    // Timer value of the log.
    [Test]
    public void ArrivalsDuringTheLoad_RunAfterTheLoadedLog_InArrivalOrder()
    {
        var logged = Cmd(1, 100, order: 7);
        var loggedWorld = Cmd(World, 100, CommandType.Sync, order: 9);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [loggedWorld], [1] = [logged] };
        var next = CommandQueues.NumberInSendOrder(held, 40);
        Assert.That(next, Is.EqualTo(42));

        var arrived0 = Cmd(0, 100);
        var arrived1 = Cmd(World, 100, CommandType.Sync);
        foreach (var cmd in new[] { arrived0, arrived1 })
        {
            cmd.order = next++; // MultiplayerSession.ScheduleCommand
            held.GetOrAddNew(cmd.mapId).Add(cmd);
        }

        Assert.That(ClientCommandModel.LoadedRunOrder(held, [0, 1], 100),
            Is.EqualTo(new[] { logged, loggedWorld, arrived0, arrived1 }));
    }

    // ---- The end of a load (Loader.PostLoad) ----

    [Test]
    public void AfterLoad_PutsEveryHeldCommandInTheWorldQueueOnce_InSendOrder()
    {
        var held = new Dictionary<int, List<ScheduledCommand>>
        {
            [World] = [Cmd(World, 1, CommandType.Sync, 0), Cmd(World, 3, CommandType.PauseAll, 5)],
            [0] = [Cmd(0, 1, order: 1), Cmd(0, 2, order: 3), Cmd(0, 2, order: 4)],
            [4] = [Cmd(4, 2, order: 2)],
        };

        var queue = CommandQueues.AfterLoad(held, 0);

        Assert.That(queue.Select(c => c.order), Is.EqualTo(new long[] { 0, 1, 2, 3, 4, 5 }));
        foreach (var cmd in held.Values.SelectMany(l => l))
            Assert.That(queue.Count(c => ReferenceEquals(c, cmd)), Is.EqualTo(1), $"held command {cmd}");
    }

    // A map that the save lacks (one that a logged command creates later) has its commands in the world queue, as on
    // a live client; the world queue runs them on the map once it exists.
    [Test]
    public void AfterLoad_TakesTheCommandsOfAMapThatIsNotLoaded()
    {
        var create = Cmd(World, 30, CommandType.Sync, 0);
        var later = Cmd(9, 40, order: 1);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [create], [0] = [], [9] = [later] };

        Assert.That(CommandQueues.AfterLoad(held, 0), Is.EqualTo(new[] { create, later }));
    }

    // The save contains what a command stamped before its timer did, and such a command at the head of the world queue
    // would stop it for good.
    [Test]
    public void AfterLoad_LeavesOutCommandsStampedBeforeTheLoadedTimer()
    {
        var past = Cmd(7, 499, order: 0);
        var atTimer = Cmd(World, 500, CommandType.Sync, 1);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [atTimer], [7] = [past] };

        Assert.That(CommandQueues.AfterLoad(held, 500), Is.EqualTo(new[] { atTimer }));
    }

    // After a join point the held world list is the world queue's copy, which holds map commands too. A command object
    // in two lists runs once.
    [Test]
    public void AfterLoad_TakesACommandObjectInTwoListsOnce()
    {
        var mapCmd = Cmd(0, 10, order: 0);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [mapCmd], [0] = [mapCmd] };

        Assert.That(CommandQueues.AfterLoad(held, 0), Is.EqualTo(new[] { mapCmd }));
    }

    // ---- Logs without send positions (protocol 5702 command files, older replays) ----

    // Merged by tick; within a tick the world's list, then the maps' lists from the highest id down, each in its
    // stored order. A client of the released build ran the maps in reverse load order, so this is its order when the
    // maps loaded in ascending id order. Every client of this build computes the same one.
    [Test]
    public void NumberInSendOrder_LegacyLog_MergesByTick_WorldFirst_ThenMapIdsDescending()
    {
        var w100 = Cmd(World, 100, CommandType.Sync);
        var w101 = Cmd(World, 101, CommandType.Sync);
        var m0a = Cmd(0, 100);
        var m0b = Cmd(0, 101);
        var m1a = Cmd(1, 100);
        var m1b = Cmd(1, 100, CommandType.Designator);
        var m3 = Cmd(3, 99);
        var held = new Dictionary<int, List<ScheduledCommand>>
        {
            [0] = [m0a, m0b], [World] = [w100, w101], [3] = [m3], [1] = [m1a, m1b],
        };

        Assert.That(CommandQueues.NumberInSendOrder(held, 10), Is.EqualTo(17));

        var expected = new[] { m3, w100, m1a, m1b, m0a, w101, m0b };
        Assert.That(CommandQueues.InSendOrder(held), Is.EqualTo(expected));
        Assert.That(expected.Select(c => c.order), Is.EqualTo(new long[] { 10, 11, 12, 13, 14, 15, 16 }));
    }

    // A server that took this build over the released one's files holds both: the legacy commands were all sent first,
    // and the server resumes at or after their newest tick, so on a shared tick they come first.
    [Test]
    public void NumberInSendOrder_LegacyCommandsComeBeforeTheOnesWithASendPosition()
    {
        var legacy = Cmd(1, 200);
        var newSameTick = Cmd(World, 200, CommandType.Sync, 0);
        var newLate = Cmd(1, 201, order: 1);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [newSameTick], [1] = [legacy, newLate] };

        CommandQueues.NumberInSendOrder(held, 0);

        Assert.That(CommandQueues.InSendOrder(held), Is.EqualTo(new[] { legacy, newSameTick, newLate }));
    }

    // C's M4 (A195, A204). A world command that removes map 1 and a command for map 1 share Timer 100, and the map's
    // command was sent first: the live clients ran it and then removed the map.
    // - With send positions a loaded client runs the pair in that order, and the map's command finds its map.
    // - A log of the released build (protocol 5702) holds no order across its lists. The world's list comes first, so
    //   the removal runs first and the map's command meets no tickable: TickPatch.RunCmds logs "Tickable of 1 not
    //   found" and skips it. A client of the released build ran the world's queue first as well and then never came
    //   to the queue of the removed map, so it skipped the same command without a line. Both builds leave the same
    //   state behind; this build adds the line.
    // The released build's files hold nothing that tells the two orders apart, so the merge order stays as it is. This
    // build's server makes no command without a send position
    // (CommandOrderTest.EveryStoredCommand_CarriesASendPosition_AcrossAJoinPointAndARestart). With send positions the
    // line still appears where the live clients logged it too: a map's command sent after the removal.
    [Test]
    public void MapRemovalOnASharedTimer_RunsAfterTheMapsCommand_OnlyWithSendPositions()
    {
        var mapCmd = Cmd(1, 100, order: 0);
        var removal = Cmd(World, 100, CommandType.Sync, 1);
        var stamped = new Dictionary<int, List<ScheduledCommand>> { [World] = [removal], [1] = [mapCmd] };
        CommandQueues.NumberInSendOrder(stamped, 0);
        var run = ClientCommandModel.LoadedRunOrder(stamped, [0, 1], 100);

        Assert.That(run, Is.EqualTo(new[] { mapCmd, removal }));
        Assert.That(ClientCommandModel.MeetNoTickable(run, removal, 1), Is.Empty);

        var legacyMapCmd = Cmd(1, 100);
        var legacyRemoval = Cmd(World, 100, CommandType.Sync);
        var legacy = new Dictionary<int, List<ScheduledCommand>> { [World] = [legacyRemoval], [1] = [legacyMapCmd] };
        CommandQueues.NumberInSendOrder(legacy, 0);
        var legacyRun = ClientCommandModel.LoadedRunOrder(legacy, [0, 1], 100);

        Assert.That(legacyRun, Is.EqualTo(new[] { legacyRemoval, legacyMapCmd }));
        Assert.That(ClientCommandModel.MeetNoTickable(legacyRun, legacyRemoval, 1), Is.EqualTo(new[] { legacyMapCmd }));
    }

    // A damaged send position (a later tick numbered before an earlier one) cannot put a later tick at the head of the
    // world queue, which would stop it: the queue stays in tick order.
    [Test]
    public void InSendOrder_KeepsTickOrder_WhenAnOrderIsDamaged()
    {
        var late = Cmd(0, 200, order: 1);
        var early = Cmd(1, 100, order: 5);
        var held = new Dictionary<int, List<ScheduledCommand>> { [0] = [late], [1] = [early] };

        Assert.That(CommandQueues.AfterLoad(held, 0), Is.EqualTo(new[] { early, late }));
    }

    // The stored form carries the send position; a frame without one reads as NoOrder.
    [Test]
    public void Serialize_KeepsTheSendPosition_AndALegacyFrameReadsAsNoOrder()
    {
        var cmd = Cmd(3, 77, order: 123456789012);
        var back = ScheduledCommand.Deserialize(new ByteReader(ScheduledCommand.Serialize(cmd)));
        Assert.That(back.order, Is.EqualTo(123456789012));
        Assert.That((back.type, back.ticks, back.mapId, back.data), Is.EqualTo((cmd.type, cmd.ticks, cmd.mapId, cmd.data)));

        var legacy = Cmd(3, 77);
        var legacyBytes = ScheduledCommand.Serialize(legacy);
        Assert.That(ScheduledCommand.Deserialize(new ByteReader(legacyBytes)).order, Is.EqualTo(ScheduledCommand.NoOrder));
        Assert.That(legacyBytes.Length, Is.EqualTo(ScheduledCommand.Serialize(cmd).Length - sizeof(long)));
    }

    // ---- R3: a command for a map created after the save runs twice on a client that runs behind ----

    // Runs the world queue and then each map queue the way TickPatch.RunCmds does and returns how often each command
    // executed: every command runs on the tickable of its map id, whichever queue it came from.
    private static Dictionary<ScheduledCommand, int> RunAll(Queue<ScheduledCommand> world,
        params Queue<ScheduledCommand>[] maps)
    {
        var runs = new Dictionary<ScheduledCommand, int>(ReferenceEqualityComparer.Instance);
        foreach (var queue in maps.Prepend(world))
            while (queue.Count > 0)
            {
                var cmd = queue.Dequeue();
                runs[cmd] = runs.GetValueOrDefault(cmd) + 1;
            }
        return runs;
    }

    // A client that catches up after a join replays a logged command that creates map 7. Before the replay gets there,
    // the map's owner keeps commanding it: each live command goes to the held list of map 7 and to the world queue.
    // When the replay creates the map, its queue must leave the live ones to the world queue, so every command runs
    // once.
    [Test]
    public void ForNewMap_LeavesOutTheLiveCommandsTheWorldQueueHolds_SoEachRunsOnce()
    {
        var stored1 = Cmd(7, 100);
        var stored2 = Cmd(7, 150);
        var live1 = Cmd(7, 900);
        var live2 = Cmd(7, 905, CommandType.Designator);
        var held = new Dictionary<int, List<ScheduledCommand>> { [7] = [stored1, stored2] };
        var world = new Queue<ScheduledCommand>([Cmd(World, 80, CommandType.Sync)]);
        foreach (var live in new[] { live1, live2 })
        {
            held[7].Add(live); // MultiplayerSession.ScheduleCommand
            world.Enqueue(live);
        }

        var mapQueue = CommandQueues.ForNewMap(held[7], world);
        var runs = RunAll(new Queue<ScheduledCommand>(world), new Queue<ScheduledCommand>(mapQueue));

        foreach (var cmd in new[] { stored1, stored2, live1, live2 })
            Assert.That(runs.GetValueOrDefault(cmd), Is.EqualTo(1), $"runs of {cmd}");
        Assert.That(mapQueue, Is.EqualTo(new[] { stored1, stored2 }));
    }

    // After a load the world queue holds every held command still to run (AfterLoad), so a map created later takes
    // none of them into its own queue.
    [Test]
    public void ForNewMap_AfterALoad_TakesNoneOfTheHeldCommandsStillToRun()
    {
        var create = Cmd(World, 510, CommandType.Sync, 0);
        var stored = Cmd(7, 520, order: 1);
        var live = Cmd(7, 900, order: 2);
        var held = new Dictionary<int, List<ScheduledCommand>> { [World] = [create], [7] = [stored, live] };
        var world = new Queue<ScheduledCommand>(CommandQueues.AfterLoad(held, 500));
        world.Dequeue(); // the command that creates map 7 runs

        Assert.That(CommandQueues.ForNewMap(held[7], world), Is.Empty);
    }

    // The world queue holds command objects; equal fields are no match. A stored command and a live one can carry the
    // same type, tick, map and data.
    [Test]
    public void ForNewMap_MatchesTheWorldQueueByReference()
    {
        var stored = Cmd(7, 300);
        var live = Cmd(7, 300);
        var mapQueue = CommandQueues.ForNewMap([stored, live], [live]);

        Assert.That(mapQueue, Has.Count.EqualTo(1));
        Assert.That(mapQueue[0], Is.SameAs(stored));
    }

    // An up-to-date client holds no command for a map before the map exists, so for it the queue is the held list.
    [Test]
    public void ForNewMap_IsTheHeldListWhenTheWorldQueueHoldsNoneOfIt()
    {
        var held = new List<ScheduledCommand> { Cmd(3, 1), Cmd(3, 2), Cmd(3, 2) };

        Assert.That(CommandQueues.ForNewMap(held, [Cmd(World, 2), Cmd(4, 2)]), Is.EqualTo(held));
        Assert.That(CommandQueues.ForNewMap(held, []), Is.EqualTo(held));
        Assert.That(CommandQueues.ForNewMap(null, []), Is.Empty);
    }

    // ---- R18: the reload of a join point that a client replays from the log ----

    // A joiner after an aborted join point replays its CreateJoinPoint at tick 500 and reloads there. Map 7 does not
    // exist yet: a logged command at 510 creates it, and the log holds commands for it at 520 and 530. The join
    // point's reload makes the held commands from the queues (SaveLoad.CreateGameDataSnapshot); they sit in the world
    // queue, so the new held commands keep them, and a load of them runs them in send order.
    [Test]
    public void JoinPointReplay_KeepsTheStoredCommandsOfAMapThatIsCreatedLater()
    {
        var joinPoint = Cmd(World, 500, CommandType.CreateJoinPoint, 0);
        var map0 = Cmd(0, 505, order: 1);
        var create = Cmd(World, 510, CommandType.Sync, 2);
        var stored1 = Cmd(7, 520, order: 3);
        var stored2 = Cmd(7, 530, CommandType.Designator, 4);
        var held = new Dictionary<int, List<ScheduledCommand>>
        {
            [World] = [joinPoint, create], [0] = [map0], [7] = [stored1, stored2],
        };

        var world = new Queue<ScheduledCommand>(CommandQueues.AfterLoad(held, 400));
        Assert.That(world.Dequeue(), Is.SameAs(joinPoint)); // RunCmds yields to the join point's reload

        // SaveLoad.CreateGameDataSnapshot: the world queue's copy and the (empty) queue of map 0, the map in the save.
        var after = new Dictionary<int, List<ScheduledCommand>> { [World] = [..world], [0] = [] };

        Assert.That(CommandQueues.AfterLoad(after, 500), Is.EqualTo(new[] { map0, create, stored1, stored2 }));
    }
}
