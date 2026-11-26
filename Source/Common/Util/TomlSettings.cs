using System;
using System.Linq;
using System.IO;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common.Util;

public static class TomlSettings
{
    public static ServerSettings Load(string filename) => Parse(File.ReadAllText(filename));

    /// Reads settings from TOML text the way Load reads the file. Throws a FormatException for a value it refuses.
    /// The message is the rendered SettingsProblem and holds no value from the file.
    public static ServerSettings Parse(string text)
    {
        var problem = TryParse(text, out var settings);
        if (problem != null) throw new FormatException(problem.Render());
        return settings;
    }

    /// Reads the flat keys of settings.toml. Returns the first problem, or null. On a problem settings is a default
    /// ServerSettings. A flat unknown key and a table are ignored here; SettingsFile.Read reports tables.
    public static SettingsProblem? TryParse(string text, out ServerSettings settings,
        string fileName = "settings.toml")
    {
        var tables = TomlTables.Create(text, fileName);
        if (tables.Problem != null)
        {
            settings = new ServerSettings();
            return tables.Problem;
        }

        return ReadFlat(tables.Root, fileName, out settings);
    }

    internal static SettingsProblem? ReadFlat(TomlTable root, string fileName, out ServerSettings settings)
    {
        var toml = new TomlScribe
        {
            mode = TomlScribeMode.Loading,
            root = root
        };

        ScribeLike.provider = toml;

        settings = new ServerSettings();
        try
        {
            settings.ExposeData();
        }
        catch (SettingsProblemException e)
        {
            settings = new ServerSettings();
            return new SettingsProblem(fileName, null, null, e.Key, e.Kind);
        }

        if (settings.lan) settings.lanAddress = Endpoints.GetLocalIpAddress() ?? "127.0.0.1";

        return null;
    }

    public static void Save(ServerSettings settings, string filename) =>
        File.WriteAllText(filename, Serialize(settings));

    public static string Serialize(ServerSettings settings)
    {
        var toml = new TomlScribe { mode = TomlScribeMode.Saving };
        ScribeLike.provider = toml;

        settings.ExposeData();

        return Toml.FromModel(toml.root);
    }
}

class TomlScribe : ScribeLike.Provider
{
    public TomlTable root = new();
    public TomlScribeMode mode;

    public override void Look<T>(ref T value, string label, T defaultValue, bool forceSave)
    {
        if (mode == TomlScribeMode.Loading)
        {
            if (root.ContainsKey(label))
            {
                try
                {
                    if (typeof(T).IsEnum)
                        value = TomlEnum.Parse<T>(label, root[label]);
                    else if (root[label] is IConvertible convertible)
                        value = (T)convertible.ToType(typeof(T), null);
                    else
                        value = (T)root[label];
                }
                catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
                {
                    throw new SettingsProblemException(label, SettingsProblemKind.WrongType);
                }
            }
            else
            {
                value = defaultValue;
            }
        }
        else if (mode == TomlScribeMode.Saving)
        {
            if (typeof(T).IsEnum)
                root[label] = value.ToString()!;
            else
                root[label] = value;
        }
    }
}


// Case-insensitive; a flags enum takes comma separated names, as ToString writes them.
static class TomlEnum
{
    public static T Parse<T>(string label, object? raw)
    {
        var names = Enum.GetNames(typeof(T));

        if (raw is not string text || text.Trim().Length == 0)
            throw new SettingsProblemException(label, SettingsProblemKind.ValueNotAllowed);

        var parts = typeof(T).IsDefined(typeof(FlagsAttribute), false)
            ? text.Split(',').Select(p => p.Trim()).ToArray()
            : new[] { text.Trim() };

        // Enum.ToString writes "0" for a flags enum with no zero member, so that must load too.
        var isZeroFlags = typeof(T).IsDefined(typeof(FlagsAttribute), false) && text.Trim() == "0";

        foreach (var part in parts)
            if (!isZeroFlags && !names.Any(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase)))
                throw new SettingsProblemException(label, SettingsProblemKind.ValueNotAllowed);

        return isZeroFlags ? (T)Enum.ToObject(typeof(T), 0) : (T)Enum.Parse(typeof(T), string.Join(",", parts), true);
    }
}

/// A refused flat key, carried out of ExposeData to TomlSettings.TryParse. It holds the key and the kind, never the value.
sealed class SettingsProblemException(string key, SettingsProblemKind kind) : Exception(kind.ToString())
{
    public string Key { get; } = key;
    public SettingsProblemKind Kind { get; } = kind;
}

enum TomlScribeMode
{
    Saving,
    Loading
}
