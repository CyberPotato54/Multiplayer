using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// One stored generation as retention sees it. Tiers lists the letters present, space separated. Keep holds the names
/// the sidecar history/keeps.toml gives it, space separated, sorted: auto-* names are tier A, owner names count in K.
/// </summary>
public sealed record GenerationInfo(string Id, int Seq, string Kind, DateTime CreatedUtc, int Tick, long Bytes,
    string Issuer, string IssuerState, string ModsHash, string Tiers, string Label = "", string Keep = "");

public sealed record RetentionPlan(bool CanWrite, bool KeepNext, IReadOnlyList<string> DeleteFirst,
    IReadOnlyList<string> DeleteAfter, string Reason);

public static class GenerationRetention
{
    private const string PrerestoreKind = "prerestore";

    private sealed record Member(string Id, int Seq, string Kind, DateTime Utc, long Bytes, string Label, string Keep = "");

    private static List<Member> Members(IReadOnlyList<GenerationInfo> all) =>
        all.Select(g => new Member(g.Id, g.Seq, g.Kind, g.CreatedUtc.ToUniversalTime(), g.Bytes, g.Label, g.Keep)).ToList();

    /// <summary>The tier letters of every member, in the order R H D P K A. A member with no tier maps to "".</summary>
    public static IReadOnlyDictionary<string, string> Tiers(IReadOnlyList<GenerationInfo> all, HistoryOptions s) =>
        TiersOf(Members(all), s);

    private static Dictionary<string, string> TiersOf(List<Member> set, HistoryOptions s)
    {
        var recent = new HashSet<string>(set.OrderByDescending(m => m.Seq).Take(Math.Max(0, s.KeepRecent)).Select(m => m.Id));
        var hourly = FirstOfEach(set, m => m.Utc.Date.AddHours(m.Utc.Hour), s.KeepHourly);
        var daily = FirstOfEach(set, m => m.Utc.Date, s.KeepDaily);
        var restore = new HashSet<string>(set.Where(m => m.Kind == PrerestoreKind).OrderByDescending(m => m.Seq)
            .Take(HistoryLimits.RestorePointsKept).Select(m => m.Id));
        var labelled = new HashSet<string>(set.Where(m => m.Label.Length > 0 || OwnerKeep(m)).OrderByDescending(m => m.Seq)
            .Take(HistoryLimits.LabelledKept).Select(m => m.Id));

        var result = new Dictionary<string, string>();
        foreach (var m in set)
        {
            var letters = new List<string>(6);
            if (recent.Contains(m.Id)) letters.Add("R");
            if (hourly.Contains(m.Id)) letters.Add("H");
            if (daily.Contains(m.Id)) letters.Add("D");
            if (restore.Contains(m.Id)) letters.Add("P");
            if (labelled.Contains(m.Id)) letters.Add("K");
            if (AutoKeep(m)) letters.Add("A");
            result[m.Id] = string.Join(" ", letters);
        }
        return result;
    }

    private static IEnumerable<string> KeepNames(Member m) =>
        m.Keep.Length == 0 ? Enumerable.Empty<string>() : m.Keep.Split(' ');

    private static bool AutoKeep(Member m) => KeepNames(m).Any(CheckpointLabel.IsAuto);

    private static bool OwnerKeep(Member m) => KeepNames(m).Any(k => !CheckpointLabel.IsAuto(k));

    private static HashSet<string> FirstOfEach(List<Member> set, Func<Member, DateTime> bucket, int keep)
    {
        var ids = new HashSet<string>();
        if (keep <= 0) return ids;
        foreach (var group in set.GroupBy(bucket).OrderByDescending(g => g.Key).Take(keep))
            ids.Add(group.OrderBy(m => m.Seq).First().Id);
        return ids;
    }

    public static RetentionPlan Plan(IReadOnlyList<GenerationInfo> all, long? nextBytes, DateTime nextUtc,
        HistoryOptions s, long otherBytes, long? freeBytes, string nextKind = "joinpoint", string nextLabel = "")
    {
        var members = Members(all);

        if (nextBytes == null)
        {
            var tiers = TiersOf(members, s);
            var drop = members.Where(m => tiers[m.Id].Length == 0).OrderBy(m => m.Seq).Select(m => m.Id).ToList();
            return new RetentionPlan(true, false, new List<string>(), drop, "");
        }

        var b = nextBytes.Value;
        var seq = members.Count == 0 ? 1 : members.Max(m => m.Seq) + 1;
        var next = new Member(GenerationId.Format(seq, nextUtc), seq, nextKind, nextUtc.ToUniversalTime(), b, nextLabel);
        var t = TiersOf(new List<Member>(members) { next }, s);

        var candidates = new List<Member>();
        candidates.AddRange(members.Where(m => t[m.Id].Length == 0).OrderBy(m => m.Seq));
        candidates.AddRange(members.Where(m => t[m.Id] == "R").OrderBy(m => m.Seq));
        candidates.AddRange(members.Where(m => HasLetter(t[m.Id], "H") && !HasLetter(t[m.Id], "D") &&
                                               !HasLetter(t[m.Id], "P") && !HasLetter(t[m.Id], "K") &&
                                               !HasLetter(t[m.Id], "A")).OrderBy(m => m.Seq));

        var used = members.Sum(m => m.Bytes) + otherBytes;
        long freed = 0;
        int? firstRule1 = null;
        string? rule1Reason = null;
        for (var n = 0; n <= candidates.Count; n++)
        {
            if (n > 0) freed += candidates[n - 1].Bytes;
            var rule1 = freeBytes == null || freeBytes.Value + freed >= 2 * b + HistoryLimits.WriteHeadroomBytes;
            if (!rule1) continue;
            var failure = Rule2Failure(b, used, freed, freeBytes, s);
            if (failure == null)
            {
                var run = candidates.Take(n).Select(m => m.Id).ToList();
                var runSet = new HashSet<string>(run);
                var after = members.Where(m => t[m.Id].Length == 0 && !runSet.Contains(m.Id))
                    .OrderBy(m => m.Seq).Select(m => m.Id).ToList();
                return new RetentionPlan(true, true, run, after, "");
            }
            if (firstRule1 == null)
            {
                firstRule1 = n;
                rule1Reason = failure;
            }
        }

        if (firstRule1 != null)
        {
            var run = candidates.Take(firstRule1.Value).Select(m => m.Id).ToList();
            return new RetentionPlan(true, false, run, new List<string>(), rule1Reason!);
        }

        var need = 2 * b + HistoryLimits.WriteHeadroomBytes;
        return new RetentionPlan(false, false, new List<string>(), new List<string>(),
            $"the data volume has {HistoryText.MiBUp(freeBytes ?? 0)} MiB free and the write needs {HistoryText.MiBUp(need)} MiB");
    }

    private static bool HasLetter(string tiers, string letter) => tiers.Split(' ').Contains(letter);

    private static string? Rule2Failure(long b, long used, long freed, long? free, HistoryOptions s)
    {
        if (b > HistoryLimits.MaxGenerationBytes)
            return $"it is {HistoryText.MiBUp(b)} MiB, over the {HistoryLimits.MaxGenerationBytes / HistoryLimits.MiB} MiB limit";
        if (used - freed + b > (long)s.MaxTotalMiB * HistoryLimits.MiB)
            return $"history/ would exceed its budget of {s.MaxTotalMiB} MiB";
        if (free != null && free.Value + freed - 2 * b < (long)s.MinFreeMiB * HistoryLimits.MiB)
            return $"free space would fall under the floor of {s.MinFreeMiB} MiB";
        return null;
    }
}
