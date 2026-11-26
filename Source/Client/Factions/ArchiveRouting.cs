#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The archive router (spec 6.1, 6.2, 6.5). Inside the world tick, a map tick or a command of a multifaction game, an
/// item added to the installed archive goes to the archive of its route's colony, and a letter stays in the stacks of
/// that colony's players. The route reads synced state only: <c>Faction.OfPlayer</c>, the real player factions, the
/// world comp's faction data, the item, its quests and look targets, the world objects, the maps' routing owners and the
/// two markers. It never reads the local faction, which only the two letter patches read through
/// <see cref="KeepsLetter"/>.
/// </summary>
public static class ArchiveRouting
{
    // One entry per running LetterStack.ReceiveLetter(Letter, ...) call, innermost last. A letter raised while another
    // letter is received pushes its own entry, so the outer letter keeps its route once the inner call ends.
    private static readonly List<(Letter letter, ArchiveRoute? route)> held = new();

    // The markers (spec 6.5): one entry per running quest method (QuestMarkerPatch) and per running world object method
    // (WorldObjectMethodPatches), innermost last. The current quest and world object are the last entries.
    private static readonly List<Quest> quests = new();
    private static readonly List<WorldObject> worldObjects = new();

    // The relation marker (spec 6.8): one entry per running goodwill or relation change (SpectatorRelationMarkerPatch),
    // innermost last, true when the spectator is one side. Only RouteOf reads it, and the route is taken only while the
    // router acts, so a change at load or on the creation pages pushes and pops an entry nobody reads.
    private static readonly List<bool> relations = new();

    /// <summary>
    /// The router acts with a client, in a multifaction game, while the world tick, a map tick or a command runs. The
    /// game comp is read through <c>game?.gameComp</c> because <c>Multiplayer.GameComp</c> throws while game is null.
    /// </summary>
    public static bool Acts =>
        Multiplayer.Client != null && Multiplayer.game?.gameComp is { multifaction: true } &&
        FactionAddContext.InTickOrCommand;

    /// <summary>
    /// The route of an item (spec 6.2). Rule 1 is asked first with the context alone, so a real
    /// <c>Faction.OfPlayer</c> gives its colony without reading the rest. Otherwise the rule reads the facts of rule 2:
    /// the item's quest (<c>ChoiceLetter.quest</c>, <c>Message.quest</c>), the current quest, the item's look targets in
    /// order, its related faction (<c>Letter.relatedFaction</c>, <c>ArchivedDialog.relatedFaction</c>), the current
    /// world object and the routing owner of <c>AsyncTimeComp.tickingMap</c>. Every fact is synced world state.
    /// </summary>
    public static ArchiveRoute RouteOf(IArchivable item)
    {
        var context = Faction.OfPlayer?.loadID;
        var real = RealPlayerIds();

        var contextOnly = new RouteFacts(context, false, null, null, Array.Empty<TargetFacts>(), null, null, null);
        var byContext = ArchiveRouteRule.Route(contextOnly, _ => null, real);
        if (byContext.Kind == RouteKind.Colony) return byContext;

        var currentQuest = quests.Count > 0 ? quests[quests.Count - 1] : null;
        var currentWorldObject = worldObjects.Count > 0 ? worldObjects[worldObjects.Count - 1] : null;
        var spectatorRelationChange = relations.Count > 0 && relations[relations.Count - 1];

        return RuleTwoRoute(item, item.LookTargets?.targets, context, spectatorRelationChange, currentQuest,
            currentWorldObject, MapRouting.OwnerOf(AsyncTimeComp.tickingMap)?.loadID, real);
    }

