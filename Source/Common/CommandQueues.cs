using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Multiplayer.Common;

/// <summary>
/// How a client fills its command queues from the commands it holds. The held commands are GameDataSnapshot.MapCmds:
/// per tickable id, the commands of the loaded log followed by every command received since. A live client runs every
/// command from the world queue in arrival order, which is the server's send order (MultiplayerSession.ScheduleCommand,
/// TickPatch.RunCmds). A client that loads must run the held commands in that same order, also across tickable ids, so
/// every held command carries its place in it (ScheduledCommand.order). The methods return new lists.
/// </summary>
public static class CommandQueues
{
    /// <summary>
    /// Numbers the held commands first, first + 1, ... in their send order and returns the next free number. A client
    /// calls it on the commands of a log it receives or reads (Server_WorldData, a replay section) before it holds any
    /// other command; MultiplayerSession.ScheduleCommand then numbers each arriving command after them. Commands that
    /// carry a send position (CommandHandler.Send stamps one) keep its order. Commands without one, from a log of the
    /// released build (protocol 5702), come first: they were all sent before the server took this build. They are
    /// merged by tick, and within a tick the world's list comes first and then the maps' lists from the highest id
    /// down, each in its stored order. A client of that build ran a loaded log by tick, then the world, then the maps
    /// in reverse load order, so this is its order when the maps loaded in ascending id order. Every client of this
    /// build computes the same order, which is what keeps them in step. Such a log holds no order across its lists,
    /// so a pair on one tick that was sent map first and world second runs swapped, as it did on a loading client of
    /// that build. If the world command removes that map, TickPatch.RunCmds finds no tickable for the map's command
    /// and logs "Tickable of X not found", where that build skipped the command without a line. CommandHandler.Send
    /// stores no command without a send position, so this ends when the first join point after the upgrade completes.
    /// </summary>
    public static long NumberInSendOrder(IReadOnlyDictionary<int, List<ScheduledCommand>> held, long first)
    {
        var next = first;
        foreach (var cmd in InSendOrder(held))
            cmd.order = next++;
        return next;
    }

    /// <summary>
    /// The world queue at the end of a load (Loader.PostLoad): every held command of every tickable id, each once, in
    /// send order, as the live client's world queue holds them. A command for a map runs on that map when its turn
    /// comes (TickPatch.RunCmds looks the map up), also for a map that a logged command creates after the save. Held
    /// commands stamped before the loaded timer are left out: the save already contains what they did, and one of
    /// them at the head of the queue would stop the queue for good. The maps' own queues stay empty.
    /// </summary>
    public static List<ScheduledCommand> AfterLoad(IReadOnlyDictionary<int, List<ScheduledCommand>> held, int timer) =>
        InSendOrder(held).Where(cmd => cmd.ticks >= timer).ToList();

    /// <summary>
    /// Every held command once, in send order: by tick, then the ones without an order first, merged as
    /// NumberInSendOrder describes, then by ScheduledCommand.order. Ties keep the world's list first, then the maps'
    /// lists from the highest id down, each in its stored order, so the result is the same on every client. The
    /// server stamps commands with a timer that never goes back, so the send order never goes against the ticks and
    /// the tick key changes nothing for a sound log. For a damaged order it keeps the world queue in tick order, which
    /// TickPatch.RunCmds needs: a head stamped with a past Timer value stops the queue.
    /// </summary>
    public static List<ScheduledCommand> InSendOrder(IReadOnlyDictionary<int, List<ScheduledCommand>> held)
    {
        var seen = new HashSet<ScheduledCommand>(ByReference.Instance);
        var all = new List<(ScheduledCommand cmd, int listRank, int index)>();
        var ids = held.Keys.OrderBy(id => id == ScheduledCommand.Global ? 0 : 1).ThenByDescending(id => id).ToList();
        for (var rank = 0; rank < ids.Count; rank++)
        {
            var list = held[ids[rank]];
            for (var i = 0; i < list.Count; i++)
                if (seen.Add(list[i]))
                    all.Add((list[i], rank, i));
        }

        return all
            .OrderBy(e => e.cmd.ticks)
            .ThenBy(e => e.cmd.order >= 0 ? 1 : 0)
            .ThenBy(e => e.cmd.order)
            .ThenBy(e => e.listRank)
            .ThenBy(e => e.index)
            .Select(e => e.cmd)
            .ToList();
    }

    /// <summary>
    /// The queue of a map when it initialises (AsyncTimeComp.FinalizeInit): its held commands in order, without the
    /// command objects that the world queue already holds. A client that runs behind, as one catching up after a join
    /// does, can receive commands for a map before the logged command that creates the map runs there. While the game
    /// is playing such a command goes to the map's held list and to the world queue (consistentCommandOrder), and the
    /// world queue runs it on the map once it exists, so a plain copy would run it a second time. After a load the
    /// world queue holds every held command that is still to run (AfterLoad), so for a map that a command creates
    /// later this holds at most commands that already ran or were stamped before the loaded timer, which never come
    /// to the head of a Timer value's turn.
    /// </summary>
    public static List<ScheduledCommand> ForNewMap(IEnumerable<ScheduledCommand>? held,
        IEnumerable<ScheduledCommand> worldQueue)
    {
        if (held == null) return [];

        var inWorldQueue = new HashSet<ScheduledCommand>(worldQueue, ByReference.Instance);
        return held.Where(cmd => !inWorldQueue.Contains(cmd)).ToList();
    }

    private sealed class ByReference : IEqualityComparer<ScheduledCommand>
    {
        public static readonly ByReference Instance = new();
        public bool Equals(ScheduledCommand? x, ScheduledCommand? y) => ReferenceEquals(x, y);
        public int GetHashCode(ScheduledCommand obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
