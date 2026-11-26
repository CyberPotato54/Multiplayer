using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>One visit: the host map and the faction whose pawns stand on it.</summary>
public readonly record struct VisitKey(int HostMapId, int VisitorFactionId) : IComparable<VisitKey>
{
    public int CompareTo(VisitKey other)
    {
        var c = HostMapId.CompareTo(other.HostMapId);
        return c != 0 ? c : VisitorFactionId.CompareTo(other.VisitorFactionId);
    }
}

public sealed class VisitEdge
{
    /// <summary>The visitor faction's home maps at the last census, sorted.</summary>
    public int[] HomeMapIds = Array.Empty<int>();

    /// <summary>Timer ticks the edge has been active while its group was not paused.</summary>
    public int RunningTicks;

    /// <summary>Timer ticks in a row with no visitor.</summary>
    public int EmptyTicks;

    public int StartedAtTimer;

    /// <summary>An end map is held by the server.</summary>
    public bool Suspended;

    /// <summary>0 none, 1 visitor, 2 host: an End that the next census carries out.</summary>
    public byte EndedBy;
}

public struct SpeedRequest
{
    public int Timer;

    /// <summary>The lowest MapTimeSpeed of this Timer value; VisitLinkRules.NoRequest when only a vote ran.</summary>
    public byte Lowest;

    /// <summary>The server's hold pause is part of this Timer value's request.</summary>
    public bool ServerPause;

    /// <summary>
    /// A vote of this Timer value ran for the map's group (ruling A132). An entry with ServerPause never has it.
    /// </summary>
    public bool Voted;

    /// <summary>
    /// With Voted: the union's lowest vote over the group that the last vote of this Timer value wrote. A MapTimeSpeed
    /// of the same Timer value takes it, so a later change of the stored votes that writes no map cannot change its
    /// result.
    /// </summary>
    public byte VoteUnion;
}

/// <summary>The saved record of the visit link. Plain types only; every collection is sorted by key.</summary>
public sealed class VisitLinkState
{
    public readonly SortedDictionary<VisitKey, VisitEdge> Edges = new();

    /// <summary>Pair to the Timer ticks in a row with no visitor.</summary>
    public readonly SortedDictionary<VisitKey, int> Dismissed = new();

    /// <summary>Pairs the host ended, until LinkAgain.</summary>
    public readonly SortedSet<VisitKey> Declined = new();

    /// <summary>Maps the server paused for being offline, until a player lifts it.</summary>
    public readonly SortedSet<int> HeldMaps = new();

    /// <summary>
    /// Map id to the lowest request of its last Timer value; ServerPause marks the server's hold pause, and Voted a
    /// vote of that Timer value with the union it wrote. Task 12's Request still keys by the group's lowest id.
    /// </summary>
    public readonly SortedDictionary<int, SpeedRequest> Requests = new();

    /// <summary>
    /// Counts every change to the edges, their Suspended flag or their homes. Not saved, not in Digest.
    /// </summary>
    public int Revision { get; internal set; }
}
