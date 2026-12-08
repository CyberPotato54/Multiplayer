#nullable enable
using System.Collections.Generic;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved colony stamp table (v0.1.3 DLC clocks): rows of (colony faction id, key) to a tick, for the timers that belong to a
/// colony and count on the world clock. MultiplayerWorldComp.ExposeData saves it after the colony difficulty record, as three
/// parallel lists in (colony id, ordinal key) order under the labels "colonyStampColonies", "colonyStampKeys" and
/// "colonyStampValues". A save without the nodes loads an empty table, so every colony starts with no row (the vanilla start).
/// The table is world comp state, not FactionWorldData: the world comp is saved by every client at a join point and loaded by
/// every client and by a joiner, so all of them hold the same rows. Only code that runs in a tick or a synced command writes it.
/// </summary>
public class ColonyStampComp
{
    public ColonyStampTable Table = new();

    // The saved lists. They hold values only while Expose runs.
    private List<int>? colonies;
    private List<string>? keys;
    private List<int>? values;

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit. A list
    // reads empty there, so only Saving writes the table and only LoadingVars reads it, as QuestOwnerComp does.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            (colonies, keys, values) = Table.ToSaved();

        Scribe_Collections.Look(ref colonies, "colonyStampColonies", LookMode.Value);
        Scribe_Collections.Look(ref keys, "colonyStampKeys", LookMode.Value);
        Scribe_Collections.Look(ref values, "colonyStampValues", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = ColonyStampTable.FromSaved(colonies, keys, values);

        colonies = null;
        keys = null;
        values = null;
    }
}

/// <summary>
/// The access to the table. It reads through Multiplayer.game?.worldComp, because Multiplayer.WorldComp throws while the game is
/// null. Null when there is no game or no world comp yet; a caller that writes treats null as "not in a multiplayer game".
/// </summary>
public static class ColonyStamps
{
    public static ColonyStampTable? Table => Multiplayer.game?.worldComp?.colonyStamps.Table;

    /// <summary>The stamp of a colony's row, or <paramref name="fallback"/> when there is no table or no row.</summary>
    public static int GetOr(int colony, string key, int fallback) => Table?.GetOr(colony, key, fallback) ?? fallback;
}
