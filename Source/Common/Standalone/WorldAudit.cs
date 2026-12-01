using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Multiplayer.Common;

/// <summary>One map array of the world, with the colony that owns it ("" when no colony does).</summary>
public sealed record AuditMap(int MapId, string Colony, byte[] Data);

/// <summary>
/// Plain copies taken on the server thread: the arrays are replaced, never edited, by a join point, so the worker reads them
/// safely. Clock gives milliseconds; tests replace it.
/// </summary>
public sealed record AuditInput(int Tick, long CapBytes, byte[]? World, byte[]? Session, IReadOnlyList<AuditMap> Maps,
    int TopKinds = 3, Func<long>? Clock = null);

/// <summary>The outcome of one audit. Lines is the report; Top the largest kinds as "Filth 31 %".</summary>
public sealed record AuditResult(bool Ok, string Reason, IReadOnlyList<string> Lines, IReadOnlyList<string> Top, long Bytes,
    int Percent, bool Empty = false);

/// <summary>The world audit: sizes by map and colony (exact, compressed) and the largest kinds (an estimate from the text).</summary>
public static class WorldAudit
{
    public const int MaxLines = 60, MaxMapRows = 20, MaxSeconds = 60;

    public static AuditResult Run(AuditInput input, CancellationToken cancel = default)
    {
        var world = input.World?.LongLength ?? 0;
        var session = input.Session?.LongLength ?? 0;
        var maps = input.Maps.Sum(m => m.Data.LongLength);
        var total = world + session + maps;
        if (total == 0) return new AuditResult(false, WorldAuditTexts.NoWorld, [WorldAuditTexts.NoWorld], [], 0, 0, Empty: true);

        var percent = input.CapBytes <= 0 ? 0 : (int)Math.Min(999, total * 100 / input.CapBytes);
        var lines = new List<string>
        {
            WorldAuditTexts.Headline(input.Tick, Mib(total), percent, input.CapBytes >> 20),
            WorldAuditTexts.Parts(Mib(world), Mib(session), Mib(maps)),
        };

        AddByMap(lines, input, total);
        AddByColony(lines, input, world + session);

        // The shares: one pass over every array, within the time and byte caps. A failure leaves them out.
        var clock = input.Clock ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);
        var started = clock();
        var failure = "";
        var kinds = new Dictionary<string, long>(StringComparer.Ordinal);
        var perMap = new Dictionary<string, Dictionary<int, long>>(StringComparer.Ordinal);
        long chars = 0;
        var unreadable = new List<string>();
        try
        {
            foreach (var m in input.Maps)
            {
                cancel.ThrowIfCancellationRequested();
                IReadOnlyDictionary<string, long> shares;
                try { shares = StoredWorld.KindShares(m.Data, Limits(clock, started)); }
                catch (StoredWorldUnreadable) { unreadable.Add(MapName(m)); continue; }
                foreach (var (kind, n) in shares)
                {
                    kinds[kind] = (kinds.TryGetValue(kind, out var v) ? v : 0) + n;
                    if (!perMap.TryGetValue(kind, out var by)) perMap[kind] = by = new Dictionary<int, long>();
                    by[m.MapId] = n;
                    chars += n;
                }
            }

            if (input.World != null)
            {
                var sections = StoredWorld.SectionShares(input.World, Limits(clock, started), "game");
                if (sections.Count == 0) sections = StoredWorld.SectionShares(input.World, Limits(clock, started));
                foreach (var (name, n) in sections)
                {
                    kinds["World: " + name] = (kinds.TryGetValue("World: " + name, out var v) ? v : 0) + n;
                    chars += n;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (StoredWorldTooLarge e) { failure = e.Message; }
        catch (StoredWorldUnreadable e) { failure = e.Message; }

        var top = new List<string>();
        if (failure.Length > 0 || chars == 0)
        {
            lines.Add(failure.Length > 0 ? WorldAuditTexts.TooLarge(failure) : "No shares could be counted: the arrays hold no readable text.");
        }
        else
        {
            var ranked = kinds.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .Take(Math.Max(1, Math.Min(input.TopKinds, 10))).ToList();
            lines.Add(WorldAuditTexts.KindsHeader);
            var names = input.Maps.ToDictionary(m => m.MapId, m => MapName(m));
            foreach (var (kind, n) in ranked)
            {
                var share = (int)Math.Round(n * 100.0 / chars);
                var approx = total * (n / (double)chars) / (1 << 20);
                var where = perMap.TryGetValue(kind, out var by)
                    ? string.Join(", ", by.OrderByDescending(p => p.Value).Take(2).Select(p =>
                        $"in {names[p.Key]} {WorldAuditTexts.Mib(total * (p.Value / (double)chars) / (1 << 20))}"))
                    : "";
                lines.Add($"  {kind,-12} {share.ToString(CultureInfo.InvariantCulture),3} %   about {WorldAuditTexts.Mib(approx)} MiB" +
                          (where.Length > 0 ? "   " + where : ""));
                top.Add($"{kind} {share.ToString(CultureInfo.InvariantCulture)} %");
            }

            foreach (var name in unreadable.Take(5)) lines.Add($"  {name} cannot be read as XML; its shares are left out.");
            lines.Add("What to do:");
            foreach (var (kind, _) in ranked) lines.Add("  " + WorldAuditTexts.Advice(kind));
            lines.Add(WorldAuditTexts.Estimate);
        }

        if (lines.Count > MaxLines) lines = lines.Take(MaxLines).ToList();
        return failure.Length > 0 ? new AuditResult(false, WorldAuditTexts.TooLarge(failure), lines, top, total, percent)
            : new AuditResult(true, "", lines, top, total, percent);
    }

    private static StoredWorldLimits Limits(Func<long> clock, long started) =>
        new(StoredWorldLimits.DefaultMaxBytes, 128, Math.Max(1, MaxSeconds * 1000L - (clock() - started)), clock);

    private static double Mib(long bytes) => bytes / (double)(1 << 20);

    private static string MapName(AuditMap m)
    {
        var colony = m.Colony.Length == 0 ? WorldAuditTexts.NoOwner : HistoryText.Clean(m.Colony, 60);
        return $"Map {m.MapId.ToString(CultureInfo.InvariantCulture)} {colony}";
    }

    private static void AddByMap(List<string> lines, AuditInput input, long total)
    {
        lines.Add("By map (compressed):");
        var maps = input.Maps.OrderByDescending(m => m.Data.LongLength).ThenBy(m => m.MapId).ToList();
        foreach (var m in maps.Take(MaxMapRows))
        {
            var pct = (int)Math.Round(m.Data.LongLength * 100.0 / total);
            lines.Add($"  {MapName(m)}   {WorldAuditTexts.Mib(Mib(m.Data.LongLength))} MiB  {pct.ToString(CultureInfo.InvariantCulture)} %");
        }
        if (maps.Count > MaxMapRows) lines.Add(WorldAuditTexts.More(maps.Count - MaxMapRows));
    }

    private static void AddByColony(List<string> lines, AuditInput input, long worldAndSession)
    {
        var groups = input.Maps.Where(m => m.Colony.Length > 0).GroupBy(m => m.Colony).ToList();
        if (groups.Count == 0) return;
        lines.Add("By colony (maps plus an even share of the world and session saves):");
        var share = worldAndSession / groups.Count;
        foreach (var g in groups.Select(g => (Name: g.Key, Bytes: g.Sum(m => m.Data.LongLength) + share))
                     .OrderByDescending(g => g.Bytes).ThenBy(g => g.Name, StringComparer.Ordinal).Take(MaxMapRows))
            lines.Add($"  {HistoryText.Clean(g.Name, 60)}   {WorldAuditTexts.Mib(Mib(g.Bytes))} MiB");
    }
}
