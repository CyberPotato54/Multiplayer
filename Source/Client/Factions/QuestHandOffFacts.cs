#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Multiplayer.Client.Exchange;
using Multiplayer.Common.Exchange;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Reads the facts of a quest hand-off (G5) from synced state: the quest, its parts' map parents, the owner record and
/// the hand-off table, the real factions and the routing owner of the maps. It never reads the viewer: no camera, no
/// current map, no selection and no random numbers, so the button and the synced command read the same facts on every
/// client.
/// </summary>
public static class QuestHandOffFactsReader
{
    public static QuestHandOffFacts Read(Quest quest, Faction giver, Faction recipient, QuestHandOffTable handOffs)
    {
        var quests = Find.QuestManager.QuestsListForReading;
        var parts = AllParts(quest).Select(p => FactOf(p, giver)).ToList();

        return new QuestHandOffFacts(
            NotYetAccepted: quest.State == QuestState.NotYetAccepted,
            Expired: quest.TicksUntilExpiry == 0,
            Hidden: quest.hidden,
            InitiallyAccepted: quest.initiallyAccepted,
            Dismissed: quest.dismissed,
            HasParentOrChild: quest.parent != null || quests.Any(q => q != null && q.parent == quest),
            OwnerRecord: QuestOwners.OwnerOf(quest),
            AlreadyHanded: handOffs.Contains(quest.id),
            GiverId: giver.loadID,
            RecipientId: recipient.loadID,
            RecipientReal: PlayerFactions.IsReal(recipient),
            RecipientExchangeable: ExchangeFactions.CanExchange(giver, recipient),
            RecipientHasColonyMap: RecipientMap(recipient) != null,
            RecipientOpenHandOffs: OpenHandOffsOf(recipient, handOffs, quests),
            Parts: parts,
            RecipientName: GiftNoteRule.ColonyName(recipient.Name),
            RecipientSuitable: RecipientSuitable(quest, recipient));
    }

    // The parts that re-pick their map at fire time when the quest script finds the map parent unsuitable (DropPods,
    // PawnsArrive, the planet layer requirement) call Quest.IsParentSuitableForQuest. The give asks it of the recipient's
    // map now, so a quest that the script would not run there is refused instead of re-picking some other map later.
    private static bool RecipientSuitable(Quest quest, Faction recipient)
    {
        var map = RecipientMap(recipient);
        if (map == null || quest.root == null) return true;

        var checks = AllParts(quest).Any(p => QuestPartKinds.KindOf(p.GetType().FullName ?? "") is
            PartKind.Retargetable or PartKind.MapParentOnly);
        return !checks || quest.IsParentSuitableForQuest(map.Parent);
    }

    /// <summary>
    /// The map a handed quest lands on: the first colony map of the recipient in Find.Maps order. Ownership is the
    /// routing owner of the map, so it is the same map on every client. Null when the recipient has none.
    /// </summary>
    public static Map? RecipientMap(Faction recipient)
    {
        foreach (var map in Find.Maps)
            if (MapRouting.IsColonyMap(map) && MapRouting.OwnerOf(map) == recipient)
                return map;

        return null;
    }

    /// <summary>Whether the quest has a site that is not on the world map yet (a QuestPart_SpawnWorldObject).</summary>
    public static bool HasSite(Quest quest) =>
        AllParts(quest).Any(p => p.GetType().FullName == "RimWorld.QuestPart_SpawnWorldObject");

    /// <summary>
    /// Every part of the quest, the parts of its choices included, each once, in quest part order. The reward parts of
    /// a choice are also listed in the quest's own part list; a part that only a choice holds follows after them.
    /// </summary>
    public static List<QuestPart> AllParts(Quest quest)
    {
        var result = new List<QuestPart>();
        var seen = new HashSet<QuestPart>();
        foreach (var part in quest.parts)
            Collect(part, result, seen);
        return result;
    }

    private static void Collect(QuestPart? part, List<QuestPart> result, HashSet<QuestPart> seen)
    {
        if (part == null || !seen.Add(part)) return;

        result.Add(part);
        if (part is not QuestPart_Choice choice) return;

        foreach (var option in choice.choices)
            foreach (var nested in option.questParts)
                Collect(nested, result, seen);
    }

    private static int OpenHandOffsOf(Faction recipient, QuestHandOffTable handOffs, List<Quest> quests)
    {
        var open = new HashSet<int>();
        foreach (var q in quests)
            if (q != null && !q.ended && q.State == QuestState.NotYetAccepted)
                open.Add(q.id);

        return handOffs.OpenFor(recipient.loadID, id => QuestOwnerOf(id, quests), open.Contains);
    }

    private static int? QuestOwnerOf(int questId, List<Quest> quests)
    {
        foreach (var q in quests)
            if (q != null && q.id == questId)
                return QuestOwners.OwnerOf(q);

        return null;
    }

