using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;
using Tomlyn;
using Tomlyn.Model;

namespace Tests;

/// <summary>
/// The start and rollback state machine of world history (spec P2 3.3 and 3.4), checked by exhaustive enumeration.
///
/// The state that lasts from one start to the next: Saved/ (a stored world, or torn while a marker is live),
/// Saved/joinpoint.incomplete (absent, restoring T P, applied T P), restore.request (absent, or naming T under the key
/// requestedUtc + " " + T), history/state.toml (absent, the values decided so far, an empty or damaged file, a
/// directory), MP_RESTORE (unset or a value) and the generations of history/, among them the restore points
/// (prerestore).
///
/// The cases. Each starts from one of 48 data directories: Saved/ holds a world that no generation holds (W0), the
/// world of generation 3, or the world of generation 3 while the newest generation is P0, the restore point of an
/// earlier rollback to generation 1; history/state.toml is readable (an old value), empty, damaged or a directory;
/// and a rollback to generation 1 is asked for by restore.request (written by the rollback command, with MP_RESTORE
/// unset or set to "002"), by MP_RESTORE=1 or by MP_RESTORE set to the full id of generation 1. The values the owner
/// sets are drawn in order from "1", "002" and the full id of generation 3 ("002", the full id, "1" after a command
/// request): a plain number, a padded number and a full id, so a record of a value as given and one of the generation
/// it resolves to differ. After the full id of generation 1 they are "1" and "001": three forms of one generation in
/// one sequence (hardening round 5, X1 of the hard4 prober: no sequence held two forms of one generation, and a full
/// id rolled back a second time after the owner set the number). Then up to three starts.
/// Before each start after the first the owner does one thing: nothing, removes MP_RESTORE, sets a new value, sets
/// the last value again, deletes restore.request or deletes history/state.toml. A sequence holds at most two faults,
/// at every operation position of the start they fall in: one operation fails (HistoryFiles.FailOnly), two operations
/// of one start fail (FailOnly and FailAlso), every operation from k on fails (FailFrom k), the process stops after
/// operation k, the last one included (CrashAfter k), every operation on one file name fails (FailName) or every
/// deletion of one does (FailDeleteName). A crash keeps the log lines written before the operation after k began and
/// nothing later; after the last operation it keeps every line and the start does not run. When the last start of a
/// sequence stops, the owner takes the way on its line names (H27: remove MP_RESTORE; a record that cannot be written
/// into a directory: delete it; otherwise start again) for up to two more starts without a fault. After the last start
/// that runs, the owner sets each value of the sequence again, one start each with no fault (the value again: B1 of
/// hardening round 4 needed four starts).
///
/// The invariants, checked after every start (the oracle follows each run operation by operation through
/// HistoryFiles.Completed and its log lines):
/// I1 a request or an MP_RESTORE value causes at most one rollback, and a value that was refused or ignored causes
///    none. A rollback is the write of the marker "restoring T P"; it belongs to the request on disk at that moment.
///    The forms of one generation (its number with any leading zeros and its full id) are one value, in I1 and I2
///    alike (ValueKey).
/// I2 a new MP_RESTORE value loses when, at the first start that sees it with history/state.toml absent or readable,
///    another request is on disk or another rollback is under way (the marker says "restoring"): it never causes a
///    rollback. Two things undo a loss, since no start could know of it: the owner deletes the competing request
///    before it began its rollback, or removes MP_RESTORE or replaces it with another value while history/state.toml
///    does not hold the value (a refusal that no record holds goes the same way). The value then counts as new when it
///    is set again.
/// I3 every rollback that changes Saved/ is announced by exactly one "Rollback: applied generation" line over all
///    starts, and the restore point the line before it names (H11) holds the world Saved/ held when the rollback
///    began and is the one the rollback's marker names. A rollback whose marker names a restore point names it; one
///    whose marker says "-" names none. The line that the restore point is unknown is for a marker without the field,
///    which only a build before the design pass hist-sm writes, so it is a violation here (spec 3.4). When a start
///    runs, every rollback so far has been announced, and its rollback.applied events match its H12 lines and the
///    restore points their H11 lines name.
/// I4 the world Saved/ held when a rollback began is held by a generation of history/ after every start.
/// I5 a start that runs loads the target of the last rollback, or the world it started with when there was none.
/// I6 a start that stops throws a ServerStartException whose line names a way on, and what the line says about the
///    disk is true (H8: a marker exists; H29: Saved/ holds that generation; H33: the marker and restore.request exist;
///    H27: restore.request exists exactly when the line says so; "Saved/ is unchanged": it is, since the start began or
///    since the generation the line names when step 3 of that start finished Saved/ from it, the copy it names holds
///    it, and the request it names is still there); following the way on with no fault leads to a start that runs
///    within two starts.
///
/// The enumeration memoizes each run of the product by the data directory, MP_RESTORE, the start's clock and the fault,
/// and visits each state (data directory, the oracle's state, faults used, starts made) once. The world files of
/// Saved/ are left out of a state while the marker is live (every path rewrites them from the generation the marker
/// names), and so are the files of a history/*.tmp directory without its generation.toml (every path deletes it).
/// The run with CrashAfter k is also the run with FailFrom k + 1 (the seam throws the same exception from the same
/// operation on), so one run gives both cases: the crash drops what follows the moment, FailFrom keeps it.
///
/// HSM_DUMP, when set, names a file that receives the shortest sequence of every shape of every violation.
/// </summary>
[TestFixture]
public class HistoryStateMachineTest
{
    public enum SavedKind { W0, EqualsG3, PriorRestorePoint }

    public enum StateKind { Readable, Empty, Damaged, Directory }

    public enum TriggerKind { Request, RequestAndNewValue, MpRestore, MpRestoreForms }

    private enum StateForm { Absent, Readable, Damaged, Directory }

    private const int MaxStarts = 3;
    private const int MaxFaults = 2;
    private const int SettleStarts = 2;
    private const string CommandUtc = "2026-11-14T20:25:15Z";
    private const string OldHandled = "000099-20261101T000000Z";
    private const string Marker = "Saved/" + StandalonePersistence.IncompleteJoinPointMarker;
    private const string Request = StandaloneHistory.RequestFileName;
    private const string State = "history/state.toml";

    private static readonly string[] FailNames =
        ["state.toml", StandaloneHistory.RequestFileName, StandalonePersistence.IncompleteJoinPointMarker];

    private static readonly string[] FailDeleteNames =
        [StandaloneHistory.RequestFileName, StandalonePersistence.IncompleteJoinPointMarker];

    // The worlds by name: the four world files of each. A world is named by an exact match of its world files.
    private static readonly Dictionary<string, Dictionary<string, byte[]>> Known = new(StringComparer.Ordinal)
    {
        ["W0"] = WorldFiles([1, 2, 3], [4], 150),
        ["G1"] = WorldFiles([11], [], 110),
        ["G2"] = WorldFiles([12], [], 120),
        ["G3"] = WorldFiles([13], [], 130),
        ["P0"] = WorldFiles([14], [], 140),
    };

    private static readonly Regex AppliedLine = new(@"^Rollback: applied generation (\S+)\. The world is at tick -?[0-9]+(, [0-9]+ game days [0-9]+ hours before the state it replaced)?\.$");
    private static readonly Regex KeptLine = new(@"^Rollback: kept the replaced state as generation (\S+) \(prerestore, tick");
    private const string UnknownLine = "Rollback: the restore point of this rollback is unknown";
    // The ways on a stop line can name: an instruction, never the error it reports.
    private static readonly Regex WayOn = new(
        @"start again|[Rr]emove MP_RESTORE|Write restore\.request|write restore\.request or|" +
        @"[Dd]elete (Saved/|restore\.request|history/|the file)|Restore Saved/|move history/ away");

