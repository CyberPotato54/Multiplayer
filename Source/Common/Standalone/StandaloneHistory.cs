using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public sealed record JoinPointMeta(string Issuer, string IssuerState, string Label = "");

public enum JoinPointWrite { Kept, Staged, Failed }

public sealed record JoinPointReport(string Generation, long Bytes, string Reason);

internal sealed record StoreResult(JoinPointWrite Outcome, string? Id, GenerationSet.Set? Set, long Bytes,
    string Reason, IReadOnlyList<string> DeleteAfter);

/// <summary>The bounded history of join points under history/. This file is the store; later files add the rest.</summary>
public sealed partial class StandaloneHistory
{
    private readonly MultiplayerServer server;
    private readonly Dictionary<string, GenerationManifest> index = new(StringComparer.Ordinal);
    private readonly HashSet<string> reportedLeftOut = new(StringComparer.Ordinal);
    private int nextSeq = 1;
    private long usedBytes;
    private byte[]? hashedWorld;
    private string hashedWorldHex = "";

    /// <summary>Touches no file.</summary>
    public StandaloneHistory(MultiplayerServer server, string dataDir)
    {
        this.server = server;
        DataDir = dataDir;
        HistoryDir = Path.Combine(dataDir, "history");
        SavedDir = Path.Combine(dataDir, "Saved");
    }

    public string DataDir { get; }
    public string HistoryDir { get; }
    public string SavedDir { get; }

    public HistoryFiles Files { get; internal set; } = new();

    public Func<string, long?> FreeBytes { get; set; } = _ => null;

    /// <summary>Every byte under history/: LoadIndex measures it, each write adds what it wrote, each delete subtracts.</summary>
    public long UsedBytes => usedBytes;

    public string? BaseGeneration { get; internal set; }

    /// <summary>SHA-256 of the world save in memory, cached per array.</summary>
    public string WorldSha256
    {
        get
        {
            var saved = server.worldData.savedGame;
            if (saved == null) return "";
            if (!ReferenceEquals(saved, hashedWorld))
            {
                hashedWorldHex = HistoryText.Sha256Hex(saved);
                hashedWorld = saved;
            }
            return hashedWorldHex;
        }
    }

    private HistoryOptions Options => HistorySettings.Of(server).History;

    private static string ErrorName(Exception e) => e.GetType().Name;

    /// <summary>
    /// Newest first, staged generations left out, Tiers filled. The index belongs to the server thread once it runs
    /// (spec 3.12), so a call from another thread while it runs is logged, as other server state is (F-9).
    /// </summary>
    public IReadOnlyList<GenerationInfo> List()
    {
        server.CheckServerThread();
        var infos = index.Values.Where(m => !m.Staged).OrderByDescending(m => m.Seq).Select(m =>
            new GenerationInfo(m.Id, m.Seq, m.Kind, m.CreatedUtc, m.Tick, m.Bytes, m.Issuer, m.IssuerState, m.ModsHash, "", m.Label,
                KeepNamesOf(m.Id)))
            .ToList();
        var tiers = GenerationRetention.Tiers(infos, Options);
        return infos.Select(i => i with { Tiers = tiers.TryGetValue(i.Id, out var t) ? t : "" }).ToList();
    }

    internal GenerationManifest? Manifest(string id) => index.TryGetValue(id, out var m) ? m : null;

    internal long? ReadFreeBytes()
    {
        try { return FreeBytes(DataDir); }
        catch (Exception) { return null; }
    }

    /// <summary>Reads history/id/generation.toml. H16 for an invalid entry, which stays on disk.</summary>
    internal void LoadIndex()
    {
        index.Clear();
        nextSeq = 1;
        usedBytes = 0;
        keeps = GenerationKeeps.Empty;
        if (!Directory.Exists(HistoryDir)) return;

        usedBytes = DirectoryBytes(HistoryDir);
        foreach (var dir in Directory.GetDirectories(HistoryDir))
        {
            var name = Path.GetFileName(dir);
            var seq = GenerationId.SeqOfEntry(name);
            if (seq != null && seq.Value >= nextSeq) nextSeq = seq.Value + 1;
            if (!GenerationId.Pattern.IsMatch(name)) continue;

            var manifest = ReadManifest(dir, name, out var reason);
            if (manifest == null)
            {
                ServerLog.Error($"History: ignored {name}: {reason}.");
                continue;
            }
            index[name] = manifest;
            if (manifest.Seq >= nextSeq) nextSeq = manifest.Seq + 1;
        }
        LoadKeeps();
    }