    private static PartFact FactOf(QuestPart part, Faction giver)
    {
        var type = part.GetType();
        var kind = QuestPartKinds.KindOf(type.FullName ?? "");

        return kind switch
        {
            PartKind.Retargetable => new PartFact(type.FullName!,
                MapParentIsGiversOrNull(part, giver) && NoPlayerFaction(part) && PawnsFreeOf(part), false),
            PartKind.MapParentOnly => new PartFact(type.FullName!,
                MapParentIsGiversOrNull(part, giver) && NoPlayerFaction(part) &&
                part.GetType().GetField("mapPawn")?.GetValue(part) == null, false),
            PartKind.NpcFaction => new PartFact(type.FullName!, false, NoPlayerFaction(part) && NoLookTarget(part)),
            PartKind.FreeTargets => new PartFact(type.FullName!, false, false, TargetsFree: TargetsFreeOf(part)),
            PartKind.PendingActivable => new PartFact(type.FullName!, false, false, Started: Started(part),
                TargetsFree: TargetsFreeOf(part)),
            _ => new PartFact(type.FullName ?? "", false, false),
        };
    }

    // The map parent of a retargetable part is null (the part finds a map when it fires) or a map parent of the giver:
    // its map is the giver's colony map, or, with no map loaded, its faction is the giver.
    private static bool MapParentIsGiversOrNull(QuestPart part, Faction giver)
    {
        if (part.GetType().GetField("mapParent")?.GetValue(part) is not MapParent mapParent) return true;
        if (mapParent.HasMap) return MapRouting.OwnerOf(mapParent.Map) == giver;
        return mapParent.Faction == giver;
    }

    // The pawns of an arrival (the pawns, pawnsInContainers and similar lists of a part) are unspawned world pawns of no
    // player faction: they arrive at the retargeted map under the recipient's context and join it there.
    private static bool PawnsFreeOf(QuestPart part)
    {
        foreach (var value in InstanceFieldValues(part))
        {
            if (value is Pawn pawn && !PawnFree(pawn)) return false;
            if (value is not (string or null) && value is System.Collections.IEnumerable items)
                foreach (var item in items)
                    if (item is Pawn listed && !PawnFree(listed))
                        return false;
        }

        return true;
    }

    // An activable part that has been enabled (or holds an enable tick) in an open offer is already running: its tick is
    // an absolute stamp. An offer's parts are NeverEnabled with EnableTick -1 (QuestPartActivable.cs:28-35, 147, 219).
    private static bool Started(QuestPart part) =>
        part is QuestPartActivable activable &&
        (activable.State != QuestPartState.NeverEnabled || activable.EnableTick != -1);

    // The free check runs at give, not at accept, and on every client alike (it reads synced state at the command). A pawn
    // may be spawned later and before the accept, as in a quest that was never handed over; nothing re-checks at accept.
    // Every world object, look target and pawn the part holds is free: a world object that is not spawned and has no
    // map or player faction, a pawn that is an unspawned world pawn of no player faction. Read through reflection on
    // the whole type chain below QuestPart; the answer is a yes or no, so field order decides nothing.
    private static bool TargetsFreeOf(QuestPart part)
    {
        foreach (var value in InstanceFieldValues(part))
            if (!ObjectFree(value))
                return false;

        return true;
    }

    private static bool ObjectFree(object? value)
    {
        switch (value)
        {
            case null:
            case string:
                return true;
            case WorldObject worldObject:
                return WorldObjectFree(worldObject);
            case Pawn pawn:
                return PawnFree(pawn);
            case Thing thing:
                return !thing.Spawned && thing.MapHeld == null;
            case GlobalTargetInfo target:
                return !target.IsValid || (target.HasWorldObject ? WorldObjectFree(target.WorldObject)
                    : target.HasThing && ObjectFree(target.Thing));
            case LookTargets look:
                return ObjectFree(look.targets);
            case Letter letter:
                return ObjectFree(letter.lookTargets);
            case System.Collections.IEnumerable items:
                foreach (var item in items)
                    if (!ObjectFree(item))
                        return false;
                return true;
            default:
                return true;
        }
    }

    private static bool WorldObjectFree(WorldObject? worldObject) =>
        worldObject == null ||
        (!worldObject.Spawned && !(worldObject is MapParent { HasMap: true }) &&
         (worldObject.Faction == null || !worldObject.Faction.IsPlayer));

    private static bool PawnFree(Pawn? pawn) =>
        pawn == null ||
        (!pawn.Spawned && pawn.MapHeld == null && (pawn.Faction == null || !pawn.Faction.IsPlayer) &&
         Find.WorldPawns.Contains(pawn));

    // A faction field that holds a player faction binds the part to a colony. Fields are read through reflection on the
    // whole type chain; the result is a yes or no, so the order of the fields decides nothing.
    private static bool NoPlayerFaction(QuestPart part)
    {
        foreach (var value in InstanceFieldValues(part))
        {
            if (value is Faction faction && faction.IsPlayer) return false;
            if (value is IEnumerable<Faction> factions && factions.Any(f => f != null && f.IsPlayer)) return false;
        }

        return true;
    }

    // A faction part with a look target names a place on a map of the giver.
    private static bool NoLookTarget(QuestPart part)
    {
        foreach (var value in InstanceFieldValues(part))
            if (value is GlobalTargetInfo { IsValid: true })
                return false;

        return true;
    }

    private static IEnumerable<object?> InstanceFieldValues(QuestPart part)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.DeclaredOnly;
        for (var type = part.GetType(); type != null && type != typeof(object); type = type.BaseType)
            foreach (var field in type.GetFields(flags))
                yield return field.GetValue(part);
    }
}
