#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// "My pawns" (F3): the claim of each pawn of a shared colony, pawn id to the claimant's name and to the faction the claim
/// was made in. It is saved world state, so every PC, a joiner and a reloaded save hold the same table with no new packet
/// or file. Only synced commands change it. It is a social table (a name, not an identity), so a deliberately wrong name
/// cannot hurt a simulation. The faction keeps one colony's claims apart from another's: the cap counts per faction, and a
/// claim ends when its pawn leaves the faction. The pairs are kept and saved in ascending pawn id order.
/// </summary>
public sealed class PawnClaimTable
{
    private readonly SortedDictionary<int, (string name, int factionId)> claims = new();

    public int Count => claims.Count;

    public string? ClaimantOf(int pawnId) => claims.TryGetValue(pawnId, out var claim) ? claim.name : null;

    /// <summary>The faction the claim was made in, or null when the pawn has no claim.</summary>
    public int? FactionOf(int pawnId) => claims.TryGetValue(pawnId, out var claim) ? claim.factionId : null;

    public void Set(int pawnId, string claimant, int factionId) => claims[pawnId] = (claimant, factionId);

    public bool Remove(int pawnId) => claims.Remove(pawnId);

    /// <summary>How many claims were made in <paramref name="factionId"/>.</summary>
    public int CountFor(int factionId) => claims.Values.Count(c => c.factionId == factionId);

    /// <summary>Removes every entry whose pawn id <paramref name="drop"/> accepts.</summary>
    public void DropWhere(Func<int, bool> drop)
    {
        foreach (var id in claims.Keys.Where(drop).ToList())
            claims.Remove(id);
    }

    /// <summary>
    /// Removes the entries made in <paramref name="factionId"/> whose pawn id <paramref name="drop"/> accepts. The entries
    /// of every other faction are never offered to the predicate, so a command of one colony cannot change another's.
    /// </summary>
    public void DropWhereFaction(int factionId, Func<int, bool> drop)
    {
        foreach (var pair in claims.Where(c => c.Value.factionId == factionId).ToList())
            if (drop(pair.Key))
                claims.Remove(pair.Key);
    }

    /// <summary>The entries as three parallel lists, in ascending pawn id order.</summary>
    public (List<int> ids, List<string> names, List<int> factions) ToSaved() =>
        (claims.Keys.ToList(), claims.Values.Select(c => c.name).ToList(), claims.Values.Select(c => c.factionId).ToList());

    /// <summary>
    /// The table of three saved lists. A save without the node reads null, which gives an empty table; lists of unequal
    /// length keep the shortest. A claim with no saved faction gets -1, which no faction has, so the next prune drops it.
    /// </summary>
    public static PawnClaimTable FromSaved(IReadOnlyList<int>? ids, IReadOnlyList<string>? names,
        IReadOnlyList<int>? factions)
    {
        var table = new PawnClaimTable();
        if (ids == null || names == null) return table;

        var count = Math.Min(ids.Count, names.Count);
        if (factions != null) count = Math.Min(count, factions.Count);
        for (var i = 0; i < count; i++)
            table.Set(ids[i], names[i] ?? "", factions == null ? -1 : factions[i]);

        return table;
    }
}
