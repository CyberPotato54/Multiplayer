using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>The start of the standalone server: unfinished directories, the marker, a lost world and adoption.</summary>
public sealed partial class StandaloneHistory
{
    private readonly List<PendingEvent> startEvents = new();
    private string unfinishedReason = "";
    private bool markerIsReliabilityForm;

    // The generation step 3 of this start wrote Saved/ from when it finished a join point or a rollback, else null. A
    // line of step 5 that changed nothing names it (SavedUnchanged).
    private string? finishedFrom;

    // A marker that step 3 acts on: the word applied, or applying or restoring with a generation that passed its check
    // (Files holds that generation's files).
    private sealed record FinishableMarker(MarkerState State, IReadOnlyList<GenerationSet.Entry> Files);

    /// <summary>
    /// Step 3 found an unfinished Saved/: any marker but Named Applied or a Named one that verifies. A restore clears it.
    /// </summary>
    internal bool SavedUnfinished { get; private set; }

    /// <summary>True when the marker is the reliability work's 4 byte form, which names no generation.</summary>
    internal bool ReliabilityMarker => markerIsReliabilityForm;

    internal sealed record PendingEvent(string Kind, string Text, IReadOnlyDictionary<string, string> Data);

    /// <summary>history.repaired, history.adopted, rollback.applied and rollback.refused, in the order they happened.</summary>
    internal IReadOnlyList<PendingEvent> StartEvents => startEvents;

    internal void AddStartEvent(string kind, string text, params (string Key, string Value)[] data) =>
        startEvents.Add(new PendingEvent(kind, text, data.ToDictionary(d => d.Key, d => d.Value)));

    internal static string H8(string reason) =>
        $"History: Saved/ is unfinished and cannot be completed: {reason}. The server does not start. " +
        "Write restore.request for a generation, or delete Saved/joinpoint.incomplete to load Saved/ as it is. " +
        "See \"A start that stops at History\" in the runbook.";

    /// <summary>
    /// H29: every file of generation id is in Saved/ and the marker says applied, but deleting the marker failed. The
    /// load refuses Saved/ while the file exists (LoadInto), so the start stops; Saved/ is whole, so H8 would be wrong.
    /// </summary>
    internal static string H29(string id, Exception e) =>
        $"History: Saved/ holds the world of generation {id}, and Saved/joinpoint.incomplete could not be deleted " +
        $"({Reason(e)}). The server does not start, because it does not load Saved/ while that file exists. Fix the " +
        "error or delete the file, then start again.";

    // True when the marker on disk names id with the word applied: the apply wrote every file and set the word, and
    // only the deletion of the marker failed (B2 of hardening round 2's verify probe). Any other marker, or one that
    // cannot be read, means Saved/ may be unfinished.
    private bool OnlyTheMarkerIsLeft(string id)
    {
        try { return MarkerOnDisk() is { Form: MarkerForm.Named, Word: MarkerWord.Applied } m && m.Id == id; }
        catch (Exception) { return false; }
    }

    /// <summary>The G27 reason for H8 when SavedUnfinished and the marker is not the reliability form.</summary>
    internal string UnfinishedReason => unfinishedReason;

    /// <summary>Step 2 alone, for bootstrap mode.</summary>
    public void LoadIndexOnly() => LoadIndex();

