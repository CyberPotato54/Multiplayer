using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

public static class GenerationId
{
    public static readonly Regex Pattern = new(@"^[0-9]{6,9}-[0-9]{8}T[0-9]{6}Z\z");

    private const string TimeFormat = "yyyyMMdd'T'HHmmss'Z'";

    public static string Format(int seq, DateTime utc) =>
        seq.ToString("D6", CultureInfo.InvariantCulture) + "-" +
        utc.ToUniversalTime().ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static bool TryParse(string id, out int seq, out DateTime utc)
    {
        seq = 0;
        utc = default;
        if (id == null || !Pattern.IsMatch(id)) return false;
        var dash = id.IndexOf('-');
        if (!int.TryParse(id.Substring(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out seq)) return false;
        return DateTime.TryParseExact(id.Substring(dash + 1), TimeFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
    }

    /// <summary>The leading digits of any "seq-..." name, .tmp and .del included.</summary>
    public static int? SeqOfEntry(string directoryName)
    {
        if (directoryName == null) return null;
        var i = 0;
        while (i < directoryName.Length && directoryName[i] >= '0' && directoryName[i] <= '9') i++;
        if (i == 0 || i > 9 || i >= directoryName.Length || directoryName[i] != '-') return null;
        return int.TryParse(directoryName.Substring(0, i), NumberStyles.None, CultureInfo.InvariantCulture, out var seq)
            ? seq
            : null;
    }
}

public sealed record ManifestFile(string Path, long Bytes, string Sha256);

public sealed record GenerationManifest(int Format, string Id, int Seq, string Kind, bool Staged, DateTime CreatedUtc,
    int Tick, string Issuer, string IssuerState, string ServerVersion, string ModsHash, string Request, long Bytes,
    IReadOnlyList<ManifestFile> Files, string Label = "")
{
    public const string FileName = "generation.toml";

    private static readonly Regex SegmentPattern = new(@"^[A-Za-z0-9._-]+\z");
    private const string CreatedFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public string ToToml()
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append("format = ").Append(Format.ToString(inv)).Append('\n');
        sb.Append("id = ").Append(TomlText.Quote(Id)).Append('\n');
        sb.Append("seq = ").Append(Seq.ToString(inv)).Append('\n');
        sb.Append("kind = ").Append(TomlText.Quote(Kind)).Append('\n');
        sb.Append("staged = ").Append(Staged ? "true" : "false").Append('\n');
        sb.Append("createdUtc = ").Append(TomlText.Quote(CreatedUtc.ToUniversalTime().ToString(CreatedFormat, inv))).Append('\n');
        sb.Append("tick = ").Append(Tick.ToString(inv)).Append('\n');
        sb.Append("issuer = ").Append(TomlText.Quote(Issuer)).Append('\n');
        sb.Append("issuerState = ").Append(TomlText.Quote(IssuerState)).Append('\n');
        sb.Append("serverVersion = ").Append(TomlText.Quote(ServerVersion)).Append('\n');
        sb.Append("modsHash = ").Append(TomlText.Quote(ModsHash)).Append('\n');
        sb.Append("request = ").Append(TomlText.Quote(Request)).Append('\n');
        sb.Append("bytes = ").Append(Bytes.ToString(inv)).Append('\n');
        if (Label.Length > 0) sb.Append("label = ").Append(TomlText.Quote(Label)).Append('\n');
        foreach (var file in Files)
        {
            sb.Append("\n[[file]]\n");
            sb.Append("path = ").Append(TomlText.Quote(file.Path)).Append('\n');
            sb.Append("bytes = ").Append(file.Bytes.ToString(inv)).Append('\n');
            sb.Append("sha256 = ").Append(TomlText.Quote(file.Sha256)).Append('\n');
        }
        return sb.ToString();
    }

    public static bool TryParse(string text, string directoryName, out GenerationManifest? manifest, out string reason)
    {
        manifest = null;
        reason = "";
        if (text == null)
        {
            reason = "generation.toml is missing";
            return false;
        }
        if (Encoding.UTF8.GetByteCount(text) > HistoryLimits.MaxManifestBytes)
        {
            reason = "generation.toml is over 256 KiB";
            return false;
        }

        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (Exception)
        {
            reason = "generation.toml does not parse";
            return false;
        }

        if (!root.TryGetValue("format", out var formatValue) || formatValue is not long format)
        {
            reason = "format is missing";
            return false;
        }
        if (format != 1)
        {
            reason = $"format {format.ToString(CultureInfo.InvariantCulture)} is not 1";
            return false;
        }

        if (!Read<string>(root, "id", out var id, out reason)) return false;
        if (!Read<long>(root, "seq", out var seq, out reason)) return false;
        if (!Read<string>(root, "kind", out var kind, out reason)) return false;
        if (!Read<bool>(root, "staged", out var staged, out reason)) return false;
        if (!Read<string>(root, "createdUtc", out var createdText, out reason)) return false;
        if (!Read<long>(root, "tick", out var tick, out reason)) return false;
        if (!Read<string>(root, "issuer", out var issuer, out reason)) return false;
        if (!Read<string>(root, "issuerState", out var issuerState, out reason)) return false;
        if (!Read<string>(root, "serverVersion", out var serverVersion, out reason)) return false;
        if (!Read<string>(root, "modsHash", out var modsHash, out reason)) return false;
        if (!Read<string>(root, "request", out var request, out reason)) return false;
        if (!Read<long>(root, "bytes", out var bytes, out reason)) return false;

        if (id != directoryName)
        {
            reason = $"id {id} differs from the directory name";
            return false;
        }
        if (seq < 0 || seq > int.MaxValue || tick < int.MinValue || tick > int.MaxValue
            || !DateTime.TryParseExact(createdText, CreatedFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
        {
            reason = "generation.toml does not parse";
            return false;
        }

        var files = new List<ManifestFile>();
        if (root.TryGetValue("file", out var fileValue))
        {
            if (fileValue is not TomlTableArray array)
            {
                reason = "generation.toml does not parse";
                return false;
            }
            foreach (var entry in array)
            {
                if (!Read<string>(entry, "path", out var path, out reason)) return false;
                if (!Read<long>(entry, "bytes", out var fileBytes, out reason)) return false;
                if (!Read<string>(entry, "sha256", out var sha, out reason)) return false;
                files.Add(new ManifestFile(path, fileBytes, sha));
            }
        }

        var problem = CheckFiles(files);
        if (problem != null)
        {
            reason = problem;
            return false;
        }

        // Optional (v0.1.2). A value that is not a label reads as no label, so a damaged line never loses a generation.
        var label = root.TryGetValue("label", out var labelValue) && labelValue is string labelText
            ? CheckpointLabel.Normalize(labelText) ?? ""
            : "";
        if (CheckpointLabel.IsReserved(label)) label = "";

        manifest = new GenerationManifest(1, id, (int)seq, kind, staged, created, (int)tick, issuer, issuerState,
            serverVersion, modsHash, request, bytes, files, label);
        return true;
    }

    private static bool Read<T>(TomlTable table, string key, out T value, out string reason)
    {
        value = default!;
        reason = "";
        if (!table.TryGetValue(key, out var raw) || raw is not T typed)
        {
            reason = $"{key} is missing";
            return false;
        }
        value = typed;
        return true;
    }

    /// <summary>Null when the path rule holds, else the G27 reason.</summary>
    public static string? CheckPath(string path)
    {
        var broken = $"path \"{path}\" breaks the path rule";
        if (string.IsNullOrEmpty(path)) return broken;
        var segments = path.Split('/');
        if (segments.Length > HistoryLimits.MaxPathSegments) return broken;
        foreach (var segment in segments)
            if (segment == "." || segment == ".." || !SegmentPattern.IsMatch(segment))
                return broken;
        // The commit file is written last into the generation directory and must not be a listed file (G18, G19).
        if (segments.Length == 1 && string.Equals(path, FileName, StringComparison.OrdinalIgnoreCase)) return broken;
        return null;
    }

    /// <summary>The count first, then each path in order: the rule, then a repeat.</summary>
    public static string? CheckFiles(IReadOnlyList<ManifestFile> files)
    {
        if (files.Count > HistoryLimits.MaxGenerationFiles)
            return $"it lists {files.Count.ToString(CultureInfo.InvariantCulture)} files, more than {HistoryLimits.MaxGenerationFiles.ToString(CultureInfo.InvariantCulture)}";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var problem = CheckPath(file.Path);
            if (problem != null) return problem;
            if (!seen.Add(file.Path)) return $"path \"{file.Path}\" is listed twice";
        }
        return null;
    }
}

/// <summary>The one writer of TOML string values (D16).</summary>
public static class TomlText
{
    public static string Quote(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (char.IsControl(c)) sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}

public enum MarkerWord { Applying, Restoring, Applied }

public enum MarkerForm { Named, Reliability, Unreadable }

/// <summary>
/// Point is the restore point field of a rollback's marker (spec 3.3, "The marker"): null when the marker has none (a
/// join point's marker, or a rollback's marker from before the design pass hist-sm), "" when the rollback kept no
/// restore point ("-" on disk), else the id of the prerestore generation that holds the world it replaces.
/// </summary>
public sealed record MarkerState(MarkerForm Form, MarkerWord? Word, string? Id, string? Point = null);

public static class GenerationMarker
{
    public const int Length = 64;

    private static string WordText(MarkerWord word) => word switch
    {
        MarkerWord.Applying => "applying ",
        MarkerWord.Restoring => "restoring",
        _ => "applied  ",
    };

    public static byte[] WordBytes(MarkerWord word) => Encoding.ASCII.GetBytes(WordText(word));

    /// <summary>
    /// The word, a space, the id, then for a rollback a space and its restore point (point "" is written "-"), spaces
    /// up to byte 62 and a line feed. Two ids of the longest form fill bytes 0 to 62 exactly.
    /// </summary>
    public static byte[] Encode(MarkerWord word, string id, string? point = null)
    {
        var bytes = new byte[Length];
        for (var i = 0; i < Length - 1; i++) bytes[i] = (byte)' ';
        WordBytes(word).CopyTo(bytes, 0);
        var text = point == null ? id : id + " " + (point.Length == 0 ? "-" : point);
        Encoding.ASCII.GetBytes(text).CopyTo(bytes, 10);
        bytes[Length - 1] = (byte)'\n';
        return bytes;
    }

    public static MarkerState Decode(byte[] data)
    {
        var unreadable = new MarkerState(MarkerForm.Unreadable, null, null);
        if (data == null) return unreadable;
        if (data.Length == 4) return new MarkerState(MarkerForm.Reliability, null, null);
        if (data.Length != Length || data[Length - 1] != (byte)'\n' || data[9] != (byte)' ') return unreadable;
        foreach (var b in data)
            if (b > 0x7e || (b < 0x20 && b != (byte)'\n')) return unreadable;
        var wordText = Encoding.ASCII.GetString(data, 0, 9);
        MarkerWord? word = null;
        foreach (MarkerWord candidate in Enum.GetValues(typeof(MarkerWord)))
            if (WordText(candidate) == wordText) word = candidate;
        if (word == null) return unreadable;
        var text = Encoding.ASCII.GetString(data, 10, Length - 1 - 10).TrimEnd(' ');
        var space = text.IndexOf(' ');
        var id = space < 0 ? text : text.Substring(0, space);
        var field = space < 0 ? null : text.Substring(space + 1);
        if (!GenerationId.Pattern.IsMatch(id)) return unreadable;
        if (field != null && field != "-" && !GenerationId.Pattern.IsMatch(field)) return unreadable;
        var point = field == "-" ? "" : field;
        // The id, and the restore point after one space, are followed by spaces only: the bytes must be exactly what
        // Encode makes.
        var expected = Encode(word.Value, id, point);
        for (var i = 0; i < Length; i++)
            if (expected[i] != data[i]) return unreadable;
        return new MarkerState(MarkerForm.Named, word, id, point);
    }
}
