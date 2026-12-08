#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Persistent;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// D7, the colony sitter in the simulation. The server's Sitters command writes the table of sitting players (player id to
/// the faction id of the colony he runs) into the game comp at the same point of the command order on every client, and the
/// game comp saves it, so a client that joins later holds the table a running client holds. A hosted game and a game
/// without multifaction never receive the command: the table stays empty and every guard returns at its first line.
///
/// <see cref="Refuses"/> is called from inside a synced command only. It judges by the executing command's own player id
/// and faction id (the server stamps both) and by the table, so every client refuses the same commands: a command is a
/// sitter's when his player id is listed AND the command carries the colony the table gives for him. A listed player who
/// acts under another faction is not a sitter for that command. It reads no local state: not the viewer's faction, map,
/// selection or username.
/// </summary>
public static class SitterGuard
{
    // The game comp is read through game?: Multiplayer.GameComp throws while game is null
    private static Dictionary<int, int>? Table => Multiplayer.game?.gameComp?.sitters;

    /// <summary>Whether any sitter is in the table. The first line of every guard that does work before it asks.</summary>
    public static bool Active => Table is { Count: > 0 };

    /// <summary>
    /// Whether the command that executes is on a map of a colony other than the command's own, judged by the command's own map
    /// (set by the map comp's command handler) and faction, never by the viewer's map. Only a sitter's refusal asks it.
    /// </summary>
    public static bool IsOnAnotherColonysMap()
    {
        if (AsyncTimeComp.executingCmdMap is not { } map) return false;
        var owner = MapRouting.OwnerOf(map);
        return owner != null && owner != SessionIssuer.ExecutingFaction;
    }

    private static readonly List<string> missingGuards = new();

    /// <summary>
    /// Guards whose target the game no longer has. Each one is logged as one error naming it; a missing guard leaves its
    /// refusal open, and the Take text promises it, so the owner can read this list (it is the whole signal: no window).
    /// </summary>
    public static IReadOnlyList<string> MissingGuards => missingGuards;

    public static void NoteMissing(string name)
    {
        if (!missingGuards.Contains(name)) missingGuards.Add(name);
    }

    /// <summary>Whether the player is in the table, and the colony he sits.</summary>
    public static bool IsSitter(int playerId, out int factionId)
    {
        factionId = -1;
        var table = Table;
        return table != null && table.TryGetValue(playerId, out factionId);
    }

    /// <summary>
    /// Whether the executing command is a sitter's. True also means the refusal is written: one log line on every client
    /// and, on the client that issued the command only, the message of <see cref="SitterTexts.Refused"/>. The caller then
    /// returns before it changes anything.
    /// </summary>
    public static bool Refuses(string what)
    {
        var table = Table;
        if (table == null || table.Count == 0) return false;
        if (!SessionIssuer.Applies) return false;
        if (!SitterSimRules.IsSittingFor(table, SessionIssuer.executingPlayerId, SessionIssuer.executingFactionId))
            return false;

        var factionId = SessionIssuer.executingFactionId!.Value;
        Log.Warning(SitterTexts.RefusedLog(what, factionId));
        Show(factionId);
        return true;
    }

    // The message for the player whose command it was: the acting client only, never while a catch-up simulates.
    private static void Show(int factionId)
    {
        if (!TickPatch.currentExecutingCmdIssuedBySelf || TickPatch.Simulating) return;

        Messages.Message(SitterTexts.Refused(OwnerName(factionId)), MessageTypeDefOf.RejectInput, false);
    }

    // Display only: the first connected player of the colony who is not the sitter, or null (the text then says the owner).
    private static string? OwnerName(int factionId)
    {
        var players = Multiplayer.session?.players;
        if (players == null) return null;

        foreach (var p in players)
            if (p.factionId == factionId && p.id != SessionIssuer.executingPlayerId)
                return p.username;

        return null;
    }

    /// <summary>
    /// The interface only question: is the local player a sitter of the faction? It reads the saved table and the local
    /// player, so it may colour a button and nothing else.
    /// </summary>
    public static bool LocalIsSitterOf(Faction? faction)
    {
        if (faction == null || Multiplayer.Client == null || Multiplayer.session == null) return false;
        var table = Table;
        return table != null && table.Count > 0 && table.TryGetValue(Multiplayer.session.playerId, out var sat) &&
               sat == faction.loadID;
    }

    /// <summary>The handler of the Sitters command: the table is replaced by the command's table.</summary>
    public static void Apply(ScheduledCommand cmd) => ApplyPayload(cmd.data, cmd.playerId, cmd.factionId);

    /// <summary>
    /// Replaces the table by the payload. Only the server writes it: a command that names a player or a faction is ignored,
    /// and so is a malformed payload (the table stays as it was). Both rules read the command's own fields, so every
    /// client does the same.
    /// </summary>
    public static bool ApplyPayload(byte[] data, int playerId, int factionId)
    {
        var comp = Multiplayer.game?.gameComp;
        if (comp == null) return false;

        if (playerId != ScheduledCommand.NoPlayer || factionId != ScheduledCommand.NoFaction)
        {
            Log.Warning("Sitters: ignored a table that names a player or a faction.");
            return false;
        }

        if (!SitterSimRules.TryReplace(comp.sitters, data))
        {
            Log.Warning("Sitters: ignored a malformed table, the table stays as it was.");
            return false;
        }

        return true;
    }
}
