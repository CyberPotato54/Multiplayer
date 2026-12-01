using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Harness;

/// What `run --desync-table` says about the installed build's server: `auto` scans the assemblies, `on` and `off`
/// state the answer (for a build the scan misjudges, such as an obfuscated one).
public enum DesyncTableChoice { Auto, On, Off }

/// What the server of an installed build understands in settings.toml. A table the server does not know stops it at start
/// (Server.cs, SettingsFile.Read), so the rig writes a table only for a server that knows it.
public static class ServerBuildProbe
{
    /// The key the drift healing build added to the [desync] table; its text is in the assembly that reads the table.
    public const string DesyncMarker = "healsPerHour";

    /// The refusal of a row that needs the heal switch on a build whose server lacks the table.
    public const string NeedsTableText =
        "the row needs a server with the [desync] table (heal), and the installed build's server lacks it";

    /// Parses the value of `--desync-table`; null means the option was not given (auto).
    public static bool TryParseChoice(string? text, out DesyncTableChoice choice)
    {
        choice = DesyncTableChoice.Auto;
        if (text == null) return true;
        switch (text)
        {
            case "auto": return true;
            case "on": choice = DesyncTableChoice.On; return true;
            case "off": choice = DesyncTableChoice.Off; return true;
            default: return false;
        }
    }

    /// Whether the server knows the [desync] table: the stated choice, or the scan for `auto` (run only then).
    public static bool Knows(DesyncTableChoice choice, Func<bool> scan) => choice switch
    {
        DesyncTableChoice.On => true,
        DesyncTableChoice.Off => false,
        _ => scan()
    };

    /// The heal switch the rig writes: what the row asks for, else `false` on a Log row when the server knows the table
    /// (so every other Log row keeps its meaning once the server heals by default), else nothing.
    public static bool? EffectiveHeal(bool? rowHeal, bool tableKnown, StandaloneDesyncCheck mode)
    {
        if (rowHeal != null) return rowHeal;
        return tableKnown && mode == StandaloneDesyncCheck.Log ? false : null;
    }

    /// True when a dll or exe in the folder holds the text as a .NET string literal (UTF-16) or as UTF-8.
    public static bool KnowsDesyncTable(string serverDir)
    {
        if (!Directory.Exists(serverDir)) return false;
        var utf16 = Encoding.Unicode.GetBytes(DesyncMarker);
        var utf8 = Encoding.UTF8.GetBytes(DesyncMarker);
        foreach (var file in Directory.EnumerateFiles(serverDir, "*.*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                continue;
            var bytes = File.ReadAllBytes(file);
            if (bytes.AsSpan().IndexOf(utf16) >= 0 || bytes.AsSpan().IndexOf(utf8) >= 0) return true;
        }

        return false;
    }
}