    private readonly Dictionary<string, RunResult> runs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Count, Found Min)> found = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> notes = new(StringComparer.Ordinal);
    private readonly HashSet<string> settled = new(StringComparer.Ordinal);
    private readonly HashSet<string> again = new(StringComparer.Ordinal);
    private HistorySettings settings = null!;
    private string work = "";
    private int productRuns, cases, settleStarts, againStarts;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        var s = TestServers.Standalone();
        HistoryTestSettings.Change(s, h => h with
        {
            History = h.History with { KeepRecent = 100, KeepHourly = 0, KeepDaily = 0, MinFreeMiB = 0 },
        });
        settings = HistorySettings.Of(s);
        MultiplayerServer.instance = null;
        work = NewDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        try { Directory.Delete(work, true); }
        catch (IOException) { }
        Interned.Clear();
    }

    [Test]
    public void EverySequenceOfUpToThreeStarts_KeepsI1ToI6()
    {
        var watch = Stopwatch.StartNew();
        var level = new List<PathState>();
        foreach (var saved in Enum.GetValues<SavedKind>())
            foreach (var state in Enum.GetValues<StateKind>())
                foreach (var trigger in Enum.GetValues<TriggerKind>())
                    level.Add(Initial(saved, state, trigger));

        var perDepth = new List<string>();
        for (var depth = 0; depth < MaxStarts; depth++)
        {
            var next = new Dictionary<string, PathState>(StringComparer.Ordinal);
            var before = cases;
            foreach (var ps in level)
                foreach (var action in depth == 0 ? new[] { Owner.First } : Actions(ps))
                {
                    var (disk, ghost) = Apply(ps, action);
                    foreach (var (label, cost, view) in Faults(disk, ghost.Env, depth, MaxFaults - ps.Faults))
                    {
                        cases++;
                        var outcome = Check(ghost, disk, view);
                        var child = new PathState(view.R.Post, outcome.Ghost, ps.Faults + cost, depth + 1, ps.Initial, ps,
                            action, ghost.Env, label, view, outcome.Stop);
                        if (Record(child, outcome)) continue;
                        if (depth + 1 < MaxStarts) next.TryAdd(child.Key, child);
                        else Settle(child);
                    }
                }
            perDepth.Add($"{cases - before} cases from {level.Count} states");
            level = next.Values.ToList();
        }

        var report = Report(perDepth, watch.Elapsed);
        TestContext.Out.WriteLine(report);
        var dump = Environment.GetEnvironmentVariable("HSM_DUMP");
        if (!string.IsNullOrEmpty(dump)) File.WriteAllText(dump, Dump());
        if (found.Count > 0) Assert.Fail(report);
    }

    // B1 of hardening round 4 (HistSmProbeR1Named.B1_ALostValue_FiresAfterAStartWithoutTheVariableRecordsAnotherValue,
    // "crash"), the prober's sequence through this oracle. The enumeration reaches its states by other paths too and
    // keeps the first, so this replays the path itself. From Saved/ W0 in no generation, a readable history/state.toml
    // and MP_RESTORE=1: start 1 stops after operation 1 (the request for 1 is written, nothing recorded); start 2 sets
    // MP_RESTORE=002, which loses to that request and is recorded, and its write of the marker fails (H30); start 3,
    // without the variable as H14 said, applies the request for 1; start 4 sets 002 again. Start 3 recorded 1 over 002,
    // so 002 counted as new and rolled back (I2). The record now holds every value decided, so start 4 says 002 was
    // already handled.
    [Test]
    public void TheSequenceOfB1_KeepsI1ToI6()
    {
        var violations = new List<string>();

        PathState Step(PathState at, Owner action, string? value, Func<RunResult, Fault> fault, bool crash)
        {
            var (disk, ghost) = Apply(at, action, value);
            var f = fault(Run(disk, ghost.Env, at.Depth, Fault.None));
            var view = new View(Run(disk, ghost.Env, at.Depth, f), crash);
            var outcome = Check(ghost, disk, view);
            violations.AddRange(outcome.Violations.Select(x => $"start {at.Depth + 1}: {x.Sig}: {x.Detail}"));
            return new PathState(view.R.Post, outcome.Ghost, at.Faults + (f == Fault.None ? 0 : 1), at.Depth + 1, at.Initial,
                at, action, ghost.Env, f.ToString(), view, outcome.Stop);
        }

        var start = Initial(SavedKind.W0, StateKind.Readable, TriggerKind.MpRestore);
        var first = Step(start, Owner.First, null, _ => new Fault('c', 1, 0, null), crash: true);
        var second = Step(first, Owner.NewValue, null,
            r => new Fault('o', r.Events.OfType<OpEv>().First(o => o.What == "write" && o.Path == Marker).N, 0, null), crash: false);
        var third = Step(second, Owner.RemoveValue, null, _ => Fault.None, crash: false);
        var fourth = Step(third, Owner.ValueAgain, "002", _ => Fault.None, crash: false);

        Assert.Multiple(() =>
        {
            Assert.That(first.View!.Crashed, Is.True, "start 1 stops after operation 1");
            Assert.That(first.Disk.Request?.Source, Is.EqualTo("MP_RESTORE"), "start 1 leaves the request for 1");
            Assert.That(second.Env, Is.EqualTo("002"));
            Assert.That(second.View!.Events.OfType<LineEv>().Select(l => l.Text),
                Does.Contain("Rollback: MP_RESTORE=002 is ignored because restore.request exists. Remove the variable."));
            Assert.That(second.View.Stop?.Message, Does.StartWith("Rollback: could not write Saved/joinpoint.incomplete: "));
            Assert.That(third.Stop, Is.EqualTo("ran"), "start 3");
            Assert.That(third.View!.R.Loaded, Is.EqualTo("G1"), "start 3 applies the request for 1");
            Assert.That(fourth.View!.Events.OfType<LineEv>().Select(l => l.Text),
                Does.Contain("Rollback: MP_RESTORE=002 was already handled. Remove the variable."), "start 4");
            Assert.That(fourth.View.R.Loaded, Is.EqualTo("G1"), "start 4 stays on generation 1");
            Assert.That(violations, Is.Empty);
        });
    }

    // X1 of the hard4 prober (Hard4ProbeR1Named.X1 with the full id of generation 1, then 1), the prober's sequence
    // through this oracle. From Saved/ W0 in no generation, a readable history/state.toml and MP_RESTORE set to the full
    // id of generation 1: start 1 writes the request for the full id and its record fails (H30); start 2 sets
    // MP_RESTORE=1, which took the full id's request for its own, applied it with no H14 and recorded 1 only; start 3
    // runs without the variable; start 4 sets the full id again. It was new to the record and rolled back a second time
    // (I1). The forms of one generation are one value now, so start 4 says the full id was already handled.
    [Test]
    public void TheSequenceOfX1_KeepsI1ToI6()
    {
        var violations = new List<string>();

        PathState Step(PathState at, Owner action, string? value, Func<RunResult, Fault> fault)
        {
            var (disk, ghost) = Apply(at, action, value);
            var f = fault(Run(disk, ghost.Env, at.Depth, Fault.None));
            var view = new View(Run(disk, ghost.Env, at.Depth, f), false);
            var outcome = Check(ghost, disk, view);
            violations.AddRange(outcome.Violations.Select(x => $"start {at.Depth + 1}: {x.Sig}: {x.Detail}"));
            return new PathState(view.R.Post, outcome.Ghost, at.Faults + (f == Fault.None ? 0 : 1), at.Depth + 1, at.Initial,
                at, action, ghost.Env, f.ToString(), view, outcome.Stop);
        }

        var start = Initial(SavedKind.W0, StateKind.Readable, TriggerKind.MpRestoreForms);
        var fullId = start.Ghost.Values[0];
        var first = Step(start, Owner.First, null,
            r => new Fault('o', r.Events.OfType<OpEv>().First(o => o.What == "write" && o.Path == State).N, 0, null));
        var second = Step(first, Owner.NewValue, null, _ => Fault.None);
        var third = Step(second, Owner.RemoveValue, null, _ => Fault.None);
        var fourth = Step(third, Owner.ValueAgain, fullId, _ => Fault.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Env, Is.EqualTo(fullId));
            Assert.That(first.View!.Stop?.Message, Does.StartWith("Rollback: could not write history/state.toml: "), "start 1");
            Assert.That(first.Disk.Request?.Id, Is.EqualTo(fullId), "start 1 leaves the request for the full id");
            Assert.That(second.Env, Is.EqualTo("1"));
            Assert.That(second.Stop, Is.EqualTo("ran"), "start 2");
            Assert.That(second.View!.R.Loaded, Is.EqualTo("G1"), "start 2 applies the request for the full id");
            Assert.That(third.Stop, Is.EqualTo("ran"), "start 3");
            Assert.That(fourth.View!.Events.OfType<LineEv>().Select(l => l.Text),
                Does.Contain($"Rollback: MP_RESTORE={fullId} was already handled. Remove the variable."), "start 4");
            Assert.That(fourth.View.Events.OfType<MarkerSetEv>(), Is.Empty, "start 4 begins no rollback");
            Assert.That(violations, Is.Empty);
        });
    }

    // ---- The worlds and the data directories ----

    private static Dictionary<string, byte[]> WorldFiles(byte[] world, byte[] session, int tick) => new(StringComparer.Ordinal)
    {
        ["world.dat"] = world,
        ["session.dat"] = session,
        ["world_cmds.dat"] = new byte[4],
        ["state.bin"] = BitConverter.GetBytes(tick),
    };

    // The name of the world these files hold (paths relative to Saved/ or to the generation), else "torn".
    private static string WorldName(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        var world = files.Where(kv => GenerationSet.IsWorldFile(kv.Key)).ToList();
        foreach (var (name, set) in Known)
            if (world.Count == set.Count && world.All(kv => set.TryGetValue(kv.Key, out var d) && d.AsSpan().SequenceEqual(kv.Value)))
                return name;
        return "torn";
    }

    private static string LoadedName(WorldData data)
    {
        foreach (var (name, set) in Known)
            if (data.mapData.Count == 0 && (data.savedGame ?? []).AsSpan().SequenceEqual(set["world.dat"]) &&
                (data.sessionData ?? []).AsSpan().SequenceEqual(set["session.dat"]))
                return name;
        return "torn";
    }

    private static DateTime Clock(int depth) => Worlds.Now.AddMinutes(depth + 1);

    private PathState Initial(SavedKind saved, StateKind state, TriggerKind trigger)
    {
        var dir = NewDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "Saved"));
            foreach (var (path, data) in Known["W0"])
                File.WriteAllBytes(Path.Combine(dir, "Saved", path), data);
            var g1 = Generations.Write(dir, 1, Worlds.Now.AddMinutes(-50), files: Known["G1"], tick: 110);
            Generations.Write(dir, 2, Worlds.Now.AddMinutes(-40), files: Known["G2"], tick: 120);
            var g3 = saved == SavedKind.W0
                ? Generations.Write(dir, 3, Worlds.Now.AddMinutes(-30), files: Known["G3"], tick: 130)
                : Generations.Write(dir, 3, Worlds.Now.AddMinutes(-30), files: Known["W0"], tick: 150);
            if (saved == SavedKind.PriorRestorePoint)
                Generations.Write(dir, 4, Worlds.Now.AddMinutes(-20), kind: "prerestore", request: "2026-11-14T20:00:00Z " + g1,
                    files: Known["P0"], tick: 140);

            var statePath = Path.Combine(dir, "history", "state.toml");
            switch (state)
            {
                case StateKind.Readable:
                    File.WriteAllText(statePath, $"envRestoreHandled = \"{OldHandled}\"\nhandledUtc = \"2026-11-01T00:00:00Z\"\n");
                    break;
                case StateKind.Empty:
                    File.WriteAllBytes(statePath, []);
                    break;
                case StateKind.Damaged:
                    File.WriteAllText(statePath, "envRestoreHandled = [\n");
                    break;
                case StateKind.Directory:
                    Directory.CreateDirectory(statePath);
                    break;
            }

            // A plain number, a padded number and a full id (hardening round 4: the values were numbers only, so a
            // record of the generation's full id where the value as given belongs was not checked), and three forms of
            // generation 1 (hardening round 5, X1).
            var ghost = new Ghost { Expected = "W0" };
            if (trigger is TriggerKind.MpRestore or TriggerKind.MpRestoreForms)
            {
                ghost.Values = trigger == TriggerKind.MpRestore ? ["1", "002", g3] : [g1, "1", "001"];
                ghost.Env = ghost.Last = ghost.Values[0];
                ghost.Next = 1;
            }
            else
            {
                ghost.Values = ["002", g3, "1"];
                var request = new StandaloneHistory.RestoreRequestFile(g1, "dylan", CommandUtc, "command");
                File.WriteAllText(Path.Combine(dir, Request), StandaloneHistory.RequestText(request));
                ghost.Keys[KeyOf(request)] = "command";
                if (trigger == TriggerKind.RequestAndNewValue)
                {
                    ghost.Env = ghost.Last = "002";
                    ghost.Next = 1;
                }
            }

            var name = $"Saved/ {(saved == SavedKind.W0 ? "W0 (in no generation)" : "W0 = generation 3")}" +
                       (saved == SavedKind.PriorRestorePoint
                           ? ", newest generation 4 = P0 (prerestore of an earlier rollback to 1)"
                           : "") +
                       $"; history/state.toml {state}; " +
                       (trigger == TriggerKind.MpRestore ? "MP_RESTORE=1" :
                           trigger == TriggerKind.MpRestoreForms ? $"MP_RESTORE={g1} (then 1 and 001)" :
                           trigger == TriggerKind.Request ? "restore.request for generation 1 (command)" :
                           "restore.request for generation 1 (command) and MP_RESTORE=002");
            return new PathState(Disk.Capture(dir), ghost, 0, 0, name, null, Owner.First, null, "", null, "");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---- The owner between starts ----

    // ValueAgain: after the last start that runs, the owner sets a value of the sequence again (Again).
    private enum Owner { First, Nothing, RemoveValue, NewValue, SameValueAgain, DeleteRequest, DeleteState, ValueAgain }

    private static IEnumerable<Owner> Actions(PathState ps)
    {
        yield return Owner.Nothing;
        if (ps.Ghost.Env != null) yield return Owner.RemoveValue;
        if (ps.Ghost.Next < ps.Ghost.Values.Length) yield return Owner.NewValue;
        if (ps.Ghost.Env == null && ps.Ghost.Last != null) yield return Owner.SameValueAgain;
        if (ps.Disk.Files.ContainsKey(Request)) yield return Owner.DeleteRequest;
        if (ps.Disk.State is StateForm.Damaged or StateForm.Directory) yield return Owner.DeleteState;
    }

    private static (Disk, Ghost) Apply(PathState ps, Owner action, string? value = null)
    {
        var g = ps.Ghost.Clone();
        var disk = ps.Disk;
        // A loss or a refusal of a value that history/state.toml does not hold goes with the variable, when the owner
        // removes it or replaces it with another value: no start can know of it, so the value counts as new when it is
        // set again. (Replacing a value kept its loss until hardening round 4, when a value could not come back after it
        // was replaced; with Again it can.) Another form of the same generation replaces the variable too: the start
        // decides it as new when no record holds a form of that generation.
        void Forget(string? gone)
        {
            if (gone == null || disk.Holds(gone)) return;
            if (g.Triggers.TryGetValue(Trigger(gone), out var lost) && (lost.MustLose || lost.Refused))
                g.Triggers[Trigger(gone)] = lost with { MustLose = false, Refused = false, Competitor = null };
            g.Contested.Remove(ValueKey(gone));
        }

        switch (action)
        {
            case Owner.RemoveValue:
                Forget(g.Env);
                g.Env = null;
                break;
            case Owner.NewValue:
            {
                var next = g.Values[g.Next++];
                if (g.Env != next) Forget(g.Env);
                g.Env = g.Last = next;
                break;
            }
            case Owner.SameValueAgain:
                g.Env = g.Last;
                break;
            case Owner.ValueAgain:
                if (g.Env != value) Forget(g.Env);
                g.Env = g.Last = value;
                break;
            case Owner.DeleteRequest:
                // A value that lost to this request, which never began its rollback, has nothing left to lose to.
                if (disk.Request is { } deleted)
                {
                    var key = KeyOf(deleted);
                    if (!g.Episodes.Any(ep => ep.Request == key))
                        foreach (var (name, t) in g.Triggers.ToList())
                            if (t.MustLose && t.Competitor == key)
                                g.Triggers[name] = t with { MustLose = false, Competitor = null };
                }
                disk = disk.Without(Request);
                break;
            case Owner.DeleteState:
                disk = disk.Without(State);
                break;
        }
        return (disk, g);
    }

    private static string Describe(Owner action, string? env) => action switch
    {
        Owner.First => "",
        Owner.Nothing => "the owner changes nothing",
        Owner.RemoveValue => "the owner removes MP_RESTORE",
        Owner.NewValue => $"the owner sets MP_RESTORE={env}",
        Owner.SameValueAgain => $"the owner sets MP_RESTORE={env} again",
        Owner.DeleteRequest => "the owner deletes restore.request",
        Owner.DeleteState => "the owner deletes history/state.toml",
        Owner.ValueAgain => $"the owner sets MP_RESTORE={env} again (a value of this sequence)",
        _ => action.ToString(),
    };

    // ---- Faults ----

    private readonly record struct Fault(char Kind, int A, int B, string? Name)
    {
        public static readonly Fault None = new('n', 0, 0, null);

        public void Arm(HistoryFiles f)
        {
            switch (Kind)
            {
                case 'o': f.FailOnly = A; break;
                case 'p': f.FailOnly = A; f.FailAlso = B; break;
                case 'c': f.CrashAfter = A; break;
                case 'f': f.FailName = Name; break;
                case 'd': f.FailDeleteName = Name; break;
            }
        }

        public override string ToString() => $"{Kind}{A}.{B}.{Name}";
    }

    // Every fault the budget allows at this start, each with the view of its run: no fault; one operation; the
    // process stopping after operation k and, from the same run, every operation from k + 1 on; the process stopping
    // after the last operation (the run without a fault, every line kept, and the start does not run); a file name; a
    // deletion; two operations.
    private IEnumerable<(string Label, int Cost, View View)> Faults(Disk disk, string? env, int depth, int budget)
    {
        var none = Run(disk, env, depth, Fault.None);
        yield return ("no fault", 0, new View(none, false));
        var n = none.Operations;
        if (n == 0) yield break;
        if (budget >= 1)
        {
            for (var k = 1; k <= n; k++)
                yield return ($"operation {k} fails", 1, new View(Run(disk, env, depth, new Fault('o', k, 0, null)), false));
            for (var k = 0; k < n; k++)
            {
                var r = Run(disk, env, depth, new Fault('c', k, 0, null));
                yield return ($"the process stops after operation {k}", 1, new View(r, true));
                yield return ($"every operation from {k + 1} on fails", 1, new View(r, false));
            }
            yield return ($"the process stops after operation {n}, the last", 1, new View(none, true, AtEnd: true));
            foreach (var name in FailNames)
                yield return ($"every operation on {name} fails", 1,
                    new View(Run(disk, env, depth, new Fault('f', 0, 0, name)), false));
            foreach (var name in FailDeleteNames)
                yield return ($"every deletion of {name} fails", 1,
                    new View(Run(disk, env, depth, new Fault('d', 0, 0, name)), false));
        }
        if (budget >= 2)
            for (var a = 1; a <= n; a++)
            {
                var m = Run(disk, env, depth, new Fault('o', a, 0, null)).Operations;
                for (var b = a + 1; b <= m; b++)
                    yield return ($"operations {a} and {b} fail", 2,
                        new View(Run(disk, env, depth, new Fault('p', a, b, null)), false));
            }
    }

    // ---- One start of the product ----

    private abstract record Ev;

    private sealed record LineEv(string Text) : Ev;

    private sealed record OpEv(int N, string What, string Path) : Ev;

    // The marker appeared with this word, id and restore point field (null: none): the request on disk at that moment
    // and the world Saved/ held.
    private sealed record MarkerSetEv(MarkerWord? Word, string Id, StandaloneHistory.RestoreRequestFile? Request, string Saved,
        string? Point) : Ev;

    private sealed record MarkerAppliedEv(string Id) : Ev;

    private sealed record MarkerGoneEv(string Id) : Ev;

    private sealed record RequestSetEv(StandaloneHistory.RestoreRequestFile Request, StandaloneHistory.RestoreRequestFile? Before)
        : Ev;

    private sealed record RequestGoneEv(StandaloneHistory.RestoreRequestFile Request, bool Refused) : Ev;

    private sealed record RunResult(List<Ev> Events, int CrashIndex, int Operations, Exception? Stop, string? Loaded,
        List<StandaloneHistory.PendingEvent> StartEvents, Disk Post);

    // Crash: the process stopped after operation k; only what happened before the operation after k began counts.
    // AtEnd: it stopped after the last operation, so every line counts and the start does not run.
    private sealed record View(RunResult R, bool Crash, bool AtEnd = false)
    {
        public IEnumerable<Ev> Events => Crash && !AtEnd && R.CrashIndex >= 0 ? R.Events.Take(R.CrashIndex) : R.Events;
        public bool Crashed => Crash && (AtEnd || R.CrashIndex >= 0);
        public bool Ran => !Crashed && R.Stop == null;
        public Exception? Stop => Crashed ? null : R.Stop;
    }

    private static string KeyOf(StandaloneHistory.RestoreRequestFile r) => $"{r.RequestedUtc} {r.Id}";

    // Mirrors HistoryModule.BeforeLoad, Server.cs and HistoryModule.AfterLoad for history: the cleanup of Saved/,
    // PrepareForLoad(MP_RESTORE), LoadInto and the adoption.
    private RunResult Run(Disk pre, string? env, int depth, Fault fault)
    {
        var memo = $"{pre.Key}|{env ?? "-"}|{depth}|{fault}";
        if (runs.TryGetValue(memo, out var cached)) return cached;
        productRuns++;

        if (Directory.Exists(work)) Directory.Delete(work, true);
        pre.Materialize(work);
        var events = new List<Ev>();
        var server = TestServers.Standalone(work);
        server.UtcNow = () => Clock(depth);
        HistoryTestSettings.Set(server, settings);
        var history = new StandaloneHistory(server, work) { FreeBytes = _ => null };
        var files = history.Files;
        var crashIndex = -1;

        void Sink(string line)
        {
            if (files.Crashed && crashIndex < 0) crashIndex = events.Count;
            events.Add(new LineEv(line));
        }

        ServerLog.info = Sink;
        ServerLog.error = Sink;
        files.Completed = new Watch(work, events).After;
        fault.Arm(files);
        Exception? stop = null;
        string? loaded = null;
        try
        {
            server.persistence!.CleanupTempFiles();
            history.PrepareForLoad(env);
            if (!server.persistence.HasValidState()) throw new InvalidOperationException("Saved/ has no world.dat");
            server.persistence.LoadInto(server);
            history.AdoptIfUnknown(server.worldData);
            loaded = LoadedName(server.worldData);
        }
        catch (Exception e)
        {
            stop = e;
        }
        finally
        {
            ServerLog.info = _ => { };
            ServerLog.error = _ => { };
            MultiplayerServer.instance = null;
        }
        if (files.Crashed && crashIndex < 0) crashIndex = events.Count;

        var result = new RunResult(events, crashIndex, files.Operations, stop, loaded, history.StartEvents.ToList(),
            Disk.Capture(work));
        runs[memo] = result;
        return result;
    }

    // Reads the marker and restore.request after each operation that touched them and records what changed.
    private sealed class Watch
    {
        private readonly string dir;
        private readonly List<Ev> events;
        private MarkerState? marker;
        private StandaloneHistory.RestoreRequestFile? request;
        private bool bad;

        public Watch(string dir, List<Ev> events)
        {
            this.dir = dir;
            this.events = events;
            marker = ReadMarker();
            request = ReadRequest();
            bad = File.Exists(BadPath);
        }

        private string MarkerPath => Path.Combine(dir, "Saved", StandalonePersistence.IncompleteJoinPointMarker);
        private string RequestPath => Path.Combine(dir, StandaloneHistory.RequestFileName);
        private string BadPath => Path.Combine(dir, StandaloneHistory.BadRequestFileName);

        private MarkerState? ReadMarker() => File.Exists(MarkerPath) ? GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)) : null;

        private StandaloneHistory.RestoreRequestFile? ReadRequest() =>
            File.Exists(RequestPath)
                ? StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _) ??
                  new StandaloneHistory.RestoreRequestFile(null, null, null, null)
                : null;

        public void After(int n, string what, string path)
        {
            var relative = path.Substring(dir.TrimEnd(Path.DirectorySeparatorChar).Length + 1)
                .Replace(Path.DirectorySeparatorChar, '/');
            if (events.LastOrDefault() is not OpEv last || last.N != n) events.Add(new OpEv(n, what, relative));
            var name = Path.GetFileName(path);
            if (name == StandalonePersistence.IncompleteJoinPointMarker) MarkerChanged();
            else if (name is StandaloneHistory.RequestFileName or StandaloneHistory.BadRequestFileName) RequestChanged();
        }

        private void MarkerChanged()
        {
            var now = ReadMarker();
            if (now == marker) return;
            if (now == null)
                events.Add(new MarkerGoneEv(marker!.Id ?? ""));
            else if (marker != null && now.Word == MarkerWord.Applied && now.Id == marker.Id)
                events.Add(new MarkerAppliedEv(now.Id ?? ""));
            else
            {
                if (marker != null) events.Add(new MarkerGoneEv(marker.Id ?? ""));
                var saved = Disk.Read(Path.Combine(dir, "Saved"));
                events.Add(new MarkerSetEv(now.Word, now.Id ?? "", request, WorldName(saved), now.Point));
            }
            marker = now;
        }

        // A request that goes while the marker says restoring the generation it resolves to was consumed by its
        // rollback; any other that goes was set aside (refused). The request names the generation as given: the full
        // id, or its number (hardening round 4: an MP_RESTORE request names "1" while the marker holds the full id,
        // and every consumed one was taken for refused).
        private void RequestChanged()
        {
            var now = ReadRequest();
            var nowBad = File.Exists(BadPath);
            if (request != null && now == null)
            {
                var consumed = marker is { Word: MarkerWord.Restoring } m && Names(request.Id, m.Id);
                events.Add(new RequestGoneEv(request, (nowBad && !bad) || !consumed));
            }
            else if (now != null && now != request)
                events.Add(new RequestSetEv(now, request));
            request = now;
            bad = nowBad;
        }
    }

    // True when value names generation id as StandaloneHistory.Resolve reads it: the full id, or its sequence number
    // with any leading zeros.
    private static bool Names(string? value, string? id)
    {
        if (value == null || id == null) return false;
        if (value == id) return true;
        var dash = id.IndexOf('-');
        return dash > 0 && value.Length > 0 && value.All(char.IsAsciiDigit) &&
               int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) &&
               int.TryParse(id[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var seq) && n == seq;
    }

    // ---- The oracle ----

    // Competitor: the key of the request that beat the value (MustLose), or "a rollback under way".
    private sealed record Trig(bool MustLose, bool Refused, int Rollbacks, string? Competitor = null);

    // Point: the restore point field of the marker that began the rollback (null: none, "": "-"). ClosedBy (for the
    // report only): how the start that finished the rollback ended, and whether it left the word applied or deleted the
    // marker.
    private sealed record Episode(string Target, string TargetWorld, string Trigger, string? Request, string Before, int Lines,
        bool Closed, string Named, string? Point, string ClosedBy = "")
    {
        public bool Changes => Before != TargetWorld;
    }

    private sealed class Ghost
    {
        public string? Env, Last;
        public int Next;
        public string[] Values = [];
        public string Expected = "";
        public SortedDictionary<string, Trig> Triggers = new(StringComparer.Ordinal);
        public SortedDictionary<string, string> Keys = new(StringComparer.Ordinal);
        public List<Episode> Episodes = [];
        public SortedSet<string> Contested = new(StringComparer.Ordinal);

        public Ghost Clone() => new()
        {
            Env = Env, Last = Last, Next = Next, Values = Values, Expected = Expected,
            Triggers = new SortedDictionary<string, Trig>(Triggers, StringComparer.Ordinal),
            Keys = new SortedDictionary<string, string>(Keys, StringComparer.Ordinal),
            Episodes = [..Episodes],
            Contested = new SortedSet<string>(Contested, StringComparer.Ordinal),
        };

        public Trig Trig(string name) => Triggers.TryGetValue(name, out var t) ? t : new Trig(false, false, 0);

        public string Key() =>
            string.Join(";", Env ?? "-", Last ?? "-", Next, string.Join(",", Values), Expected,
                string.Join(",", Triggers.Select(t =>
                    $"{t.Key}:{t.Value.MustLose}{t.Value.Refused}{t.Value.Rollbacks}{t.Value.Competitor}")),
                string.Join(",", Keys.Select(k => $"{k.Key}>{k.Value}")),
                string.Join(",", Episodes.Select(e =>
                    $"{e.Target}/{e.Trigger}/{e.Request}/{e.Before}/{e.Lines}/{e.Closed}/{e.Named}/{e.Point ?? "(none)"}")),
                string.Join(",", Contested));
    }

    private sealed record Outcome(Ghost Ghost, List<(string Sig, string Detail)> Violations, string Stop);

    private static string Trigger(string? env) => env == null ? "MP_RESTORE (unset)" : $"MP_RESTORE={ValueKey(env)}";

    // The value as the record and the request match it: the forms of one generation, its number with any leading zeros
    // and its full id, are one value, "generation <n>" (hardening round 5, X1 of the hard4 prober). Every generation the
    // values name exists in every case, so this equals StandaloneHistory's match through Resolve. Any other value is
    // itself.
    private static string ValueKey(string value)
    {
        var dash = value.IndexOf('-');
        var number = GenerationId.Pattern.IsMatch(value) && dash > 0 ? value[..dash] : value;
        return number.Length > 0 && number.All(char.IsAsciiDigit) &&
               int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? "generation " + n.ToString(CultureInfo.InvariantCulture)
            : value;
    }

    private Outcome Check(Ghost before, Disk pre, View view)
    {
        var g = before.Clone();
        var v = new List<(string, string)>();
        var post = view.R.Post;

        // I2: the first start that sees a value with a readable (or no) history/state.toml decides it.
        var env = g.Env;
        if (env != null && !g.Contested.Contains(ValueKey(env)) && pre.State is StateForm.Absent or StateForm.Readable)
        {
            g.Contested.Add(ValueKey(env));
            // The value's own request, or its own rollback under way (the variable was removed and set again), is no
            // competitor.
            string? competitor = null;
            if (pre.Request is { } r && g.Keys.GetValueOrDefault(KeyOf(r)) != Trigger(env))
                competitor = KeyOf(r);
            else if (pre.Marker is { Word: MarkerWord.Restoring } && g.Episodes.LastOrDefault(x => !x.Closed)?.Trigger != Trigger(env))
                competitor = "a rollback under way";
            if (competitor != null)
                g.Triggers[Trigger(env)] = g.Trig(Trigger(env)) with { MustLose = true, Competitor = competitor };
        }

        string? previous = null;
        var named = new List<string>();
        foreach (var e in view.Events)
        {
            switch (e)
            {
                case RequestSetEv r:
                    if (r.Before == null && r.Request.Source == "MP_RESTORE") g.Keys[KeyOf(r.Request)] = Trigger(env);
                    else if (r.Before != null && g.Keys.TryGetValue(KeyOf(r.Before), out var stamped))
                        g.Keys[KeyOf(r.Request)] = stamped;
                    break;
                case RequestGoneEv { Refused: true } r:
                    if (g.Keys.TryGetValue(KeyOf(r.Request), out var refused))
                        g.Triggers[refused] = g.Trig(refused) with { Refused = true };
                    break;
                case MarkerSetEv { Word: MarkerWord.Restoring } m:
                {
                    if (g.Episodes.Any(x => !x.Closed))
                        v.Add(("I5 a rollback begins while another is unfinished", $"the marker now says restoring {m.Id}"));
                    var trigger = m.Request == null ? "no request" : g.Keys.GetValueOrDefault(KeyOf(m.Request), "an unknown request");
                    var t = g.Trig(trigger);
                    var context = $"history/state.toml at this start: {pre.StateText}";
                    if (t.Rollbacks >= 1)
                        v.Add(($"I1 {Kind(trigger)} causes a second rollback", $"{trigger} rolls back to {m.Id} again; {context}"));
                    if (t.MustLose)
                        v.Add(("I2 a new MP_RESTORE value that a request or a rollback under way should beat causes a rollback",
                            $"{trigger} rolls back to {m.Id}; it lost to " +
                            (t.Competitor == "a rollback under way" ? "a rollback under way whose request was already deleted" :
                                $"the request {t.Competitor}, " +
                                (pre.Request is { } still && KeyOf(still) == t.Competitor ? "still on disk" : "gone since"))));
                    if (t.Refused)
                        v.Add(($"I1 {Kind(trigger)} that was refused causes a rollback", $"{trigger} rolls back to {m.Id}"));
                    if (m.Saved == "torn")
                        v.Add(("I4 a rollback begins on a torn Saved/", $"rollback to {m.Id}"));
                    g.Triggers[trigger] = t with { Rollbacks = t.Rollbacks + 1 };
                    Note("rollbacks begun (the marker restoring written)");
                    var targetWorld = pre.GenerationWorld(m.Id) ?? post.GenerationWorld(m.Id) ?? "unknown";
                    g.Episodes.Add(new Episode(m.Id, targetWorld, trigger, m.Request == null ? null : KeyOf(m.Request), m.Saved,
                        0, false, "", m.Point));
                    g.Expected = targetWorld;
                    break;
                }
                case MarkerAppliedEv m:
                    Close(g, m.Id, StopKind(view) + ", word applied left");
                    break;
                case MarkerGoneEv m:
                    Close(g, m.Id, StopKind(view) + ", marker deleted");
                    break;
                case LineEv l:
                {
                    var a = AppliedLine.Match(l.Text);
                    if (a.Success)
                    {
                        named.Add(Announce(g, a.Groups[1].Value, previous, pre, post, v));
                        Note(named[^1] switch
                        {
                            "" => "H12 lines with no restore point named",
                            "?" => "H12 lines after the unknown line",
                            _ => "H12 lines after H11",
                        });
                    }
                    if (l.Text.Contains("is ignored because restore.request exists") && !post.Files.ContainsKey(Request))
                        Note("H14 says restore.request exists, and step 3 of the same start deleted it (consumed)");
                    break;
                }
            }
            previous = e is LineEv line ? line.Text : null;
        }

        if (view.Ran)
        {
            if (view.R.Loaded != g.Expected)
                v.Add(("I5 a start loads another world than the last rollback's target or the world it started with",
                    $"loads {view.R.Loaded}, expected {g.Expected}"));
            foreach (var ep in g.Episodes)
            {
                if (!ep.Closed)
                    v.Add(("I5 a start runs while a rollback is unfinished", $"rollback to {ep.Target}"));
                else if (ep.Lines == 0 && ep.Changes)
                    v.Add(("I3 a rollback that changed Saved/ is never announced",
                        $"rollback to {ep.Target} ({ep.Before} -> {ep.TargetWorld}) by {ep.Trigger}; " +
                        $"finished by a start that ended: {ep.ClosedBy}"));
            }
            Note("starts that run");
            var raised = view.R.StartEvents.Where(x => x.Kind == "rollback.applied").Select(x => x.Data["prerestore"]).ToList();
            if (!raised.SequenceEqual(named.Select(n => n == "?" ? "" : n)))
                v.Add(("I3 a start that runs raises rollback.applied events that differ from its H12 lines and their H11",
                    $"events name [{string.Join(", ", raised)}], the lines [{string.Join(", ", named)}]"));
        }
        else if (view.Crashed)
            Note("starts that crash");
        else
        {
            Note("starts that stop");
            if (named.Count > 0)
                Note("starts that stop after they announced a rollback (its rollback.applied is never raised, spec 3.4)");
        }

        // I4: the world before each rollback is kept.
        var kept = post.KeptWorlds;
        foreach (var ep in g.Episodes)
            if (ep.Changes && ep.Before != "torn" && !kept.Contains(ep.Before))
                v.Add(("I4 the world before a rollback is in no generation", $"rollback to {ep.Target} replaced {ep.Before}"));

        if (view.Stop != null) CheckStop(view.Stop, pre, post, g, v);

        return new Outcome(g, v, StopKind(view));
    }

    private static string Kind(string trigger) =>
        trigger == "command" ? "a request" :
        trigger.StartsWith("MP_RESTORE", StringComparison.Ordinal) ? "an MP_RESTORE value" : trigger;

    private static void Close(Ghost g, string id, string how)
    {
        var i = g.Episodes.FindIndex(x => x.Target == id && !x.Closed);
        if (i >= 0) g.Episodes[i] = g.Episodes[i] with { Closed = true, ClosedBy = how };
    }

    // An H12 line: the rollback it announces, and the restore point the line before it names, which it returns ("" for
    // none, "?" for the unknown line).
    private static string Announce(Ghost g, string id, string? previous, Disk pre, Disk post, List<(string, string)> v)
    {
        var named = previous == null ? "" :
            KeptLine.Match(previous) is { Success: true } k ? k.Groups[1].Value :
            previous.StartsWith(UnknownLine, StringComparison.Ordinal) ? "?" : "";
        // The line announces the latest rollback to that generation: the one the start just finished.
        var i = g.Episodes.FindLastIndex(x => x.Target == id);
        if (i < 0)
        {
            v.Add(("I3 an announcement of a rollback that did not happen", $"Rollback: applied generation {id}"));
            return named;
        }
        if (g.Episodes[i].Lines > 0 && g.Episodes[i].Changes)
            v.Add(("I3 a rollback is announced twice", $"rollback to {id} by {g.Episodes[i].Trigger}"));

        var ep = g.Episodes[i];
        var field = ep.Point == null ? "no restore point field" : ep.Point == "" ? "-" : ep.Point;
        if (named == "?")
        {
            // Spec 3.4: the restore point is unknown only for a marker without the field, which a build before the design
            // pass hist-sm wrote. Every rollback here began with a marker this build wrote (hardening round 4: the line
            // was accepted in every case, so a marker written without the field passed).
            v.Add(("I3 the line says the restore point is unknown for a rollback whose marker this build wrote",
                $"rollback to {id}; its marker had {field}"));
        }
        else if (named != "")
        {
            var world = post.GenerationWorld(named) ?? pre.GenerationWorld(named);
            if (world == null)
                v.Add(("I3 the line names a restore point that does not exist", $"names {named}"));
            else if (world != ep.Before && ep.Changes)
                v.Add(("I3 the line names a wrong restore point",
                    $"names {named}, which holds {world}; the rollback to {id} replaced {ep.Before}; the restore point's request " +
                    $"field is '{(post.Manifests.TryGetValue(named, out var nm) ? nm.Request : "?")}', " +
                    $"the rollback's request key '{ep.Request}'"));
            if (ep.Point != named)
                v.Add(("I3 the line names another restore point than the rollback's marker", $"names {named}; the marker had {field}"));
        }
        else if (ep.Changes && (ep.Point is { Length: > 0 } ||
                                (ep.Request != null && post.Manifests.Values.Any(m => m.Kind == "prerestore" && m.Request == ep.Request))))
            v.Add(("I3 the line does not name the restore point that the rollback kept", $"rollback to {id}; its marker had {field}"));
        g.Episodes[i] = ep with { Lines = ep.Lines + 1, Named = named };
        return named;
    }

    private static void CheckStop(Exception stop, Disk pre, Disk post, Ghost g, List<(string, string)> v)
    {
        if (stop is not ServerStartException)
        {
            v.Add(("I6 a start stops with an exception that is no stop line", $"{stop.GetType().Name}: {stop.Message}"));
            return;
        }
        var msg = stop.Message;
        if (!WayOn.IsMatch(msg)) v.Add(("I6 a stop line that names no way on", Short(msg)));

        if (msg.StartsWith("Rollback: MP_RESTORE=", StringComparison.Ordinal) && msg.Contains("history/state.toml"))
        {
            var says = msg.Contains("A restore.request exists");
            if (says != post.Files.ContainsKey(Request))
                v.Add(("I6 H27 is wrong about restore.request",
                    says ? "says it exists, and it does not" : "says nothing, and it exists"));
        }
        if (msg.StartsWith("History: Saved/ holds the world of generation ", StringComparison.Ordinal))
        {
            var id = msg.Substring("History: Saved/ holds the world of generation ".Length).Split(',')[0];
            if (post.SavedWorld != (post.GenerationWorld(id) ?? pre.GenerationWorld(id)))
                v.Add(("I6 H29 names another world than Saved/ holds", $"names {id}, Saved/ holds {post.SavedWorld}"));
            if (post.Marker == null) v.Add(("I6 H29 says the marker could not be deleted, and it is gone", Short(msg)));
        }
        if (msg.StartsWith("History: Saved/ is unfinished", StringComparison.Ordinal) && post.Marker == null)
            v.Add(("I6 H8 says Saved/ is unfinished, and no marker exists", Short(msg)));
        var h33 = Regex.Match(msg, @"^History: the rollback to generation (\S+) that Saved/joinpoint\.incomplete names is not finished");
        if (h33.Success)
        {
            if (post.Marker is not { Word: MarkerWord.Restoring } m || m.Id != h33.Groups[1].Value)
                v.Add(("I6 H33 names a rollback that the marker does not name", Short(msg)));
            if (post.Request == null) v.Add(("I6 H33 says restore.request could not be deleted, and it is gone", Short(msg)));
        }
        if (msg.Contains("Saved/ is unchanged"))
        {
            // "Saved/ is unchanged since this start finished it from generation <id>": step 3 of the start wrote Saved/
            // from that generation before the stop (hardening round 5: after step 3 finished a join point the line said
            // "Saved/ is unchanged" alone).
            var since = Regex.Match(msg, @"Saved/ is unchanged since this start finished it from generation (\S+?)[.,]");
            var announced = g.Episodes.LastOrDefault(ep => ep.Closed);
            var before = since.Success ? pre.GenerationWorld(since.Groups[1].Value) ?? post.GenerationWorld(since.Groups[1].Value) :
                pre.Marker is { Word: MarkerWord.Restoring } && announced != null ? announced.TargetWorld : pre.SavedWorld;
            if (post.SavedWorld != before)
                v.Add(("I6 a stop line says Saved/ is unchanged, and it changed", $"{before} -> {post.SavedWorld}: {Short(msg)}"));
            var copy = Regex.Match(msg, @"generation (\S+) \(prerestore, tick");
            if (copy.Success && post.GenerationWorld(copy.Groups[1].Value) != post.SavedWorld)
                v.Add(("I6 a stop line names a copy that does not hold Saved/", Short(msg)));
            var target = Regex.Match(msg, @"start again to apply the rollback to generation (\S+),");
            if (target.Success && post.Request?.Id != target.Groups[1].Value)
                v.Add(("I6 a stop line says the next start applies a request that is not there", Short(msg)));
        }
    }

    private static string StopKind(View view)
    {
        if (view.Crashed) return "crash";
        if (view.R.Stop == null) return "ran";
        var msg = view.R.Stop.Message;
        if (msg.StartsWith("Rollback: MP_RESTORE=", StringComparison.Ordinal) && msg.Contains("history/state.toml")) return "H27";
        if (msg.StartsWith("History: Saved/ is unfinished", StringComparison.Ordinal)) return "H8";
        if (msg.StartsWith("History: Saved/ holds the world", StringComparison.Ordinal)) return "H29";
        if (msg.StartsWith("History: the rollback to generation ", StringComparison.Ordinal)) return "H33";
        if (msg.Contains("could not write history/state.toml")) return "record";
        if (msg.Contains("could not write restore.request")) return "request";
        if (msg.Contains("restore.request.bad")) return "H13";
        return "other";
    }

    private static string Short(string text) => text.Length <= 160 ? text : text[..160] + "...";

    private void Note(string what) => notes[what] = notes.GetValueOrDefault(what) + 1;

    // ---- Paths, the settle and the record ----

    private sealed record PathState(Disk Disk, Ghost Ghost, int Faults, int Depth, string Initial, PathState? Parent,
        Owner Action, string? Env, string Fault, View? View, string Stop)
    {
        public string Key => $"{Disk.Key}|{Ghost.Key()}|{Faults}|{Depth}" + (Depth >= MaxStarts ? "|" + Stop : "");
    }

    // The last start of a sequence stopped or crashed: the owner takes the way on its line names, with no fault, until
    // a start runs, at most SettleStarts times (I6). From the start that runs, Again.
    private void Settle(PathState leaf)
    {
        if (leaf.Stop == "ran")
        {
            Again(leaf);
            return;
        }
        if (!settled.Add(leaf.Key)) return;
        var cur = leaf;
        for (var s = 0; s < SettleStarts; s++)
        {
            var action = cur.Stop switch
            {
                "H27" => Owner.RemoveValue,
                "record" or "request" when cur.Disk.State == StateForm.Directory => Owner.DeleteState,
                _ => Owner.Nothing,
            };
            var (disk, ghost) = Apply(cur, action);
            var r = Run(disk, ghost.Env, cur.Depth, Fault.None);
            settleStarts++;
            var outcome = Check(ghost, disk, new View(r, false));
            cur = new PathState(r.Post, outcome.Ghost, cur.Faults, cur.Depth + 1, cur.Initial, cur, action, ghost.Env,
                "no fault (the way on)", new View(r, false), outcome.Stop);
            if (Record(cur, outcome)) return;
            if (cur.Stop == "ran")
            {
                Again(cur);
                return;
            }
        }
        Record(cur, new Outcome(cur.Ghost, [("I6 the way on that the stop line names does not lead to a start that runs",
            Short(cur.View!.R.Stop?.Message ?? ""))], cur.Stop));
    }

    // The sequence ended with a start that runs: the owner sets each value the sequence drew again, other than the one
    // set now, for one start with no fault. A value that rolled back, lost or was refused must not roll back then (I1,
    // I2). Hardening round 4, B1: a value that lost (H14 said it was ignored) rolled back when set again after a start
    // without the variable recorded another value over it, which takes four starts.
    private void Again(PathState ran)
    {
        if (!again.Add(ran.Key)) return;
        foreach (var value in ran.Ghost.Values.Take(ran.Ghost.Next))
        {
            if (value == ran.Ghost.Env) continue;
            var (disk, ghost) = Apply(ran, Owner.ValueAgain, value);
            var r = Run(disk, ghost.Env, ran.Depth, Fault.None);
            againStarts++;
            var outcome = Check(ghost, disk, new View(r, false));
            Record(new PathState(r.Post, outcome.Ghost, ran.Faults, ran.Depth + 1, ran.Initial, ran, Owner.ValueAgain, value,
                "no fault (a value again)", new View(r, false), outcome.Stop), outcome);
        }
    }

    private sealed record Found(string Detail, PathState Path);

    // Per violation, the shortest path of each shape (the start it begins from, the owner's actions, the kinds of
    // fault and how each start ended), written to the file HSM_DUMP names.
    private readonly Dictionary<string, Dictionary<string, Found>> shapes = new(StringComparer.Ordinal);

    // True when the outcome holds a violation.
    private bool Record(PathState ps, Outcome outcome)
    {
        foreach (var (sig, detail) in outcome.Violations)
        {
            if (!found.TryGetValue(sig, out var f) || Better(ps, f.Min.Path))
                found[sig] = (f.Count + 1, new Found(detail, ps));
            else
                found[sig] = (f.Count + 1, f.Min);
            if (!shapes.TryGetValue(sig, out var bySig)) shapes[sig] = bySig = new Dictionary<string, Found>(StringComparer.Ordinal);
            var shape = Shape(ps);
            if (!bySig.TryGetValue(shape, out var known) || Better(ps, known.Path)) bySig[shape] = new Found(detail, ps);
        }
        return outcome.Violations.Count > 0;
    }

    private static string Shape(PathState ps)
    {
        var sb = new StringBuilder(ps.Initial);
        for (var p = ps; p.Parent != null; p = p.Parent)
            sb.Append(" <- ").Append(p.Action).Append(' ').Append(Regex.Replace(p.Fault, "[0-9]+", "k")).Append(' ').Append(p.Stop);
        return sb.ToString();
    }

    private static bool Better(PathState a, PathState b) =>
        a.Depth != b.Depth ? a.Depth < b.Depth :
        a.Faults != b.Faults ? a.Faults < b.Faults : string.CompareOrdinal(a.Fault, b.Fault) < 0;

    private string Dump()
    {
        var sb = new StringBuilder();
        foreach (var (sig, bySig) in shapes.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("== ").Append(sig).Append(": ").Append(bySig.Count).Append(" shapes\n");
            foreach (var f in bySig.Values.OrderBy(f => f.Path.Depth).ThenBy(f => f.Path.Faults))
                sb.Append("- ").Append(f.Detail).Append('\n').Append(Render(f.Path));
        }
        return sb.ToString();
    }

    private string Render(PathState ps)
    {
        var steps = new List<PathState>();
        for (var p = ps; p.Parent != null; p = p.Parent) steps.Add(p);
        steps.Reverse();
        var sb = new StringBuilder();
        sb.Append("    from: ").Append(ps.Initial).Append('\n');
        foreach (var s in steps)
        {
            var who = Describe(s.Action, s.Env);
            sb.Append("    start ").Append(s.Depth).Append(": ").Append(who.Length > 0 ? who + "; " : "")
                .Append(s.Env == null ? "MP_RESTORE unset" : $"MP_RESTORE={s.Env}").Append("; ").Append(s.Fault)
                .Append(" -> ")
                .Append(s.View!.Crashed ? "the process stops" : s.View.R.Stop == null ? $"runs on {s.View.R.Loaded}" : $"stops ({s.Stop})")
                .Append('\n');
            foreach (var e in s.View.Events.OfType<LineEv>())
                if (e.Text.StartsWith("Rollback:", StringComparison.Ordinal) || e.Text.StartsWith("History: Saved/", StringComparison.Ordinal) ||
                    e.Text.StartsWith("History: restore", StringComparison.Ordinal))
                    sb.Append("      | ").Append(Short(e.Text)).Append('\n');
            if (s.View.Stop != null) sb.Append("      | stop: ").Append(Short(s.View.Stop.Message)).Append('\n');
            if (!s.Fault.StartsWith("no fault", StringComparison.Ordinal))
            {
                var (disk, ghost) = Apply(s.Parent!, s.Action);
                var plain = Run(disk, ghost.Env, s.Depth - 1, Fault.None);
                sb.Append("      operations without a fault: ")
                    .Append(string.Join("; ", plain.Events.OfType<OpEv>().Select(o => $"{o.N} {o.What} {o.Path}"))).Append('\n');
            }
        }
        return sb.ToString();
    }

    private string Report(List<string> perDepth, TimeSpan elapsed)
    {
        var sb = new StringBuilder();
        sb.Append($"{cases} cases ({string.Join("; ", perDepth)}), {settled.Count} sequences settled with {settleStarts} starts, " +
                  $"{again.Count} sequences that end with a start that runs followed by {againStarts} starts with a value set again, " +
                  $"{productRuns} runs of the product, {elapsed.TotalSeconds:F1} s.\n");
        foreach (var (what, count) in notes.OrderBy(n => n.Key, StringComparer.Ordinal))
            sb.Append($"  note: {what}: {count}\n");
        sb.Append($"{found.Count} kinds of violation:\n");
        foreach (var (sig, (count, min)) in found.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            sb.Append($"- {sig}: {count} cases. Shortest ({min.Path.Depth} starts, {min.Path.Faults} faults): {min.Detail}\n");
            sb.Append(Render(min.Path));
        }
        return sb.ToString();
    }

    // ---- The data directory as a value ----

    private static readonly Dictionary<string, byte[]> Interned = new(StringComparer.Ordinal);

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..20];

    private sealed class Disk
    {
        public readonly SortedDictionary<string, byte[]> Files;
        public readonly SortedSet<string> Dirs;
        private string? key;
        private Dictionary<string, GenerationManifest>? manifests;

        private Disk(SortedDictionary<string, byte[]> files, SortedSet<string> dirs)
        {
            Files = files;
            Dirs = dirs;
        }

        private static string Rel(string root, string path) =>
            path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace(Path.DirectorySeparatorChar, '/');

        private static byte[] Intern(byte[] data)
        {
            var h = Hash(data);
            if (Interned.TryGetValue(h, out var known)) return known;
            Interned[h] = data;
            return data;
        }

        public static Disk Capture(string root)
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            var dirs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)) dirs.Add(Rel(root, d));
            foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                files[Rel(root, f)] = Intern(File.ReadAllBytes(f));
            return new Disk(files, dirs);
        }

        // The files of a directory as paths relative to it.
        public static Dictionary<string, byte[]> Read(string dir)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (!Directory.Exists(dir)) return result;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) result[Rel(dir, f)] = File.ReadAllBytes(f);
            return result;
        }

        public void Materialize(string root)
        {
            Directory.CreateDirectory(root);
            foreach (var d in Dirs) Directory.CreateDirectory(Path.Combine(root, d));
            foreach (var (p, data) in Files) File.WriteAllBytes(Path.Combine(root, p), data);
        }

        public Disk Without(string path)
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var (p, d) in Files)
                if (p != path && !p.StartsWith(path + "/", StringComparison.Ordinal)) files[p] = d;
            var dirs = new SortedSet<string>(Dirs.Where(d => d != path && !d.StartsWith(path + "/", StringComparison.Ordinal)),
                StringComparer.Ordinal);
            return new Disk(files, dirs);
        }

        private byte[]? Get(string path) => Files.TryGetValue(path, out var d) ? d : null;

        public MarkerState? Marker => Get(HistoryStateMachineTest.Marker) is { } b ? GenerationMarker.Decode(b) : null;

        public StandaloneHistory.RestoreRequestFile? Request =>
            Get(HistoryStateMachineTest.Request) is { } b ? StandaloneHistory.ParseRequest(b, out _) : null;

        public StateForm State
        {
            get
            {
                if (Dirs.Contains(HistoryStateMachineTest.State)) return StateForm.Directory;
                if (Get(HistoryStateMachineTest.State) is not { } b) return StateForm.Absent;
                return Handled(b) != null ? StateForm.Readable : StateForm.Damaged;
            }
        }

        // True when history/state.toml is readable and holds the value, or another form of its generation, among the
        // values it records as decided.
        public bool Holds(string value) =>
            State == StateForm.Readable &&
            Handled(Get(HistoryStateMachineTest.State)!)!.Any(h => ValueKey(h) == ValueKey(value));

        public string StateText => State switch
        {
            StateForm.Readable => $"holds {string.Join(", ", Handled(Get(HistoryStateMachineTest.State)!)!)}",
            StateForm.Damaged => "a damaged file",
            StateForm.Directory => "a directory",
            _ => "absent",
        };

        // The values the record holds, in order: envRestoreDecided (when present) and envRestoreHandled. Null when the
        // file does not parse, has no envRestoreHandled string, or an envRestoreDecided entry that is no list of strings.
        private static List<string>? Handled(byte[] b)
        {
            try
            {
                var root = Toml.ToModel(Encoding.UTF8.GetString(b));
                if (!root.TryGetValue("envRestoreHandled", out var v) || v is not string last) return null;
                var all = new List<string>();
                if (root.TryGetValue("envRestoreDecided", out var list))
                {
                    if (list is not TomlArray array || array.Any(x => x is not string)) return null;
                    all.AddRange(array.Cast<string>());
                }
                if (!all.Contains(last)) all.Add(last);
                return all;
            }
            catch (Exception) { return null; }
        }

        public string SavedWorld => WorldName(Files.Where(kv => kv.Key.StartsWith("Saved/", StringComparison.Ordinal))
            .Select(kv => new KeyValuePair<string, byte[]>(kv.Key["Saved/".Length..], kv.Value)));

        // The generations of history/: every history/<id>/ with a generation.toml that parses for its name.
        public IReadOnlyDictionary<string, GenerationManifest> Manifests
        {
            get
            {
                if (manifests != null) return manifests;
                manifests = new Dictionary<string, GenerationManifest>(StringComparer.Ordinal);
                foreach (var d in Dirs)
                {
                    if (!d.StartsWith("history/", StringComparison.Ordinal)) continue;
                    var id = d["history/".Length..];
                    if (!GenerationId.Pattern.IsMatch(id) || Get(d + "/" + GenerationManifest.FileName) is not { } toml) continue;
                    if (GenerationManifest.TryParse(new UTF8Encoding(false).GetString(toml), id, out var m, out _) && m != null)
                        manifests[id] = m;
                }
                return manifests;
            }
        }

        public string? GenerationWorld(string id)
        {
            if (!Manifests.TryGetValue(id, out var m) || m.Staged) return null;
            var prefix = $"history/{id}/";
            return WorldName(Files.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(kv => new KeyValuePair<string, byte[]>(kv.Key[prefix.Length..], kv.Value)));
        }

        public HashSet<string> KeptWorlds => Manifests.Keys.Select(GenerationWorld).OfType<string>().ToHashSet(StringComparer.Ordinal);

        public string Key => key ??= ComputeKey();

        // The state as later starts see it: the world files of Saved/ are left out while the marker is live, and the
        // files of a history/*.tmp directory without its generation.toml; history/state.toml counts by its value.
        private string ComputeKey()
        {
            var sb = new StringBuilder();
            var live = Marker is { Form: MarkerForm.Named, Word: not MarkerWord.Applied };
            var partial = Dirs.Where(d => d.StartsWith("history/", StringComparison.Ordinal) && d.EndsWith(".tmp", StringComparison.Ordinal) &&
                                          !Files.ContainsKey(d + "/" + GenerationManifest.FileName)).ToList();
            bool InPartial(string p) => partial.Any(t => p.StartsWith(t + "/", StringComparison.Ordinal));
            foreach (var d in Dirs)
                if (!InPartial(d)) sb.Append("d ").Append(d).Append('\n');
            foreach (var (p, data) in Files)
            {
                if (InPartial(p)) continue;
                if (live && p.StartsWith("Saved/", StringComparison.Ordinal) && GenerationSet.IsWorldFile(p["Saved/".Length..])) continue;
                sb.Append("f ").Append(p).Append(' ');
                sb.Append(p == HistoryStateMachineTest.State && Handled(data) is { } h
                    ? "values " + string.Join(",", h.Distinct().OrderBy(x => x, StringComparer.Ordinal))
                    : Hash(data)).Append('\n');
            }
            return Hash(Encoding.UTF8.GetBytes(sb.ToString()));
        }
    }

    private static string NewDir()
    {
        var root = Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath();
        var dir = Path.Combine(root, "mp-hsm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
