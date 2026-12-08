using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The server's view of who is sitting a colony now, as the pairs of player id and faction id that the Sitters command
/// carries. The standalone server's sitter service implements it; nothing else does.
/// </summary>
public interface ISitterSnapshot
{
    /// <summary>One pair per player who is in a colony as its sitter: his player id and the colony's faction id.</summary>
    IReadOnlyList<(int PlayerId, int FactionId)> SittingPairs();
}

/// <summary>
/// The payload of <see cref="CommandType.Sitters"/>: an int count, then count pairs of int player id and int faction id,
/// in ascending player id. It is always the whole table, so a client replaces what it has. At most MaxPairs pairs, none
/// with a negative id, no player twice.
/// </summary>
public static class SittersPayload
{
    /// <summary>The table's cap: one grant per colony, 64 grants (SitterTable.MaxGrants).</summary>
    public const int MaxPairs = SitterTable.MaxGrants;

    public static byte[] Write(IEnumerable<(int PlayerId, int FactionId)> pairs)
    {
        var sorted = pairs.OrderBy(p => p.PlayerId).Take(MaxPairs).ToList();
        var writer = new ByteWriter();
        writer.WriteInt32(sorted.Count);
        foreach (var (player, faction) in sorted)
        {
            writer.WriteInt32(player);
            writer.WriteInt32(faction);
        }

        return writer.ToArray();
    }

    /// <summary>The pairs of a payload, or null when it is malformed (the reader leaves its table as it was).</summary>
    public static IReadOnlyList<(int PlayerId, int FactionId)>? TryRead(byte[]? data)
    {
        if (data == null || data.Length < 4) return null;
        var reader = new ByteReader(data);
        var count = reader.ReadInt32();
        if (count < 0 || count > MaxPairs || data.Length != 4 + 8 * count) return null;

        var pairs = new List<(int, int)>(count);
        var seen = new HashSet<int>();
        for (var i = 0; i < count; i++)
        {
            var player = reader.ReadInt32();
            var faction = reader.ReadInt32();
            if (player < 0 || faction < 0 || !seen.Add(player)) return null;
            pairs.Add((player, faction));
        }

        return pairs;
    }
}
