using System.IO.Compression;
using Multiplayer.Common;

namespace Tests.Harness;

/// Builds a replay zip and a Saved directory in a temp folder (S1 Task 5).
public sealed class SavedFixture : IDisposable
{
    public SavedFixture()
    {
        Dir = Path.Combine(Path.GetTempPath(), "saved-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
    }

    public string Dir { get; }

    public string In(string name) => Path.Combine(Dir, name);

    /// A command file: the int32 count, then bytes the loader's tick scan ignores.
    public static byte[] Cmds(int count, byte fill) =>
        BitConverter.GetBytes(count).Concat(Enumerable.Repeat(fill, 5)).ToArray();

    public static byte[] Info(int start, int end, int faction = 16) =>
        ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = faction, multifaction = true, asyncTime = true,
            sections = [new ReplaySection(start, end)]
        });

    /// Maps 0 and 3 with saves and commands, 2 world commands, 4 map commands, an info section (40, 1200).
    public string BuildReplayZip(string name = "orig.zip")
    {
        var path = In(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, bytes) in new[]
                 {
                     ("info", Info(40, 1200)), ("world/000_save", new byte[] { 1, 2, 3 }),
                     ("world/000_cmds", Cmds(2, 7)), ("maps/000_0_save", new byte[] { 4, 5 }),
                     ("maps/000_0_cmds", Cmds(1, 8)), ("maps/000_3_save", new byte[] { 6 }),
                     ("maps/000_3_cmds", Cmds(3, 9))
                 })
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes, 0, bytes.Length);
        }

        return path;
    }

    /// Seeds a Saved directory from the replay zip and returns the Saved directory (the one holding world.dat).
    public string SeedSaved(string zipPath, string folder = "seeded")
    {
        var persistence = new StandalonePersistence(In(folder));
        persistence.SeedFromSaveZip(zipPath);
        return persistence.SavedDir;
    }

    public void Dispose()
    {
        try { Directory.Delete(Dir, true); }
        catch (IOException) { }
    }
}
