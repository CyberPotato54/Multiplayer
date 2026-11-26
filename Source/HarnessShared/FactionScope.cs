namespace Multiplayer.Harness.Shared;

/// <summary>The faction id folded into the digest hash of a map's zones and designations (ruling A188). Under
/// multifaction the mod swaps each map's zone and designation managers to the current faction's, and the digest runs
/// outside any faction scope, so it hashes every faction's managers and keys each item by the faction that owns it.
/// The value then holds the same on every PC whatever its local faction is.</summary>
public static class FactionScope
{
    /// <summary>The faction id of the map's own managers when the map has no MpComp. In MP factionData always holds the player and spectator factions, so the fallback is rare.</summary>
    public const int NoFaction = -1;

    /// <summary>Fnv64.OfInts with the faction id as the first value.</summary>
    public static ulong ItemHash(int factionId, params int[] values)
    {
        var hash = Fnv64.Add(Fnv64.Start(), factionId);
        foreach (var value in values)
            hash = Fnv64.Add(hash, value);
        return hash;
    }
}
