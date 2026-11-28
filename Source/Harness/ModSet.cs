using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Multiplayer.Harness;

/// A refusal of a mod set: the text is what the harness prints.
public sealed class ModSetException(string message) : Exception(message);

/// One line of modset.txt: the package id, where `modset import` copies the mod from, and whether the mod loads on a
/// windowed role only (RimHUD cannot run in a batch instance).
public sealed record ModSetMod(string Id, string Source, bool WindowedOnly);

/// modset.txt (A146): one mod per line in load order, `<package id> | <source> [| windowed-only]`. The source is
/// `workshop:<id>` (a folder of the Workshop content folder) or an absolute folder. Lines that start with # and empty
/// lines are skipped. The harness's own mods are loaded first and must not be listed.
public sealed record ModSetDefinition(IReadOnlyList<ModSetMod> Mods)
{
    public const string WorkshopPrefix = "workshop:";
    public const string WindowedOnlyFlag = "windowed-only";

    private static readonly HashSet<string> HarnessIds = new(
        InstanceTemplate.ActiveMods.Concat(InstanceTemplate.KnownExpansions), StringComparer.OrdinalIgnoreCase);

    public static ModSetDefinition Parse(string text)
    {
        var mods = new List<ModSetMod>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            var at = $"line {i + 1}";
            var fields = line.Split('|').Select(f => f.Trim()).ToArray();
            if (fields.Length > 3) throw new ModSetException($"{at}: too many fields");
            if (fields.Length < 2 || fields[0].Length == 0 || fields[1].Length == 0)
                throw new ModSetException($"{at}: needs an id and a source");

            var id = fields[0];
            var source = fields[1];
            if (!IsPackageId(id))
                throw new ModSetException($"{at}: {id} is not a package id (letters, digits, . _ - only)");
            if (HarnessIds.Contains(id))
                throw new ModSetException($"{at}: {id} is loaded by the harness already");
            if (mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) is { } first)
                throw new ModSetException($"{at}: {first.Id} is listed twice");
            if (source.StartsWith(WorkshopPrefix, StringComparison.OrdinalIgnoreCase)
                && !IsDigits(source.Substring(WorkshopPrefix.Length)))
                throw new ModSetException($"{at}: {source} needs a numeric Workshop id");

            var windowedOnly = false;
            if (fields.Length == 3)
            {
                if (fields[2] != WindowedOnlyFlag) throw new ModSetException($"{at}: unknown flag '{fields[2]}'");
                windowedOnly = true;
            }

            mods.Add(new ModSetMod(id, source, windowedOnly));
        }

        if (mods.Count == 0) throw new ModSetException("the definition has no mods");
        return new ModSetDefinition(mods);
    }

    private static bool IsPackageId(string id) =>
        id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool IsDigits(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);
}

/// The file count and the SHA-256 manifest of a mod folder: one line per file, `<path>\t<size>\t<sha256>`, paths
/// relative with forward slashes in ordinal order. Sha256 is the hash of those lines.
public sealed record ModFolderManifest(string Id, int FileCount, string Sha256, IReadOnlyList<string> Lines)
{
    public static ModFolderManifest Compute(string id, string dir, string? skipFile = null)
    {
        var lines = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(path => skipFile == null || Path.GetRelativePath(dir, path) != skipFile)
            .Select(path => (Rel: Path.GetRelativePath(dir, path).Replace('\\', '/'), Path: path))
            .OrderBy(f => f.Rel, StringComparer.Ordinal)
            .Select(f => $"{f.Rel}\t{new FileInfo(f.Path).Length}\t{HashFile(f.Path)}")
            .ToList();
        return new ModFolderManifest(id, lines.Count, HashText(lines), lines);
    }

    internal static string HashText(IEnumerable<string> lines) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n")))
            .ToLowerInvariant();

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}

/// A mod set read back and verified against its manifest: what a run loads.
public sealed class ModSet
{
    public const string InstalledPrefix = "ms-";

