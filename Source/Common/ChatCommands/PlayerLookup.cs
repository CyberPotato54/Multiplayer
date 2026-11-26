using System;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

public static class PlayerLookup
{
    /// <summary>
    /// Connections whose Username is null (a login in progress) are skipped. Order: an exact name, ignoring letter
    /// case, among connected players; then a substring match among joined players. Errors are the two texts of
    /// ChatCommandArgumentReader.TryParsePlayer.
    /// </summary>
    public static ServerPlayer? Find(MultiplayerServer server, string raw, out string? error)
    {
        var named = server.playerManager.Players.Where(p => p.Username != null).ToList();

        var exact = named.FirstOrDefault(p => string.Equals(p.Username, raw, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            error = null;
            return exact;
        }

        var matches = named
            .Where(p => p.HasJoined && p.Username.Contains(raw, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 1)
        {
            error = null;
            return matches[0];
        }

        error = matches.Count == 0
            ? "Couldn't find the player."
            : $"Player name '{raw}' is ambiguous: {string.Join(", ", matches.Select(p => p.Username))}.";
        return null;
    }
}
