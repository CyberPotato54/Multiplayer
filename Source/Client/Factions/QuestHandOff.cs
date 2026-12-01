#nullable enable
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Persistent;
using Multiplayer.Common.Exchange;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved record of handed quests (G5). MultiplayerWorldComp.ExposeData saves it after the answered letters, under
/// the label "questHandOffs". A save without the node loads an empty table.
/// </summary>
public class QuestHandOffComp
{
    public QuestHandOffTable Table = new();

    // The saved pairs. The list holds values only while Expose runs.
    private List<int>? saved;

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit.
    // A list reads empty there, so only Saving writes the record and only LoadingVars reads it, as QuestOwnerComp does.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            saved = Table.ToSaved();

        Scribe_Collections.Look(ref saved, "questHandOffs", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = QuestHandOffTable.FromSaved(saved);

        saved = null;
    }
}

/// <summary>
/// Hands an offered quest to another colony (G5). <see cref="Give"/> is a synced method, so it runs on every client in
/// the command's context. It acts as the faction of the executing command (<see cref="SessionIssuer"/>), never as the
/// local player or the viewed map, re-checks the whole rule on synced state, and changes only synced state: the map
/// parents of the retargetable parts, the owner record, the hand-off table, the tick stamps, the quest cache and a
/// letter. It reads no random number and no wall clock.
/// </summary>
public static class QuestHandOff
{
    // The game comp and world comp are read through game?: Multiplayer.GameComp and WorldComp throw while game is null.
    private static bool Multifaction => Multiplayer.game?.gameComp is { multifaction: true };

    /// <summary>The saved hand-off table, or null when no world comp is loaded.</summary>
    public static QuestHandOffTable? TableOrNull() => Multiplayer.game?.worldComp?.questHandOffs?.Table;

    /// <summary>
    /// The synced command: the colony that owns the open offer <paramref name="quest"/> gives it to the colony
    /// <paramref name="to"/>. A refused command logs one warning and changes nothing, on every client alike.
    /// </summary>
    public static void Give(Quest quest, Faction to)
    {
        if (quest == null || to == null) return;
        if (Multiplayer.Client == null || !Multifaction || !Multiplayer.ExecutingCmds) return;

        var handOffs = TableOrNull();
        var owners = Multiplayer.game?.worldComp?.questOwners?.Table;
        if (handOffs == null || owners == null) return;

        var ownerId = QuestOwners.OwnerOf(quest);
        var ownerFaction = ownerId is { } id ? Find.FactionManager.GetById(id) : null;
        if (!SessionIssuer.Allows(ownerFaction, "Quest hand-off")) return;

        var giver = SessionIssuer.ExecutingFaction;
        if (giver == null) return;

        var verdict = QuestHandOffRule.Check(QuestHandOffFactsReader.Read(quest, giver, to, handOffs));
        if (!verdict.Allowed)
        {
            Log.Warning(string.Format(QuestHandOffTexts.RefusedLog, giver.loadID, verdict.Reason));
            return;
        }

        var map = QuestHandOffFactsReader.RecipientMap(to);
        if (map == null) return;

        // The old clock is read before any change: the clock of the map that holds the quest, else the world clock.
        int? clockOffset = null;
        if (Multiplayer.GameComp.asyncTime && map.AsyncTime() is { } recipientTime)
        {
            var oldTime = MultiplayerAsyncQuest.TryGetCachedQuestMap(quest);
            var oldClock = oldTime != null ? oldTime.mapTicks : Multiplayer.AsyncWorldTime.worldTicks;
            clockOffset = recipientTime.mapTicks - oldClock;
        }

        foreach (var part in QuestHandOffFactsReader.AllParts(quest))
            if (QuestPartKinds.KindOf(part.GetType().FullName ?? "") is PartKind.Retargetable or PartKind.MapParentOnly)
                Retarget(part, map.Parent);

        owners.Set(quest.id, to.loadID);
        handOffs.Set(quest.id, giver.loadID);

        if (clockOffset is { } offset)
            MultiplayerAsyncQuest.RebaseStamps(quest, offset);
        MultiplayerAsyncQuest.RecacheInManagerOrder(quest);

        SendLetter(quest, giver, to);
    }

