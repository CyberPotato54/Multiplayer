using Multiplayer.Common;

namespace Tests;

// The client's command handling, modelled from the calls it makes into Common. The tests cannot run the client;
// CommandQueuesWiringTest checks that the client still makes these calls.
public static class ClientCommandModel
{
    // What a client holds after Server_WorldData: ServerLoadingState.SendWorldData writes every list of
    // worldData.mapCmds as it is, by map id, and ClientLoadingState.HandleWorldData deserializes every command of it
    // and numbers them in send order.
    public static Dictionary<int, List<ScheduledCommand>> Received(IReadOnlyDictionary<int, List<byte[]>> log)
    {
        var held = log.ToDictionary(kv => kv.Key,
            kv => kv.Value.Select(bytes => ScheduledCommand.Deserialize(new ByteReader(bytes))).ToList());
        CommandQueues.NumberInSendOrder(held, 0);
        return held;
    }

    // The order in which a client that loads these held commands at this timer runs them. Loader.PostLoad puts them
    // in the world queue and empties the maps' queues; TickPatch.RunCmds runs, at each Timer value, the world queue and
    // then the maps from the last Find.Maps index down. The maps load in the given order.
    public static List<ScheduledCommand> LoadedRunOrder(Dictionary<int, List<ScheduledCommand>> held,
        int[] loadedMaps, int timer) =>
        RunOrder(new Queue<ScheduledCommand>(CommandQueues.AfterLoad(held, timer)),
            loadedMaps.Select(_ => new Queue<ScheduledCommand>()).ToArray());

    // TickPatch.RunCmds over every Timer value the queues hold, in ascending order: the world queue, then the map
    // queues from the last Find.Maps index down, each while its head is stamped with the current value. A queue whose
    // head is stamped with an earlier value stays stuck, as on the client.
    public static List<ScheduledCommand> RunOrder(Queue<ScheduledCommand> world,
        params Queue<ScheduledCommand>[] mapsInFindMapsOrder)
    {
        var tickables = new List<Queue<ScheduledCommand>> { world };
        tickables.AddRange(mapsInFindMapsOrder.Reverse());

        var ran = new List<ScheduledCommand>();
        var timers = tickables.SelectMany(q => q).Select(c => c.ticks).Distinct().OrderBy(t => t).ToList();
        foreach (var timer in timers)
        foreach (var queue in tickables)
            while (queue.Count > 0 && queue.Peek().ticks == timer)
                ran.Add(queue.Dequeue());
        return ran;
    }

    // The commands of a run order that meet no tickable. Once the command that removes a map has run, TickPatch.RunCmds
    // finds no tickable for a command of that map: it logs "Tickable of X not found" and skips the command.
    public static List<ScheduledCommand> MeetNoTickable(IEnumerable<ScheduledCommand> runOrder,
        ScheduledCommand removal, int removedMap)
    {
        var missed = new List<ScheduledCommand>();
        var removed = false;
        foreach (var cmd in runOrder)
            if (ReferenceEquals(cmd, removal)) removed = true;
            else if (removed && cmd.mapId == removedMap) missed.Add(cmd);
        return missed;
    }

    // A command's label in the tests: w<data> for the world, m<map>.<data> for a map, the type for one without data.
    public static string Label(ScheduledCommand cmd) =>
        cmd.data.Length == 0 ? cmd.type.ToString()
        : cmd.mapId == ScheduledCommand.Global ? $"w{cmd.data[0]}" : $"m{cmd.mapId}.{cmd.data[0]}";
}
