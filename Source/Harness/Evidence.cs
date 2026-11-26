using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// What a run that did not pass leaves behind for a reader (spec 3.7, D6). The copies go into evidence\ in the run
/// folder. The server's history\ folder holds one full world copy per join point and is never copied.
public static class Evidence
{
    public const string FolderName = "evidence";

    private static readonly string[] Roles = { "a", "b" };

    /// Copies the evidence and returns what was copied, as paths relative to evidence\ with '/' separators (a folder
    /// ends in '/'). Nothing is created when there is nothing to copy.
    public static IReadOnlyList<string> Collect(string runDir)
    {
        var target = Path.Combine(runDir, FolderName);
        var copied = new List<string>();
        var server = Path.Combine(runDir, "server");

        CopyFile(Path.Combine(server, "server.log"), target, "server.log", copied);
        CopyFile(Path.Combine(server, "syncstats.log"), target, "syncstats.log", copied);
        CopyDir(Path.Combine(server, "Saved"), target, "Saved", copied);
        CopyDir(Path.Combine(server, "desyncs"), target, "desyncs", copied);
        CopyFile(Path.Combine(server, "status.json"), target, "status.json", copied);

        foreach (var role in Roles)
        {
            var instance = RunLayout.InstanceDir(runDir, role);
            CopyFile(Path.Combine(instance, "Player.log"), target, $"{role}/Player.log", copied);
            CopyFile(Path.Combine(RunLayout.HarnessDir(runDir, role), "events.log"), target, $"{role}/events.log",
                copied);
            CopyFile(Path.Combine(RunLayout.HarnessDir(runDir, role), "digest.log"), target, $"{role}/digest.log",
                copied);
            var harness = RunLayout.HarnessDir(runDir, role);
            if (Directory.Exists(harness))
                foreach (var save in Directory.GetFiles(harness, "save-*").OrderBy(f => f, StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(save);
                    if (SaveFiles.IsSaveFile(name))
                        CopyFile(save, target, $"{role}/{name}", copied);
                }
            var desyncs = Path.Combine(instance, "MpDesyncs");
            if (Directory.Exists(desyncs))
                foreach (var zip in Directory.GetFiles(desyncs, "Desync-*.zip").OrderBy(f => f, StringComparer.Ordinal))
                    CopyFile(zip, target, $"{role}/MpDesyncs/{Path.GetFileName(zip)}", copied);
        }

        CopyFile(Path.Combine(runDir, "run.txt"), target, "run.txt", copied);
        return copied;
    }

    private static void CopyFile(string source, string target, string relative, List<string> copied)
    {
        if (!File.Exists(source)) return;
        var destination = Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        // The server may still hold its log open for writing.
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write);
        input.CopyTo(output);
        copied.Add(relative);
    }

    private static void CopyDir(string source, string target, string relative, List<string> copied)
    {
        if (!Directory.Exists(source)) return;
        var destination = Path.Combine(target, relative);
        CopyTree(source, destination);
        copied.Add(relative + "/");
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new FileStream(Path.Combine(destination, Path.GetFileName(file)), FileMode.Create,
                FileAccess.Write);
            input.CopyTo(output);
        }

        foreach (var dir in Directory.GetDirectories(source))
            CopyTree(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
}
