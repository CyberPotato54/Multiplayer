using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>Play-style presets of settings.toml: keys that a file supplies when it does not set them itself.</summary>
public static class SettingsPresets
{
    public sealed record Key(string Table, string Name, object Value);

    public sealed record Preset(string Name, string Title, string Summary, IReadOnlyList<Key> Keys);

    public static readonly IReadOnlyList<Preset> All = new[]
    {
        new Preset("coop", "Co-op night", "One shared clock, everyone online at the same time.", new[]
        {
            new Key("", "asyncTime", false), new Key("", "multifaction", false),
            new Key("", "timeControl", "EveryoneControls"), new Key("", "pauseOnJoin", true),
            new Key("lag", "waitSeconds", 0L), new Key("offline", "holdMaps", false),
            new Key("offline", "mapSpeed", "Everyone"),
        }),
        new Preset("dropin", "Drop-in world", "Every player has a colony on its own clock and drops in when it likes.", new[]
        {
            new Key("", "asyncTime", true), new Key("", "multifaction", true),
            new Key("", "timeControl", "EveryoneControls"), new Key("", "pauseOnJoin", false),
            new Key("lag", "waitSeconds", 20L), new Key("offline", "holdMaps", true),
            new Key("offline", "mapSpeed", "Owners"),
        }),
    };

    public static IEnumerable<string> Names => All.Select(p => p.Name);

    public static Preset? Find(string? name) => All.FirstOrDefault(p => p.Name == name);

    /// <summary>
    /// Puts the preset's keys into the parsed file where the file has none. Returns a problem for a preset name that does not exist or
    /// is not text, else null. A table that exists but is not a table is left alone (the table reader reports it).
    /// </summary>
    internal static SettingsProblem? Apply(TomlTable root, string fileName)
    {
        if (!root.TryGetValue("preset", out var value)) return null;
        if (value is not string name)
            return new SettingsProblem(fileName, null, null, "preset", SettingsProblemKind.WrongType);
        if (name.Length == 0) return null;
        var preset = Find(name);
        if (preset == null) return new SettingsProblem(fileName, null, null, "preset", SettingsProblemKind.ValueNotAllowed);

        foreach (var key in preset.Keys)
        {
            if (key.Table.Length == 0)
            {
                if (!root.ContainsKey(key.Name)) root[key.Name] = key.Value;
                continue;
            }
            if (!root.TryGetValue(key.Table, out var existing))
            {
                existing = new TomlTable();
                root[key.Table] = existing;
            }
            if (existing is TomlTable table && !table.ContainsKey(key.Name)) table[key.Name] = key.Value;
        }
        return null;
    }

    /// <summary>The first-run window: copies the flat values of a preset into the settings it will upload and records the name. "" is Custom.</summary>
    public static void ApplyFlat(ServerSettings settings, string name)
    {
        var preset = Find(name);
        settings.preset = preset?.Name ?? "";
        if (preset == null) return;
        foreach (var key in preset.Keys.Where(k => k.Table.Length == 0))
            switch (key.Name)
            {
                case "asyncTime": settings.asyncTime = (bool)key.Value; break;
                case "multifaction": settings.multifaction = (bool)key.Value; break;
                case "pauseOnJoin": settings.pauseOnJoin = (bool)key.Value; break;
                case "timeControl": settings.timeControl = (TimeControl)Enum.Parse(typeof(TimeControl), (string)key.Value); break;
            }
    }
}
