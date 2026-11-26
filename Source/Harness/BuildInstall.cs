using System.Text;

namespace Multiplayer.Harness;

/// builds\<sha>\build.txt: key=value lines.
public sealed record BuildInfo(string Sha, string Short, string ModVersion)
{
    public static BuildInfo? Read(string buildDir)
    {
        var values = KeyValues.Read(Path.Combine(buildDir, "build.txt"));
        if (values == null) return null;
        return new BuildInfo(values.GetValueOrDefault("sha", ""), values.GetValueOrDefault("short", ""),
            values.GetValueOrDefault("modVersion", ""));
    }
}

/// game\<v>\Mods\Multiplayer\harness-build.txt.
public sealed record InstalledBuild(string Sha, string ModVersion)
{
    public const string FileName = "harness-build.txt";

    public static InstalledBuild? Read(string modDir)
    {
        var values = KeyValues.Read(Path.Combine(modDir, FileName));
        if (values == null || !values.TryGetValue("sha", out var sha)) return null;
        return new InstalledBuild(sha, values.GetValueOrDefault("modVersion", ""));
    }
}

internal static class KeyValues
{
    public static Dictionary<string, string>? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var values = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(path))
        {
            var split = line.IndexOf('=');
            if (split > 0) values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
        }

        return values;
    }
}

/// prepare-build (spec 3.2, deviation 7): puts a built mod into the game copy.
public static class BuildInstall
{
    /// The refusal text that starts a refusal (exit 4); any other text is an error (exit 3).
    public const string RefusalPrefix = "a harness game runs";

    /// Null when installed, else the refusal or error text.
    public static string? Install(RunLayout layout, string sha, string versionFolder, IProcessTable processes)
    {
        foreach (var process in processes.Named(Guard.GameName))
            if (process.ImagePath != null && Guard.IsUnder(process.ImagePath, layout.Root))
                return $"{RefusalPrefix} (pid {process.Id})";

        var buildDir = layout.BuildDir(sha);
        var source = Path.Combine(buildDir, "mod");
        var info = BuildInfo.Read(buildDir);
        if (!Directory.Exists(source) || info == null) return $"no build at {buildDir}";

        var target = layout.ModDir(versionFolder);
        try
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            CopyTree(source, target);
            File.WriteAllText(Path.Combine(target, InstalledBuild.FileName),
                $"sha={sha}\nmodVersion={info.ModVersion}\n", new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"could not install into {target}: {e.Message}";
        }

        return null;
    }

    internal static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
