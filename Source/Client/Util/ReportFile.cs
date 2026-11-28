using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Multiplayer.Client.Desyncs;
using Multiplayer.Common;
using Multiplayer.Common.Util;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Util;

/// <summary>
/// Writes report-[time].zip to the MpLogs folder for the Make a report buttons. The zip holds report.txt (the facts),
/// logs.txt (the game log as the desync file holds it, with server ports removed by ProblemReport.RedactPorts),
/// metadata.txt (the mod and system list) and, for a desync, the newest desync zip of this game run with its log entries
/// redacted the same way. It holds no saved
/// login, no settings file and no password. The game log may name the player's own name and the mod list;
/// LogGenerator redacts the game folder, the home folder, the Steam id and the renderer and player-connect lines.
/// </summary>
public static class ReportFile
{
    // connect is the connect string of the server ("lnl:host:port"); the log loses that exact port.
    public static string Make(ReportFacts facts, bool withNewestDesync, string connect = null)
    {
        string zipPath;
        string dir;
        try
        {
            var logs = ProblemReport.RedactPorts(LogGenerator.PrepareLogData(), connect);
            var metadata = MetadataGenerator.Generate();

            string desyncName = null;
            byte[] desyncBytes = null;
            if (withNewestDesync)
            {
                try
                {
                    (desyncName, desyncBytes) = NewestDesyncOfThisRun(connect);
                }
                catch (Exception e)
                {
                    Log.Warning($"The desync file is left out of the report: {e.GetType().Name}: {e.Message}");
                    facts = facts with { Note = "The desync file could not be read or rewritten and was skipped." };
                }
            }

            dir = Multiplayer.LogsDir;
            var name = ProblemReport.UniqueFileName(facts.Utc.ToLocalTime(), n => File.Exists(Path.Combine(dir, n)));
            zipPath = Path.Combine(dir, name);

            using (var zip = MpZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                zip.AddEntry("report.txt", ProblemReport.Body(facts));
                zip.AddEntry("logs.txt", logs);
                zip.AddEntry("metadata.txt", metadata);
                if (desyncName != null)
                    zip.AddEntry("desync/" + desyncName, desyncBytes);
            }
        }
        catch (Exception e)
        {
            // The message names a file or a cause of the file system and no secret.
            Log.Error($"Making the report failed: {e.GetType().Name}: {e.Message}");
            Messages.Message(ReportTexts.Failed, MessageTypeDefOf.RejectInput, false);
            return null;
        }

        try
        {
            ShellOpenDirectory.Execute(dir);
            GUIUtility.systemCopyBuffer = ProblemReport.Summary(facts);
            Messages.Message(ReportTexts.Written, MessageTypeDefOf.PositiveEvent, false);
        }
        catch (Exception e)
        {
            Log.Warning($"The report is written, but the folder or the clipboard failed: {e.GetType().Name}: {e.Message}");
        }

        Prune(dir);
        return zipPath;
    }

    // Only a zip written after the game started counts, so the report never carries a desync of an earlier run.
    // The zip is rewritten: its log entries lose server ports as logs.txt does. A zip that cannot be rewritten throws.
    private static (string name, byte[] bytes) NewestDesyncOfThisRun(string connect)
    {
        var started = DateTime.UtcNow - TimeSpan.FromSeconds(Time.realtimeSinceStartup);
        var dir = new DirectoryInfo(Multiplayer.DesyncsDir);
        var files = dir.GetFiles("Desync-*.zip");
        var name = ProblemReport.NewestSince(files.Select(f => (f.Name, f.LastWriteTimeUtc)), started);
        return name == null ? (null, null) : (name, ProblemReport.RedactDesyncZip(File.ReadAllBytes(Path.Combine(dir.FullName, name)), connect));
    }

    // A failed prune is logged and never turns a written report into a failed one.
    private static void Prune(string dir)
    {
        try
        {
            var files = new DirectoryInfo(dir).GetFiles("report-*.zip");
            foreach (var name in ProblemReport.ToDelete(files.Select(f => (f.Name, f.LastWriteTimeUtc))))
            {
                try
                {
                    File.Delete(Path.Combine(dir, name));
                }
                catch (Exception e)
                {
                    Log.Warning($"Could not delete the old report {name}: {e.GetType().Name}");
                }
            }
        }
        catch (Exception e)
        {
            Log.Warning($"Could not prune the old reports: {e.GetType().Name}");
        }
    }
}
