using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// One map as the census shell read it. PawnFactionIds holds one faction id (loadID) per spawned pawn that the shell
/// found to be a free, non-slave, humanlike, living colonist of a player faction; the shell reads pawns only on maps
/// where IsHome is true.
/// </summary>
public readonly record struct MapObservation(int MapId, int? ParentFactionId, bool IsHome,
    IReadOnlyList<int> PawnFactionIds);

/// <summary>
/// The census input from plain observations (addendum 3.2, 3.3 and 3.5, Task 19). Which map is a host, who is a visitor
/// and which pair is hostile is decided here, so the order in which the shell read the game never matters.
/// </summary>
public static class VisitLinkObservations
{
    /// <summary>
    /// A host map has IsHome and a parent in realFactionIds. Home maps of a real faction F are its host maps, sorted. A
    /// visitor is one entry of a host map's PawnFactionIds whose faction is real and is not the parent. Hostile pairs
    /// are every visited pair and every edge key whose host map is observed, for which isHostile(the host map's parent,
    /// the visitor faction) is true; edge keys come in so that a pair that turned hostile with no visitor present still
    /// ends. isHostile is asked once per pair, never without a parent or for a faction against itself. Every output
    /// collection is sorted; speeds are passed through.
    /// </summary>
    public static CensusInput Build(int timer, bool enabled, IEnumerable<MapObservation> maps,
        IEnumerable<int> realFactionIds, IEnumerable<VisitKey> edgeKeys, Func<int, int, bool> isHostile,
        IReadOnlyDictionary<int, byte> speeds, int maxRunningTicks)
    {
        var real = new SortedSet<int>(realFactionIds);
        var parents = new SortedDictionary<int, int?>();
        var homes = new SortedDictionary<int, SortedSet<int>>();
        var visitors = new SortedDictionary<VisitKey, int>();

        foreach (var map in maps)
        {
            parents[map.MapId] = map.ParentFactionId;
            if (!map.IsHome || map.ParentFactionId is not { } parent || !real.Contains(parent)) continue;

            if (!homes.TryGetValue(parent, out var homeMaps))
                homes[parent] = homeMaps = new SortedSet<int>();
            homeMaps.Add(map.MapId);

            foreach (var faction in map.PawnFactionIds)
            {
                if (faction == parent || !real.Contains(faction)) continue;
                var key = new VisitKey(map.MapId, faction);
                visitors[key] = visitors.TryGetValue(key, out var count) ? count + 1 : 1;
            }
        }

        var hostile = new SortedSet<VisitKey>();
        foreach (var key in new SortedSet<VisitKey>(visitors.Keys.Concat(edgeKeys)))
            if (parents.TryGetValue(key.HostMapId, out var parent) && parent is { } host &&
                host != key.VisitorFactionId && isHostile(host, key.VisitorFactionId))
                hostile.Add(key);

        var homeMapsByFaction = new SortedDictionary<int, int[]>();
        foreach (var pair in homes)
            homeMapsByFaction[pair.Key] = pair.Value.ToArray();

        return new CensusInput(timer, enabled, parents.Keys.ToArray(), real.ToArray(), visitors, homeMapsByFaction,
            hostile, speeds, maxRunningTicks);
    }

    private const uint OffsetBasis = 2166136261;
    private const uint Prime = 16777619;

    /// <summary>
    /// FNV-1a over the input's content, each collection sorted here, the speeds excluded (they are in
    /// VisitLinkRules.Digest). It is the rig's input field, compared across clients: a census that read something
    /// that differs by client shows here first.
    /// </summary>
    public static int InputHash(CensusInput input)
    {
        var h = OffsetBasis;

        void B(byte v) => h = unchecked((h ^ v) * Prime);

        void I(int v)
        {
            B((byte)(v & 0xFF));
            B((byte)((v >> 8) & 0xFF));
            B((byte)((v >> 16) & 0xFF));
            B((byte)((v >> 24) & 0xFF));
        }

        I(input.Timer);
        B(input.Enabled ? (byte)1 : (byte)0);
        I(input.MaxRunningTicks);

        B(0x1F);
        foreach (var m in input.LiveMapIds.OrderBy(x => x)) I(m);
        B(0x1E);
        foreach (var f in input.LiveFactionIds.OrderBy(x => x)) I(f);
        B(0x1D);
        foreach (var pair in input.Visitors.OrderBy(p => p.Key))
        {
            I(pair.Key.HostMapId);
            I(pair.Key.VisitorFactionId);
            I(pair.Value);
        }

        B(0x1C);
        foreach (var pair in input.HomeMaps.OrderBy(p => p.Key))
        {
            I(pair.Key);
            I(pair.Value.Length);
            foreach (var m in pair.Value.OrderBy(x => x)) I(m);
        }

        B(0x1B);
        foreach (var key in input.HostilePairs.OrderBy(k => k))
        {
            I(key.HostMapId);
            I(key.VisitorFactionId);
        }

        return unchecked((int)h);
    }
}