    private readonly IReadOnlyList<ModFolderManifest> manifests;

    internal ModSet(string name, IReadOnlyList<ModSetMod> mods, IReadOnlyList<ModFolderManifest> manifests)
    {
        Name = name;
        Mods = mods;
        this.manifests = manifests;
        Hash = ModFolderManifest.HashText(manifests.Select(ManifestLine));
    }

    public string Name { get; }
    public IReadOnlyList<ModSetMod> Mods { get; }

    /// SHA-256 of manifest.txt: every mod's id, file count and folder hash, in load order.
    public string Hash { get; }

    internal static string ManifestLine(ModFolderManifest m) => $"{m.Id}|{m.FileCount}|{m.Sha256}";

    public ModFolderManifest ManifestOf(string id) =>
        manifests.First(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// The folder of a mod in the game copy's Mods folder.
    public string InstalledFolder(string id) => $"{InstalledPrefix}{Name}-{id}";

    /// A windowed-only mod loads only when both roles are windowed. Multiplayer compares the mod lists of the two
    /// joiners and asks for a click on a mismatch, which nobody gives in an unattended run, so both roles always load
    /// the same list.
    public static bool LoadsWindowedOnly(LaunchMode a, LaunchMode b) =>
        a == LaunchMode.Windowed && b == LaunchMode.Windowed;

    /// The package ids both roles of the run load, in load order and in lower case as the game writes them.
    public IReadOnlyList<string> ActiveIds(LaunchMode a, LaunchMode b) =>
        Mods.Where(m => !m.WindowedOnly || LoadsWindowedOnly(a, b)).Select(m => m.Id.ToLowerInvariant()).ToList();

    public IReadOnlyList<string> DroppedIds(LaunchMode a, LaunchMode b) =>
        Mods.Where(m => m.WindowedOnly && !LoadsWindowedOnly(a, b)).Select(m => m.Id).ToList();

    /// The lines run.txt gets: the set, its hash, its size and the mods both roles dropped.
    public IReadOnlyList<string> RunLines(LaunchMode a, LaunchMode b)
    {
        var lines = new List<string> { $"modset={Name}", $"modsetHash={Hash}", $"modsetMods={Mods.Count}" };
        if (DroppedIds(a, b) is { Count: > 0 } dropped)
        {
            lines.Add($"modsetDroppedA={string.Join(",", dropped)}");
            lines.Add($"modsetDroppedB={string.Join(",", dropped)}");
        }

        return lines;
    }
}

/// modsets\<name>\: modset.txt, the imported copies and their manifests (A146).
public static class ModSetStore
{
    public const string MarkerFile = "harness-modset.txt";

