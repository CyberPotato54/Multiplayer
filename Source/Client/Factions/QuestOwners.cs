#nullable enable
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Comp;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved quest owner record of the world (spec 6.6). MultiplayerWorldComp.ExposeData saves it after the visit
/// links, under the label "questOwners". A save without the node loads an empty table.
/// </summary>
public class QuestOwnerComp
{
    public QuestOwnerTable Table = new();

    // The saved pairs. The list holds values only while Expose runs.
    private List<int>? saved;

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit.
    // A list reads empty there, so only Saving writes the record and only LoadingVars reads it, as VisitLinkComp does.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            saved = Table.ToSaved();

        Scribe_Collections.Look(ref saved, "questOwners", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = QuestOwnerTable.FromSaved(saved);

        saved = null;
    }
}

/// <summary>
/// Each quest's colony (spec 6.4, 6.6, W3). The record is written at generation inside a tick or a command, at the
/// accept command for a public quest, and dropped when the quest leaves the quest manager or is missing at load. Every
/// write reads synced state only: the quest, its parts' map parents, <c>Faction.OfPlayer</c>, the real player factions
/// and the maps' routing owners. With no client, at the main menu or in a game without multifaction nothing is read or
/// written.
/// </summary>
public static class QuestOwners
{
    /// <summary>The recorded colony of a quest, or null when it has none or no world comp is loaded.</summary>
    public static int? OwnerOf(Quest? quest) => quest == null ? null : TableOrNull()?.OwnerOf(quest.id);

    /// <summary>
    /// The colony of a quest (design 4.13), for the important quest gate: the owner record when real, else the first
    /// real owner of the map parents its parts name, else the first real faction of its spawn parts' pawns, else null
    /// (counts for nobody). It reads the parts field: inside the storyteller tick PartsListForReading drops other maps'
    /// threat generator parts, and a quest's colony must not depend on which map's storyteller asks. Null with no
    /// client or in a game without multifaction.
    /// </summary>
    public static int? ColonyOf(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || !Multifaction) return null;

