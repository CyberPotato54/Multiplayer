using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Multiplayer.Common;

/// <summary>Applying a generation to Saved/: the two forms, the marker and the check that comes first.</summary>
public sealed partial class StandaloneHistory
{
    /// <summary>Saved/joinpoint.incomplete.</summary>
    public string MarkerPath => Path.Combine(SavedDir, StandalonePersistence.IncompleteJoinPointMarker);

    private string SavedFilePath(string relative) =>
        Path.Combine(SavedDir, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Null when generation id is in the index and passes its check; else the G27 reason.</summary>
    internal string? Verify(string id, out IReadOnlyList<GenerationSet.Entry> files)
    {
        if (!index.ContainsKey(id))
        {
            files = new List<GenerationSet.Entry>();
            return $"generation {id} does not exist";
        }
        return VerifyDirectory(Path.Combine(HistoryDir, id), id, out files);
    }

    /// <summary>
    /// Null when path/generation.toml is valid for the name id and every listed file has its size and SHA-256.
    /// Reads generation.toml again from disk and each file once. Writes nothing.
    /// </summary>
    internal string? VerifyDirectory(string path, string id, out IReadOnlyList<GenerationSet.Entry> files)
    {
        files = new List<GenerationSet.Entry>();
        var manifestPath = Path.Combine(path, GenerationManifest.FileName);
        string? text = null;
        if (File.Exists(manifestPath))
        {
            if (new FileInfo(manifestPath).Length > HistoryLimits.MaxManifestBytes) return "generation.toml is over 256 KiB";
            try { text = new UTF8Encoding(false).GetString(File.ReadAllBytes(manifestPath)); }
            catch (Exception) { text = ""; }
        }
        if (!GenerationManifest.TryParse(text!, id, out var manifest, out var reason)) return reason;

        var read = new List<GenerationSet.Entry>();
        foreach (var listed in manifest!.Files)
        {
            var full = Path.Combine(path, listed.Path.Replace('/', Path.DirectorySeparatorChar));
            byte[] data;
            try
            {
                if (!File.Exists(full)) return $"{listed.Path} is missing";
                data = File.ReadAllBytes(full);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"{listed.Path} is missing";
            }
            if (data.LongLength != listed.Bytes)
                return $"{listed.Path} has {data.LongLength.ToString(CultureInfo.InvariantCulture)} bytes and the manifest says {listed.Bytes.ToString(CultureInfo.InvariantCulture)}";
            var sha = HistoryText.Sha256Hex(data);
            if (!string.Equals(sha, listed.Sha256, StringComparison.Ordinal)) return $"{listed.Path} has another SHA-256";
            read.Add(new GenerationSet.Entry(listed.Path, data, sha));
        }
        files = read;
        return null;
    }

    /// <summary>point: a rollback's restore point, "" for none (GenerationMarker.Encode); null writes no field.</summary>
    internal void WriteMarker(MarkerWord word, string id, string? point = null) =>
        Files.WriteFile(MarkerPath, GenerationMarker.Encode(word, id, point), true);

    /// <summary>The marker as it is on disk, null when there is none. Throws when it exists and cannot be read.</summary>
    private MarkerState? MarkerOnDisk() =>
        File.Exists(MarkerPath) ? GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)) : null;

    /// <summary>
    /// The generation Saved/ is becoming: the one the marker on disk names with the word applying or restoring. Null
    /// when there is no marker, its word is applied (Saved/ is already whole) or it names no generation: the 4 byte
    /// form, and bytes that do not decode, which a start stops over whatever history holds. While it is not null, the
    /// next start finishes Saved/ from that generation, so it must stay in history/ and whole. Throws when the marker
    /// exists and cannot be read from disk (an I/O error), since it may then name any generation.
    /// </summary>
    internal string? MarkedGeneration() =>
        MarkerOnDisk() is { Form: MarkerForm.Named, Word: not MarkerWord.Applied } m ? m.Id : null;

    /// <summary>
    /// Overwrites the word with applied, then deletes the marker. A marker that is already gone is fine. Only a join point
    /// written at run time ends its marker this way (FinishFrom); start step 3 and restore step 3 set the word, announce
    /// what they finished and then delete the marker (FinishRollback, FinishJoinPoint).
    /// </summary>
    internal void EndMarker()
    {
        if (!File.Exists(MarkerPath)) return;
        Files.OverwriteMarkerWord(MarkerPath, MarkerWord.Applied);
        Files.DeleteFile(MarkerPath);
    }

    /// <summary>
    /// Writes the world files of the list into Saved/ and deletes every other world file of Saved/ (cut.bin included).
    /// Other files are not touched.
    /// </summary>
    internal void WriteWorldFiles(IReadOnlyList<GenerationSet.Entry> worldFiles)
    {
        Directory.CreateDirectory(SavedDir);
        Directory.CreateDirectory(Path.Combine(SavedDir, "maps"));
        foreach (var entry in worldFiles)
            Files.WriteFile(SavedFilePath(entry.Path), entry.Data, true);

        var keep = new HashSet<string>(worldFiles.Select(e => e.Path), StringComparer.Ordinal);
        foreach (var relative in SavedFiles())
            if (GenerationSet.IsWorldFile(relative) && !keep.Contains(relative))
                Files.DeleteFile(SavedFilePath(relative));
    }

    /// <summary>
    /// Makes Saved/ equal to the generation: writes every entry, deletes the world files it does not list and every
    /// other file it does not list that the walk would take. The marker is left to the caller (FinishRollback).
    /// </summary>
    internal void WriteRestoredFiles(IReadOnlyList<GenerationSet.Entry> files)
    {
        WriteWorldFiles(files.Where(f => GenerationSet.IsWorldFile(f.Path)).ToList());
        // The tick of a start's set-aside belongs to the log that start loaded, not to the restored world.
        StandalonePersistence.ForgetSetAsideFile(SavedDir);
        foreach (var entry in files.Where(f => !GenerationSet.IsWorldFile(f.Path)))
            Files.WriteFile(SavedFilePath(entry.Path), entry.Data, true);

        var keep = new HashSet<string>(files.Select(e => e.Path), StringComparer.Ordinal);
        foreach (var relative in SavedFiles())
        {
            if (keep.Contains(relative) || GenerationSet.IsWorldFile(relative) || GenerationSet.IsWalkSkipped(relative)) continue;
            if (GenerationManifest.CheckPath(relative) != null) continue;
            var full = SavedFilePath(relative);
            long length;
            try { length = new FileInfo(full).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (length > HistoryLimits.MaxOtherFileBytes) continue;
            Files.DeleteFile(full);
        }
    }

    // Relative paths of the regular files of Saved/, '/' separators. An entry that cannot be listed or read is left
    // out. That is fine for a foreign entry outside maps/. An entry that is maps/, lies under maps/ or has a world
    // file name could hide a stale world file, so it throws: the apply must not end its marker over it.
    private List<string> SavedFiles()
    {
        var found = new List<string>();
        if (!Directory.Exists(SavedDir)) return found;
        var leftOut = new List<GenerationSet.LeftOut>();
        GenerationSet.Collect(SavedDir, SavedDir.TrimEnd(Path.DirectorySeparatorChar).Length, found, leftOut);
        var blocking = leftOut.FirstOrDefault(l =>
            l.Path == "maps" || l.Path.StartsWith("maps/", StringComparison.Ordinal) || GenerationSet.IsWorldFile(l.Path));
        if (blocking != null)
            throw new IOException($"Saved/{blocking.Path} cannot be checked for stale world files: {blocking.Reason}");
        return found;
    }
}
