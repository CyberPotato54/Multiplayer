using System;

namespace Multiplayer.Common;

// Whether the standalone server must refuse to start when settings.toml is missing, instead of
// entering open bootstrap mode where the first connection configures it.
public static class ServerRequireSettings
{
    public const string EnvVar = "MP_REQUIRE_SETTINGS";

    // Unset, empty, "0" and "false" (any case, surrounding spaces ignored) leave it off. Any other value turns it on,
    // so a value such as "yes" or "on" fails closed.
    public static bool IsEnabled(string? value)
    {
        var trimmed = value?.Trim();
        return !string.IsNullOrEmpty(trimmed) && trimmed != "0" &&
               !string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase);
    }
}