    // The map parent of a part and the cell that aimed at the old map. Vanilla clears spawnNear when it retargets a
    // PawnsArrive part, and a DropPods part would drop at a cell of the other map.
    private static void Retarget(QuestPart part, MapParent mapParent)
    {
        var type = part.GetType();
        type.GetField("mapParent")?.SetValue(part, mapParent);
        type.GetField("dropSpot")?.SetValue(part, IntVec3.Invalid);
        type.GetField("spawnNear")?.SetValue(part, IntVec3.Invalid);
    }

    // The letter is made on every client: the archive and the letter id counter are simulated. The recipient context
    // puts it in the recipient's archive and stack only (ArchiveRouting rule 1, KeepsLetter).
    private static void SendLetter(Quest quest, Faction giver, Faction to)
    {
        var left = quest.TicksUntilExpiry < 0
            ? QuestHandOffTexts.UnlimitedTime
            : quest.TicksUntilExpiry.ToStringTicksToPeriod();

        FactionContext.Push(to, force: true);
        try
        {
            Find.LetterStack.ReceiveLetter(
                string.Format(QuestHandOffTexts.LetterLabel, GiftNoteRule.ColonyName(giver.Name)),
                string.Format(QuestHandOffTexts.LetterText, GiftNoteRule.ColonyName(giver.Name), quest.name, left),
                LetterDefOf.PositiveEvent, (LookTargets)null!, relatedFaction: giver, quest: quest);
        }
        finally
        {
            FactionContext.Pop();
        }
    }

    /// <summary>
    /// The refusal of an accept command for a handed quest by a colony that is not its owner. It runs in the command
    /// path only: the click sends the command and the body is skipped (<c>Multiplayer.ShouldSync</c>), and the
    /// simulation never accepts a quest. It reads the owner record and the command's faction id, synced on every PC.
    /// </summary>
    public static bool RefusesAccept(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || !Multifaction) return false;
        if (Multiplayer.ShouldSync || !Multiplayer.ExecutingCmds) return false;

        var table = TableOrNull();
        if (table == null || !table.Contains(quest.id) || quest.State != QuestState.NotYetAccepted) return false;

        if (QuestOwners.OwnerOf(quest) is not { } owner) return false;
        // An unknown executing faction is not the owner: the accept is refused.
        if (SessionIssuer.executingFactionId is not { } executing) return true;
        if (SessionIssuer.ExecutingFaction == null)
        {
            Log.Warning(string.Format(QuestHandOffTexts.RefusedLog, executing,
                string.Format(QuestHandOffTexts.AcceptRefusal, owner)));
            return true;
        }

        if (executing == owner) return false;

        var ownerName = GiftNoteRule.ColonyName(Find.FactionManager.GetById(owner)?.Name);
        if (ownerName.Length == 0) ownerName = owner.ToString();
        Log.Warning(string.Format(QuestHandOffTexts.RefusedLog, executing,
            string.Format(QuestHandOffTexts.AcceptRefusal, ownerName)));
        return true;
    }

    /// <summary>The postfix of <c>QuestManager.Remove</c>: the removed quest's entry goes.</summary>
    public static void Drop(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || !Multifaction) return;

        TableOrNull()?.Remove(quest.id);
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
}

[HarmonyPatch(typeof(QuestManager), nameof(QuestManager.Remove))]
static class DropQuestHandOffOnRemove
{
    static void Postfix(Quest quest) => QuestHandOff.Drop(quest);
}

[HarmonyPatch(typeof(Game), nameof(Game.FinalizeInit))]
static class DropOrphanQuestHandOffsOnLoad
{
    static void Postfix() => QuestHandOff.DropOrphans();
}
