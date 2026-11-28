namespace Multiplayer.Harness;

/// Where the harness keeps its files under the harness root (spec 3.14).
public sealed class RunLayout(string root)
{
    /// The folder in the user's profile folder that is the harness root when nothing else names one.
    public const string DefaultFolderName = "rwmp-harness";

    /// The root of last resort: rwmp-harness in the user's profile folder (%USERPROFILE% on Windows).
    public static string DefaultRoot =>
        DefaultRootIn(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// rwmp-harness in the given profile folder. An empty profile folder throws FormatException, because a relative
    /// root would follow the working folder.
    public static string DefaultRootIn(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile))
            throw new FormatException("no harness root: give --root or set MP_HARNESS_ROOT");
        return Path.Combine(profile, DefaultFolderName);
    }

    /// The root of a build that tools/harness/build.sh wrote: mp-harness runs from <root>\builds\<short>\harness, so
    /// the root is three folders up. Null for any other folder, such as the test runner's or a development build's.
    public static string? InstalledRoot(string baseDirectory)
    {
        var harness = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory)));
        var builds = harness.Parent?.Parent;
        if (!harness.Name.Equals("harness", StringComparison.OrdinalIgnoreCase)
            || builds == null || !builds.Name.Equals("builds", StringComparison.OrdinalIgnoreCase)
            || builds.Parent == null)
            return null;
        return builds.Parent.FullName;
    }

    public string Root { get; } = root;
    public string ConfigPath => Path.Combine(Root, "harness.toml");
    public string BusyPath => Path.Combine(Root, "BUSY");
    public string LockPath => Path.Combine(Root, "harness.lock");
    public string RegistryPendingPath => Path.Combine(Root, "registry.pending");
    public string RegistryBaselinePath => Path.Combine(Root, "registry-baseline.txt");
    public string RunsDir => Path.Combine(Root, "runs");

    /// The lock files, slot records and registry session of two runs at once (concurrentRuns = 2). Nothing in it needs
    /// cleaning: the OS frees a lock when its process dies, and a stale record exempts nothing.
    public string LocksDir => Path.Combine(Root, "locks");
    public string SlotLockPath(int slot) => Path.Combine(LocksDir, $"slot-{slot}.lock");
    public string SlotRecordPath(int slot) => Path.Combine(LocksDir, $"slot-{slot}.txt");
    public string RegistryLockPath => Path.Combine(LocksDir, "registry.lock");
    public string RegistrySessionPath => Path.Combine(LocksDir, "registry.session");

    /// A seed name is plain (IsPlainName), so it is safe in a file name.
    public string SeedLockPath(string seed) => Path.Combine(LocksDir, $"seed-{seed}.lock");

    public string GameDir(string versionFolder) => Path.Combine(Root, "game", versionFolder);
    public string ModDir(string versionFolder) => Path.Combine(GameDir(versionFolder), "Mods", "Multiplayer");
    public string BuildDir(string sha) => Path.Combine(Root, "builds", sha);

    /// A named mod set (A146): modsets\<name>\modset.txt, the imported copies in mods\<id>, manifest.txt and the
    /// per-file manifests in manifests\<id>.txt.
    public string ModSetDir(string name) => Path.Combine(Root, "modsets", name);
    public string ModSetDefinitionPath(string name) => Path.Combine(ModSetDir(name), "modset.txt");
    public string ModSetModsDir(string name) => Path.Combine(ModSetDir(name), "mods");
    public string ModSetManifestPath(string name) => Path.Combine(ModSetDir(name), "manifest.txt");
    public string ModSetFileManifestPath(string name, string id) => Path.Combine(ModSetDir(name), "manifests", id + ".txt");

    public string SeedZip(string name) => Path.Combine(Root, "seeds", name, "seed.zip");
    public string SeedText(string name) => Path.Combine(Root, "seeds", name, "seed.txt");

    /// The ids and values a run on the seed learned (plan variables, Part C of the economy plan).
    public string SeedFacts(string name) => Path.Combine(Root, "seeds", name, "facts.txt");

    /// G67: a name that may become a path part: not empty, with no separator, no ':' and no "..".
    public static bool IsPlainName(string name) =>
        name.Length > 0
        && name.IndexOfAny(new[] { '/', '\\', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ':' }) < 0
        && !name.Contains("..", StringComparison.Ordinal);

    /// Creates and returns runs\yyyyMMdd-HHmmss-scenario, or runs\yyyyMMdd-HHmmss-tag-scenario for a batch slot's tag
    /// (s1, s2): a slot runs one run at a time, so the tag keeps two runs started in the same second apart. The tag
    /// sits after the time stamp, so PruneRuns still reads the first 15 characters and names still sort by time.
    public string NewRunDir(DateTime utc, string scenario, string? tag = null)
    {
        var name = tag == null ? $"{utc:yyyyMMdd-HHmmss}-{scenario}" : $"{utc:yyyyMMdd-HHmmss}-{tag}-{scenario}";
        var dir = Path.Combine(RunsDir, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// The first whitespace-separated token of Version.txt, for example "1.6.4871" from "1.6.4871 rev590".
    public static string VersionFolder(string versionTxt) =>
        versionTxt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    public static string InstanceDir(string runDir, string role) => Path.Combine(runDir, role);
    public static string HarnessDir(string runDir, string role) => Path.Combine(InstanceDir(runDir, role), "harness");
}
