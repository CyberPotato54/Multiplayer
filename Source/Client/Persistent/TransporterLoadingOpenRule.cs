#nullable enable
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// v0.1.2: the pods a loading session may be opened on. The interface offers the Load gizmo for the local player's own
/// pods only (TransporterLoadingGate disables it for pods of another colony in a multifaction game), so a command that
/// opens a session on other pods is refused. The rule reads the command's faction id and the faction of each pod's
/// parent, which are synced state, so every client answers the same. A call while no command executes (the simulation)
/// passes the faction test, as for every owner check.
/// </summary>
public static class TransporterLoadingOpenRule
{
    public const string OtherColonyReason = "This transport pod belongs to another colony.";
    public const string NobodyOnMapReason = "Your colony has nobody on this map.";

    /// <summary>Whether the command may open a loading session on <paramref name="transporters"/>. A refusal logs one warning.</summary>
    public static bool Allows(List<CompTransporter>? transporters)
    {
        if (transporters == null || transporters.Count == 0)
        {
            Log.Warning("Transporter loading: refused a session without transporters.");
            return false;
        }

        for (var i = 0; i < transporters.Count; i++)
        {
            if (transporters[i]?.parent == null)
            {
                Log.Warning("Transporter loading: refused a session with a transporter that has no building.");
                return false;
            }
        }

        for (var i = 0; i < transporters.Count; i++)
        {
            var parent = transporters[i].parent;

            // A pod of a faction: the sender's own only. SessionIssuer.Allows refuses a null owner, so a pod or shuttle
            // with no faction is handled below.
            if (parent.Faction != null)
            {
                if (!SessionIssuer.Allows(parent.Faction, "Transporter loading")) return false;
                continue;
            }

            // No faction (a quest or permit shuttle, an unclaimed pod): vanilla shows its Load gizmo to everyone
            // (CompShuttle.ShowLoadingGizmos), so a colony that is on its map may open the session, and nobody else.
            // Without a command executing (the simulation) or in a single faction game this passes.
            if (!SessionIssuer.Applies || SessionIssuer.executingFactionId == null) continue;

            var sender = SessionIssuer.ExecutingFaction;
            if (sender is { IsPlayer: true } && FactionOnMap.IsOn(sender, parent.Map)) continue;

            Log.Warning($"Transporter loading: refused a command from faction {SessionIssuer.executingFactionId} for a transporter with no faction on a map it is not on.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Interface only: why the Load gizmo of <paramref name="transporter"/> is disabled for a player of
    /// <paramref name="local"/>, or null when it stays enabled. A pod of the player's own faction is enabled, a pod of
    /// another faction is disabled, and a pod with no faction is enabled when the player's faction is on its map (the
    /// command side allows the same). Never in a single faction game or without a client.
    /// </summary>
    public static string? DisabledReason(CompTransporter? transporter, Faction? local)
    {
        if (!SessionIssuer.Applies || transporter?.parent == null) return null;

        var faction = transporter.parent.Faction;
        if (faction != null) return faction == local ? null : OtherColonyReason;
        return FactionOnMap.IsOn(local, transporter.parent.Map) ? null : NobodyOnMapReason;
    }
}