    /// The Workshop content folder of RimWorld in the Steam library that holds steamGame:
    /// <library>\steamapps\common\<game> gives <library>\steamapps\workshop\content\294100. Both separators count, and
    /// the result keeps the one steamGame uses, so a Windows path gives the same folder on any OS. A steamGame whose
    /// parent is not common or whose grandparent is not steamapps (either case) is refused.
    public static string WorkshopFor(string steamGame)
    {
        var separators = new[] { '\\', '/' };
        var separator = steamGame.Contains('\\') ? '\\' : '/';
        var parts = steamGame.TrimEnd(separators).Split(separators);
        if (parts.Length < 4
            || !parts[^2].Equals("common", StringComparison.OrdinalIgnoreCase)
            || !parts[^3].Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            throw new ModSetException(
                $"steamGame '{steamGame}' is not a <Steam library>\\steamapps\\common\\RimWorld folder, give --workshop");

        return string.Join(separator, parts[..^2].Append("workshop").Append("content").Append("294100"));
    }

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static void CheckName(string name)
    {
        if (!RunLayout.IsPlainName(name)) throw new ModSetException($"a mod set needs a plain name, got '{name}'");
    }

    private static ModSetDefinition ReadDefinition(RunLayout layout, string name)
    {
        var path = layout.ModSetDefinitionPath(name);
        if (!File.Exists(path)) throw new ModSetException($"modset {name}: no definition at {path}");
        try
        {
            return ModSetDefinition.Parse(File.ReadAllText(path));
        }
        catch (ModSetException e)
        {
            throw new ModSetException($"modset {name}: {path} {e.Message}");
        }
    }

    /// Copies each mod of the definition from its source into modsets\<name>\mods\<id> and writes the manifests. The
    /// sources are only read. Nothing is written when a source is missing or has another package id. Returns the report
    /// lines.
    public static IReadOnlyList<string> Import(RunLayout layout, string name, string workshopDir)
    {
        CheckName(name);
        var definition = ReadDefinition(layout, name);

        var sources = new List<(ModSetMod Mod, string Dir)>();
        foreach (var mod in definition.Mods)
        {
            var dir = SourceDir(mod, workshopDir);
            if (!Directory.Exists(dir)) throw new ModSetException($"{mod.Id}: source {mod.Source} is missing ({dir})");
            var about = Path.Combine(dir, "About", "About.xml");
            if (!File.Exists(about)) throw new ModSetException($"{mod.Id}: {dir} has no About/About.xml");
            var found = PackageId(about);
            if (!string.Equals(found, mod.Id, StringComparison.OrdinalIgnoreCase))
                throw new ModSetException(
                    $"{mod.Id}: {dir} has package id {found ?? "none"}, the definition says {mod.Id}");
            if (Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length == 0)
                throw new ModSetException($"{mod.Id}: {dir} holds no files");
            sources.Add((mod, dir));
        }

        // The manifest goes first: a copy that stops half way leaves no manifest, so no run loads it.
        var manifestPath = layout.ModSetManifestPath(name);
        if (File.Exists(manifestPath)) File.Delete(manifestPath);
        var modsDir = layout.ModSetModsDir(name);
        if (Directory.Exists(modsDir)) Directory.Delete(modsDir, true);
        var perFile = Path.GetDirectoryName(layout.ModSetFileManifestPath(name, "x"))!;
        if (Directory.Exists(perFile)) Directory.Delete(perFile, true);
        Directory.CreateDirectory(perFile);

        var manifests = new List<ModFolderManifest>();
        foreach (var (mod, dir) in sources)
        {
            var target = Path.Combine(modsDir, mod.Id);
            BuildInstall.CopyTree(dir, target);
            var manifest = ModFolderManifest.Compute(mod.Id, target);
            // A source that changed during the copy (Steam updating an item) is not the copy.
            if (ModFolderManifest.Compute(mod.Id, dir).Sha256 != manifest.Sha256)
                throw new ModSetException(
                    $"{mod.Id}: {dir} changed while it was copied: run modset import {name} again");

            File.WriteAllText(layout.ModSetFileManifestPath(name, mod.Id), string.Join("\n", manifest.Lines) + "\n",
                Utf8NoBom);
            manifests.Add(manifest);
        }

        File.WriteAllText(manifestPath, string.Join("\n", manifests.Select(ModSet.ManifestLine)) + "\n", Utf8NoBom);

        var report = manifests.Select(m => $"{m.Id}: {m.FileCount} files, sha256 {m.Sha256}").ToList();
        var hash = ModFolderManifest.HashText(manifests.Select(ModSet.ManifestLine));
        report.Add($"modset {name}: {manifests.Count} mods, hash {hash}");
        return report;
    }

    private static string SourceDir(ModSetMod mod, string workshopDir)
    {
        if (mod.Source.StartsWith(ModSetDefinition.WorkshopPrefix, StringComparison.OrdinalIgnoreCase))
            return Path.Combine(workshopDir, mod.Source.Substring(ModSetDefinition.WorkshopPrefix.Length));
        if (!Path.IsPathRooted(mod.Source))
            throw new ModSetException($"{mod.Id}: source {mod.Source} needs an absolute folder or workshop:<id>");
        return mod.Source;
    }

    private static string? PackageId(string aboutPath)
    {
        try
        {
            return XDocument.Load(aboutPath).Root?.Element("packageId")?.Value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// Reads the set and checks every mod folder against the manifest. Throws a ModSetException that says what to do.
    public static ModSet Load(RunLayout layout, string name)
    {
        CheckName(name);
        var definition = ReadDefinition(layout, name);
        var manifestPath = layout.ModSetManifestPath(name);
        if (!File.Exists(manifestPath))
            throw new ModSetException($"modset {name}: no manifest at {manifestPath}: run modset import {name}");

        var recorded = new List<(string Id, int Files, string Sha)>();
        var lineNo = 0;
        foreach (var line in File.ReadAllLines(manifestPath))
        {
            lineNo++;
            if (line.Length == 0) continue;
            var f = line.Split('|');
            if (f.Length != 3 || !int.TryParse(f[1], out var files))
                throw new ModSetException(
                    $"modset {name}: manifest.txt line {lineNo} is not id|files|sha256: run modset import {name}");
            recorded.Add((f[0], files, f[2]));
        }

        foreach (var mod in definition.Mods)
            if (!recorded.Any(r => string.Equals(r.Id, mod.Id, StringComparison.OrdinalIgnoreCase)))
                throw new ModSetException($"modset {name}: {mod.Id} is not in the manifest: run modset import {name}");
        if (recorded.Count != definition.Mods.Count)
            throw new ModSetException($"modset {name}: the manifest lists {recorded.Count} mods and the definition " +
                                      $"lists {definition.Mods.Count}: run modset import {name}");
        if (!recorded.Select(r => r.Id)
                .SequenceEqual(definition.Mods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase))
            throw new ModSetException(
                $"modset {name}: the load order differs from the manifest: run modset import {name}");

        var found = new List<ModFolderManifest>();
        foreach (var (mod, record) in definition.Mods.Zip(recorded))
        {
            var dir = Path.Combine(layout.ModSetModsDir(name), mod.Id);
            if (!Directory.Exists(dir))
                throw new ModSetException($"modset {name}: {mod.Id} is missing at {dir}: run modset import {name}");
            var manifest = ModFolderManifest.Compute(mod.Id, dir);
            if (manifest.FileCount != record.Files || manifest.Sha256 != record.Sha)
                throw new ModSetException(
                    $"modset {name}: {mod.Id} no longer matches its manifest ({record.Files} files recorded, " +
                    $"{manifest.FileCount} found; first difference " +
                    $"{FirstDifference(layout, name, mod.Id, manifest)}): run modset import {name}");
            found.Add(manifest);
        }

        return new ModSet(name, definition.Mods, found);
    }

    /// The first path whose line differs from the per-file manifest the import wrote, or "unknown" without one.
    private static string FirstDifference(RunLayout layout, string name, string id, ModFolderManifest now)
    {
        var path = layout.ModSetFileManifestPath(name, id);
        if (!File.Exists(path)) return "unknown";
        var before = File.ReadAllLines(path).Where(l => l.Length > 0).ToDictionary(l => l.Split('\t')[0], l => l);
        var after = now.Lines.ToDictionary(l => l.Split('\t')[0], l => l);
        return before.Keys.Union(after.Keys).OrderBy(p => p, StringComparer.Ordinal)
                   .FirstOrDefault(p => before.GetValueOrDefault(p) != after.GetValueOrDefault(p)) ?? "unknown";
    }

    public const string ExclusiveRefusalPrefix = "the set is not installed in the game copy";
    public const string ChangedRefusalPrefix = "the set changed after it was verified";

    /// True for the texts of Install that are refusals (exit 4), false for errors.
    public static bool IsRefusal(string text) =>
        text.StartsWith(BuildInstall.RefusalPrefix, StringComparison.Ordinal)
        || text.StartsWith(ExclusiveRefusalPrefix, StringComparison.Ordinal)
        || text.StartsWith(ChangedRefusalPrefix, StringComparison.Ordinal);

    /// Puts the set's mods into the game copy's Mods folder as ms-<set>-<id>, each with a marker of what it holds, and
    /// removes the ms- folders of other sets. Every installed folder is hashed against the manifest, so a folder that
    /// was changed after the install is copied again; a folder that matches is left alone, so a run with nothing to
    /// change writes nothing. The caller holds the run lock. A run in a batch slot (exclusive false) shares the game
    /// copy with another run and so never writes: it refuses when a mod needs copying and leaves the folders of
    /// other sets alone. The set's own files are verified again here, under the lock. Null when installed, else the
    /// refusal or error text, as BuildInstall gives it.
    public static string? Install(RunLayout layout, ModSet set, string versionFolder, IProcessTable processes,
        bool exclusive = true)
    {
        try
        {
            if (Load(layout, set.Name).Hash != set.Hash)
                return $"{ChangedRefusalPrefix}: modset {set.Name} was imported again since the run read it";
        }
        catch (ModSetException e)
        {
            return $"{ChangedRefusalPrefix}: {e.Message}";
        }

        var gameDir = layout.GameDir(versionFolder);
        if (!Directory.Exists(gameDir)) return $"no game copy at {gameDir}";
        var mods = Path.Combine(gameDir, "Mods");

        var wanted = set.Mods.Select(m => set.InstalledFolder(m.Id)).ToHashSet(StringComparer.Ordinal);
        var stale = Directory.Exists(mods)
            ? Directory.GetDirectories(mods).Where(d => Path.GetFileName(d).StartsWith(ModSet.InstalledPrefix,
                StringComparison.Ordinal) && !wanted.Contains(Path.GetFileName(d))).ToList()
            : new List<string>();
        var toCopy = set.Mods.Where(m => !IsInstalled(Path.Combine(mods, set.InstalledFolder(m.Id)), set, m)).ToList();
        if (!exclusive)
        {
            return toCopy.Count == 0
                ? null
                : $"{ExclusiveRefusalPrefix} ({string.Join(", ", toCopy.Select(m => m.Id))}): run once with " +
                  "--exclusive to install it";
        }

        if (stale.Count == 0 && toCopy.Count == 0) return null;

        foreach (var process in processes.Named(Guard.GameName))
            if (process.ImagePath != null && Guard.IsUnder(process.ImagePath, layout.Root))
                return $"{BuildInstall.RefusalPrefix} (pid {process.Id})";

        try
        {
            foreach (var dir in stale) Directory.Delete(dir, true);
            foreach (var mod in toCopy)
            {
                var target = Path.Combine(mods, set.InstalledFolder(mod.Id));
                if (Directory.Exists(target)) Directory.Delete(target, true);
                BuildInstall.CopyTree(Path.Combine(layout.ModSetModsDir(set.Name), mod.Id), target);
                var manifest = set.ManifestOf(mod.Id);
                File.WriteAllText(Path.Combine(target, MarkerFile),
                    $"set={set.Name}\nid={mod.Id}\nfiles={manifest.FileCount}\nsha256={manifest.Sha256}\n", Utf8NoBom);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"could not install into {mods}: {e.Message}";
        }

        return null;
    }

    /// The installed folder holds exactly the manifest's files plus a marker that names the set and the hash.
    private static bool IsInstalled(string dir, ModSet set, ModSetMod mod)
    {
        var values = KeyValues.Read(Path.Combine(dir, MarkerFile));
        if (values == null) return false;
        var manifest = set.ManifestOf(mod.Id);
        if (values.GetValueOrDefault("set") != set.Name || values.GetValueOrDefault("id") != mod.Id
            || values.GetValueOrDefault("files") != manifest.FileCount.ToString()
            || values.GetValueOrDefault("sha256") != manifest.Sha256)
            return false;
        var found = ModFolderManifest.Compute(mod.Id, dir, MarkerFile);
        return found.FileCount == manifest.FileCount && found.Sha256 == manifest.Sha256;
    }
}