    private static GenerationManifest? ReadManifest(string dir, string name, out string reason)
    {
        var path = Path.Combine(dir, GenerationManifest.FileName);
        string? text = null;
        if (File.Exists(path))
        {
            if (new FileInfo(path).Length > HistoryLimits.MaxManifestBytes)
            {
                reason = "generation.toml is over 256 KiB";
                return null;
            }
            try { text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)); }
            catch (Exception) { text = ""; }
        }
        return GenerationManifest.TryParse(text!, name, out var manifest, out reason) ? manifest : null;
    }

    private static long DirectoryBytes(string dir)
    {
        long total = 0;
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
            total += file.Length;
        return total;
    }

    private long SizeOrZero(string dir)
    {
        try { return Directory.Exists(dir) ? DirectoryBytes(dir) : 0; }
        catch (Exception) { return 0; }
    }

    internal StoreResult StoreJoinPoint(WorldData data, int tick, JoinPointMeta meta) =>
        Store("joinpoint", tick, meta, "", true, leftOut => GenerationSet.FromJoinPoint(data, tick, SavedDir, leftOut));

    /// <summary>An adopted or prerestore copy of Saved/. Never staged.</summary>
    internal StoreResult StoreCopy(string kind, string request, string keepId = "") =>
        Store(kind, TickOfSaved(), new JoinPointMeta("", "unchecked"), request, false,
            leftOut => GenerationSet.FromSaved(SavedDir, leftOut), keepId);

    private int TickOfSaved()
    {
        try
        {
            var path = Path.Combine(SavedDir, "state.bin");
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length >= sizeof(int)) return BitConverter.ToInt32(bytes, 0);
            }
        }
        catch (Exception) { }
        return 0;
    }

    private static StoreResult Failed(string reason) =>
        new(JoinPointWrite.Failed, null, null, 0, reason, new List<string>());

    private StoreResult Store(string kind, int tick, JoinPointMeta meta, string request, bool allowStaged,
        Func<List<GenerationSet.LeftOut>, GenerationSet.Set> build, string keepId = "")
    {
        string? tmp = null;
        try
        {
            // The generation the marker on disk names (MarkedGeneration), which the next start finishes Saved/ from,
            // and the one restore.request names (RequestedGeneration), which the next start restores. Both are read
            // from disk, so the keep follows the files whichever attempt or command wrote them. The marker is read
            // before anything is deleted, and one that cannot be read from disk (an I/O error) fails the store here,
            // since it may name any generation. The request is read after the repair and before the plan: a request
            // resolves only through the index, so it never names an entry the repair deletes, and a .tmp the repair
            // finishes is then kept when the request names it (decision 13). A request that cannot be read names
            // nothing, since no start applies it while it stays unreadable (M3, F-5).
            var marked = MarkedGeneration();
            RepairBeforeStore(marked);
            var requested = RequestedGeneration();

            var now = server.UtcNow();
            var seq = nextSeq;
            var id = GenerationId.Format(seq, now);

            var leftOut = new List<GenerationSet.LeftOut>();
            var set = build(leftOut);
            foreach (var l in leftOut)
                if (reportedLeftOut.Add(l.Path))
                    ServerLog.Error($"History: left {l.Path} out of generation {id}: {l.Reason}.");

            var files = set.All.Select(e => new ManifestFile(e.Path, e.Data.LongLength, e.Sha256)).ToList();
            var problem = GenerationManifest.CheckFiles(files);
            if (problem != null) return Failed(problem);

            // Three generations stay out of the list handed to Plan, so none is in this write's DeleteFirst or
            // DeleteAfter and their bytes count as otherBytes: keepId, a restore target; the marked generation; and the
            // requested one, which a rollback confirmed before this store (the stop's own retry, probe F3) or an owner
            // asked for by hand. The marker was read above, from disk, so the keep holds whether or not the attempt that
            // wrote it saw its write succeed. A marker whose bytes do not decode, and the 4 byte form, name no
            // generation and keep none: a start stops over either whatever history holds (H8, or LoadInto's refusal of
            // the 4 byte form) unless a restore request replaces Saved/.
            var all = List().Where(g => g.Id != keepId && g.Id != marked && g.Id != requested && !IsHeld(g.Id)).ToList();
            var otherBytes = Math.Max(0, usedBytes - all.Sum(g => g.Bytes));
            var plan = GenerationRetention.Plan(all, set.Bytes, now, Options, otherBytes, ReadFreeBytes(), kind, meta.Label);
            if (!plan.CanWrite) return Failed(plan.Reason);
            if (!plan.KeepNext && !allowStaged) return Failed(plan.Reason);

            Prune(plan.DeleteFirst);

            var staged = !plan.KeepNext;
            var manifest = new GenerationManifest(1, id, seq, kind, staged, now.ToUniversalTime(), tick, meta.Issuer,
                meta.IssuerState, MpVersion.Version, server.InitData?.ModsHash ?? "", request, set.Bytes, files, meta.Label);
            var toml = new UTF8Encoding(false).GetBytes(manifest.ToToml());

            tmp = Path.Combine(HistoryDir, id + ".tmp");
            var final = Path.Combine(HistoryDir, id);
            // A guard that no sequence reaches: the repair took the number of every .tmp in history/, so this id is no
            // .tmp's (probes R1 and R2). Should a later change reach it, the bytes it deletes leave the count (r3-n2).
            if (Directory.Exists(tmp))
            {
                var stale = SizeOrZero(tmp);
                Files.DeleteDirectory(tmp);
                usedBytes = Math.Max(0, usedBytes - stale);
            }
            foreach (var entry in set.All)
                Files.WriteFile(Path.Combine(tmp, entry.Path.Replace('/', Path.DirectorySeparatorChar)), entry.Data, false);
            Files.WriteFile(Path.Combine(tmp, GenerationManifest.FileName), toml, false);
            Files.RenameDirectory(tmp, final);
            tmp = null;

            usedBytes += set.Bytes + toml.Length;
            index[id] = manifest;
            nextSeq = seq + 1;
            return new StoreResult(staged ? JoinPointWrite.Staged : JoinPointWrite.Kept, id, set, set.Bytes,
                staged ? plan.Reason : "", staged ? new List<string>() : plan.DeleteAfter);
        }
        catch (Exception e)
        {
            if (tmp != null)
            {
                try { Files.DeleteDirectory(tmp); }
                catch (Exception) { }
            }
            return Failed($"{ErrorName(e)}: {e.Message}");
        }
    }

    /// <summary>
    /// What a failed attempt can leave in history/, cleaned up before a store plans for room, by the rules of the start's
    /// repair (spec 3.4 steps 1 and 7), so that its room counts again (probes F1 and F2): every *.del directory is
    /// deleted; a *.tmp directory that verifies under a free final name becomes that generation, unless it is staged,
    /// and any other is deleted (H15); a staged generation is deleted. Left alone: the generation the marker on disk
    /// names, and directories that are not generations (H16, as at a start). H16 when a deletion or a rename fails, once
    /// per entry and run. The number of every *.tmp directory is taken, so the store that follows never reuses the
    /// number or the id of one that stays. The pending write needs no keep here (r1-m1): a store sees its generation
    /// only after the retry found it failing its check, and nothing can finish from it then. Nor does restore.request,
    /// which never names a staged generation or a *.tmp.
    /// </summary>
    private void RepairBeforeStore(string? marked)
    {
        if (!Directory.Exists(HistoryDir)) return;

        var remeasure = false;
        foreach (var dir in Directory.GetDirectories(HistoryDir, "*.del"))
        {
            var size = SizeOrZero(dir);
            try
            {
                Files.DeleteDirectory(dir);
                usedBytes = Math.Max(0, usedBytes - size);
            }
            catch (Exception e)
            {
                ReportStuck(Path.GetFileName(dir), $"deleting it failed: {ErrorName(e)}");
            }
        }

        foreach (var dir in Directory.GetDirectories(HistoryDir, "*.tmp"))
        {
            var name = Path.GetFileName(dir);
            // Every .tmp takes its number, whatever the repair does with it, as LoadIndex takes the number of every entry
            // at a start. A .tmp the repair can neither finish nor delete stays, and a later store or a start finishes
            // it under its own id; a store that reused its number would make two generations with one number, so that
            // a request or MP_RESTORE by number could name another world than the one saves listed (probes E1, E2,
            // R3), and with an unmoved clock it would take the .tmp's very id and delete the .tmp (R1, and R2's count).
            if (GenerationId.SeqOfEntry(name) is { } tmpSeq && tmpSeq >= nextSeq) nextSeq = tmpSeq + 1;
            if (name.Substring(0, name.Length - ".tmp".Length) == marked) continue;
            remeasure = true;
            var id = FinishOrDeleteTmp(dir);
            if (id == null) continue;
            var manifest = ReadManifest(Path.Combine(HistoryDir, id), id, out var reason);
            if (manifest == null)
            {
                ServerLog.Error($"History: ignored {id}: {reason}.");
                continue;
            }
            index[id] = manifest;
            if (manifest.Seq >= nextSeq) nextSeq = manifest.Seq + 1;
        }

        foreach (var id in index.Values.Where(m => m.Staged && m.Id != marked).OrderBy(m => m.Seq)
                     .Select(m => m.Id).ToList())
            TryDelete(id, out _, reportOnce: true);

        // A .tmp directory's bytes are counted only when it existed at the start (LoadIndex measures history/), so
        // after one was finished or deleted the count is taken from the disk again.
        if (remeasure)
        {
            try { usedBytes = DirectoryBytes(HistoryDir); }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Start step 1 for one history/&lt;id&gt;.tmp directory: renamed to its final name when its commit file is present,
    /// its files verify, it is not staged and that name is free (the rename was lost), else deleted. H15, or H16 when
    /// that fails. Returns the id when the directory became a generation. A staged one is deleted at once (r1-m7 d):
    /// nothing can name it, since a marker is written only after the rename, and step 7 or the repair would delete the
    /// finished generation right after.
    /// </summary>
    private string? FinishOrDeleteTmp(string dir)
    {
        var name = Path.GetFileName(dir);
        var id = name.Substring(0, name.Length - ".tmp".Length);
        var action = "deleting it";
        try
        {
            var final = Path.Combine(HistoryDir, id);
            if (GenerationId.Pattern.IsMatch(id) && !Directory.Exists(final) && VerifyDirectory(dir, id, out _) == null &&
                ReadManifest(dir, id, out _) is { Staged: false })
            {
                action = $"renaming it to {id}";
                Files.RenameDirectory(dir, final);
                ServerLog.Log($"History: finished the unfinished directory {name}.");
                return id;
            }

            Files.DeleteDirectory(dir);
            ServerLog.Log($"History: deleted the unfinished directory {name}.");
        }
        catch (Exception e)
        {
            ReportStuck(name, $"{action} failed: {ErrorName(e)}");
        }
        return null;
    }

    // H16 for an entry of history/ that the start or the repair before a store could not finish or delete. The repair
    // tries again before every store, so the line is logged once per entry and run (r1-m7 c).
    private readonly HashSet<string> reportedStuck = new(StringComparer.Ordinal);

    private void ReportStuck(string name, string reason)
    {
        if (reportedStuck.Add(name)) ServerLog.Error($"History: ignored {name}: {reason}.");
    }

    internal void DeleteGeneration(string id) => TryDelete(id, out _);

    // True when the generation left the index (renamed to id.del), also when the deletion after that failed.
    // Every deletion of a generation comes here, and none while a live marker names it: Store's room run leaves the
    // marked generation out of its plan; Store's repair deletes only staged generations that the marker read just
    // before does not name; FinishFrom's tier pass and its deletion of a staged generation run after its EndMarker; the
    // start deletes staged generations after the marker was finished, or with a marker that names none. reportOnce: the
    // repair's call, which runs before every store, logs H16 once per entry and run.
    private bool TryDelete(string id, out long bytes, bool reportOnce = false)
    {
        var dir = Path.Combine(HistoryDir, id);
        var gone = dir + ".del";
        bytes = SizeOrZero(dir);
        try
        {
            Files.RenameDirectory(dir, gone);
        }
        catch (Exception e)
        {
            if (reportOnce) ReportStuck(id, $"deleting it failed: {ErrorName(e)}");
            else ServerLog.Error($"History: ignored {id}: deleting it failed: {ErrorName(e)}.");
            return false;
        }

        index.Remove(id);
        try
        {
            Files.DeleteDirectory(gone);
            usedBytes = Math.Max(0, usedBytes - bytes);
        }
        catch (Exception e)
        {
            ReportStuck(id + ".del", $"deleting it failed: {ErrorName(e)}");
        }
        return true;
    }

    /// <summary>H2 and history.pruned when something went.</summary>
    internal (int Count, long Bytes) Prune(IReadOnlyList<string> ids)
    {
        var count = 0;
        long total = 0;
        foreach (var id in ids)
        {
            if (!TryDelete(id, out var bytes)) continue;
            count++;
            total += bytes;
        }

        if (count > 0)
        {
            var text = $"History: pruned {count} generations ({total} bytes).";
            ServerLog.Log(text);
            server.events.Raise("history.pruned", text, data: new Dictionary<string, string>
            {
                ["count"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["bytes"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }
        return (count, total);
    }

    /// <summary>
    /// Null when a prerestore copy of the state in memory would be kept: B is the bytes of the world files a join point
    /// would write (the base bytes, the serialized command files of mapCmds, 4 for state.bin) and the walk's other
    /// files, and Plan(B, UtcNow, "prerestore") must give KeepNext. Else the plan's reason (R1 to R4). keepId, the
    /// rollback's target, stays out of the plan as the start's copy keeps it out (StoreCopy with keepId): its bytes
    /// count as other bytes and it is never a deletion candidate, so the confirm does not pass on room only its
    /// deletion would make (T9 M1 of the plan 2 review).
    /// </summary>
    internal string? CannotKeepCurrent(WorldData data, string keepId = "")
    {
        try
        {
            var files = StandalonePersistence.JoinPointFiles(data, server.gameTimer);
            long b = files.Files.Sum(f => (long)f.Data.LongLength);
            b += GenerationSet.WalkOtherFiles(SavedDir, new List<GenerationSet.LeftOut>()).Sum(e => (long)e.Data.LongLength);

            var all = List().Where(g => g.Id != keepId).ToList();
            var otherBytes = Math.Max(0, usedBytes - all.Sum(g => g.Bytes));
            var plan = GenerationRetention.Plan(all, b, server.UtcNow(), Options, otherBytes, ReadFreeBytes(), "prerestore");
            return plan.CanWrite && plan.KeepNext ? null : plan.Reason;
        }
        catch (Exception e)
        {
            return Reason(e);
        }
    }

    // ---- Export (H3). Server thread only. ----

    // The generation an export reads right now. Nothing prunes it until ReleaseExportHold, so the export thread never
    // reads a directory that a store deletes. One entry at most: a second export is refused while it is set.
    private readonly HashSet<string> exportHold = new(StringComparer.Ordinal);

    /// <summary>Null and a plan when an export of target may start; else the refusal text. Takes the hold on the generation.</summary>
    public string? PrepareExport(GenerationInfo target, out ExportPlan? plan)
    {
        plan = null;
        server.CheckServerThread();
        lock (exportHold)
        {
            if (exportHold.Count > 0) return "An export is already running.";
        }
        var manifest = Manifest(target.Id);
        if (manifest == null || manifest.Staged)
            return $"No generation \"{HistoryText.Clean(target.Id)}\". Use saves to list them.";

        var live = new List<ExportFile>();
        var leftOut = new List<string>();
        long liveBytes = 0;
        foreach (var (entry, file) in LiveFileNames())
        {
            var path = Path.Combine(DataDir, file);
            if (!File.Exists(path)) continue;
            var info = new FileInfo(path);
            if (info.Length > HistoryLimits.MaxExportLiveFileBytes)
            {
                leftOut.Add(file);   // named in the outcome and in last.json; the export still goes on
                continue;
            }
            live.Add(new ExportFile(entry, File.ReadAllBytes(path), info.LastWriteTimeUtc));
            liveBytes += info.Length;
        }

        var need = manifest.Bytes + liveBytes;
        var room = GenerationExport.RoomProblem(ReadFreeBytes(), need, Options.MinFreeMiB);
        if (room != null) return room;

        lock (exportHold) exportHold.Add(target.Id);
        plan = new ExportPlan(target.Id, target.Seq, target.Tick, Path.Combine(HistoryDir, target.Id), manifest, live,
            Path.Combine(DataDir, GenerationExport.FolderName), need, leftOut);
        return null;
    }

    /// <summary>After the outcome: the generation may be pruned again.</summary>
    // May run on the export thread when the queue cannot take the callback, so the set is locked.
    public void ReleaseExportHold(string id)
    {
        lock (exportHold) exportHold.Remove(id);
    }

    private bool IsHeld(string id)
    {
        lock (exportHold) return exportHold.Contains(id);
    }

    private static readonly Regex PlannedName = new(@"^modlist-planned\.[A-Za-z0-9_-]+\z");

    // (entry name in the archive, file name in the data folder). A file that does not exist is skipped by the caller.
    private IEnumerable<(string Entry, string File)> LiveFileNames()
    {
        foreach (var name in new[]
                 {
                     "settings.toml", AccountFile.FileName, "mailbox.toml", "journal.toml", ModPin.FileName,
                     ModPin.BuildFileName, LoginSecret.FileName,
                 })
            yield return ("data/" + name, name);

        string[] planned;
        try { planned = Directory.GetFiles(DataDir, "modlist-planned.*"); }
        catch (Exception) { planned = Array.Empty<string>(); }
        foreach (var name in planned.Select(p => Path.GetFileName(p)).Where(n => PlannedName.IsMatch(n))
                     .OrderBy(n => n, StringComparer.Ordinal))
            yield return ("data/" + name, name);
    }

    // ---- Join points (Task 8). Server thread only. ----

    private sealed record PendingWrite(JoinPointMeta Meta, int Tick, string? Generation, bool Staged, string StagedReason);

    // Unfinished: the finish of the marked generation that the attempt tried first, when it failed (H7 gives it).
    private sealed record WriteOutcome(JoinPointWrite Outcome, string? Committed, long Bytes, string Reason,
        FinishFailure? Unfinished = null);

    private sealed record FinishFailure(string Id, string Reason);

    private PendingWrite? pending;
    private DateTime? h7Utc;
    private bool lowDisk;

    public bool HasPendingWrite => pending != null;

    public JoinPointReport LastReport { get; private set; } = new("", 0, "");

    /// <summary>Why the last join point was stored in Saved/ and not kept as a generation; empty after a kept one.</summary>
    public string LastStagedReason { get; private set; } = "";

    /// <summary>A join point written with history off drops a pending history write.</summary>
    internal void ForgetPending()
    {
        pending = null;
        h7Utc = null;
    }

    private static string Num(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Spec 3.3 steps 2 to 9. id: the kept generation, else null.</summary>
    public JoinPointWrite WriteJoinPoint(WorldData data, int tick, JoinPointMeta meta, out string? id)
    {
        pending = null;
        h7Utc = null;
        var o = StoreAndApply(data, tick, meta);
        if (o.Outcome == JoinPointWrite.Failed)
        {
            var staged = o.Committed != null && Manifest(o.Committed) is { Staged: true };
            pending = new PendingWrite(meta, tick, o.Committed, staged, staged ? StagedReasonOf(o.Committed!) : "");
            LogH7(tick, o);
            h7Utc = server.UtcNow();
        }
        LastReport = new JoinPointReport(o.Outcome == JoinPointWrite.Kept ? o.Committed! : "", o.Bytes, o.Reason);
        id = o.Outcome == JoinPointWrite.Kept ? o.Committed : null;
        return o.Outcome;
    }

    internal JoinPointWrite RetryJoinPoint(WorldData data, int tick)
    {
        var meta = pending?.Meta ?? new JoinPointMeta("", "unchecked");
        var g = pending?.Generation;
        WriteOutcome o;
        if (g != null && Verify(g, out var files) == null)
        {
            var deleteAfter = GenerationRetention.Plan(List(), null, server.UtcNow(), Options, 0, null).DeleteAfter;
            o = FinishFrom(g, files.Where(f => GenerationSet.IsWorldFile(f.Path)).ToList(), Manifest(g)!.Bytes,
                pending!.Staged, pending.StagedReason, deleteAfter, pending.Tick, meta);
        }
        else
        {
            o = StoreAndApply(data, tick, meta);
        }

        if (o.Outcome == JoinPointWrite.Failed)
        {
            var failedTick = pending?.Tick ?? tick;
            var staged = o.Committed != null && Manifest(o.Committed) is { Staged: true };
            pending = new PendingWrite(meta, failedTick, o.Committed, staged,
                staged ? StagedReasonOf(o.Committed!) : "");
            var now = server.UtcNow();
            if (h7Utc == null || now - h7Utc.Value >= TimeSpan.FromMinutes(10))
            {
                LogH7(failedTick, o);
                h7Utc = now;
            }
            LastReport = new JoinPointReport("", o.Bytes, o.Reason);
            return JoinPointWrite.Failed;
        }

        pending = null;
        h7Utc = null;
        LastReport = new JoinPointReport(o.Outcome == JoinPointWrite.Kept ? o.Committed! : "", o.Bytes, "");
        return o.Outcome;
    }

    // The reason a staged generation was not kept is not stored in its manifest; the request field of a staged
    // join point is empty. A retry that restarts after a restart of the process cannot happen (pending is in memory),
    // so the reason is remembered when the staged generation is made.
    private readonly Dictionary<string, string> stagedReasons = new(StringComparer.Ordinal);

    private string StagedReasonOf(string id) => stagedReasons.TryGetValue(id, out var r) ? r : "";

    // H7. Its middle sentence says what Saved/ holds after the failed attempt, from the marker on disk: with none, the
    // whole state before the join point; with a live one, an unfinished Saved/ that a start finishes from the generation
    // it names (with the error of this attempt's finish of that generation, when that finish failed); with the word
    // applied, the world of the generation it names (only the deletion of the marker failed).
    private void LogH7(int tick, WriteOutcome o) =>
        ServerLog.Error($"History: the join point at tick {tick} could not be stored: {o.Reason}. " +
                        $"{SavedAfterAFailure(o.Unfinished)} Trying again every 60 seconds.");

    private string SavedAfterAFailure(FinishFailure? unfinished)
    {
        MarkerState? marker;
        try { marker = MarkerOnDisk(); }
        catch (Exception) { return "Saved/joinpoint.incomplete cannot be read, so Saved/ may be unfinished."; }
        if (marker == null) return "Saved/ still holds the state before it.";
        if (marker.Form != MarkerForm.Named) return "Saved/ is unfinished, and Saved/joinpoint.incomplete names no generation.";
        if (marker.Word == MarkerWord.Applied)
            return $"Saved/ holds the world of generation {marker.Id}, and only Saved/joinpoint.incomplete is left, which " +
                   "the next start deletes.";
        return unfinished != null && unfinished.Id == marker.Id
            ? $"Saved/ is unfinished: Saved/joinpoint.incomplete names generation {marker.Id}, and finishing Saved/ from it " +
              $"failed: {unfinished.Reason}."
            : $"Saved/ is unfinished: Saved/joinpoint.incomplete names generation {marker.Id}, and the next start finishes " +
              "Saved/ from it.";
    }

    private WriteOutcome StoreAndApply(WorldData data, int tick, JoinPointMeta meta)
    {
        var unfinished = FinishMarkedGeneration();
        var r = StoreJoinPoint(data, tick, meta);
        if (r.Outcome == JoinPointWrite.Failed)
        {
            BaseGeneration = null;
            return new WriteOutcome(JoinPointWrite.Failed, null, r.Bytes, r.Reason, unfinished);
        }
        var staged = r.Outcome == JoinPointWrite.Staged;
        if (staged) stagedReasons[r.Id!] = r.Reason;
        LastStagedReason = staged ? r.Reason : "";
        return FinishFrom(r.Id!, r.Set!.WorldFiles, r.Bytes, staged, r.Reason, r.DeleteAfter, tick, meta) with
        {
            Unfinished = unfinished,
        };
    }

    // An earlier join point whose Saved/ write failed leaves the marker naming its committed generation X. Before a new
    // store, that write is finished from X as a retry finishes it, so Saved/ is whole again and the room rule may take X
    // like any other generation. Without this, a disk on which only X can make room refuses every later write while the
    // marker names X. The finish logs its own line and raises history.repaired (m4 of the I1 code review): X was
    // committed earlier, so H1 ("wrote generation") would be wrong; a staged X is then deleted with H4 as after any
    // apply. When X cannot be finished (it fails its check, or a write throws), the marker stays, Store keeps X out of
    // the room rule, and the failure is returned for H7 (minor 2 of the I1 spec review).
    private FinishFailure? FinishMarkedGeneration()
    {
        MarkerState? marker;
        try { marker = MarkerOnDisk(); }
        catch (Exception) { return null; } // the store's own read of the marker fails it, with that reason
        if (marker is not { Form: MarkerForm.Named, Word: MarkerWord.Applying }) return null;
        var id = marker.Id!;
        var why = Verify(id, out var files);
        if (why != null) return new FinishFailure(id, why);
        var m = Manifest(id)!;
        var o = FinishFrom(id, files.Where(f => GenerationSet.IsWorldFile(f.Path)).ToList(), m.Bytes, m.Staged,
            StagedReasonOf(id), new List<string>(), m.Tick, new JoinPointMeta(m.Issuer, m.IssuerState, m.Label), finishing: true);
        return o.Outcome == JoinPointWrite.Failed ? new FinishFailure(id, o.Reason) : null;
    }

    // finishing: the write of an earlier join point, which left Saved/ unfinished, is finished before a new store.
    private WriteOutcome FinishFrom(string id, IReadOnlyList<GenerationSet.Entry> worldFiles, long bytes, bool staged,
        string stagedReason, IReadOnlyList<string> deleteAfter, int tick, JoinPointMeta meta, bool finishing = false)
    {
        try
        {
            WriteMarker(MarkerWord.Applying, id);
            WriteWorldFiles(worldFiles);
            EndMarker();
        }
        catch (Exception e)
        {
            BaseGeneration = staged ? null : id;
            return new WriteOutcome(JoinPointWrite.Failed, id, bytes, Reason(e));
        }

        // The join point is a new world: a start's set-aside tick no longer describes the tables (it cannot fail the join point).
        StandalonePersistence.ForgetSetAsideFile(SavedDir);

        if (finishing)
        {
            // An error line, as H6 is, the start's line for the same repair (r1-m7 a).
            var text = $"History: Saved/ was left unfinished by the join point at tick {Num(tick)}. Finished it from generation {id}.";
            ServerLog.Error(text);
            server.events.Raise("history.repaired", text, data: new Dictionary<string, string> { ["generation"] = id });
        }

        if (staged)
        {
            DeleteGeneration(id);
            stagedReasons.Remove(id);
            var text = $"History: the join point at tick {tick} is stored in Saved/ and is not kept as a generation: {stagedReason}.";
            ServerLog.Error(text);
            server.events.Raise("history.not_kept", text, data: new Dictionary<string, string> { ["reason"] = stagedReason });
            BaseGeneration = null;
        }
        else
        {
            Prune(WithoutRequested(deleteAfter));
            if (!finishing)
                ServerLog.Log($"History: wrote generation {id} at tick {tick} ({Num(bytes)} bytes, issuer {meta.Issuer}).");
            BaseGeneration = id;
        }

        CheckLowDisk();
        return new WriteOutcome(staged ? JoinPointWrite.Staged : JoinPointWrite.Kept, id, bytes, "");
    }

    // The tier pass leaves the generation restore.request names, which the next start restores (probe F3: the retry of
    // the stop that a confirmed rollback causes computes its list before it applies). A request that cannot be read
    // names nothing here either, as in Store (M3).
    private IReadOnlyList<string> WithoutRequested(IReadOnlyList<string> ids)
    {
        if (ids.Count == 0) return ids;
        var requested = RequestedGeneration();
        return ids.Where(id => id != requested && !IsHeld(id)).ToList();
    }

    // H5 and history.low_disk when free space first falls under the floor; again only after it has been above.
    private void CheckLowDisk()
    {
        var free = ReadFreeBytes();
        var floor = (long)Options.MinFreeMiB * HistoryLimits.MiB;
        if (free == null || free.Value >= floor)
        {
            lowDisk = false;
            return;
        }
        if (lowDisk) return;
        lowDisk = true;
        var freeMiB = Num(HistoryText.MiBRound(free.Value));
        var text = $"History: the disk is low ({freeMiB} MiB free, floor {Options.MinFreeMiB} MiB). Kept {List().Count} generations.";
        ServerLog.Error(text);
        server.events.Raise("history.low_disk", text, data: new Dictionary<string, string> { ["freeMiB"] = freeMiB });
    }
}