    /// <summary>Spec 3.4 steps 1 to 8. A ServerStartException (one of the stop lines of spec 3.11) stops the start.</summary>
    public void PrepareForLoad(string? envRestore)
    {
        startEvents.Clear();
        SavedUnfinished = false;
        unfinishedReason = "";
        markerIsReliabilityForm = false;
        finishedFrom = null;

        FinishUnfinishedDirectories();
        LoadIndex();
        var marker = ReadMarker();

        // Step 4 decides an MP_RESTORE value and records it before step 3 changes anything (design pass hist-sm). The
        // decision then rests on the disk as the start found it: the request on disk and the rollback under way that
        // step 3 is about to finish. A record that fails stops the start with that state unchanged, so the next start
        // decides the same way. When step 3 ran first, it consumed the request or finished the rollback that beat the
        // value, and a start after a failed record saw nothing that beat it and applied the value (V3 of the model).
        // With a record that cannot be read there is nothing to decide: step 3 runs, announces what it finished, and
        // the start stops with H27 (hardening round 3, B1). H14 for an ignored value comes with its record; H14 for a
        // value that was already handled comes after step 3's announcement.
        var value = envRestore?.Trim();
        if (string.IsNullOrEmpty(value)) value = null;
        record = ReadHandled(out var stateProblem);
        string? valueLine = null;
        if (value != null && stateProblem == null)
            valueLine = DecideValue(value, marker is { State.Word: MarkerWord.Restoring } ? marker.State.Id : null,
                unfinished: marker is { State.Word: not MarkerWord.Applied } || SavedUnfinished);

        FinishMarker(marker);

        if (value != null && stateProblem != null) throw H27(value, stateProblem);
        if (valueLine != null) ServerLog.Log(valueLine);

        ApplyRequest(value);

        if (SavedUnfinished && !markerIsReliabilityForm)
            throw new ServerStartException(H8(unfinishedReason));

        foreach (var id in index.Values.Where(m => m.Staged).Select(m => m.Id).ToList())
            DeleteGeneration(id);

        if (!File.Exists(Path.Combine(SavedDir, "world.dat")))
        {
            var count = List().Count;
            if (count > 0)
                throw new ServerStartException(
                    $"History: Saved/ has no world and history/ holds {count.ToString(CultureInfo.InvariantCulture)} generations. " +
                    "The server does not start. To restore one, write restore.request or set MP_RESTORE. " +
                    "To start a new world, move history/ away.");
        }
    }

    private void FinishUnfinishedDirectories()
    {
        if (!Directory.Exists(HistoryDir)) return;

        foreach (var dir in Directory.GetDirectories(HistoryDir, "*.del"))
        {
            var name = Path.GetFileName(dir);
            try
            {
                Files.DeleteDirectory(dir);
                ServerLog.Log($"History: deleted the unfinished directory {name}.");
            }
            catch (Exception e)
            {
                ReportStuck(name, $"deleting it failed: {ErrorName(e)}");
            }
        }

        foreach (var dir in Directory.GetDirectories(HistoryDir, "*.tmp"))
            FinishOrDeleteTmp(dir);
    }

