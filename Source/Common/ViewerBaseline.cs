using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The per-map viewer counts (AsyncTimeComp.CurrentPlayerCount, which sets VTR, the tick interval of a map's things) are
/// moved only by PlayerCount commands and are in no save. The server holds who looks at what (ServerPlayer.currentMapId).
/// It is the one source: it rewrites the "previous map" of every PlayerCount to its own record (a client's idea of the
/// previous map is interface state), and a join point's command log starts with one baseline command per viewer, so a
/// joiner counts what the clients that executed the join point carry across their own reload.
/// </summary>
public static class ViewerBaseline
{
    /// <summary>The id the client uses for a player who looks at the world map (the planet) instead of a map.</summary>
    public const int WorldMapId = -2;

    /// <summary>No view: the player has not reported one, or looks at no map.</summary>
    public const int NoMapId = -1;

    /// <summary>The ids a count is kept for: a map, or the world.</summary>
    public static bool IsViewable(int mapId) => mapId >= 0 || mapId == WorldMapId;

    /// <summary>
    /// Whether executing a world command adds an entry to the sync window (the commandRandomStates of the opinion). A
    /// PlayerCount command does not: the server sends the baseline only to a joiner, which replays it through the same
    /// ExecuteCmd, while a client that executed the join point carries its counts across its own reload and replays
    /// nothing. An entry per baseline command would give the joiner's first window after the join point entries that the
    /// other clients' window does not hold. The command draws no random numbers and writes nothing a sync opinion reads
    /// (the counts only set VTR, which later ticks read identically on every client), so it has nothing to add.
    /// </summary>
    public static bool RecordsCommandRandomState(CommandType type) => type != CommandType.PlayerCount;

    /// <summary>A reported id made safe to store: anything that is neither a map nor the world means no view.</summary>
    public static int Sanitize(int mapId) => IsViewable(mapId) ? mapId : NoMapId;

    /// <summary>The data of the PlayerCount the server relays for a report: from its own record to the reported id.</summary>
    public static byte[] Transition(int recorded, int reported) => ByteWriter.GetBytes(recorded, reported);

    /// <summary>
    /// One PlayerCount payload (from no map to the player's map) for every player with a view, in player id order.
    /// The same player ids give the same list, so a joiner and the log agree.
    /// </summary>
    public static List<byte[]> Payloads(IEnumerable<(int PlayerId, int MapId)> viewers) =>
        viewers.Where(v => IsViewable(v.MapId)).OrderBy(v => v.PlayerId).Select(v => Transition(NoMapId, v.MapId)).ToList();

    /// <summary>
    /// The PlayerCount payloads that bring every count of a stored command log back to 0: for each id (a map, or the
    /// world) that is still counted after the stored PlayerCount commands, one move to no map per counted viewer. A
    /// server that loads its log has no player connected, so a viewer that the log still holds (the server stopped
    /// without its leave commands, or the process was killed) is gone. The stored commands stay as they were: a client
    /// that replays the log must replay the history that was played.
    ///
    /// The count is replayed as a client applies the commands (AsyncWorldTimeComp.ApplyPlayerCount): a move out of an id
    /// lowers it, but not below 0, and a move into an id raises it. A client that does not hold a map counts nothing on
    /// it, so its count is never above the server's, and a closing command that finds it at 0 changes nothing (the
    /// decrement is clamped). A command that cannot be read is skipped. Ids are in ascending order, so the same log
    /// gives the same list.
    /// </summary>
    public static List<byte[]> ClosingPayloads(IEnumerable<byte[]> storedCmds)
    {
        var counts = new SortedDictionary<int, int>();
        foreach (var raw in storedCmds)
        {
            int previous, next;
            try
            {
                var cmd = ScheduledCommand.Deserialize(new ByteReader(raw));
                if (cmd.type != CommandType.PlayerCount) continue;
                var reader = new ByteReader(cmd.data);
                previous = reader.ReadInt32();
                next = reader.ReadInt32();
            }
            catch (Exception) { continue; }

            if (IsViewable(previous))
                counts[previous] = Math.Max(0, (counts.TryGetValue(previous, out var held) ? held : 0) - 1);
            if (IsViewable(next))
                counts[next] = (counts.TryGetValue(next, out var current) ? current : 0) + 1;
        }

        var closing = new List<byte[]>();
        foreach (var (id, count) in counts)
            for (var i = 0; i < count; i++)
                closing.Add(Transition(id, NoMapId));
        return closing;
    }
}
