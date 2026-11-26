using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// How server texts name a colony: by its players, never by its faction id. A colony with no members reads "colony 17
/// (no members)". The verbs follow the number of players, so a text reads "ben is away" and "ben and cid are away".
/// </summary>
public sealed class ColonyLabel
{
    private ColonyLabel(string colony, string lead, string who, bool plural)
    {
        Colony = colony;
        Lead = lead;
        Who = who;
        Plural = plural;
    }

    /// <summary>The colony inside a sentence: "ben and cid's colony" or "colony 17 (no members)".</summary>
    public string Colony { get; }

    /// <summary>The colony at the start of a sentence: the same, with a capital for the no-members form.</summary>
    public string Lead { get; }

    /// <summary>The players: "ben", "ben and cid" or, for a colony with no members, "its players".</summary>
    public string Who { get; }

    public bool Plural { get; }

    public string Is => Plural ? "are" : "is";
    public string Plays => Plural ? "play" : "plays";
    public string Leaves => Plural ? "leave" : "leaves";

    /// <summary>The label of a colony with these player names, in the order given.</summary>
    public static ColonyLabel Build(int factionId, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
            return new ColonyLabel($"colony {factionId} (no members)", $"Colony {factionId} (no members)", "its players",
                true);

        var who = JoinNames(names);
        var colony = $"{who}'s colony";
        return new ColonyLabel(colony, colony, who, names.Count > 1);
    }

    /// <summary>The label of a colony as the server knows it now (the faction memory and the accounts).</summary>
    public static ColonyLabel Of(MultiplayerServer server, int factionId) =>
        Build(factionId, PlayerNames(server, factionId));

    /// <summary>A colony's member names: the account's name, else the name in the game, else the key.</summary>
    public static List<string> PlayerNames(MultiplayerServer server, int factionId) =>
        server.factionMemory?.MembersOf(factionId).Select(key => DisplayName(server, key)).ToList() ?? [];

    public static string DisplayName(MultiplayerServer server, string key) =>
        server.accounts?.Find(key)?.Name ?? server.PlayingPlayers.FirstOrDefault(p => p.Identity?.Key == key)
            ?.Username ?? key;

    /// <summary>"ben", "ben and cid", "ben, cid and dan".</summary>
    public static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]
    };
}