    /// <summary>
    /// The route of an archived item at display time (spec 6.8 third bullet), read in the interface by the History view
    /// (<see cref="WorldNewsView"/>). It is the rule with the spectator as context and no marker, no held letter and no
    /// ticking map: only the item's quest, its look targets and its related faction count. A look target whose thing or
    /// world object is destroyed counts as gone, as it is after a load (a save drops a reference to a destroyed thing or
    /// world object), so an old entry naming a caravan that no longer exists names no colony on every PC. That filter
    /// covers the item's own look targets only. The quest facts (the accepter pawn and the quest's look targets) still
    /// read destroyed pawns and world objects in a running session, while a PC that loaded a save reads those
    /// references as null. So an old quest entry can still name a colony on one PC and no colony on another. The view is
    /// per PC (spec 7). It reads no local state.
    /// </summary>
    public static ArchiveRoute DisplayRouteOf(IArchivable item) =>
        DisplayRouteOf(item, Multiplayer.game?.worldComp?.spectatorFaction?.loadID, RealPlayerIds());

    /// <summary>
    /// <see cref="DisplayRouteOf(IArchivable)"/> with the spectator's id and the real player faction ids given, so the
    /// History view reads them once for a whole merge.
    /// </summary>
    public static ArchiveRoute DisplayRouteOf(IArchivable item, int? spectator, List<int> real) =>
        RuleTwoRoute(item, ExistingTargets(item.LookTargets?.targets), spectator, false, null, null, null, real);

    /// <summary>The ids of the real player factions (<c>PlayerFactions.AllReal</c>), in its order.</summary>
    public static List<int> RealPlayerIds() => PlayerFactions.AllReal().Select(f => f.loadID).ToList();

    // Rule 2's facts of an item (spec 6.2): the item's quest and the current quest with their parent chains, the given
    // look targets, the item's related faction, the current world object and the ticking map's owner. The context and the
    // markers come in as arguments, so the display route passes none.
    private static ArchiveRoute RuleTwoRoute(IArchivable item, IEnumerable<GlobalTargetInfo>? itemTargets, int? context,
        bool spectatorRelationChange, Quest? currentQuest, WorldObject? currentWorldObject, int? tickingMapOwnerId,
        List<int> real)
    {
        var itemQuest = item switch
        {
            ChoiceLetter letter => letter.quest,
            Message message => message.quest,
            _ => null,
        };

        var chain = new Dictionary<int, Quest>();
        AddChain(itemQuest, chain);
        AddChain(currentQuest, chain);
        var read = new Dictionary<int, QuestFacts>();
        QuestFacts? FactsById(int id)
        {
            if (read.TryGetValue(id, out var known)) return known;
            if (!chain.TryGetValue(id, out var quest)) return null;
            return read[id] = QuestFactsOf(quest);
        }

        var relatedFaction = item switch
        {
            Letter letter => letter.relatedFaction,
            ArchivedDialog dialog => dialog.relatedFaction,
            _ => null,
        };

        var facts = new RouteFacts(context, spectatorRelationChange,
            itemQuest == null ? null : FactsById(itemQuest.id),
            currentQuest == null ? null : FactsById(currentQuest.id),
            TargetsOf(itemTargets),
            relatedFaction?.loadID,
            currentWorldObject == null ? null : WorldObjectFacts(currentWorldObject),
            tickingMapOwnerId);
        return ArchiveRouteRule.Route(facts, FactsById, real);
    }

    // The look targets whose thing or world object is not destroyed. A cell or tile target stays.
    private static List<GlobalTargetInfo> ExistingTargets(IEnumerable<GlobalTargetInfo>? targets)
    {
        var existing = new List<GlobalTargetInfo>();
        if (targets == null) return existing;
        foreach (var target in targets)
        {
            if (target.HasThing && target.Thing.Destroyed) continue;
            if (target.HasWorldObject && target.WorldObject.Destroyed) continue;
            existing.Add(target);
        }
        return existing;
    }

    /// <summary>Marks the quest whose method runs (the prefix of <c>QuestMarkerPatch</c>).</summary>
    public static void PushQuest(Quest quest) => quests.Add(quest);

    /// <summary>Unmarks the innermost quest (the finalizer of <c>QuestMarkerPatch</c>). Does nothing when none is marked.</summary>
    public static void PopQuest()
    {
        if (quests.Count > 0)
            quests.RemoveAt(quests.Count - 1);
    }

