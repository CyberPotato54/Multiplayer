using System.Globalization;
using System.IO;

namespace Multiplayer.Harness.Shared;

/// <summary>The names of the canonical save files and how they are written (G60). The driver writes them and the
/// orchestrator reads them, so both build the names here.</summary>
public static class SaveFiles
{
    /// <summary>The suffixes of the two saves of a round trip.</summary>
    public const string Before = "-before";

    public const string After = "-after";

    private const string Prefix = "save-";
    private const string ShaExtension = ".sha";
    private const string XmlExtension = ".xml.gz";

    /// <summary>save-&lt;tick&gt;&lt;suffix&gt;, the name without its extension.</summary>
    public static string Stem(int tick, string suffix = "") =>
        Prefix + tick.ToString(CultureInfo.InvariantCulture) + suffix;

    /// <summary>The hash file of a save: save-&lt;tick&gt;&lt;suffix&gt;.sha.</summary>
    public static string Sha(int tick, string suffix = "") => Stem(tick, suffix) + ShaExtension;

    /// <summary>The XML dump of a save: save-&lt;tick&gt;&lt;suffix&gt;.xml.gz.</summary>
    public static string Xml(int tick, string suffix = "") => Stem(tick, suffix) + XmlExtension;

    /// <summary>A final save file name. The temporary name of a write in progress is not one.</summary>
    public static bool IsSaveFile(string fileName) =>
        fileName.StartsWith(Prefix, StringComparison.Ordinal) &&
        (fileName.EndsWith(ShaExtension, StringComparison.Ordinal) ||
         fileName.EndsWith(XmlExtension, StringComparison.Ordinal));

    /// <summary>Writes the file under a temporary name in its folder and renames it when the write is done, so the
    /// path holds a whole file or none (a process killed mid-write leaves only the temporary name). A failure while
    /// the temporary file is written removes it and leaves an earlier file at the path as it was.</summary>
    public static void WriteWhole(string path, Action<Stream> write)
    {
        var temporary = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                write(stream);
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temporary, path);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            throw;
        }
    }
}
