#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.Persistent;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved claims of "my pawns" (F3). MultiplayerWorldComp.ExposeData saves them after the quest hand-offs, as three
/// parallel lists in pawn id order under the labels "pawnClaimIds", "pawnClaims" and "pawnClaimFactions". A save without the nodes loads an
/// empty table.
/// </summary>
public class PawnClaimComp
{
    public PawnClaimTable Table = new();

    // The saved lists. They hold values only while Expose runs.
    private List<int>? ids;
    private List<string>? names;
    private List<int>? factions;

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit. A
    // list reads empty there, so only Saving writes the table and only LoadingVars reads it, as QuestOwnerComp does.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            (ids, names, factions) = Table.ToSaved();

        Scribe_Collections.Look(ref ids, "pawnClaimIds", LookMode.Value);
        Scribe_Collections.Look(ref names, "pawnClaims", LookMode.Value);
        Scribe_Collections.Look(ref factions, "pawnClaimFactions", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = PawnClaimTable.FromSaved(ids, names, factions);

        ids = null;
        names = null;
        factions = null;
    }
}

/// <summary>
/// "My pawns" (F3): the three synced commands that write the claim table. Each runs on every client in the command's
/// context. The executing command's faction must own the pawn (SessionIssuer), and the claimant name comes only from the
/// payload, cleaned by one pure function: the player-id to name mapping is session data, not simulated state, so the
/// name is not read from anywhere else. The table is etiquette, not security: any colony mate may take a claim over, and
/// the gate that reads it is interface only (PawnClaimGate). Every command first prunes the ended claims of its own colony only
/// (the pawn is gone, dead or no longer in the colony), from synced state, so every client holds the same table.
/// </summary>
public static class PawnClaims
{
    // The game comp and world comp are read through game?: Multiplayer.GameComp and WorldComp throw while game is null.
    private static bool Multifaction => Multiplayer.game?.gameComp is { multifaction: true };

    private static PawnClaimTable? TableOrNull() => Multiplayer.game?.worldComp?.pawnClaims?.Table;

    /// <summary>Claims a free pawn for <paramref name="name"/>. A pawn claimed by another name is taken over, not claimed.</summary>
    public static void Claim(Pawn pawn, string name)
    {
        if (pawn == null || !SessionIssuer.Allows(pawn.Faction, "Pawn claim")) return;
        if (SitterGuard.Refuses("Pawn claim")) return;
        if (pawn.Dead || pawn.Destroyed) return;
        if (Prepare(pawn) is not { } table) return;

        var clean = PawnClaimRule.CleanName(name);
        var existing = table.ClaimantOf(pawn.thingIDNumber);
        if (clean.Length == 0 || (existing != null && existing != clean)) return;
        if (!PawnClaimRule.CanClaim(table.CountFor(pawn.Faction.loadID), existing != null))
        {
            Log.Warning($"Pawn claim: refused, the colony holds {PawnClaimRule.MaxClaims} claims.");
            return;
        }

        table.Set(pawn.thingIDNumber, clean, pawn.Faction.loadID);
    }

    /// <summary>Removes the claim of a pawn of the executing faction.</summary>
    public static void Release(Pawn pawn)
    {
        if (pawn == null || !SessionIssuer.Allows(pawn.Faction, "Pawn claim")) return;
        if (SitterGuard.Refuses("Pawn claim")) return;
        if (Prepare(pawn) is not { } table) return;

        table.Remove(pawn.thingIDNumber);
    }

    /// <summary>Gives the claim of a pawn of the executing faction to <paramref name="name"/>, whoever held it.</summary>
    public static void TakeOver(Pawn pawn, string name)
    {
        if (pawn == null || !SessionIssuer.Allows(pawn.Faction, "Pawn claim")) return;
        if (SitterGuard.Refuses("Pawn claim")) return;
        if (pawn.Dead || pawn.Destroyed) return;
        if (Prepare(pawn) is not { } table) return;

        var clean = PawnClaimRule.CleanName(name);
        if (clean.Length == 0) return;
        if (!PawnClaimRule.CanClaim(table.CountFor(pawn.Faction.loadID), table.ClaimantOf(pawn.thingIDNumber) != null))
        {
            Log.Warning($"Pawn claim: refused, the colony holds {PawnClaimRule.MaxClaims} claims.");
            return;
        }

        table.Set(pawn.thingIDNumber, clean, pawn.Faction.loadID);
    }

    // The table to write, pruned, or null: not in a multifaction game, not in a command, or a pawn of no player faction.
    private static PawnClaimTable? Prepare(Pawn pawn)
    {
        if (Multiplayer.Client == null || !Multifaction || !Multiplayer.ExecutingCmds) return null;
        if (pawn.Faction == null || !pawn.Faction.IsPlayer) return null;

        var table = TableOrNull();
        if (table == null) return null;

        Prune(table, pawn.Faction.loadID);
        return table;
    }

    // Drops the claims of the command's own faction that ended: the pawn no longer resolves (not among the pawns of maps, caravans and travelling
    // transporters, nor among the world pawns), is dead, or is no longer in the faction the claim was made in. Every input
    // is synced state and the decision is the pure PawnClaimRule.ShouldDrop, so every client drops the same entries. It
    // runs inside the synced commands only and touches the command's own faction's entries only: another colony's pawns are on
    // its own clock, so reading them here could differ between clients. A load prunes nothing, so a joiner holds the saved table.
    private static void Prune(PawnClaimTable table, int factionId)
    {
        var pawns = new Dictionary<int, Pawn>();
        foreach (var pawn in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive)
            pawns[pawn.thingIDNumber] = pawn;
        foreach (var pawn in Find.WorldPawns.AllPawnsAliveOrDead)
            if (!pawns.ContainsKey(pawn.thingIDNumber))
                pawns[pawn.thingIDNumber] = pawn;

        table.DropWhereFaction(factionId, id =>
        {
            var resolved = pawns.TryGetValue(id, out var pawn);
            return PawnClaimRule.ShouldDrop(resolved, resolved && (pawn.Dead || pawn.Destroyed),
                resolved ? pawn.Faction?.loadID : null, table.FactionOf(id) ?? -1);
        });
    }
}
