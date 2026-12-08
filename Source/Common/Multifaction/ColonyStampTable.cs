#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The names of the rows that the items of the DLC clocks plan keep in the colony stamp table. A key is any non-empty
/// string: another stream adds its own prefix (a quest or an incident def) without changing this class.
/// </summary>
public static class ColonyStampKeys
{
    public const string PsychicPrefix = "psychic:";
    public const string BossTimesPrefix = "boss:times:";
    public const string BossCalled = "boss:called";
    public const string AnomalyBiosignature = "anomaly:biosignature";

    public static string Psychic(string defName) => PsychicPrefix + defName;
    public static string BossTimes(string defName) => BossTimesPrefix + defName;
}

/// <summary>
/// Saved world state of colony timers: rows of (colony faction id, key) to one tick (a world clock stamp, or a count for the
/// boss wave tier). Every PC, a joiner and a reloaded save hold the same rows. Rows are kept and saved in ascending colony id,
/// then ordinal key order, so two tables with the same rows save the same bytes whatever order they were filled in.
/// </summary>
public sealed class ColonyStampTable
{
    private readonly SortedDictionary<int, SortedDictionary<string, int>> rows = new();

    public int Count => rows.Values.Sum(r => r.Count);

    public int? Get(int colony, string key) =>
        rows.TryGetValue(colony, out var own) && own.TryGetValue(key, out var value) ? value : null;

    public int GetOr(int colony, string key, int fallback) => Get(colony, key) ?? fallback;

    public void Set(int colony, string key, int value)
    {
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("A row needs a key.", nameof(key));

        if (!rows.TryGetValue(colony, out var own))
            rows[colony] = own = new SortedDictionary<string, int>(StringComparer.Ordinal);
        own[key] = value;
    }

    public bool Remove(int colony, string key)
    {
        if (!rows.TryGetValue(colony, out var own) || !own.Remove(key)) return false;

        if (own.Count == 0) rows.Remove(colony);
        return true;
    }

    /// <summary>Removes every row of one colony. Returns how many rows went.</summary>
    public int RemoveColony(int colony)
    {
        if (!rows.TryGetValue(colony, out var own)) return 0;

        rows.Remove(colony);
        return own.Count;
    }

    /// <summary>Removes the rows whose key matches, in every colony. Returns how many rows went.</summary>
    public int RemoveWhereKey(Func<string, bool> match)
    {
        var removed = 0;
        foreach (var colony in rows.Keys.ToList())
        {
            var own = rows[colony];
            foreach (var key in own.Keys.Where(match).ToList())
            {
                own.Remove(key);
                removed++;
            }

            if (own.Count == 0) rows.Remove(colony);
        }

        return removed;
    }

    /// <summary>Removes every row of a colony that is not in <paramref name="real"/>. Returns how many colonies went.</summary>
    public int DropColoniesNotIn(IEnumerable<int> real)
    {
        var keep = new HashSet<int>(real);
        var gone = rows.Keys.Where(c => !keep.Contains(c)).ToList();
        foreach (var colony in gone)
            rows.Remove(colony);
        return gone.Count;
    }

    /// <summary>Every row, in ascending colony id then ordinal key order.</summary>
    public IEnumerable<(int Colony, string Key, int Value)> Entries()
    {
        foreach (var colony in rows)
            foreach (var row in colony.Value)
                yield return (colony.Key, row.Key, row.Value);
    }

    /// <summary>The rows as three parallel lists, in the order of <see cref="Entries"/>.</summary>
    public (List<int> colonies, List<string> keys, List<int> values) ToSaved()
    {
        var entries = Entries().ToList();
        return (entries.Select(e => e.Colony).ToList(), entries.Select(e => e.Key).ToList(), entries.Select(e => e.Value).ToList());
    }

    /// <summary>
    /// The table of three saved lists. A save without the nodes reads null lists, and lists of unequal length are not trusted:
    /// both give an empty table. A row with no key is skipped, and a row that appears twice keeps the later value.
    /// </summary>
    public static ColonyStampTable FromSaved(IReadOnlyList<int>? colonies, IReadOnlyList<string>? keys, IReadOnlyList<int>? values)
    {
        var table = new ColonyStampTable();
        if (colonies == null || keys == null || values == null) return table;
        if (colonies.Count != keys.Count || colonies.Count != values.Count) return table;

        for (var i = 0; i < colonies.Count; i++)
            if (!string.IsNullOrEmpty(keys[i]))
                table.Set(colonies[i], keys[i], values[i]);

        return table;
    }
}
