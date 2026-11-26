using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>Where an archived message, letter or dialog goes: one colony, every player, or only the spectator.</summary>
public enum RouteKind { Colony, WorldWide, SpectatorOnly }

/// <summary>A route. <see cref="ColonyId"/> is the colony's faction id for <see cref="RouteKind.Colony"/>, else -1.</summary>
public readonly record struct ArchiveRoute(RouteKind Kind, int ColonyId)
{
    public static ArchiveRoute Colony(int id) => new(RouteKind.Colony, id);

    public static readonly ArchiveRoute WorldWide = new(RouteKind.WorldWide, -1);

    public static readonly ArchiveRoute SpectatorOnly = new(RouteKind.SpectatorOnly, -1);
}

public enum TargetKind { Pawn, Thing, WorldObject, Cell, Tile }

/// <summary>
/// What the rule reads from one look target. <see cref="MapOwnerId"/> is the routing owner of the map the target is
/// on; for a world object it is set only for a map parent with a map. <see cref="TileMapOwnerIds"/> lists the routing
/// owners of the map parents with a map on a tile in world object order, and <see cref="TileCaravanFactionIds"/> the
/// factions of the caravans on it.
/// </summary>
public sealed record TargetFacts(TargetKind Kind, int? FactionId = null, int? HostFactionId = null,
    int? CaravanFactionId = null, int? MapOwnerId = null, IReadOnlyList<int?>? TileMapOwnerIds = null,
    IReadOnlyList<int>? TileCaravanFactionIds = null);

/// <summary>What the rule reads from one quest: its owner record (W3), its accepter's faction and its look targets.</summary>
public sealed record QuestFacts(int Id, int? ParentId, int? OwnerFactionId, int? AccepterFactionId,
    IReadOnlyList<TargetFacts> LookTargets);

/// <summary>
/// What the rule reads when an item is archived: the faction of the context (<c>Faction.OfPlayer</c>), the mark of a
/// relation change of the spectator, the item's quest, the current quest, the item's look targets, the item's related
/// faction, the current world object and the routing owner of the ticking map.
/// </summary>
public sealed record RouteFacts(int? ContextFactionId, bool SpectatorRelationChange, QuestFacts? ItemQuest,
    QuestFacts? CurrentQuest, IReadOnlyList<TargetFacts> ItemTargets, int? RelatedFactionId,
    TargetFacts? CurrentWorldObject, int? TickingMapOwnerId);

/// <summary>
/// The archive route of a world message, letter or dialog (spec 6.2 to 6.4). A colony is a real player faction: a
/// candidate counts only when it is in the real set, and the spectator is never in it. It reads the facts it is given
/// and nothing else.
/// </summary>
public static class ArchiveRouteRule
{
    public const int MaxQuestDepth = 5;

    /// <summary>
    /// The colony of a target (spec 6.3). A pawn reads its faction, its host faction, its caravan's faction and its
    /// map's owner; a thing and a world object read their faction and their map's owner; a cell reads its map's owner;
    /// a tile reads its map parents in order, then the caravan of the real faction with the lowest id.
    /// </summary>
    public static int? ColonyOfTarget(TargetFacts target, IReadOnlyCollection<int> real)
    {
        switch (target.Kind)
        {
            case TargetKind.Pawn:
                return FirstReal(real, target.FactionId, target.HostFactionId, target.CaravanFactionId,
                    target.MapOwnerId);
            case TargetKind.Thing:
            case TargetKind.WorldObject:
                return FirstReal(real, target.FactionId, target.MapOwnerId);
            case TargetKind.Cell:
                return FirstReal(real, target.MapOwnerId);
            case TargetKind.Tile:
                if (target.TileMapOwnerIds != null && FirstReal(real, target.TileMapOwnerIds.ToArray()) is { } owner)
                    return owner;
                var caravans = (target.TileCaravanFactionIds ?? Enumerable.Empty<int>()).Where(real.Contains).ToList();
                return caravans.Count == 0 ? null : caravans.Min();
            default:
                return null;
        }
    }

    /// <summary>
    /// The colony of a quest (spec 6.4): the owner record of the quest and of its parents, reading at most
    /// <see cref="MaxQuestDepth"/> quests and stopping at a quest already read; then the quest's accepter; then the
    /// first colony among its look targets; then the accepter and the look targets of its direct parent.
    /// </summary>
    public static int? ColonyOfQuest(QuestFacts quest, Func<int, QuestFacts?> questById, IReadOnlyCollection<int> real)
    {
        var read = new HashSet<int>();
        for (QuestFacts? q = quest; q != null && read.Count < MaxQuestDepth && read.Add(q.Id);
             q = q.ParentId is { } parentId ? questById(parentId) : null)
        {
            if (FirstReal(real, q.OwnerFactionId) is { } owner) return owner;
        }

        if (OwnSteps(quest, real) is { } own) return own;

        var parent = quest.ParentId is { } id ? questById(id) : null;
        return parent == null ? null : OwnSteps(parent, real);
    }

    /// <summary>
    /// The route (spec 6.2). Rule 1: a real context gives its colony. A relation change of the spectator gives
    /// <see cref="ArchiveRoute.SpectatorOnly"/>. Rule 2: the first colony of the item's quest, the current quest, the
    /// item's look targets in order, the related faction, the current world object and the ticking map's owner. Else
    /// <see cref="ArchiveRoute.WorldWide"/>.
    /// </summary>
    public static ArchiveRoute Route(RouteFacts facts, Func<int, QuestFacts?> questById, IReadOnlyCollection<int> real)
    {
        if (FirstReal(real, facts.ContextFactionId) is { } context) return ArchiveRoute.Colony(context);
        if (facts.SpectatorRelationChange) return ArchiveRoute.SpectatorOnly;

        var colony =
            (facts.ItemQuest == null ? null : ColonyOfQuest(facts.ItemQuest, questById, real))
            ?? (facts.CurrentQuest == null ? null : ColonyOfQuest(facts.CurrentQuest, questById, real))
            ?? FirstColony(facts.ItemTargets, real)
            ?? FirstReal(real, facts.RelatedFactionId)
            ?? (facts.CurrentWorldObject == null ? null : ColonyOfTarget(facts.CurrentWorldObject, real))
            ?? FirstReal(real, facts.TickingMapOwnerId);

        return colony is { } id ? ArchiveRoute.Colony(id) : ArchiveRoute.WorldWide;
    }

    private static int? OwnSteps(QuestFacts quest, IReadOnlyCollection<int> real) =>
        FirstReal(real, quest.AccepterFactionId) ?? FirstColony(quest.LookTargets, real);

    private static int? FirstColony(IReadOnlyList<TargetFacts>? targets, IReadOnlyCollection<int> real)
    {
        if (targets == null) return null;
        foreach (var target in targets)
            if (ColonyOfTarget(target, real) is { } colony)
                return colony;
        return null;
    }

    private static int? FirstReal(IReadOnlyCollection<int> real, params int?[] candidates)
    {
        foreach (var candidate in candidates)
            if (candidate is { } id && real.Contains(id))
                return id;
        return null;
    }
}
