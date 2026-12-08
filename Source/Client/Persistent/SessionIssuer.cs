#nullable enable
using Multiplayer.API;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>A session whose synced commands only the players of one faction may send (<see cref="SessionIssuer"/>).</summary>
public interface IIssuerOwnedSession
{
    /// <summary>The faction whose players may act in the session. Null lets nobody act in a multifaction game.</summary>
    Faction? IssuerOwner { get; }
}

/// <summary>
/// v0.1.2: the windows of shared sessions only let the owner's players act, but a modified client can send the synced
/// commands directly. The check judges by the executing command's own faction id (cmd.factionId, which the server
/// stamps from the sending player), recorded by AsyncTimeComp.ExecuteCmd and AsyncWorldTimeComp.ExecuteCmd, and not by
/// Faction.OfPlayer: the faction push leaves OfPlayer unchanged for an unset, unknown or non-player id, and a world
/// command is not forced, so OfPlayer can be the map owner's or the local player's faction. The id and the faction list
/// are the same on every client, so every client refuses the same commands. A call while no command executes (the
/// simulation, for example while ticking) is not a command and passes. Without a client or without multifaction there
/// is one player faction and every command passes.
/// </summary>
public static class SessionIssuer
{
    /// <summary>The faction id of the command that is executing, or null while no command is executing.</summary>
    public static int? executingFactionId;

    /// <summary>Records the faction id of the command about to run. The result goes to <see cref="LeaveCommand"/>.</summary>
    public static int? EnterCommand(int factionId)
    {
        var previous = executingFactionId;
        executingFactionId = factionId;
        return previous;
    }

    public static void LeaveCommand(int? previous) => executingFactionId = previous;

    /// <summary>
    /// The player id of the command that is executing (cmd.playerId, stamped by the server from the sending connection), or
    /// null while no command is executing. It is set and cleared where <see cref="executingFactionId"/> is. It names the author
    /// in texts, and since D7 the sitter guard reads it: the server stamps it, so every client reads the same value, and the
    /// guard judges it with the saved sitter table (SitterGuard), never with a local fact.
    /// </summary>
    public static int? executingPlayerId;

    /// <summary>Records the player id of the command about to run. The result goes to <see cref="LeavePlayer"/>.</summary>
    public static int? EnterPlayer(int playerId)
    {
        var previous = executingPlayerId;
        executingPlayerId = playerId;
        return previous;
    }

    public static void LeavePlayer(int? previous) => executingPlayerId = previous;

    /// <summary>
    /// The faction of the command that is executing (resolved from its own faction id, never from Faction.OfPlayer), or
    /// null while no command executes or when the id names no faction. Allows judges by the same value.
    /// </summary>
    public static Faction? ExecutingFaction => executingFactionId is { } id ? FactionOf(id) : null;

    // Read through game?: Multiplayer.GameComp throws while game is null
    public static bool Applies => Multiplayer.Client != null && Multiplayer.game?.gameComp is { multifaction: true };

    /// <summary>
    /// Whether the faction of the running command may act for <paramref name="owner"/>. A refusal logs one warning that
    /// names <paramref name="what"/>, the command's faction id and the load id of the owner's faction.
    /// </summary>
    public static bool Allows(Faction? owner, string what)
    {
        if (!Applies) return true;
        if (executingFactionId is not { } id) return true;

        var issuer = ExecutingFaction;
        if (issuer is { IsPlayer: true } && owner != null && owner == issuer) return true;

        Log.Warning($"{what}: refused a command from faction {id}, the owner's faction is {Id(owner)}.");
        return false;
    }

    public static bool Allows(IIssuerOwnedSession session) =>
        Allows(session.IssuerOwner,
            session is Session s ? $"{session.GetType().Name} {s.SessionId}" : session.GetType().Name);

    // The faction with this load id, or null for the unset id and for an id no faction has
    private static Faction? FactionOf(int id)
    {
        var list = Find.FactionManager.AllFactionsListForReading;
        for (var i = 0; i < list.Count; i++)
            if (list[i].loadID == id)
                return list[i];
        return null;
    }

    private static string Id(Faction? faction) => faction?.loadID.ToString() ?? "none";
}
