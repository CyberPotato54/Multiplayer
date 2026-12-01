using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>One mod of a list: its package id, name and, for a pinned mod, the file paths the pin holds.</summary>
public sealed record DiffMod(string PackageId, string Name, IReadOnlyList<string> Files);

/// <summary>What the scan of the stored world found for one removed mod: its namespace hint and the places.</summary>
public sealed record ModHit(string Hint, int Count, IReadOnlyList<string> Where);

/// <summary>Plain values of a mods diff. Hits is null when the world was not scanned.</summary>
public sealed record ModDiffInput(IReadOnlyList<DiffMod> Pinned, IReadOnlyList<DiffMod> Planned, int DefTypes, string DefsHash,
    int GenerationsUnderPin, int GenerationsTotal, IReadOnlyDictionary<string, ModHit>? Hits, string? ScanProblem = null);

public enum ModVerdict { DoNotShip, CheckFirst, NothingFound }

/// <summary>
/// The mod change preflight: what the planned list adds, removes and reorders against the pinned list, and whether a removed
/// mod's classes are still named in the stored world. The server keeps the def types of the pin with a count and a hash only,
/// never def names, so this reports mod level differences and a namespace hint and says so. Pure.
/// </summary>
public static class ModDiff
{
    public const int MaxLines = 40;

    public static string KeyOf(string packageId) =>
        (PlannedModListFile.Normalize(packageId, out _) ?? packageId.Trim()).ToLowerInvariant();

