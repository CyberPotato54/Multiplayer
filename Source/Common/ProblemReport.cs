using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public enum ReportKind : byte { Desync, Disconnect }

/// <summary>
/// What a report states about the problem. Host is the server's host without the port (ConnectionText.HostOf). Reason
/// is the name of the disconnect reason. Text is what the server sent or the window showed.
/// </summary>
public sealed record ReportFacts(DateTime Utc, ReportKind Kind, string GameBuild, string? ServerBuild, string? Reason,
    string? Text, int? Tick, string? Host, string? Note = null);

public static class ReportTexts
{
    public const string Button = "Make a report";
    public const string Written = "The report is in the MpLogs folder, and a summary line is on the clipboard.";
    public const string Failed = "The report could not be written. The game log names the cause.";

    public const string QuickRepeatLine =
        "Automatic resync is off: two desyncs within 10 minutes. Make a report and send it to the server owner.";

    public const string CapLine =
        "Automatic resync is off: it ran 3 times in this game session. Make a report and send it to the server owner.";
}

/// <summary>
/// The text of a problem report: the file name, the summary line that goes on the clipboard, the report.txt body and
/// the pruning rule. Every text field passes HistoryText.Clean, and the server's text loses rich-text tags too. The
/// facts hold no password, key, verifier or port.
/// </summary>
public static class ProblemReport
{
    public const int Keep = 10;
    private const string Unknown = "unknown";

    public static string FileName(DateTime local) =>
        "report-" + local.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";

    public static string Summary(ReportFacts f)
    {
        var what = f.Kind == ReportKind.Desync ? "desync" : "disconnected";
        var reason = f.Kind == ReportKind.Disconnect && !string.IsNullOrEmpty(f.Reason)
            ? $" ({Clean(f.Reason)})"
            : "";
        var tick = f.Tick is { } t ? $" at tick {t.ToString(CultureInfo.InvariantCulture)}" : "";
        return $"Multiplayer report {Stamp(f.Utc)}: {what}{reason}{tick}. Server build {Build(f.ServerBuild)}, " +
               $"game build {Build(f.GameBuild)}.";
    }

    public static string Body(ReportFacts f)
    {
        var sb = new StringBuilder();
        Line(sb, "Time", Stamp(f.Utc));
        Line(sb, "Kind", f.Kind.ToString());
        Line(sb, "Game build", Build(f.GameBuild));
        Line(sb, "Server build", Build(f.ServerBuild));
        if (!string.IsNullOrEmpty(f.Host)) Line(sb, "Server", Clean(f.Host));
        if (!string.IsNullOrEmpty(f.Reason)) Line(sb, "Reason", Clean(f.Reason));
        if (!string.IsNullOrEmpty(f.Text)) Line(sb, "Text", Clean(RejoinTarget.StripTags(f.Text)));
        if (f.Tick is { } t) Line(sb, "Tick", t.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(f.Note)) Line(sb, "Note", Clean(f.Note));
        return sb.ToString();
    }

    /// <summary>The names of the reports beyond the newest <see cref="Keep"/>.</summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<(string Name, DateTime Written)> reports) =>
        reports.OrderByDescending(r => r.Written).ThenByDescending(r => r.Name, StringComparer.Ordinal)
            .Skip(Keep).Select(r => r.Name).ToList();

    /// <summary>
    /// report-[time].zip, or report-[time]-2.zip, -3 and so on when a report of the same second exists.
    /// </summary>
    public static string UniqueFileName(DateTime local, Func<string, bool> exists)
    {
        var name = FileName(local);
        if (!exists(name)) return name;
        var stem = name.Substring(0, name.Length - ".zip".Length);
        for (var n = 2; ; n++)
        {
            var candidate = $"{stem}-{n}.zip";
            if (!exists(candidate)) return candidate;
        }
    }

    /// <summary>The newest zip written at or after the start of this game run, or null.</summary>
    public static string? NewestSince(IEnumerable<(string Name, DateTime Written)> zips, DateTime startedUtc)
    {
        var newest = zips.Where(z => z.Written.ToUniversalTime() >= startedUtc.ToUniversalTime())
            .OrderByDescending(z => z.Written).ThenByDescending(z => z.Name, StringComparer.Ordinal)
            .Select(z => z.Name).FirstOrDefault();
        return newest;
    }

