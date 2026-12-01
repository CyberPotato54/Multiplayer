using System;
using System.Collections.Generic;
using System.Net;

namespace Multiplayer.Common.Social;

/// <summary>
/// The rate limits of the probe answer: per address a burst of 3 and one more every 2 seconds; over all addresses a
/// burst of 80 and 40 a second. At most 256 addresses are remembered, the one asked longest ago is dropped first, so a
/// flood of forged addresses cannot grow the table and still meets the overall limit. The clock is milliseconds,
/// injected. Not thread safe: the caller is the one thread that polls the network.
/// </summary>
public sealed class StatusProbeLimiter
{
    public const int AddressBurst = 3, AddressRefillMs = 2000, GlobalBurst = 80, GlobalPerSecond = 40, MaxAddresses = 256;

    private sealed class Bucket
    {
        public double Tokens;
        public long LastMs;
    }

    private readonly Func<long> nowMs;
    private readonly Dictionary<IPAddress, Bucket> buckets = new();
    private double globalTokens = GlobalBurst;
    private long globalLastMs;
    private bool started;

    public StatusProbeLimiter(Func<long> nowMs) => this.nowMs = nowMs;

    public int AddressCount => buckets.Count;

    /// <summary>True when the request may be answered. A refusal costs nothing and writes nothing.</summary>
    public bool Allow(IPAddress address)
    {
        var now = nowMs();
        if (!started)
        {
            started = true;
            globalLastMs = now;
        }

        globalTokens = Math.Min(GlobalBurst, globalTokens + (now - globalLastMs) * GlobalPerSecond / 1000.0);
        globalLastMs = now;
        if (globalTokens < 1) return false;

        var key = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (!buckets.TryGetValue(key, out var bucket))
        {
            if (buckets.Count >= MaxAddresses) DropOldest();
            bucket = new Bucket { Tokens = AddressBurst, LastMs = now };
            buckets[key] = bucket;
        }
        else
        {
            bucket.Tokens = Math.Min(AddressBurst, bucket.Tokens + (now - bucket.LastMs) / (double)AddressRefillMs);
            bucket.LastMs = now;
        }

        if (bucket.Tokens < 1) return false;
        bucket.Tokens -= 1;
        globalTokens -= 1;
        return true;
    }

    private void DropOldest()
    {
        IPAddress? oldest = null;
        var oldestMs = long.MaxValue;
        foreach (var pair in buckets)
            if (pair.Value.LastMs < oldestMs)
            {
                oldestMs = pair.Value.LastMs;
                oldest = pair.Key;
            }

        if (oldest != null) buckets.Remove(oldest);
    }
}
