using System.Text;
using System.Text.Json;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>
/// Runs a world audit on its own thread at the lowest priority. It reads the arrays it was given and writes audit/last.txt and
/// audit/last.json (mode 600 in a folder of mode 700, as exports/), and touches no server state.
/// </summary>
public sealed class WorldAuditor : IWorldAuditor
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private int running;

    public bool IsRunning => Volatile.Read(ref running) != 0;

    public void Start(AuditInput input, string auditDir, Action<AuditOutcome> done)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) throw new InvalidOperationException("an audit is already running");
        var thread = new Thread(() =>
        {
            AuditOutcome outcome;
            try { outcome = Run(input, auditDir); }
            catch (Exception e)
            {
                outcome = new AuditOutcome(new AuditResult(false, $"the audit failed ({e.GetType().Name})", [], [], 0, 0),
                    input.Tick, input.CapBytes, DateTime.UtcNow);
            }
            finally { Volatile.Write(ref running, 0); }
            try { done(outcome); }
            catch (Exception) { }
        }) { IsBackground = true, Name = "rwmp-audit", Priority = ThreadPriority.Lowest };
        thread.Start();
    }

    internal AuditOutcome Run(AuditInput input, string dir)
    {
        var result = WorldAudit.Run(input);
        var outcome = new AuditOutcome(result, input.Tick, input.CapBytes, DateTime.UtcNow);
        try
        {
            WriteReport(dir, WorldAuditRunner.LastTextName, string.Join("\n", result.Lines) + "\n");
            WriteReport(dir, WorldAuditRunner.LastJsonName, LastJson(outcome));
        }
        catch (Exception e)
        {
            // The outcome still reaches the caller and the next audit writes the files again. The log says why rwmp audit finds no
            // new last.json, instead of leaving it to wait for its timeout.
            ServerLog.Error($"World audit: could not write the files in the audit folder ({e.GetType().Name}).");
        }
        return outcome;
    }

    public void WriteReport(string auditDir, string fileName, string text)
    {
        EnsureDirectory(auditDir);
        AtomicFile.WriteText(Path.Combine(auditDir, fileName), text, durable: true, secret: true, restrictToOwner: RestrictFile);
    }

    internal static string LastJson(AuditOutcome o)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("time", new DateTimeOffset(DateTime.SpecifyKind(o.UtcAtEnd, DateTimeKind.Utc)).ToUnixTimeSeconds());
            w.WriteNumber("tick", o.Tick);
            w.WriteNumber("bytes", o.Result.Bytes);
            w.WriteNumber("capBytes", o.CapBytes);
            w.WriteNumber("percent", o.Result.Percent);
            w.WriteString("result", o.Result.Ok ? "ok" : "fail");
            w.WriteString("reason", o.Result.Reason);
            w.WriteEndObject();
        }
        return new UTF8Encoding(false).GetString(stream.ToArray()) + "\n";
    }

    private static void EnsureDirectory(string dir)
    {
        if (!Directory.Exists(dir))
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
            else Directory.CreateDirectory(dir, OwnerFolder);
        }
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(dir, OwnerFolder); }
        catch (Exception) { }
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, OwnerOnly);
    }
}