    /// <summary>Marks the world object whose method runs (the prefix of <c>WorldObjectMethodPatches</c>).</summary>
    public static void PushWorldObject(WorldObject worldObject) => worldObjects.Add(worldObject);

    /// <summary>Unmarks the innermost world object (the finalizer of <c>WorldObjectMethodPatches</c>). Does nothing when none is marked.</summary>
    public static void PopWorldObject()
    {
        if (worldObjects.Count > 0)
            worldObjects.RemoveAt(worldObjects.Count - 1);
    }

    /// <summary>
    /// Marks a running goodwill or relation change between <paramref name="a"/> and <paramref name="b"/> (the prefix of
    /// <c>SpectatorRelationMarkerPatch</c>). The entry is true when either side is the world comp's spectator faction,
    /// which is synced world state; without a world comp or a spectator faction no side is the spectator.
    /// </summary>
    public static void PushSpectatorRelation(Faction? a, Faction? b)
    {
        var spectator = Multiplayer.game?.worldComp?.spectatorFaction;
        relations.Add(spectator != null && (a == spectator || b == spectator));
    }

    /// <summary>Unmarks the innermost relation change (the finalizer of <c>SpectatorRelationMarkerPatch</c>). Does nothing when none is marked.</summary>
    public static void PopSpectatorRelation()
    {
        if (relations.Count > 0)
            relations.RemoveAt(relations.Count - 1);
    }

    /// <summary>
    /// The spectator's archive, or null when the game, the world comp, the spectator faction, its entry or its history is
    /// missing. The synced letter reader looks here after <c>Find.Archive</c> (spec 6.8); it reads synced state only.
    /// </summary>
    public static Archive? SpectatorArchive() =>
        Multiplayer.game?.worldComp?.spectatorFaction is { } spectator ? ArchiveOf(spectator.loadID) : null;

    /// <summary>
    /// What the rule reads from one look target (spec 6.3), or null for an invalid target. A pawn gives its faction,
    /// host faction, caravan's faction and the routing owner of <c>MapHeld</c>; another thing its faction and that
    /// owner; a world object its faction and, for a map parent with a map, the map's owner; a cell the map's owner; a
    /// tile the owners of the map parents with a map on it and the factions of the caravans on it, both in world object
    /// order. Validity is read from the target's parts: <c>GlobalTargetInfo.IsValid</c> reads
    /// <c>DebugSettings.showHiddenPawns</c> and <c>Faction.OfPlayer</c> for a pawn, which the route must not.
    /// </summary>
    public static TargetFacts? TargetFactsOf(GlobalTargetInfo target)
    {
        if (target.HasThing)
        {
            var thing = target.Thing;
            if (thing is Pawn pawn)
                return new TargetFacts(TargetKind.Pawn, pawn.Faction?.loadID, pawn.HostFaction?.loadID,
                    pawn.GetCaravan()?.Faction?.loadID, MapRouting.OwnerOf(pawn.MapHeld)?.loadID);
            return new TargetFacts(TargetKind.Thing, thing.Faction?.loadID,
                MapOwnerId: MapRouting.OwnerOf(thing.MapHeld)?.loadID);
        }

        if (target.HasWorldObject)
            return WorldObjectFacts(target.WorldObject);

        if (target.IsMapTarget)
            return new TargetFacts(TargetKind.Cell, MapOwnerId: MapRouting.OwnerOf(target.Map)?.loadID);

        if (target.IsWorldTarget)
        {
            var tile = target.Tile;
            var mapOwners = new List<int?>();
            foreach (var mapParent in Find.WorldObjects.MapParents)
                if (mapParent.Tile == tile && mapParent.HasMap)
                    mapOwners.Add(MapRouting.OwnerOf(mapParent.Map)?.loadID);

            var caravanFactions = new List<int>();
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.Tile == tile && caravan.Faction != null)
                    caravanFactions.Add(caravan.Faction.loadID);

            return new TargetFacts(TargetKind.Tile, TileMapOwnerIds: mapOwners, TileCaravanFactionIds: caravanFactions);
        }

