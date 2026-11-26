using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Harness;

/// The files every instance's data folder starts with (G17, D2).
public static class InstanceTemplate
{
    public const string PrefsTemplateFile = "Prefs.windowed.xml";
    public const string ModSettingsFile = "Mod_Multiplayer_Multiplayer.xml";

    public static readonly IReadOnlyList<string> ActiveMods = new[]
    {
        "zetrith.prepatcher", "brrainz.harmony", "ludeon.rimworld", "ludeon.rimworld.royalty",
        "ludeon.rimworld.ideology", "ludeon.rimworld.biotech", "ludeon.rimworld.anomaly",
        "ludeon.rimworld.odyssey", ForkIds.PackageIdLower,
    };

    public static readonly IReadOnlyList<string> KnownExpansions = new[]
    {
        "ludeon.rimworld", "ludeon.rimworld.royalty", "ludeon.rimworld.ideology", "ludeon.rimworld.biotech",
        "ludeon.rimworld.anomaly", "ludeon.rimworld.odyssey",
    };

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// The mod settings the harness pins (D2). The game's own file wraps the block in a SettingsBlock root.
    public static string ModSettingsXml(string saveOnQuit = "Never") => string.Join("\r\n",
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
        "<SettingsBlock>",
        "  <ModSettings Class=\"Multiplayer.Client.MpSettings\">",
        "    <autoReconnect>False</autoReconnect>",
        "    <autoResync>False</autoResync>",
        $"    <saveOnQuit>{saveOnQuit}</saveOnQuit>",
        "  </ModSettings>",
        "</SettingsBlock>",
        "");

    public static string ModsConfigXml(string versionLine) => ModsConfigXml(versionLine, null, LaunchMode.Batch, LaunchMode.Batch);

    /// The harness's mods first, then the mods of the set the run loads, in the set's order (A146). Both roles of a
    /// run get the same list.
    public static string ModsConfigXml(string versionLine, ModSet? modSet, LaunchMode modeA, LaunchMode modeB)
    {
        var lines = new List<string>
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
            "<ModsConfigData>",
            $"  <version>{versionLine}</version>",
            "  <activeMods>",
        };
        lines.AddRange(ActiveMods.Concat(modSet?.ActiveIds(modeA, modeB) ?? Array.Empty<string>())
            .Select(id => $"    <li>{id}</li>"));
        lines.Add("  </activeMods>");
        lines.Add("  <knownExpansions>");
        lines.AddRange(KnownExpansions.Select(id => $"    <li>{id}</li>"));
        lines.Add("  </knownExpansions>");
        lines.Add("</ModsConfigData>");
        lines.Add("");
        return string.Join("\r\n", lines);
    }

    /// Writes Config\ModsConfig.xml and Config\Mod_Multiplayer_Multiplayer.xml, and in windowed mode Config\Prefs.xml
    /// copied from the template. Batch mode writes no Prefs.xml. A mod set adds its mods to ModsConfig.xml.
    public static void Write(string dataDir, string versionLine, LaunchMode mode, string prefsTemplatePath,
        ModSet? modSet = null, LaunchMode modeA = LaunchMode.Batch, LaunchMode modeB = LaunchMode.Batch,
        string saveOnQuit = "Never")
    {
        var config = Path.Combine(dataDir, "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "ModsConfig.xml"), ModsConfigXml(versionLine.Trim(), modSet, modeA, modeB),
            Utf8NoBom);
        File.WriteAllText(Path.Combine(config, ModSettingsFile), ModSettingsXml(saveOnQuit), Utf8NoBom);
        if (mode == LaunchMode.Windowed)
            File.Copy(prefsTemplatePath, Path.Combine(config, "Prefs.xml"), true);
    }
}
