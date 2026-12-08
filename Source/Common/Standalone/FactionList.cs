using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The tail of a join point upload: the id of every faction of the world, with one flag (is it a player faction), and
/// the world's faction id counter. The server cannot read the world's factions without parsing the save, so the issuing
/// client sends this short list with it. Layout, after the session data: byte version (1), int nextFactionId, int
/// count (at most MaxFactions), then count times { int factionId, byte flags } with flags bit 0 = IsPlayer.
/// </summary>
public sealed record FactionList(int NextId, IReadOnlyDictionary<int, bool> IsPlayerById)
{
    public const byte Version = 1;
    public const int MaxFactions = 4096;

    private const int EntryBytes = 5;

    /// <summary>
    /// Null when there is no tail, or the tail is unusable. reason says why, for the one log line, and is null when
    /// there are no bytes left (an older client sends no tail). A counter that cannot be right (CounterReason) makes
    /// the tail unusable too. A duplicate id keeps the first entry.
    /// </summary>
    public static FactionList? TryRead(ByteReader data, out string? reason)
    {
        reason = null;
        if (data.Left <= 0) return null;

        try
        {
            var version = data.ReadByte();
            if (version != Version)
            {
                reason = $"it has version {version}, and this server reads version {Version}";
                return null;
            }

            if (data.Left < 8)
            {
                reason = "it is cut short";
                return null;
            }

            var nextId = data.ReadInt32();
            var count = data.ReadInt32();
            if (count < 0 || count > MaxFactions)
            {
                reason = $"it declares {count} factions, more than {MaxFactions}";
                return null;
            }

            if ((long)count * EntryBytes > data.Left)
            {
                reason = $"it declares {count} factions but holds fewer";
                return null;
            }

            var map = new Dictionary<int, bool>(count);
            for (var i = 0; i < count; i++)
            {
                var id = data.ReadInt32();
                var flags = data.ReadByte();
                if (!map.ContainsKey(id)) map[id] = (flags & 1) != 0;
            }

            var counterReason = CounterReason(nextId, map.Keys);
            if (counterReason != null)
            {
                reason = counterReason;
                return null;
            }

            return new FactionList(nextId, map);
        }
        catch (ReaderException e)
        {
            reason = e.Message;
            return null;
        }
        catch (System.ArgumentException e)
        {
            reason = e.Message;
            return null;
        }
    }

    /// <summary>
    /// Why a counter cannot be right for the ids listed with it, or null. A world's counter is above every id it ever
    /// handed out, and a world holds few ids beyond what is listed, so the counter must be at least 0, above the largest
    /// listed id (when there is one), and at most MaxNewIdGap above it (above 0 for an empty list). This catches a
    /// counter that cannot be right for the list it came with. It does not stop a lying issuer: the counter is checked
    /// against ids the issuer also writes, so a fake id near int.MaxValue with a matching counter passes. A join
    /// point's issuer is trusted for the list as it is for the world; a false list lasts until the next join point or a
    /// restart. Done in long, so ids near int.MaxValue do not wrap.
    /// </summary>
    public static string? CounterReason(int nextId, IEnumerable<int> listedIds)
    {
        if (nextId < 0) return $"its counter {nextId} is negative";

        long largest = 0;
        var any = false;
        long largestListed = long.MinValue;
        foreach (var id in listedIds)
        {
            any = true;
            if (id > largestListed) largestListed = id;
        }

        if (any)
        {
            if (nextId <= largestListed) return $"its counter {nextId} is not above its largest id {largestListed}";
            largest = Math.Max(0, largestListed);
        }

        if (nextId > largest + FactionIdRules.MaxNewIdGap)
            return $"its counter {nextId} is more than {FactionIdRules.MaxNewIdGap} above its largest id {largest}";
        return null;
    }

    /// <summary>Writes the tail. At most MaxFactions entries: player factions come first, so a cut drops NPC factions only.</summary>
    public static void Write(ByteWriter w, int nextId, IReadOnlyList<(int Id, bool IsPlayer)> factions)
    {
        var kept = factions.Where(f => f.IsPlayer).Concat(factions.Where(f => !f.IsPlayer)).Take(MaxFactions).ToList();
        w.WriteByte(Version);
        w.WriteInt32(nextId);
        w.WriteInt32(kept.Count);
        foreach (var (id, isPlayer) in kept)
        {
            w.WriteInt32(id);
            w.WriteByte(isPlayer ? (byte)1 : (byte)0);
        }
    }
}
