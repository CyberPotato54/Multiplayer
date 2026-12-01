using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>Restore requests and MP_RESTORE: spec 3.4 steps 4 and 5.</summary>
public sealed partial class StandaloneHistory
{
    public const string RequestFileName = "restore.request", BadRequestFileName = "restore.request.bad";
    private const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public string RequestPath => Path.Combine(DataDir, RequestFileName);
    public string StatePath => Path.Combine(HistoryDir, "state.toml");
    private string BadRequestPath => Path.Combine(DataDir, BadRequestFileName);

    public bool RestoreRequested => File.Exists(RequestPath);

    internal sealed record RestoreRequestFile(string? Id, string? RequestedBy, string? RequestedUtc, string? Source);

    private static bool IsIdOrNumber(string value) =>
        GenerationId.Pattern.IsMatch(value) || (value.Length > 0 && value.All(c => c >= '0' && c <= '9'));

    /// <summary>The full id or the number (leading zeros allowed), trimmed. A staged generation never resolves.</summary>
    public GenerationInfo? Resolve(string idOrNumber)
    {
        var value = (idOrNumber ?? "").Trim();
        if (!IsIdOrNumber(value)) return null;

        if (GenerationId.Pattern.IsMatch(value))
            return index.TryGetValue(value, out var byId) && !byId.Staged ? List().FirstOrDefault(i => i.Id == value) : null;

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seq)) return null;
        return List().FirstOrDefault(i => i.Seq == seq);
    }

    /// <summary>The newest stored generation with this label, or null. A staged generation never resolves.</summary>
    public GenerationInfo? ResolveLabel(string label)
    {
        var normal = CheckpointLabel.Normalize(label);
        if (normal == null) return null;
        return List().Where(i => i.Label == normal || (i.Keep.Length > 0 && i.Keep.Split(' ').Contains(normal))).OrderByDescending(i => i.Seq).FirstOrDefault();
    }

    public void RequestRestore(GenerationInfo target, string requestedBy, string source)
    {
        var request = new RestoreRequestFile(target.Id, requestedBy, server.UtcNow().ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture), source);
        Files.WriteFile(RequestPath, new UTF8Encoding(false).GetBytes(RequestText(request)), true);
    }

    /// <summary>The program's interface: false when nothing resolves.</summary>
    public bool RequestRestore(string idOrNumber, string requestedBy)
    {
        var target = Resolve(idOrNumber);
        if (target == null) return false;
        RequestRestore(target, requestedBy, "command");
        return true;
    }

    internal static string RequestText(RestoreRequestFile request)
    {
        var sb = new StringBuilder();
        if (request.Id != null) sb.Append("id = ").Append(TomlText.Quote(request.Id)).Append('\n');
        if (request.RequestedBy != null) sb.Append("requestedBy = ").Append(TomlText.Quote(request.RequestedBy)).Append('\n');
        if (request.RequestedUtc != null) sb.Append("requestedUtc = ").Append(TomlText.Quote(request.RequestedUtc)).Append('\n');
        if (request.Source != null) sb.Append("source = ").Append(TomlText.Quote(request.Source)).Append('\n');
        return sb.ToString();
    }

    /// <summary>G21. Null with the H13 reason when the size, the parse or the id fails.</summary>
    internal static RestoreRequestFile? ParseRequest(byte[] file, out string reason)
    {
        reason = "";
        if (file.Length > HistoryLimits.MaxRestoreRequestBytes)
        {
            reason = "the file is over 1 KiB";
            return null;
        }

        var start = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
        TomlTable root;
        try
        {
            root = Toml.ToModel(new UTF8Encoding(false).GetString(file, start, file.Length - start));
        }
        catch (Exception)
        {
            reason = "the file does not parse";
            return null;
        }

        string? id = null;
        if (root.TryGetValue("id", out var idValue))
        {
            if (idValue is string s) id = s.Trim();
            else if (idValue is long l) id = l.ToString(CultureInfo.InvariantCulture);
        }
        if (string.IsNullOrEmpty(id))
        {
            reason = "id is missing";
            return null;
        }

        string? requestedBy = root.TryGetValue("requestedBy", out var by) && by is string byText ? byText : null;
        string? source = root.TryGetValue("source", out var src) && src is string srcText ? srcText : null;

        string? requestedUtc = null;
        if (root.TryGetValue("requestedUtc", out var utcValue))
        {
            if (utcValue is string utcText)
            {
                var trimmed = utcText.Trim();
                if (trimmed.Length > 0) requestedUtc = trimmed;
            }
            else if (utcValue is TomlDateTime stamp)
            {
                requestedUtc = stamp.DateTime.ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture);
            }
        }
        return new RestoreRequestFile(id, requestedBy, requestedUtc, source);
    }

    // True from a failed read of restore.request until a read finds no file or reads it: the line about it is logged
    // once while it stays unreadable, though every store reads it.
    private bool requestUnreadable;

    /// <summary>
    /// The generation restore.request names, through Resolve, or null when there is no request or it names none that
    /// the next start could restore: it is over 1 KiB, does not parse, its id resolves to nothing, or it cannot be read.
    /// While it is not null the next start restores that generation. A store does not fail over a request it cannot
    /// read (M3, r1-m3): it keeps no generation for it and logs one line. No start applies such a request while it
    /// stays unreadable: the server process stops at its data directory check, which opens restore.request first
    /// (ServerDataDirCheck), and a start that gets past the check and still cannot read it refuses it as one that does
    /// not parse. Once the owner makes it readable, the next start applies it if its generation still exists (F-5 of
    /// the round 1 final review).
    /// </summary>
    internal string? RequestedGeneration()
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(RequestPath) || new FileInfo(RequestPath).Length > HistoryLimits.MaxRestoreRequestBytes)
            {
                requestUnreadable = false;
                return null;
            }
            bytes = File.ReadAllBytes(RequestPath);
        }
        catch (Exception e)
        {
            if (!requestUnreadable)
                ServerLog.Error($"History: restore.request cannot be read ({Reason(e)}), so no store keeps a generation for it. " +
                                "The next start stops at the data directory check until the file can be read. Make it " +
                                "readable to the server's user, or delete it.");
            requestUnreadable = true;
            return null;
        }
        requestUnreadable = false;
        var request = ParseRequest(bytes, out _);
        return request?.Id is { } value ? Resolve(value)?.Id : null;
    }

    // restore.request as parsed, null when there is none, it is over 1 KiB, does not parse or cannot be read.
    private RestoreRequestFile? RequestOnDisk()
    {
        try
        {
            if (!File.Exists(RequestPath) || new FileInfo(RequestPath).Length > HistoryLimits.MaxRestoreRequestBytes) return null;
            return ParseRequest(File.ReadAllBytes(RequestPath), out _);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // True when a and b are one MP_RESTORE value: equal as given, or two forms of one generation (its number, with any
    // leading zeros, and its full id) while that generation exists. Values are recorded and requests written as given,
    // and both the record and the request match by this rule (hardening round 5, X1 of the hard4 prober: a request
    // matched another form of its generation and the record did not, so a full id whose request the number applied was
    // new to the record and rolled back a second time). A value whose generation is gone matches as given only.
    private bool SameValue(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal) || (Resolve(a) is { } generation && Resolve(b)?.Id == generation.Id);

    // True when the request is one step 4 wrote for MP_RESTORE value v: its source is MP_RESTORE and its id is v as
    // given or another form of v's generation (SameValue; a build before the design pass hist-sm wrote the full id v
    // resolves to). A start that stopped between step 4 and the apply leaves it; the next start applies it, so H14
    // does not call the value ignored (N3).
    private bool IsEnvRequest(RestoreRequestFile? request, string v) =>
        request is { Source: "MP_RESTORE", Id: { } id } && SameValue(id, v);

    /// <summary>
    /// The record of history/state.toml: every MP_RESTORE value a start decided (applied, refused or ignored), as given,
    /// in the order they were decided. The last one is envRestoreHandled, which builds before hardening round 4 read and
    /// write alone; envRestoreDecided lists them all. The record held one value until then, so a start without the
    /// variable that recorded the value of a request replaced the record of a value that had lost, and that value rolled
    /// back when it was set again (B1 of the hist-sm prober); a value set again after another one rolled back again too.
    /// Whether it holds a value is RecordHolds, which counts the forms of one generation as one value.
    /// </summary>
    internal sealed record HandledValues(IReadOnlyList<string> Values);

    // True when the record holds value or another form of its generation (SameValue).
    private bool RecordHolds(string value) => record != null && record.Values.Any(r => SameValue(r, value));

    // The record in history/state.toml; null when nothing is at that path. problem says why an entry that exists gives no
    // record: it is a directory, cannot be read, does not parse, holds no envRestoreHandled string, or has an
    // envRestoreDecided entry that is not a list of strings. RecordHandled is the only writer and always writes both as a
    // file, so each of these means the entry was damaged or put there by hand (X1). A file without envRestoreDecided was
    // written by a build before hardening round 4, and its one value is the record. File.Exists is false for a directory
    // (and for a link to one), so that form is checked first; it used to read as "never handled" (F-1 of the round 1
    // final review). Any other entry is one File.Exists sees, and its read either fails or gives bytes that are judged as
    // above.
    private HandledValues? ReadHandled(out string? problem)
    {
        problem = null;
        byte[] bytes;
        try
        {
            if (Directory.Exists(StatePath))
            {
                problem = "is a directory";
                return null;
            }
            if (!File.Exists(StatePath)) return null;
            bytes = File.ReadAllBytes(StatePath);
        }
        catch (Exception e)
        {
            problem = $"cannot be read ({Reason(e)})";
            return null;
        }

        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        TomlTable root;
        try
        {
            root = Toml.ToModel(new UTF8Encoding(false).GetString(bytes, start, bytes.Length - start));
        }
        catch (Exception)
        {
            problem = "does not parse";
            return null;
        }
        if (!root.TryGetValue("envRestoreHandled", out var v) || v is not string last)
        {
            problem = "holds no envRestoreHandled value";
            return null;
        }
        var values = new List<string>();
        if (root.TryGetValue("envRestoreDecided", out var listed))
        {
            if (listed is not TomlArray array || array.Any(x => x is not string))
            {
                problem = "holds an envRestoreDecided entry that is not a list of values";
                return null;
            }
            foreach (var x in array.Cast<string>())
                if (!values.Contains(x, StringComparer.Ordinal)) values.Add(x);
        }
        if (!values.Contains(last, StringComparer.Ordinal)) values.Add(last);
        return new HandledValues(values);
    }

    // A record failed while Saved/ may be unfinished: the value lost to a request or to a rollback under way, or its own
    // request belongs to the rollback under way. Step 3 has not run and this start changed nothing, so the next start
    // decides the value the same way (n1 of the round 2 code review: the way on). The line makes no claim about Saved/.
    private static ServerStartException StateNotWritten(Exception e) =>
        new($"Rollback: could not write history/state.toml: {Reason(e)}. Fix the error or remove MP_RESTORE, then start again.");

    // The stop when a write fails before the rollback that restore.request asks for began: this start has not changed
    // Saved/ since step 3 (SavedUnchanged), the request stays for the next start, and copy, when there is one, holds
    // Saved/. The line names the generation as the request names it (the number or the id that was given). unfinished: a
    // marker that this start has not finished is on disk (a join point's, or one that names no generation that
    // verifies), so Saved/ is unchanged and unfinished, and the line says so (N1 of the hist-sm prober: "Saved/ is
    // unchanged" alone read as whole).
    private ServerStartException RequestWaits(string what, Exception e, RestoreRequestFile request, GenerationManifest? copy,
        bool env, bool unfinished)
    {
        var kept = copy == null
            ? ""
            : $", and generation {copy.Id} (prerestore, tick {copy.Tick.ToString(CultureInfo.InvariantCulture)}) holds a copy of it";
        var marker = unfinished ? ", and Saved/joinpoint.incomplete still marks it unfinished" : "";
        var apply = request.Id is { } id && Resolve(id) != null
            ? $"apply the rollback to generation {HistoryText.Clean(id)}"
            : "apply or refuse restore.request";
        return new ServerStartException(
            $"Rollback: {what}: {Reason(e)}. {SavedUnchanged()}{marker}{kept}. Fix the error, then start again to {apply}, or " +
            $"delete restore.request{(env ? " and remove MP_RESTORE" : "")} to start without it.");
    }

    // What a line of step 5 that changed nothing says about Saved/ (H30 and H13). When step 3 of this start finished a
    // join point or a rollback, it rewrote Saved/ from that generation (H6, or H12) before step 5 ran, so the line names
    // it (hardening round 5, I6 of the hard4 prober: after "Finished it from generation <J>" the line said "Saved/ is
    // unchanged" alone, which was false for the start).
    private string SavedUnchanged() =>
        finishedFrom == null ? "Saved/ is unchanged" : $"Saved/ is unchanged since this start finished it from generation {finishedFrom}";

    // The record as this start read it (PrepareForLoad) and as its own writes changed it; null when there was none or it
    // could not be read.
    private HandledValues? record;

    // Writes the record with value added to the values decided before. envRestoreHandled is the value just decided.
    private void RecordHandled(string value)
    {
        var all = new List<string>(record?.Values ?? Array.Empty<string>());
        if (!all.Contains(value, StringComparer.Ordinal)) all.Add(value);
        var text = "envRestoreHandled = " + TomlText.Quote(value) + "\n" +
                   "handledUtc = " + TomlText.Quote(server.UtcNow().ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture)) + "\n" +
                   "envRestoreDecided = [" + string.Join(", ", all.Select(TomlText.Quote)) + "]\n";
        Files.WriteFile(StatePath, new UTF8Encoding(false).GetBytes(text), true);
        record = new HandledValues(all);
    }

    private static string Reason(Exception e) => $"{ErrorName(e)}: {e.Message}";

    /// <summary>
    /// H27. The record exists so that a handled value never fires twice (spec 3.4 step 4: without it every restart
    /// would roll back again). With MP_RESTORE set and a damaged state.toml the start cannot tell a handled value from a
    /// new one, so it stops (X1); step 3 runs first and announces what it finished. Without the variable the file is not
    /// needed, and a record written later replaces it. The first way on starts without applying the value; a
    /// restore.request that exists is applied or refused at that start all the same, so the line says so when there is
    /// one (F-4 of the round 1 final review).
    /// </summary>
    private ServerStartException H27(string v, string problem) =>
        new($"Rollback: MP_RESTORE={HistoryText.Clean(v)} is set and history/state.toml {problem}. The start cannot tell " +
            "whether the value was already handled, so the server does not start. Remove MP_RESTORE to start without " +
            "applying it, or delete history/state.toml to have the next start handle the value as new." +
            (RestoreRequested ? " A restore.request exists, and the next start applies or refuses it either way." : ""));

    /// <summary>
    /// Spec 3.4 step 4 for MP_RESTORE value v, with history/state.toml absent or readable (record holds it). Runs
    /// before step 3 changes anything, and records every new value before the start goes on: a value that lost to the
    /// request on disk or to the rollback under way (rollbackUnderWay, its target) is recorded as ignored, and a value
    /// that rolls back is recorded with its request on disk, before step 5 copies, refuses or writes the marker (V4 and
    /// V5 of the model). A value is recorded as given and added to the values decided before, so the same value set
    /// again later is a handled one, also when a start without the variable applied its request or another value was
    /// recorded since (B1 of the hist-sm prober), and so is another form of its generation (SameValue). Logs H14 for an
    /// ignored value. unfinished: a marker that step 3 has not finished is on disk (RequestWaits). Returns the H14 line
    /// of a value that was already handled, which changes nothing and which the start logs after step 3, or null.
    /// </summary>
    private string? DecideValue(string v, string? rollbackUnderWay, bool unfinished)
    {
        var shown = HistoryText.Clean(v);
        var exists = RestoreRequested;
        var onDisk = exists ? RequestOnDisk() : null;
        var own = IsEnvRequest(onDisk, v);

        // Step 4 writes the request for a value, then records the value. A start that stopped between the two leaves
        // the request with the value unrecorded, and one that stopped later leaves both; the next start goes on from
        // either, and "already handled" would tell the owner that nothing happens.
        if (RecordHolds(v))
            return own ? null : $"Rollback: MP_RESTORE={shown} was already handled. Remove the variable.";

        if (own)
        {
            try { RecordHandled(v); }
            catch (Exception e)
            {
                // With the value's own rollback under way (its record lost since) Saved/ may be torn: no "unchanged".
                throw rollbackUnderWay == null
                    ? RequestWaits("could not write history/state.toml", e, onDisk!, null, true, unfinished)
                    : StateNotWritten(e);
            }
            return null;
        }

        // The file wins over a new value, and so does a rollback under way whose request is already gone (V3). The line
        // follows the record it reports, before step 3 deletes the request or finishes the rollback.
        if (exists || rollbackUnderWay != null)
        {
            try { RecordHandled(v); }
            catch (Exception e)
            {
                throw StateNotWritten(e);
            }
            ServerLog.Log(exists
                ? $"Rollback: MP_RESTORE={shown} is ignored because restore.request exists. Remove the variable."
                : $"Rollback: MP_RESTORE={shown} is ignored because a rollback to generation {rollbackUnderWay} is under way. " +
                  "Remove the variable.");
            return null;
        }

        var request = new RestoreRequestFile(v, null,
            server.UtcNow().ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture), "MP_RESTORE");
        try { Files.WriteFile(RequestPath, new UTF8Encoding(false).GetBytes(RequestText(request)), true); }
        catch (Exception e)
        {
            throw new ServerStartException(
                $"Rollback: could not write restore.request for MP_RESTORE={shown}: {Reason(e)}. Fix the error and start " +
                "again, or remove MP_RESTORE to start without the rollback.");
        }
        try { RecordHandled(v); }
        catch (Exception e)
        {
            throw RequestWaits("could not write history/state.toml", e, request, null, true, unfinished);
        }
        return null;
    }

    /// <summary>
    /// Spec 3.4 step 5 (restore steps 1 to 4). v: MP_RESTORE, null when unset. A ServerStartException stops the start.
    /// </summary>
    private void ApplyRequest(string? v)
    {
        if (!RestoreRequested) return;

        RestoreRequestFile? parsed;
        string parseReason;
        try { parsed = ParseRequest(File.ReadAllBytes(RequestPath), out parseReason); }
        catch (Exception)
        {
            parsed = null;
            parseReason = "the file does not parse";
        }

        // A request step 4 wrote whose value the record lacks: a start stopped between step 4's two writes, and the
        // owner then removed the variable or set another value. Its value is recorded before anything changes, as step 4
        // records it, so that the value set again is a handled one whether this start applies or refuses the request (V4
        // and V5). The record keeps every value decided before, among them one that lost to this request (B1 of the
        // hist-sm prober: the record held one value, so a start without the variable replaced the record of the value
        // that lost, and a start with another value set left this one out to keep that value's record, and it rolled
        // back again when set again). The request of the value that is set is that value's own (its id the value as
        // given or another form of its generation, IsEnvRequest), which step 4 recorded, so its id is not recorded as a
        // second value: the record of the value holds it (hardening round 5, X1 of the hard4 prober: the record held the
        // value as given only, so the full id of a request that the number applied stayed new to it and rolled back
        // again). A record that fails stops the start with the request in place.
        if (parsed is { Source: "MP_RESTORE", Id: { } value } && !(v != null && IsEnvRequest(parsed, v)) &&
            !RecordHolds(value))
        {
            try { RecordHandled(value); }
            catch (Exception e)
            {
                throw RequestWaits("could not write history/state.toml", e, parsed, null, v != null, SavedUnfinished);
            }
        }

        // Restore step 1. The request must not stay as restore.request, or a later start would apply it after play went
        // on (B1). When the rename fails the request is deleted; when the deletion fails too, the start stops. A value
        // of the request is recorded before this (step 4, or above), so a refusal never leaves a value that a later
        // start applies (V5 of the model: the record came after the request was set aside, and could fail).
        void Refuse(RestoreRequestFile? request, string reason)
        {
            var refused = $"Rollback: refused the request for \"{HistoryText.Clean(request?.Id)}\": {reason}. {SavedUnchanged()}.";
            string setAside;
            try
            {
                Files.RenameFile(RequestPath, BadRequestPath);
                setAside = "The request is kept as restore.request.bad.";
            }
            catch (Exception renameError)
            {
                try { Files.DeleteFile(RequestPath); }
                catch (Exception deleteError)
                {
                    throw new ServerStartException(
                        $"{refused} The request could not be renamed to restore.request.bad ({Reason(renameError)}) " +
                        $"or deleted ({Reason(deleteError)}), so the server does not start. " +
                        "Delete restore.request to start without the rollback, or fix the error and start again to apply or refuse it.");
                }
                setAside = $"The request is deleted, because renaming it to restore.request.bad failed ({Reason(renameError)}).";
            }

            var text = refused + " " + setAside;
            ServerLog.Error(text);
            AddStartEvent("rollback.refused", text, ("reason", HistoryText.Clean(reason, 256)));
        }

        if (parsed == null)
        {
            Refuse(null, parseReason);
            return;
        }

        var value5 = parsed.Id!;
        if (!IsIdOrNumber(value5))
        {
            Refuse(parsed, $"\"{HistoryText.Clean(value5)}\" is no generation id or number");
            return;
        }
        var target = Resolve(value5);
        if (target == null)
        {
            Refuse(parsed, $"generation {HistoryText.Clean(value5)} does not exist");
            return;
        }
        var why = Verify(target.Id, out var targetFiles);
        if (why != null)
        {
            Refuse(parsed, $"generation {target.Id} fails its check: {why}");
            return;
        }

        // The stamp.
        var request5 = parsed;
        if (request5.RequestedUtc == null)
        {
            try
            {
                request5 = parsed with
                {
                    Id = target.Id,
                    RequestedUtc = server.UtcNow().ToUniversalTime().ToString(UtcFormat, CultureInfo.InvariantCulture),
                };
                Files.WriteFile(RequestPath, new UTF8Encoding(false).GetBytes(RequestText(request5)), true);
            }
            catch (Exception e)
            {
                Refuse(parsed, $"the current state cannot be kept as a restore point: {Reason(e)}");
                return;
            }
        }

        // The restore point. Refuse runs outside the try, so a start it stops is not taken for a failed copy. An
        // earlier attempt of this request may have made it already (a start that stopped before the marker): that
        // generation is found by the request's key and named as this start's restore point (F-3 of the round 1 final
        // review), so H11 and rollback.applied tell the owner how to undo it.
        var key = request5.RequestedUtc + " " + target.Id;
        var copy = RestorePointByKey(key);
        string? copyFailure = null;
        if (copy == null && SavedUnfinished)
        {
            ServerLog.Error("Rollback: Saved/ was unfinished, so it is not kept as a restore point.");
        }
        else if (copy == null && File.Exists(Path.Combine(SavedDir, "world.dat")))
        {
            try
            {
                var present = GenerationSet.FromSaved(SavedDir, new List<GenerationSet.LeftOut>());
                var signature = new HashSet<string>(present.All.Select(e => e.Path + "\n" + e.Sha256), StringComparer.Ordinal);
                var needed = !index.Values.Any(m =>
                    !m.Staged && m.Files.Count == signature.Count &&
                    m.Files.All(f => signature.Contains(f.Path + "\n" + f.Sha256)));
                if (needed)
                {
                    var result = StoreCopy("prerestore", key, target.Id);
                    if (result.Outcome != JoinPointWrite.Kept || result.Id == null) copyFailure = result.Reason;
                    else copy = Manifest(result.Id);
                }
            }
            catch (Exception e)
            {
                copyFailure = Reason(e);
            }
        }
        if (copyFailure != null)
        {
            Refuse(request5, $"the current state cannot be kept as a restore point: {copyFailure}");
            return;
        }

        // Apply (restore steps 3 and 4). The marker "restoring <target> <restore point>" commits the rollback: from
        // then on step 3 of any start finishes it and names its restore point from the marker (V2 of the model). The
        // value was recorded before (step 4, or above), so a rollback never begins with its value unrecorded (F-1 of the
        // round 1 final review). The marker is written through AtomicFile, so a write that fails leaves no marker of
        // this rollback: Saved/ is unchanged and the request stays for the next start (V6 of the model: the start used
        // to stop with H8, which says Saved/ is unfinished). A marker of an unfinished Saved/ that stays is H8's case.
        try { WriteMarker(MarkerWord.Restoring, target.Id, copy?.Id ?? ""); }
        catch (Exception e)
        {
            if (SavedUnfinished)
                throw new ServerStartException(H8($"writing Saved/ from generation {target.Id} failed: {Reason(e)}"));
            throw RequestWaits("could not write Saved/joinpoint.incomplete", e, request5, copy, v != null, unfinished: false);
        }
        FinishRollback(target.Id, targetFiles, request5, copy, noPointLine: null, knownTick: target.Tick);

        SavedUnfinished = false;
        unfinishedReason = "";
        markerIsReliabilityForm = false;
    }

    // restore.request when it resolves to generation id, else null: no request, one over 1 KiB, one that does not parse
    // or cannot be read, or one that names another generation or none. Logs nothing.
    private RestoreRequestFile? RequestNaming(string id)
    {
        try
        {
            if (!File.Exists(RequestPath) || new FileInfo(RequestPath).Length > HistoryLimits.MaxRestoreRequestBytes) return null;
            var request = ParseRequest(File.ReadAllBytes(RequestPath), out _);
            return request?.Id is { } value && Resolve(value)?.Id == id ? request : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