        return QuestGatingRule.ColonyOf(OwnerOf(quest), MapParentOwnersOf(quest.parts), SpawnPawnFactions(quest.parts),
            RealIds());
    }

    // The game comp and world comp are read through game?: Multiplayer.GameComp and WorldComp throw while game is null.
    private static bool Multifaction => Multiplayer.game?.gameComp is { multifaction: true };

    private static QuestOwnerTable? TableOrNull() => Multiplayer.game?.worldComp?.questOwners?.Table;

    private static List<int> RealIds() => PlayerFactions.AllReal().Select(f => f.loadID).ToList();

    /// <summary>
    /// The postfix of <c>QuestGen.Generate</c>. Inside a tick or a command of a multifaction game, records the context
    /// faction when real, else the owner of the first map parent the parts name.
    /// </summary>
    public static void StampAtGeneration(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || !Multifaction || !FactionAddContext.InTickOrCommand) return;

        var table = TableOrNull();
        if (table == null) return;

        var owner = QuestOwnerRule.AtGeneration(Faction.OfPlayer?.loadID, MapParentOwnersOf(quest.PartsListForReading),
            RealIds());
        if (owner is { } factionId)
            table.Set(quest.id, factionId);
    }

    /// <summary>
    /// The prefix of <c>Quest.Accept</c>. A click only sends the command (the sync transpiler skips the body while
    /// <c>Multiplayer.ShouldSync</c>), so the click writes nothing; the command, on every PC, records the accepter's
    /// colony for a quest without an owner. It runs before the original sets the state and before
    /// <c>SetContextForAccept</c> pushes the quest's map faction, so <c>Faction.OfPlayer</c> is the command's faction.
    /// </summary>
    public static void StampAtAccept(Quest? quest)
    {
        if (Multiplayer.Client == null) return;
        if (Multiplayer.ShouldSync) return;
        if (quest == null || !Multifaction || !Multiplayer.ExecutingCmds || quest.State != QuestState.NotYetAccepted) return;

        var table = TableOrNull();
        if (table == null) return;

        var owner = QuestOwnerRule.AtAccept(table.OwnerOf(quest.id), Faction.OfPlayer?.loadID, RealIds());
        if (owner is { } factionId)
            table.Set(quest.id, factionId);
    }

    /// <summary>The postfix of <c>QuestManager.Remove</c>: the removed quest's entry goes.</summary>
    public static void Drop(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || !Multifaction) return;

        var table = TableOrNull();
        if (table == null) return;

        table.Remove(quest.id);
    }

    /// <summary>
    /// The postfix of <c>Game.FinalizeInit</c>. A load reads the world comp and the quest manager from the same save on
    /// every PC before FinalizeInit, so every PC drops the same entries: those whose quest is not in the quest manager.
    /// </summary>
    public static void DropOrphans()
    {
        if (Multiplayer.Client == null || !Multifaction) return;

        var table = TableOrNull();
        if (table == null) return;

        var quests = Find.QuestManager.QuestsListForReading;

        var ids = new HashSet<int>(quests.Where(q => q != null).Select(q => q.id));
        table.DropWhere(id => !ids.Contains(id));
    }

    // The owners of the map parents the quest parts name, in part order. The parts are those whose type is in
    // MultiplayerAsyncQuest.questPartsToCheck, read through their mapParent field as TryGetQuestMap reads them.
    private static List<int?> MapParentOwnersOf(IReadOnlyList<QuestPart>? parts)
    {
        var owners = new List<int?>();
        if (parts == null) return owners;

        foreach (var part in parts)
        {
            if (part == null || !MultiplayerAsyncQuest.questPartsToCheck.Contains(part.GetType())) continue;
            if (part.GetType().GetField("mapParent")?.GetValue(part) is MapParent mapParent)
                owners.Add(OwnerOfMapParent(mapParent));
        }

        return owners;
    }

    // The factions of the pawns that spawn parts aim through (mapParentOfPawn), in part order. MechanoidSignal places
    // its chunks that way with no map parent (decompile QuestNode_Root_MechanoidSignal.cs:40-49).
    private static List<int?> SpawnPawnFactions(IReadOnlyList<QuestPart>? parts)
    {
        var factions = new List<int?>();
        if (parts == null) return factions;

        foreach (var part in parts)
            if (part is QuestPart_SpawnThing spawn)
                factions.Add(spawn.mapParentOfPawn?.Faction?.loadID);

        return factions;
    }

    // A map parent's faction when it is a real colony, else the routing owner of its map when it has one.
    private static int? OwnerOfMapParent(MapParent mapParent)
    {
        if (PlayerFactions.IsReal(mapParent.Faction)) return mapParent.Faction.loadID;
        return mapParent.HasMap ? MapRouting.OwnerOf(mapParent.Map)?.loadID : null;
    }
}

[HarmonyPatch(typeof(QuestGen), nameof(QuestGen.Generate))]
static class StampQuestOwnerOnGeneration
{
    static void Postfix(Quest __result) => QuestOwners.StampAtGeneration(__result);
}

// SetContextForAccept (MultiplayerAsyncQuest.cs) has the default priority and pushes the cached map's faction. This
// prefix runs first, so it reads the command's faction and the state before the original changes it.
[HarmonyPatch(typeof(Quest), nameof(Quest.Accept))]
[HarmonyPriority(Priority.First)]
static class StampQuestOwnerOnAccept
{
    static bool Prefix(Quest __instance)
    {
        // A handed offer is refused to every colony but its owner, in the command path only (G5).
        if (QuestHandOff.RefusesAccept(__instance)) return false;

        QuestOwners.StampAtAccept(__instance);
        return true;
    }
}

[HarmonyPatch(typeof(QuestManager), nameof(QuestManager.Remove))]
static class DropQuestOwnerOnRemove
{
    static void Postfix(Quest quest) => QuestOwners.Drop(quest);
}

[HarmonyPatch(typeof(Game), nameof(Game.FinalizeInit))]
static class DropOrphanQuestOwnersOnLoad
{
    static void Postfix() => QuestOwners.DropOrphans();
}
