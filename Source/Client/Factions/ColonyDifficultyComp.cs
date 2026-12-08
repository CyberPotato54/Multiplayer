#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved cooldown record of colony difficulty (the world tick of each colony's last change). MultiplayerWorldComp.ExposeData
/// saves it after the pawn claims, as two parallel lists in faction id order under the labels "colonyDifficultyFactions" and
/// "colonyDifficultyTicks". A save without the nodes loads an empty table, so every colony may change once at once. It has its
/// own node because the data of the current faction is saved by the game's own nodes and a field of FactionWorldData would not
/// be saved for it.
/// </summary>
public class ColonyDifficultyComp
{
    public ColonyDifficultyTable Table = new();

    // The saved lists. They hold values only while Expose runs.
    private List<int>? factions;
    private List<int>? ticks;

    /// <summary>Drops the record of a faction that no longer exists. Runs once the factions are loaded.</summary>
    public void DropMissingFactions() =>
        Table.DropMissing(Find.FactionManager.AllFactionsListForReading.Select(f => f.loadID));

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit. A
    // list reads empty there, so only Saving writes the table and only LoadingVars reads it, as QuestOwnerComp does.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            (factions, ticks) = Table.ToSaved();

        Scribe_Collections.Look(ref factions, "colonyDifficultyFactions", LookMode.Value);
        Scribe_Collections.Look(ref ticks, "colonyDifficultyTicks", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = ColonyDifficultyTable.FromSaved(factions, ticks);

        factions = null;
        ticks = null;
    }
}
