using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Multiplayer.Common;

namespace Multiplayer.Harness;

public sealed record RunInfo(string Scenario, string ModSha, string ServerSha, string Game, LaunchMode A, LaunchMode B,
    double Seconds, IReadOnlyList<string> Evidence, bool DebugMode = false, bool DevModeA = false,
    bool DevModeB = false, ModSet? ModSet = null);

/// verdict.json (G30, spec 3.2 schema 2). digest is null without digests (G55); checkpoints is null without
/// --checkpoints and without plan CheckpointTicks (G62).
public static class VerdictJson
{
    public static string Write(VerdictResult v, RunFacts f, RunInfo info)
    {
        var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream,
                   new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var last = Coverage.LastPollPerEpoch(f.Polls);

            w.WriteStartObject();
            w.WriteNumber("schema", 2);
            w.WriteString("scenario", info.Scenario);
            w.WriteString("result", v.Result);
            w.WriteString("reason", v.Reason);
            if (v.Detail != null)
                w.WriteString("detail", v.Detail);

            w.WriteStartObject("build");
            w.WriteString("mod", info.ModSha);
            w.WriteString("server", info.ServerSha);
            w.WriteString("game", info.Game);
            w.WriteNumber("protocol", MpVersion.Protocol);
            w.WriteEndObject();

            w.WriteStartObject("profile");
            w.WriteString("a", ModeText(info.A));
            w.WriteString("b", ModeText(info.B));
            w.WriteBoolean("debugMode", info.DebugMode);
            w.WriteStartObject("devMode");
            w.WriteBoolean("a", info.DevModeA);
            w.WriteBoolean("b", info.DevModeB);
            w.WriteEndObject();
            w.WriteEndObject();

            if (info.ModSet != null) WriteModSet(w, info.ModSet, info);

            w.WriteStartObject("ticks");
            w.WriteNumber("start", f.StartTick);
            if (v.EndTick >= 0) w.WriteNumber("end", v.EndTick); else w.WriteNull("end");
            w.WriteEndObject();

            WriteOracle(w, f, last);

            WriteDigest(w, f.Digest);
            WriteCheckpoints(w, f.Checkpoints);
            WriteHold(w, f.Hold);
            WriteLink(w, f.Link);
            WriteFeel(w, f.Feel);
            WriteSoakHours(w, f.Soak);
            WriteResources(w, f.Resources);
            WriteWorldBytes(w, f.WorldSizes);

            w.WriteStartObject("errors");
            WriteCounts(w, "a", v.Errors.ByRole.GetValueOrDefault("a") ?? new ErrorCounts(0, 0));
            WriteCounts(w, "b", v.Errors.ByRole.GetValueOrDefault("b") ?? new ErrorCounts(0, 0));
            WriteCounts(w, "server", v.Errors.Server);
            WriteStrings(w, "oneSided", v.Errors.OneSided);
            w.WriteBoolean("logLimit", v.Errors.LogLimit);
            w.WriteEndObject();

            WriteChecks(w, Verdict.Checks(f));
            WriteStrings(w, "findings", v.Findings);
            WriteStrings(w, "coverage", v.CoverageMessages);
            WriteStrings(w, "coverageSkipped", Coverage.Skipped(f));
            WriteStrings(w, "evidence", info.Evidence);
            w.WriteNumber("seconds", info.Seconds);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// The mod set of a --modset run: its name and manifest hash, its mods in load order and what each batch role
    /// dropped. A run without a set has no such block.
    private static void WriteModSet(Utf8JsonWriter w, ModSet set, RunInfo info)
    {
        w.WriteStartObject("modset");
        w.WriteString("name", set.Name);
        w.WriteString("hash", set.Hash);
        WriteStrings(w, "mods", set.Mods.Select(m => m.Id).ToList());
        w.WriteStartObject("dropped");
        WriteStrings(w, "a", set.DroppedIds(info.A, info.B));
        WriteStrings(w, "b", set.DroppedIds(info.A, info.B));
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void WriteOracle(Utf8JsonWriter w, RunFacts f, Dictionary<int, SyncStatsPoll> last)
    {
        w.WriteStartObject("oracle");
        w.WriteString("mode", f.Mode.ToString());
        w.WriteNumber("epochs", f.Epochs);
        var final = last.GetValueOrDefault(f.Epochs);
        w.WriteNumber("lastReferenceTick", final?.Monitor.LastReferenceTick ?? -1);
        w.WriteNumber("referenceChanges", last.Values.Sum(p => p.Monitor.Changes));

        var epochs = last.Keys.OrderBy(e => e).ToList();
        var names = last.Values.SelectMany(p => p.Players).Select(p => p.Player).Distinct()
            .OrderBy(n => n, StringComparer.Ordinal);

        w.WriteStartArray("players");
        foreach (var name in names)
        {
            var lines = epochs.Select(e => last[e].Players.FirstOrDefault(p => p.Player == name))
                .Where(p => p != null).Select(p => p!).ToList();
            if (lines.All(p => p.IsReference))
                continue;

            w.WriteStartObject();
            w.WriteString("name", name);
            w.WriteNumber("expected", lines.Sum(p => p.Expected));
            w.WriteNumber("compared", lines.Sum(p => p.Compared));
            w.WriteNumber("dropped", lines.Sum(p => p.Dropped));
            w.WriteNumber("lastCompared", lines.Max(p => p.Last));
            w.WriteBoolean("diverged", lines.Any(p => p.Diverged));
            w.WriteStartArray("segments");
            foreach (var e in epochs)
                foreach (var s in last[e].Segments.Where(s => s.Player == name))
                {
                    w.WriteStartObject();
                    w.WriteNumber("epoch", e);
                    w.WriteString("reference", s.Reference);
                    w.WriteNumber("first", s.First);
                    w.WriteNumber("last", s.Last);
                    w.WriteNumber("expected", s.Expected);
                    w.WriteNumber("compared", s.Compared);
                    w.WriteNumber("dropped", s.Dropped);
                    w.WriteString("closed", s.Closed);
                    w.WriteEndObject();
                }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteDigest(Utf8JsonWriter w, DigestFacts? d)
    {
        if (d == null || !(d.OnA || d.OnB))
        {
            w.WriteNull("digest");
            return;
        }

        var s = d.Summary;
        w.WriteStartObject("digest");
        w.WriteStartObject("a");
        w.WriteBoolean("on", d.OnA);
        w.WriteNumber("lines", s.LinesA);
        w.WriteEndObject();
        w.WriteStartObject("b");
        w.WriteBoolean("on", d.OnB);
        w.WriteNumber("lines", s.LinesB);
        w.WriteEndObject();
        // A role without a digest has no sample: null, as run.txt shows `off` for it.
        w.WriteStartObject("sample");
        if (d.OnA) w.WriteNumber("a", d.SampleA); else w.WriteNull("a");
        if (d.OnB) w.WriteNumber("b", d.SampleB); else w.WriteNull("b");
        w.WriteEndObject();
        w.WriteNumber("comparedTicks", s.Level0Ticks);
        w.WriteNumber("sampledTicks", s.Level1Ticks);
        w.WriteNumber("badLines", s.BadLines);
        w.WriteNumber("repeatsUnchecked", s.RepeatsUnchecked);
        if (s.FirstDiff is { } diff)
        {
            w.WriteStartObject("firstDiff");
            w.WriteNumber("tick", diff.Tick);
            w.WriteNumber("level", diff.Level);
            w.WriteString("field", diff.Field);
            w.WriteString("a", diff.A);
            w.WriteString("b", diff.B);
            w.WriteString("kind", diff.Kind);
            w.WriteEndObject();
        }
        else
            w.WriteNull("firstDiff");
        w.WriteEndObject();
    }

    private static void WriteCheckpoints(Utf8JsonWriter w, CheckpointFacts? c)
    {
        if (c == null)
        {
            w.WriteNull("checkpoints");
            return;
        }

        w.WriteStartObject("checkpoints");
        w.WriteBoolean("trusted", c.Trusted);
        w.WriteStartArray("items");
        foreach (var item in c.Items)
        {
            w.WriteStartObject();
            w.WriteNumber("tick", item.Tick);
            w.WriteBoolean("equal", item.Equal);
            if (item.Missing != null) w.WriteString("missing", item.Missing); else w.WriteNull("missing");
            WriteStrings(w, "differs", item.Differs);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// hold: the hold check's violations, skipped and missing held hashes, and per absence and map the figures (the
    /// leak is M8). Null on a run that has no hold check.
    private static void WriteHold(Utf8JsonWriter w, HoldResult? h)
    {
        if (h == null)
        {
            w.WriteNull("hold");
            return;
        }

        w.WriteStartObject("hold");
        WriteStrings(w, "violations", h.Violations);
        WriteStrings(w, "skipped", h.Skipped);
        WriteStrings(w, "missing", h.Missing);
        w.WriteStartArray("figures");
        foreach (var f in h.Figures)
        {
            w.WriteStartObject();
            w.WriteString("role", f.Role);
            w.WriteNumber("map", f.MapId);
            w.WriteNumber("left", f.Left);
            w.WriteNumber("back", f.Back);
            if (f.PausedAt is { } at) w.WriteNumber("pausedAt", at); else w.WriteNull("pausedAt");
            if (f.Leak is { } leak) w.WriteNumber("leak", leak); else w.WriteNull("leak");
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// link: the visit link checks' violations (check, reading or series, detail) and the mixed windows that were not
    /// judged. Null on a run whose plan reads no link.
    private static void WriteLink(Utf8JsonWriter w, LinkResult? l)
    {
        if (l == null)
        {
            w.WriteNull("link");
            return;
        }

        w.WriteStartObject("link");
        w.WriteStartArray("violations");
        foreach (var v in l.Violations)
        {
            w.WriteStartObject();
            w.WriteString("check", v.Check);
            w.WriteString("name", v.Name);
            w.WriteString("detail", v.Detail);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        WriteStrings(w, "mixed", l.Mixed);
        w.WriteEndObject();
    }

    private static void WriteNumberOrNull(Utf8JsonWriter w, string name, double? v)
    {
        if (v is { } d) w.WriteNumber(name, Math.Round(d, 3)); else w.WriteNull(name);
    }

    private static void WriteKind(Utf8JsonWriter w, string name, KindFigure k)
    {
        w.WriteStartObject(name);
        w.WriteNumber("count", k.Count);
        w.WriteNumber("median", Math.Round(k.Median, 3));
        w.WriteNumber("max", Math.Round(k.Max, 3));
        w.WriteEndObject();
    }

    private static void WriteLongOrNull(Utf8JsonWriter w, string name, long? value)
    {
        if (value is { } v) w.WriteNumber(name, v); else w.WriteNull(name);
    }

    /// soakHours: the overnight soak's table, a row per hour of the run and the growth lines. Null on other runs.
    private static void WriteSoakHours(Utf8JsonWriter w, SoakTable? t)
    {
        if (t == null)
        {
            w.WriteNull("soakHours");
            return;
        }

        w.WriteStartObject("soakHours");
        w.WriteStartArray("hours");
        foreach (var h in t.Hours)
        {
            w.WriteStartObject();
            w.WriteNumber("hour", h.Hour);
            w.WriteNumber("playingSeconds", Math.Round(h.PlayingSeconds, 1));
            WriteKind(w, "m1", h.M1);
            WriteKind(w, "m2", h.M2);
            WriteKind(w, "m3JoinPoint", h.M3JoinPoint);
            WriteKind(w, "m3QuitSave", h.M3QuitSave);
            if (h.StopShare is { } share)
                w.WriteNumber("stopShare", Math.Round(share, 5));
            else
                w.WriteNull("stopShare");
            WriteNumberOrNull(w, "timerRate", h.TimerRate == null ? null : Math.Round(h.TimerRate.Value, 2));
            WriteKind(w, "m5", h.M5);
            WriteLongOrNull(w, "worldMax", h.WorldMax);
            w.WriteNumber("worldJoinPoints", h.WorldJoinPoints);
            WriteLongOrNull(w, "saved", h.Saved);
            WriteLongOrNull(w, "history", h.History);
            w.WriteStartArray("baselines");
            foreach (var b in h.Baselines)
            {
                w.WriteStartObject();
                w.WriteString("role", b.Role);
                w.WriteNumber("workingSetMiB", b.WorkingSetMiB);
                w.WriteNumber("privateMiB", b.PrivateMiB);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteNumber("clockStops", h.ClockStops);
            w.WriteNumber("stoppedSeconds", Math.Round(h.StoppedSeconds, 3));
            w.WriteNumber("slowLines", h.SlowLines);
            w.WriteNumber("slowPasses", h.SlowPasses);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("growth");
        foreach (var line in t.Growth) w.WriteStringValue(line);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// feel: the report-only figures M1 to M7 and their misses. Null on a run that has no feel figures.
    private static void WriteFeel(Utf8JsonWriter w, FeelReport? r)
    {
        if (r == null)
        {
            w.WriteNull("feel");
            return;
        }

        w.WriteStartObject("feel");
        w.WriteStartArray("m1");
        foreach (var m in r.M1)
        {
            w.WriteStartObject();
            w.WriteString("joiner", m.Joiner);
            w.WriteString("connecting", m.ConnectingUtc.ToString("O", CultureInfo.InvariantCulture));
            w.WriteNumber("count", m.Count);
            w.WriteNumber("sum", Math.Round(m.SumSeconds, 3));
            w.WriteNumber("max", Math.Round(m.MaxSeconds, 3));
            w.WriteBoolean("ok", m.Ok);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        WriteStops(w, "m2", r.M2);
        WriteStops(w, "m3", r.M3);
        w.WriteStartArray("m3Share");
        foreach (var m in r.M3Share)
        {
            w.WriteStartObject();
            w.WriteString("role", m.Role);
            w.WriteNumber("hour", m.Hour);
            w.WriteNumber("stopped", Math.Round(m.StoppedSeconds, 3));
            w.WriteNumber("playing", Math.Round(m.PlayingSeconds, 3));
            w.WriteNumber("share", Math.Round(m.Share, 5));
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("m4Windows");
        foreach (var m in r.M4Windows)
        {
            w.WriteStartObject();
            w.WriteString("role", m.Role);
            w.WriteNumber("map", m.MapId);
            w.WriteNumber("timerFrom", m.TimerFrom);
            w.WriteNumber("timerTo", m.TimerTo);
            w.WriteNumber("speed", m.Speed);
            w.WriteNumber("mapPerTimer", Math.Round(m.MapPerTimer, 4));
            w.WriteNumber("rateLow", m.RateLow);
            w.WriteNumber("rateHigh", m.RateHigh);
            if (m.WithinRate is { } within) w.WriteBoolean("withinRate", within); else w.WriteNull("withinRate");
            w.WriteBoolean("mixed", m.Mixed);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("m4Timer");
        foreach (var m in r.M4Timer)
        {
            w.WriteStartObject();
            w.WriteString("role", m.Role);
            w.WriteNumber("map", m.MapId);
            w.WriteString("from", m.From.ToString("O", CultureInfo.InvariantCulture));
            w.WriteNumber("windows", m.Windows);
            WriteNumberOrNull(w, "median", m.Median);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("m5");
        foreach (var m in r.M5)
        {
            w.WriteStartObject();
            w.WriteString("role", m.Role);
            w.WriteString("connecting", m.ConnectingUtc.ToString("O", CultureInfo.InvariantCulture));
            w.WriteNumber("seconds", Math.Round(m.Seconds, 3));
            w.WriteNumber("limit", m.Limit);
            w.WriteNumber("hour", m.Hour);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("m6");
        foreach (var m in r.M6)
        {
            w.WriteStartObject();
            w.WriteString("role", m.Role);
            w.WriteNumber("seconds", m.Seconds);
            w.WriteNumber("stopMax", Math.Round(m.StopMax, 3));
            WriteNumberOrNull(w, "catchUp", m.CatchUpSeconds);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        if (r.M7 is { } world)
        {
            w.WriteStartObject("m7");
            w.WriteNumber("maxBytes", world.MaxBytes);
            WriteNumberOrNull(w, "growthPerHour", world.GrowthPerHour);
            WriteNumberOrNull(w, "hoursToCap", world.HoursToCap);
            w.WriteEndObject();
        }
        else
            w.WriteNull("m7");

        WriteStrings(w, "findings", r.Findings);
        w.WriteEndObject();
    }

    private static void WriteStops(Utf8JsonWriter w, string name, IReadOnlyList<StopAt> stops)
    {
        w.WriteStartArray(name);
        foreach (var s in stops)
        {
            w.WriteStartObject();
            w.WriteString("role", s.Role);
            w.WriteNumber("timer", s.Timer);
            w.WriteNumber("seconds", Math.Round(s.Seconds, 3));
            w.WriteString("kind", s.Kind);
            if (s.Cause != null) w.WriteString("cause", s.Cause); else w.WriteNull("cause");
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    private static void WriteMedians(Utf8JsonWriter w, string name, Medians? m)
    {
        if (m == null)
        {
            w.WriteNull(name);
            return;
        }

        w.WriteStartObject(name);
        w.WriteNumber("workingSet", m.WorkingSet);
        w.WriteNumber("privateBytes", m.Private);
        w.WriteEndObject();
    }

    private static void WriteRatio(Utf8JsonWriter w, string name, double? ratio)
    {
        if (ratio is { } r) w.WriteNumber(name, Math.Round(r, 4)); else w.WriteNull(name);
    }

    /// resources: per process its baseline and, for one alive 30 minutes or more, the first and last 10 minutes; per
    /// role and hour the median baseline; the largest and last size of the server's Saved and history folders.
    private static void WriteResources(Utf8JsonWriter w, ResourceBlock? r)
    {
        if (r == null)
        {
            w.WriteNull("resources");
            return;
        }

        w.WriteStartObject("resources");
        w.WriteStartArray("processes");
        foreach (var p in r.Processes)
        {
            w.WriteStartObject();
            w.WriteString("role", p.Role);
            w.WriteNumber("process", p.Number);
            w.WriteNumber("samples", p.Samples);
            WriteMedians(w, "baseline", p.Baseline);
            WriteMedians(w, "firstTen", p.Early);
            WriteMedians(w, "lastTen", p.Late);
            WriteRatio(w, "workingSetRatio", p.WorkingSetRatio);
            WriteRatio(w, "privateRatio", p.PrivateRatio);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("hours");
        foreach (var h in r.Hours)
        {
            w.WriteStartObject();
            w.WriteString("role", h.Role);
            w.WriteNumber("hour", h.Hour);
            w.WriteNumber("processes", h.Processes);
            WriteMedians(w, "baseline", h.Baseline);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("dirs");
        foreach (var d in r.Dirs)
        {
            w.WriteStartObject();
            w.WriteString("name", d.Name);
            w.WriteNumber("last", d.Last);
            w.WriteNumber("max", d.Max);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// worldBytes: the world bytes of each join point with its tick, cause and result.
    private static void WriteWorldBytes(Utf8JsonWriter w, IReadOnlyList<WorldSizeLine>? sizes)
    {
        w.WriteStartArray("worldBytes");
        foreach (var s in sizes ?? Array.Empty<WorldSizeLine>())
        {
            w.WriteStartObject();
            w.WriteNumber("tick", s.Tick);
            w.WriteString("cause", s.Cause);
            w.WriteString("issuer", s.Issuer);
            w.WriteNumber("bytes", s.WorldBytes);
            w.WriteNumber("uploadMs", s.UploadMs);
            w.WriteNumber("writeMs", s.WriteMs);
            w.WriteString("result", s.Result);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    private static void WriteChecks(Utf8JsonWriter w, IReadOnlyDictionary<string, CheckSummary> checks)
    {
        w.WriteStartObject("checks");
        foreach (var (role, summary) in checks)
        {
            w.WriteStartObject(role);
            w.WriteNumber("count", summary.Count);
            WriteStrings(w, "failed", summary.Failed);
            w.WriteEndObject();
        }

        w.WriteEndObject();
    }

    private static string ModeText(LaunchMode m) => m == LaunchMode.Batch ? "batch" : "windowed";

    private static void WriteCounts(Utf8JsonWriter w, string name, ErrorCounts c)
    {
        w.WriteStartObject(name);
        w.WriteNumber("known", c.Known);
        w.WriteNumber("unknown", c.Unknown);
        w.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IReadOnlyList<string> items)
    {
        w.WriteStartArray(name);
        foreach (var s in items)
            w.WriteStringValue(s);
        w.WriteEndArray();
    }
}