    // Step 3, its first half: reads the marker and checks the generation it names, and changes nothing. Returns the
    // marker FinishMarker acts on: the word applied, or applying or restoring with a generation that verifies. A marker
    // that is unreadable or names a generation that is missing or fails its check is an unfinished Saved/
    // (SavedUnfinished), which step 5 or step 6 decides; the reliability form is left to LoadInto. Such a marker is no
    // rollback under way for step 4: no start can finish it, and a value's request is one way to replace Saved/.
    private FinishableMarker? ReadMarker()
    {
        if (!File.Exists(MarkerPath)) return null;

        MarkerState state;
        try { state = GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)); }
        catch (Exception) { state = new MarkerState(MarkerForm.Unreadable, null, null); }

        if (state.Form == MarkerForm.Reliability)
        {
            markerIsReliabilityForm = true;
            SavedUnfinished = true;
            return null;
        }
        if (state.Form == MarkerForm.Unreadable)
        {
            SavedUnfinished = true;
            unfinishedReason = "the marker is unreadable";
            return null;
        }
        if (state.Word == MarkerWord.Applied) return new FinishableMarker(state, new List<GenerationSet.Entry>());

        var id = state.Id!;
        IReadOnlyList<GenerationSet.Entry> files = new List<GenerationSet.Entry>();
        var known = index.ContainsKey(id);
        var why = known ? Verify(id, out files) : "does not exist";
        if (why != null)
        {
            SavedUnfinished = true;
            unfinishedReason = known
                ? $"the marker names generation {id}, which fails its check: {why}"
                : $"the marker names generation {id}, which does not exist";
            return null;
        }
        return new FinishableMarker(state, files);
    }

    // Step 3, its second half.
    private void FinishMarker(FinishableMarker? marker)
    {
        if (marker == null) return;
        var id = marker.State.Id!;
        switch (marker.State.Word)
        {
            case MarkerWord.Applied:
                // Saved/ is whole: an earlier apply or join point wrote every file and set the word. A start that set
                // it announced what it finished right after it set the word and before it tried this deletion, so
                // nothing is announced here (V1 of the model: a crash between the two used to leave a rollback that no
                // start announced). A join point written at run time has nothing to announce. A deletion that fails
                // again stops the start with H29, since the load refuses Saved/ while the marker exists.
                DeleteEndedMarker(id);
                return;
            case MarkerWord.Restoring:
            {
                // A rollback under way. A stop between the marker and the deletion of restore.request (restore step 3)
                // leaves the request, which then still names this generation: it is deleted first, as the stopped start
                // would have, and the rollback is finished and announced here, before step 5 can stop the start (V-1
                // and B1 of hardening round 2's verify round). A deletion that fails stops the start before Saved/
                // changes, so the next start finishes and announces it.
                var request = RequestNaming(id);
                var (point, noPointLine) = RestorePointOf(marker.State, request);
                FinishRollback(id, marker.Files, request, point, noPointLine, knownTick: null);
                finishedFrom = id;
                return;
            }
            default:
                FinishJoinPoint(id, marker.Files);
                finishedFrom = id;
                return;
        }
    }

    private const string UnknownRestorePoint =
        "Rollback: the restore point of this rollback is unknown, because its restore.request was gone when this start " +
        "finished it. saves lists the prerestore generations.";

    // The restore point of the rollback the marker "restoring" carries (V2 of the model), and the line that comes in
    // place of H11 when the start cannot name one (null: no line). The restore point is the generation the field names,
    // or none when the field is "-" (the attempt kept no copy: Saved/ equalled a generation, was unfinished or had no
    // world). A named generation that is no longer one in history/ (its directory was deleted or its generation.toml
    // damaged, which the index leaves out, or it is staged) has its own line, which names it (hardening round 4: the
    // line said that the restore.request was gone, which was not the reason). A marker without the field was written
    // before the design pass hist-sm; its restore point is the prerestore generation with the key of the request that
    // names its generation, as at step 5, and unknown when that request is gone. A request without a stamp is not the
    // one restore step 2 made a copy for, since step 5 stamps a request before the copy.
    private (GenerationManifest? Point, string? NoPointLine) RestorePointOf(MarkerState marker, RestoreRequestFile? request)
    {
        if (marker.Point == "") return (null, null);
        if (marker.Point != null)
            return Manifest(marker.Point) is { Staged: false } named
                ? (named, null)
                : (null, $"Rollback: the restore point of this rollback, generation {marker.Point}, is no longer a generation " +
                         "in history/. saves lists the prerestore generations.");
        if (request?.RequestedUtc is { } utc) return (RestorePointByKey(utc + " " + marker.Id), null);
        return (null, UnknownRestorePoint);
    }

    /// <summary>
    /// H33: the marker "restoring id" is on disk and restore.request, which still names its generation, could not be
    /// deleted, at restore step 3 or at start step 3. Saved/ has not changed at this start. The rollback is under way, and
    /// either way on finishes it once: with the request deleted by hand, step 3 of the next start finishes it from the
    /// marker. It was H8 until hardening round 4, whose reason said that writing Saved/ failed and whose way on (delete
    /// the marker) let the next start apply the request still on disk.
    /// </summary>
    internal static string H33(string id, Exception e) =>
        $"History: the rollback to generation {id} that Saved/joinpoint.incomplete names is not finished, because " +
        $"restore.request could not be deleted ({Reason(e)}). The server does not start. Fix the error, or delete " +
        "restore.request, then start again to finish the rollback.";

    /// <summary>
    /// Restore step 3 from the marker "restoring id" on, at start step 3 and at step 5: deletes request (the
    /// restore.request of this rollback, when it is still on disk), writes Saved/ from the generation, sets the
    /// marker's word to applied, announces the rollback (H11 or noPointLine, H12, rollback.applied) and deletes the
    /// marker. The announcement comes after the word and before the deletion, so a stop at any point either leaves
    /// "restoring" (the next start finishes and announces it) or comes after the announcement (the next start deletes
    /// an applied marker without a line). A failed deletion of the request stops the start with H33, a failure before the
    /// word with H8, a failed deletion of the marker with H29.
    /// </summary>
    private void FinishRollback(string id, IReadOnlyList<GenerationSet.Entry> files, RestoreRequestFile? request,
        GenerationManifest? point, string? noPointLine, int? knownTick)
    {
        if (request != null)
        {
            try { Files.DeleteFile(RequestPath); }
            catch (Exception e)
            {
                throw new ServerStartException(H33(id, e));
            }
        }
        try
        {
            WriteRestoredFiles(files);
            Files.OverwriteMarkerWord(MarkerPath, MarkerWord.Applied);
        }
        catch (Exception e)
        {
            // The word can be on disk though the write reported a failure (a flush that failed after the bytes went
            // out): Saved/ is whole then, and the rollback is announced as if the word had been set (B2 of hardening
            // round 2's verify round).
            if (!OnlyTheMarkerIsLeft(id))
                throw new ServerStartException(H8($"writing Saved/ from generation {id} failed: {Reason(e)}"));
        }
        AnnounceRollback(id, point, noPointLine, knownTick);
        DeleteEndedMarker(id);
    }

    // Finishing a join point at step 3 (H6), in the order of FinishRollback.
    private void FinishJoinPoint(string id, IReadOnlyList<GenerationSet.Entry> files)
    {
        try
        {
            WriteWorldFiles(files.Where(f => GenerationSet.IsWorldFile(f.Path)).ToList());
            Files.OverwriteMarkerWord(MarkerPath, MarkerWord.Applied);
        }
        catch (Exception e)
        {
            if (!OnlyTheMarkerIsLeft(id))
                throw new ServerStartException(H8($"writing Saved/ from generation {id} failed: {Reason(e)}"));
        }
        StandalonePersistence.ForgetSetAsideFile(SavedDir); // the finished join point is a new world, as in FinishFrom
        var text = $"History: Saved/ was being rewritten when the server stopped. Finished it from generation {id}.";
        ServerLog.Error(text);
        AddStartEvent("history.repaired", text, ("generation", id));
        DeleteEndedMarker(id);
    }

    // The marker says applied and Saved/ holds generation id: the load refuses Saved/ while the file exists, so a
    // deletion that fails stops the start with H29.
    private void DeleteEndedMarker(string id)
    {
        try { Files.DeleteFile(MarkerPath); }
        catch (Exception e)
        {
            throw new ServerStartException(H29(id, e));
        }
    }

    /// <summary>
    /// H11 when the rollback has a restore point; else noPointLine when the start cannot name it (RestorePointOf); then
    /// H12 and rollback.applied, whose prerestore field names the restore point or is empty.
    /// </summary>
    private void AnnounceRollback(string id, GenerationManifest? point, string? noPointLine, int? knownTick)
    {
        if (point != null)
            ServerLog.Log($"Rollback: kept the replaced state as generation {point.Id} (prerestore, tick " +
                          $"{point.Tick.ToString(CultureInfo.InvariantCulture)}).");
        else if (noPointLine != null)
            ServerLog.Log(noPointLine);
        RaiseApplied(id, point?.Id ?? "", knownTick, point?.Tick);
    }

    // The prerestore generation an attempt of the request with this key kept (restore step 2), the newest when a clock
    // that repeats a second made two with one key.
    private GenerationManifest? RestorePointByKey(string key) =>
        index.Values.Where(m => !m.Staged && m.Kind == "prerestore" && m.Request == key)
            .OrderByDescending(m => m.Seq).FirstOrDefault();

    /// <summary>H12 and rollback.applied.</summary>
    internal void RaiseApplied(string id, string prerestore, int? knownTick = null, int? replacedTick = null)
    {
        var tick = knownTick ?? (index.TryGetValue(id, out var m) ? m.Tick : 0);
        var text = $"Rollback: applied generation {id}. The world is at tick {tick.ToString(CultureInfo.InvariantCulture)}.";
        var data = new List<(string, string)>
        {
            ("generation", id), ("tick", tick.ToString(CultureInfo.InvariantCulture)), ("prerestore", prerestore),
        };
        if (replacedTick is { } replaced)
        {
            var lost = (long)replaced - tick;
            text = OwnerSafetyTexts.RollbackApplied(id, tick, lost);
            data.Add(("lostTicks", lost.ToString(CultureInfo.InvariantCulture)));
        }
        ServerLog.Log(text);
        AddStartEvent("rollback.applied", text, data.ToArray());
    }

    /// <summary>
    /// After the world is loaded: adopts Saved/ when no generation matches it (not in bootstrap mode, and only when a
    /// world is loaded), then logs H3 and, when the budget is too small, H24.
    /// </summary>
    public void AfterLoad()
    {
        if (!Options.Enabled) return;

        if (!server.BootstrapMode && server.worldData.savedGame != null)
            AdoptIfUnknown(server.worldData);

        var generations = List().Count;
        var free = ReadFreeBytes();
        var freeText = free == null ? "unknown" : $"{HistoryText.MiBRound(free.Value).ToString(CultureInfo.InvariantCulture)} MiB";
        var text = $"History: holds {generations.ToString(CultureInfo.InvariantCulture)} generations, " +
                   $"{HistoryText.MiBRound(usedBytes).ToString(CultureInfo.InvariantCulture)} MiB of " +
                   $"{Options.MaxTotalMiB.ToString(CultureInfo.InvariantCulture)} MiB. " +
                   $"Free on the data volume: {freeText}, floor {Options.MinFreeMiB.ToString(CultureInfo.InvariantCulture)} MiB.";

        long otherDirs = 0, otherBytes = 0;
        if (Directory.Exists(HistoryDir))
            foreach (var dir in Directory.GetDirectories(HistoryDir))
            {
                if (index.ContainsKey(Path.GetFileName(dir))) continue;
                otherDirs++;
                otherBytes += SizeOrZero(dir);
            }
        if (otherDirs > 0)
            text += $" {otherDirs.ToString(CultureInfo.InvariantCulture)} directories under history/ are not generations " +
                    $"({otherBytes.ToString(CultureInfo.InvariantCulture)} bytes).";
        ServerLog.Log(text);

        var warning = HistorySettings.Of(server).BudgetWarning();
        if (warning != null) ServerLog.Error(warning);
    }

    /// <summary>Raises each start event on the server thread, in the order they happened.</summary>
    public void RaiseStartEvents()
    {
        var pending = startEvents.ToList();
        server.Enqueue(() =>
        {
            foreach (var e in pending)
                server.events.Raise(e.Kind, e.Text, null, e.Data);
        });
    }

    /// <summary>
    /// Spec 3.4 "After the load". Finds the generation whose base equals the loaded one, else keeps Saved/ as an
    /// adopted generation. Nothing when [history] enabled is false.
    /// </summary>
    public void AdoptIfUnknown(WorldData data)
    {
        if (!Options.Enabled || data.savedGame == null) return;

        var wanted = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["world.dat"] = HistoryText.Sha256Hex(data.savedGame),
            ["session.dat"] = HistoryText.Sha256Hex(data.sessionData ?? Array.Empty<byte>()),
        };
        foreach (var (mapId, mapData) in data.mapData)
            wanted[$"maps/{mapId.ToString(CultureInfo.InvariantCulture)}.dat"] = HistoryText.Sha256Hex(mapData);
        var emptySession = HistoryText.Sha256Hex(Array.Empty<byte>());

        foreach (var m in index.Values.Where(m => !m.Staged).OrderByDescending(m => m.Seq))
        {
            var have = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in m.Files)
                if (f.Path == "world.dat" || f.Path == "session.dat" || IsMapSave(f.Path))
                    have[f.Path] = f.Sha256;
            if (!have.ContainsKey("session.dat")) have["session.dat"] = emptySession;
            if (have.Count == wanted.Count && have.All(h => wanted.TryGetValue(h.Key, out var w) && w == h.Value))
            {
                BaseGeneration = m.Id;
                return;
            }
        }

        var result = StoreCopy("adopted", "");
        if (result.Outcome == JoinPointWrite.Kept && result.Id != null)
        {
            BaseGeneration = result.Id;
            var text = $"History: Saved/ matches no stored generation. Kept it as generation {result.Id} (adopted).";
            ServerLog.Log(text);
            AddStartEvent("history.adopted", text, ("generation", result.Id));
        }
        else
        {
            ServerLog.Error($"History: Saved/ matches no stored generation and no copy was kept: {result.Reason}.");
        }
    }

    private static bool IsMapSave(string path) =>
        path.StartsWith("maps/", StringComparison.Ordinal) && path.EndsWith(".dat", StringComparison.Ordinal) &&
        !path.EndsWith("_cmds.dat", StringComparison.Ordinal) && GenerationSet.IsWorldFile(path);
}
