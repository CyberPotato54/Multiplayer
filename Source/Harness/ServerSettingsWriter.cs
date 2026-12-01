using System.Globalization;
using Multiplayer.Common;

namespace Multiplayer.Harness;

/// ExtraToml holds tables only (Plan 4, Task 16): the writer appends it after the flat keys. A flat key in it would
/// repeat one of G19's (debugMode and pauseOnJoin among them) and the server would not start.
/// ServerAutosaveMinutes above 0 (item 8a, `run --server-autosave M`) adds the table [history] with autosaveMinutes
/// after ExtraToml, which must then hold no [history] table of its own.
/// AllowUnsafeActions (design 7.2) writes allowUnsafeActions = true for a scenario that tests a guarded action; false
/// writes nothing, which is the server's default.
/// DesyncHeal (drift healing) writes the table [desync] with heal after [history]; null writes nothing. A server that does
/// not know the table stops at start, so the rig sets it only for a build whose server knows it (ServerBuildProbe).
/// HealsPerHour above 0 adds that key to the table.
public sealed record ServerSettingsSpec(int Port, bool Multifaction, bool AsyncTime, StandaloneDesyncCheck Mode,
    float AutosaveInterval = 0f, AutosaveUnit AutosaveUnit = AutosaveUnit.Days, string? Password = null,
    bool DebugMode = false, string? ExtraToml = null, string? TimeControl = null, int ServerAutosaveMinutes = 0,
    bool AllowUnsafeActions = false, bool? DesyncHeal = null, int HealsPerHour = 0);

/// The server\settings.toml of a run (G19): exactly these keys, every other key at its default.
public static class ServerSettingsWriter
{
    public static string Toml(ServerSettingsSpec spec)
    {
        var extra = spec.ExtraToml;
        if (!string.IsNullOrEmpty(extra))
        {
            var first = extra.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l[0] != '#');
            if (first != null && first[0] != '[')
                throw new ArgumentException("ExtraToml holds tables only, its first line is a flat key", nameof(spec));
            if (spec.ServerAutosaveMinutes > 0 && extra.Split('\n').Any(l => l.Trim() == "[history]"))
                throw new ArgumentException("ExtraToml holds a [history] table, so the server autosave cannot add one",
                    nameof(spec));
        }

        var lines = new List<string>
        {
            "gameName = \"Harness\"",
            "direct = true",
            $"directAddress = \"127.0.0.1:{spec.Port.ToString(CultureInfo.InvariantCulture)}\"",
            "lan = false",
            $"hasPassword = {(spec.Password != null ? "true" : "false")}",
        };
        if (spec.Password != null) lines.Add($"password = \"{spec.Password}\"");
        lines.Add($"multifaction = {Bool(spec.Multifaction)}");
        lines.Add($"asyncTime = {Bool(spec.AsyncTime)}");
        // Debug mode needs the dev mode scope Everyone: the default HostOnly would want an admin (CommandHandler.cs).
        lines.Add($"debugMode = {Bool(spec.DebugMode)}");
        if (spec.DebugMode) lines.Add("devModeScope = \"Everyone\"");
        // Rig rows R-GUARD (its "on" run) and R-MONO-END need the guarded actions live. Written only when true, so every
        // other run's settings text stays as it was.
        if (spec.AllowUnsafeActions) lines.Add("allowUnsafeActions = true");
        lines.Add("pauseOnJoin = false");
        lines.Add($"autosaveInterval = {spec.AutosaveInterval.ToString("0.0", CultureInfo.InvariantCulture)}");
        lines.Add($"autosaveUnit = \"{spec.AutosaveUnit}\"");
        lines.Add($"standaloneDesyncCheck = \"{spec.Mode}\"");
        // A world key: the server reads it for its checks, the clients' saved game keeps the hosting value (Task 17c).
        if (spec.TimeControl != null)
        {
            if (!TimeControls.Contains(spec.TimeControl))
                throw new ArgumentException("timeControl must be EveryoneControls, LowestWins or HostOnly, got '" +
                                            spec.TimeControl + "'", nameof(spec));
            lines.Add($"timeControl = \"{spec.TimeControl}\"");
        }
        lines.Add("");
        var text = string.Join("\n", lines);
        if (!string.IsNullOrEmpty(extra)) text += extra;
        if (spec.ServerAutosaveMinutes > 0)
        {
            if (!text.EndsWith('\n')) text += "\n";
            text += "[history]\nautosaveMinutes = " +
                    spec.ServerAutosaveMinutes.ToString(CultureInfo.InvariantCulture) + "\n";
        }

        if (spec.DesyncHeal is { } heal)
        {
            if (extra != null && extra.Split('\n').Any(l => l.Trim() == "[desync]"))
                throw new ArgumentException("ExtraToml holds a [desync] table, so the heal switch cannot add one", nameof(spec));
            if (!text.EndsWith('\n')) text += "\n";
            text += "[desync]\nheal = " + Bool(heal) + "\n";
            if (spec.HealsPerHour > 0)
                text += "healsPerHour = " + spec.HealsPerHour.ToString(CultureInfo.InvariantCulture) + "\n";
        }

        return text;
    }

    public static readonly IReadOnlyList<string> TimeControls = new[] { "EveryoneControls", "LowestWins", "HostOnly" };

    private static string Bool(bool value) => value ? "true" : "false";
}