    /// <summary>The assembly names of a mod: the file name without its extension of every .dll the pin lists.</summary>
    public static IReadOnlyList<string> AssembliesOf(IEnumerable<string> files) =>
        files.Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileNameWithoutExtension(f.Replace('\\', '/').Substring(f.Replace('\\', '/').LastIndexOf('/') + 1)))
            .Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    public static (IReadOnlyList<DiffMod> Added, IReadOnlyList<DiffMod> Removed, bool OrderChanged) Compare(
        IReadOnlyList<DiffMod> pinned, IReadOnlyList<DiffMod> planned)
    {
        var pinnedKeys = pinned.Select(m => KeyOf(m.PackageId)).ToList();
        var plannedKeys = planned.Select(m => KeyOf(m.PackageId)).ToList();
        var added = planned.Where(m => !pinnedKeys.Contains(KeyOf(m.PackageId))).ToList();
        var removed = pinned.Where(m => !plannedKeys.Contains(KeyOf(m.PackageId))).ToList();
        var common = pinnedKeys.Where(plannedKeys.Contains).ToList();
        var commonPlanned = plannedKeys.Where(pinnedKeys.Contains).ToList();
        return (added, removed, !common.SequenceEqual(commonPlanned));
    }

    /// <summary>The namespace hint of a removed mod: each of its assemblies' names.</summary>
    public static IReadOnlyList<string> HintsOf(DiffMod mod) => AssembliesOf(mod.Files);

    public static ModVerdict Verdict(IReadOnlyList<DiffMod> added, IReadOnlyList<DiffMod> removed, bool orderChanged,
        IReadOnlyDictionary<string, ModHit>? hits)
    {
        foreach (var m in removed)
            foreach (var h in HintsOf(m))
                if (hits != null && hits.TryGetValue(h, out var hit) && hit.Count > 0)
                    return ModVerdict.DoNotShip;
        return removed.Count > 0 || added.Count > 0 || orderChanged ? ModVerdict.CheckFirst : ModVerdict.NothingFound;
    }

    /// <summary>
    /// Counts, in each array of the stored world, the Class attributes inside the hints' namespaces. A problem (a cap, an
    /// unreadable array) leaves the hits null and names the reason. Runs on a worker thread; reads only its arguments.
    /// </summary>
    public static (IReadOnlyDictionary<string, ModHit>? Hits, string? Problem) Scan(
        IReadOnlyList<(string Label, byte[] Data)> arrays, IReadOnlyCollection<string> hints, Func<long>? clock = null)
    {
        var counts = hints.ToDictionary(h => h, _ => 0, StringComparer.Ordinal);
        var where = hints.ToDictionary(h => h, _ => new List<string>(), StringComparer.Ordinal);
        if (hints.Count == 0) return (new Dictionary<string, ModHit>(), null);
        clock ??= () => System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;
        var started = clock();
        try
        {
            foreach (var (label, data) in arrays)
            {
                var left = Math.Max(1, WorldAudit.MaxSeconds * 1000L - (clock() - started));
                var found = StoredWorld.ClassNamespaces(data, hints.ToList(),
                    new StoredWorldLimits(StoredWorldLimits.DefaultMaxBytes, 128, left, clock));
                foreach (var (hint, n) in found)
                    if (n > 0)
                    {
                        counts[hint] += n;
                        if (label.Length > 0) where[hint].Add(label);
                    }
            }
        }
        catch (StoredWorldTooLarge e) { return (null, e.Message); }
        catch (StoredWorldUnreadable e) { return (null, e.Message); }
        return (hints.ToDictionary(h => h, h => new ModHit(h, counts[h], where[h]), StringComparer.Ordinal), null);
    }

    public static IReadOnlyList<string> Lines(ModDiffInput i)
    {
        var inv = CultureInfo.InvariantCulture;
        var (added, removed, order) = Compare(i.Pinned, i.Planned);
        var lines = new List<string>
        {
            $"Mods diff: pinned list ({i.Pinned.Count.ToString(inv)} mods) against the planned list ({i.Planned.Count.ToString(inv)} mods).",
            ListLine("Added", added),
            ListLine("Removed", removed),
            $"Order changed: {(order ? "yes" : "no")}.",
        };
        lines.RemoveAll(l => l.Length == 0);

        if (removed.Count > 0)
        {
            lines.Add("Removed mods and the stored world:");
            foreach (var m in removed)
            {
                var name = HistoryText.Clean(m.Name, 40);
                var hints = HintsOf(m);
                if (hints.Count == 0)
                {
                    lines.Add($"  {name}: has no assembly, so the world cannot be checked for it.");
                    continue;
                }
                if (i.Hits == null)
                {
                    lines.Add($"  {name}: the stored world could not be scanned" + (i.ScanProblem != null ? $" ({i.ScanProblem})." : "."));
                    continue;
                }
                var found = hints.Where(h => i.Hits.TryGetValue(h, out var hit) && hit.Count > 0).Select(h => i.Hits[h]).ToList();
                var quoted = string.Join(", ", hints.Select(h => $"\"{HistoryText.Clean(h, 60)}\""));
                if (found.Count == 0)
                {
                    lines.Add($"  {name}: its assembly names the namespace {quoted}. The newest stored world does not use it.");
                    continue;
                }
                var count = found.Sum(h => h.Count);
                var where = found.SelectMany(h => h.Where).Distinct().Take(6).ToList();
                lines.Add($"  {name}: its assembly names the namespace {quoted}. The newest stored world uses it in at least " +
                          $"{count.ToString(inv)} places" + (where.Count > 0 ? ", in " + string.Join(", ", where) : "") + ".");
            }
        }

        lines.Add($"Def types of the pinned reference: {i.DefTypes.ToString(inv)}, hash {i.DefsHash}. The server keeps def types " +
                  "with a count and a hash only, never def names, so the defs of the planned list and def names in the world " +
                  "cannot be compared.");
        lines.Add($"Stored generations written under the pinned reference: {i.GenerationsUnderPin.ToString(inv)} of " +
                  $"{i.GenerationsTotal.ToString(inv)}.");
        lines.Add("Verdict: " + VerdictText(Verdict(added, removed, order, i.Hits)));
        lines.Add("This checks package ids and class names in the stored world. It cannot see def names. " +
                  "Test the new list on a copy first (rwmp trial).");

        if (lines.Count > MaxLines)
        {
            var cut = lines.Count - (MaxLines - 1);
            lines = lines.Take(MaxLines - 1).ToList();
            lines.Add($"... and {cut.ToString(inv)} more");
        }
        return lines;
    }

    public static string VerdictText(ModVerdict v) => v switch
    {
        ModVerdict.DoNotShip => "DO NOT SHIP",
        ModVerdict.CheckFirst => "CHECK FIRST",
        _ => "NOTHING FOUND",
    };

    private static string ListLine(string title, IReadOnlyList<DiffMod> mods)
    {
        if (mods.Count == 0) return "";
        var shown = string.Join(", ", mods.Take(8).Select(m => $"{HistoryText.Clean(m.Name, 40)} ({HistoryText.Clean(m.PackageId, 60)})"));
        var more = mods.Count - 8;
        return $"{title} ({mods.Count.ToString(CultureInfo.InvariantCulture)}): {shown}" +
               (more > 0 ? $" and {more.ToString(CultureInfo.InvariantCulture)} more" : "");
    }
}