        return null;
    }

    /// <summary>
    /// What the rule reads from one quest (spec 6.4): its id, its parent's id, its owner record (W3,
    /// <see cref="QuestOwners.OwnerOf"/>), its accepter's faction and its look targets through
    /// <see cref="TargetFactsOf"/>.
    /// </summary>
    public static QuestFacts QuestFactsOf(Quest quest)
    {
        var targets = quest.PartsListForReading == null
            ? Array.Empty<TargetFacts>()
            : (IReadOnlyList<TargetFacts>)TargetsOf(LookTargetsOf(quest));
        return new QuestFacts(quest.id, quest.parent?.id, QuestOwners.OwnerOf(quest), quest.AccepterPawn?.Faction?.loadID,
            targets);
    }

    /// <summary>
    /// Drops the held letters and the three markers. Every load (the <c>MultiplayerGame</c> constructor) and the end of a
    /// session (<c>Multiplayer.StopMultiplayer</c>) call it, so an entry left by an earlier session never becomes the
    /// current quest, world object or letter on one PC only.
    /// </summary>
    public static void Reset()
    {
        held.Clear();
        quests.Clear();
        worldObjects.Clear();
        relations.Clear();
    }

    /// <summary>
    /// The postfix of <c>Archive.Notify_MapRemoved</c>. MapDeiniter tells only the installed archive; with a client
    /// this tells every other archive in the world comp's faction data. Their own calls reach the postfix on an archive
    /// other than the installed one and pass through.
    /// </summary>
    public static void NotifyMapRemovedEverywhere(Archive instance, Map map)
    {
        if (Multiplayer.Client == null || instance != Find.Archive) return;

        var factionData = Multiplayer.game?.worldComp?.factionData;
        if (factionData == null) return;

        foreach (var data in factionData.Values)
        {
            var archive = data?.history?.archive;
            if (archive != null && archive != instance)
                archive.Notify_MapRemoved(map);
        }
    }

    private static TargetFacts WorldObjectFacts(WorldObject worldObject)
    {
        var mapOwner = worldObject is MapParent { HasMap: true } mapParent
            ? MapRouting.OwnerOf(mapParent.Map)?.loadID
            : null;
        return new TargetFacts(TargetKind.WorldObject, worldObject.Faction?.loadID, MapOwnerId: mapOwner);
    }

    // Some QuestPart.QuestLookTargets overrides reach GlobalTargetInfo.IsValid (through LookTargets.PrimaryTarget and
    // TryGetPrimaryTarget), which drops a pawn hidden from the player unless the local dev toggle
    // DebugSettings.showHiddenPawns is on. The targets are read with the toggle on and the toggle is restored, so every
    // PC reads the same list and a hidden pawn counts, as it does in TargetFactsOf.
    private static List<GlobalTargetInfo> LookTargetsOf(Quest quest)
    {
        var shown = DebugSettings.showHiddenPawns;
        DebugSettings.showHiddenPawns = true;
        try
        {
            return quest.QuestLookTargets.ToList();
        }
        finally
        {
            DebugSettings.showHiddenPawns = shown;
        }
    }

    private static List<TargetFacts> TargetsOf(IEnumerable<GlobalTargetInfo>? targets)
    {
        var facts = new List<TargetFacts>();
        if (targets == null) return facts;
        foreach (var target in targets)
            if (TargetFactsOf(target) is { } f)
                facts.Add(f);
        return facts;
    }

    // The quests the rule may read by id: the quest and its parents through Quest.parent, at most
    // ArchiveRouteRule.MaxQuestDepth of them. A quest already in the lookup keeps its entry.
    private static void AddChain(Quest? quest, Dictionary<int, Quest> chain)
    {
        for (var depth = 0; quest != null && depth < ArchiveRouteRule.MaxQuestDepth; quest = quest.parent, depth++)
            if (!chain.ContainsKey(quest.id))
                chain[quest.id] = quest;
    }

    /// <summary>The archive in a faction's world data, or null when the world comp, the entry or its history is missing.</summary>
    public static Archive? ArchiveOf(int factionId)
    {
        var factionData = Multiplayer.game?.worldComp?.factionData;
        if (factionData == null || !factionData.TryGetValue(factionId, out var data)) return null;
        return data?.history?.archive;
    }

    /// <summary>
    /// Called by the <c>Archive.Add</c> prefix after its refusals. When the router acts, the add is on the installed
    /// archive and the route names a colony whose archive is another one, the item goes to that archive and
    /// <paramref name="added"/> is its result. The target's own <c>Add</c> reaches the prefix on an archive other than
    /// the installed one and passes through, so no reentrancy flag is needed. A spectator-only route (spec 6.8) marks the
    /// item's load id in the world comp's <c>spectatorOnlyNews</c> and passes through, so the item stays in the
    /// installed archive, the spectator's.
    /// </summary>
    public static bool TryRedirect(Archive instance, IArchivable item, out bool added)
    {
        added = false;
        if (item == null || !Acts || instance != Find.Archive) return false;

        var route = HeldRouteOf(item) ?? RouteOf(item);
        if (route.Kind == RouteKind.SpectatorOnly)
        {
            Multiplayer.game?.worldComp?.spectatorOnlyNews?.Add(item.GetUniqueLoadID());
            return false;
        }

        if (route.Kind != RouteKind.Colony) return false;

        var target = ArchiveOf(route.ColonyId);
        if (target == null || target == instance) return false;

        added = target.Add(item);
        return true;
    }

    /// <summary>
    /// The prefix of <c>LetterStack.ReceiveLetter(Letter, ...)</c>. Pushes exactly one entry. The route is taken once,
    /// before the letter's sound; it is null when the router does not act or the letter is queued (a queued letter is
    /// routed when <c>LetterStackTick</c> receives it). The entry is pushed even when the route throws, so the
    /// finalizer's pop stays balanced.
    /// </summary>
    public static void BeginLetter(Letter letter, int delayTicks)
    {
        ArchiveRoute? route = null;
        try
        {
            if (delayTicks <= 0 && Acts)
                route = RouteOf(letter);
        }
        finally
        {
            held.Add((letter, route));
        }
    }

    /// <summary>The finalizer of <c>LetterStack.ReceiveLetter(Letter, ...)</c>. Pops the entry its prefix pushed.</summary>
    public static void EndLetter()
    {
        if (held.Count > 0)
            held.RemoveAt(held.Count - 1);
    }

    /// <summary>
    /// Whether a PC whose real player faction is <paramref name="realPlayerFaction"/> keeps the letter being received
    /// and plays its sound. Without a held route the keeper is <c>Faction.OfPlayer</c> as before; a colony route keeps
    /// it for that colony; a spectator-only route keeps it for the spectator; a world-wide route keeps it on every PC
    /// (spec 6.8).
    /// </summary>
    public static bool KeepsLetter(Faction? realPlayerFaction)
    {
        var route = held.Count > 0 ? held[held.Count - 1].route : null;
        if (route is not { } r) return realPlayerFaction == Faction.OfPlayer;

        return r.Kind switch
        {
            RouteKind.Colony => realPlayerFaction?.loadID == r.ColonyId,
            RouteKind.SpectatorOnly => realPlayerFaction == Multiplayer.game?.worldComp?.spectatorFaction,
            RouteKind.WorldWide => true,
            _ => realPlayerFaction == Faction.OfPlayer,
        };
    }

    private static ArchiveRoute? HeldRouteOf(IArchivable item)
    {
        if (held.Count == 0) return null;
        var top = held[held.Count - 1];
        return ReferenceEquals(top.letter, item) ? top.route : null;
    }
}
