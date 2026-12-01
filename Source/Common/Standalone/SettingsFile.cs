using Multiplayer.Common.Util;

namespace Multiplayer.Common;

/// <summary>The result of reading settings.toml: the flat keys, the tables and the first problem.</summary>
public sealed class SettingsRead
{
    public ServerSettings Flat = new();
    public StandaloneSettings Tables = StandaloneSettings.Default;
    public SettingsProblem? Problem;
}

public static class SettingsFile
{
    /// <summary>
    /// Reads the flat keys and the tables of a settings.toml text. A syntax error, a refused flat value, a refused
    /// table value, an unknown key in a claimed table and an unclaimed table each give a Problem. For the first three
    /// Flat and Tables are the defaults. The call has no side effect on any server.
    /// </summary>
    public static SettingsRead Read(string text, string fileName = "settings.toml")
    {
        var tables = TomlTables.Create(text, fileName);
        if (tables.Problem != null)
            return new SettingsRead { Problem = tables.Problem };

        var presetProblem = SettingsPresets.Apply(tables.Root, fileName);
        if (presetProblem != null)
            return new SettingsRead { Problem = presetProblem };

        var problem = TomlSettings.ReadFlat(tables.Root, fileName, out var flat);
        if (problem != null)
            return new SettingsRead { Problem = problem };

        var standalone = StandaloneSettings.Read(tables);
        return new SettingsRead { Flat = flat, Tables = standalone, Problem = tables.Finish() };
    }
}