    private const string KnownFileEndings = "cs|dll|xml|txt|log|json|toml|md|py|js|cpp|c|h|ini|yml|yaml|cfg|so|exe";

    private static readonly Regex[] PortPatterns =
    {
        // [::1]:30502
        new(@"(\[[0-9A-Fa-f:.]+\]):\d{2,5}\b", RegexOptions.Compiled),
        // 203.0.113.5:30502
        new(@"\b(\d{1,3}(?:\.\d{1,3}){3}):\d{2,5}\b", RegexOptions.Compiled),
        // play.example.net:30502 (not file.cs:123)
        new(@"\b((?:[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?\.)+(?!(?:" + KnownFileEndings +
            @")\b)[A-Za-z]{2,}):\d{2,5}\b", RegexOptions.Compiled),
        // localhost:30502
        new(@"\b(localhost):\d{2,5}\b", RegexOptions.Compiled | RegexOptions.IgnoreCase),
    };

    /// <summary>
    /// Removes the port from a server address in a log: the current server's own address (knownConnect, as
    /// "lnl:host:port"), an IPv4 address, a bracketed IPv6 address, a host name with a dotted ending and localhost. Times
    /// such as 12:34:56 and file:line such as Log.cs:123 stay. Other forms of address are not found.
    /// </summary>
    public static string RedactPorts(string? text, string? knownConnect)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = text!;

        var host = ConnectionText.HostOf(knownConnect);
        if (host != null && knownConnect!.StartsWith("lnl:", StringComparison.Ordinal))
        {
            var endpoint = knownConnect.Substring("lnl:".Length);
            // An IPv6 text that 0.1.2 saved without brackets has the host in brackets and the endpoint without them.
            var oldIPv6 = host.StartsWith("[", StringComparison.Ordinal) && !endpoint.StartsWith("[", StringComparison.Ordinal);
            if (endpoint.Length > 0 && (oldIPv6 || (endpoint.Length > host.Length && endpoint.StartsWith(host, StringComparison.Ordinal))))
                result = Regex.Replace(result, Regex.Escape(endpoint) + @"(?!\d)", host.Replace("$", "$$"));
        }

        foreach (var pattern in PortPatterns)
            result = pattern.Replace(result, "$1");
        return result;
    }

    /// <summary>
    /// Whether an entry of a desync zip is a text log that RedactPorts rewrites: a name (the part after the last
    /// slash) that ends with log.txt or logs.txt, such as local_logs.txt. Every other entry (traces, the metadata, the
    /// incident tally, the replay) is copied unchanged.
    /// </summary>
    public static bool IsLogEntry(string entryName)
    {
        var name = entryName.Substring(entryName.LastIndexOfAny(new[] { '/', '\\' }) + 1);
        return name.EndsWith("log.txt", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith("logs.txt", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A copy of a desync zip whose log entries (see IsLogEntry) went through RedactPorts.</summary>
    public static byte[] RedactDesyncZip(byte[] zipBytes, string? knownConnect)
    {
        using var input = new MemoryStream(zipBytes);
        using var source = new ZipArchive(input, ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;

                byte[] bytes;
                using (var stream = entry.Open())
                using (var copy = new MemoryStream())
                {
                    stream.CopyTo(copy);
                    bytes = copy.ToArray();
                }

                if (IsLogEntry(entry.FullName))
                    bytes = Encoding.UTF8.GetBytes(RedactPorts(Encoding.UTF8.GetString(bytes), knownConnect));

                var level = entry.FullName.EndsWith(".rwmts", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Optimal;
                using var written = target.CreateEntry(entry.FullName, level).Open();
                written.Write(bytes, 0, bytes.Length);
            }
        }

        return output.ToArray();
    }

    private static string Stamp(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    private static string Build(string? build) => string.IsNullOrEmpty(build) ? Unknown : Clean(build);

    private const int MaxChars = 300;

    private static string Clean(string? text) => HistoryText.Clean(text, MaxChars);

    private static void Line(StringBuilder sb, string key, string value) => sb.Append(key).Append(": ").Append(value).Append('\n');
}
