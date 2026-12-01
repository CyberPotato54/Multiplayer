namespace Multiplayer.Server.Social;

public enum KnockVerdict : byte { Ok, PairRecent, TargetBusy, SenderMany }

/// <summary>
/// The limits of /knock: one knock per friend per 30 minutes from one player, six knocks an hour from one player, and four
/// an hour to one friend from all players together (so many accounts cannot ping one person). The clock is the whole seconds
/// of the social service. The tables are bounded: when full, an entry that ran out goes first, else the oldest.
/// </summary>
public sealed class KnockLimiter
{
    public const int PerPairSeconds = 30 * 60, PerSenderSeconds = 60 * 60, PerSenderCount = 6, PerTargetSeconds = 60 * 60,
        PerTargetCount = 4, MaxTracked = 512;

    private readonly Dictionary<(string From, string To), long> pairs = new();
    private readonly Dictionary<string, List<long>> senders = new();
    private readonly Dictionary<string, List<long>> targets = new();

    public int TrackedPairs => pairs.Count;

    public KnockVerdict Check(string from, string to, long now)
    {
        if (pairs.TryGetValue((from, to), out var before) && now - before < PerPairSeconds) return KnockVerdict.PairRecent;
        if (Count(targets, to, now, PerTargetSeconds) >= PerTargetCount) return KnockVerdict.TargetBusy;
        if (Count(senders, from, now, PerSenderSeconds) >= PerSenderCount) return KnockVerdict.SenderMany;
        return KnockVerdict.Ok;
    }

    /// <summary>Counts a knock that was sent.</summary>
    public void Record(string from, string to, long now)
    {
        Add(senders, from, now);
        Add(targets, to, now);
        if (!pairs.ContainsKey((from, to)) && pairs.Count >= MaxTracked)
        {
            foreach (var old in pairs.Where(p => now - p.Value >= PerPairSeconds).Select(p => p.Key).ToList()) pairs.Remove(old);
            if (pairs.Count >= MaxTracked) pairs.Remove(pairs.MinBy(p => p.Value).Key);
        }

        pairs[(from, to)] = now;
    }

    private static int Count(Dictionary<string, List<long>> table, string key, long now, int window)
    {
        if (!table.TryGetValue(key, out var times)) return 0;
        times.RemoveAll(t => now - t >= window);
        return times.Count;
    }

    private static void Add(Dictionary<string, List<long>> table, string key, long now)
    {
        if (!table.TryGetValue(key, out var times))
        {
            if (table.Count >= MaxTracked)
            {
                foreach (var gone in table.Where(p => p.Value.Count == 0 || now - p.Value[^1] >= PerSenderSeconds).Select(p => p.Key).ToList())
                    table.Remove(gone);
                if (table.Count >= MaxTracked) table.Remove(table.MinBy(p => p.Value.Count == 0 ? 0 : p.Value[^1]).Key);
            }

            table[key] = times = [];
        }

        times.Add(now);
    }
}
