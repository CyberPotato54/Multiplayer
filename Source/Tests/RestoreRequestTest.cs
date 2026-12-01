using System.Text;
using Multiplayer.Common;
using Tomlyn;

namespace Tests;

[TestFixture]
public class RestoreRequestTest
{
    private const string T = "000136-20261114T200015Z";

    private TempDataDir dir = null!;
    private List<string> info = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = new TempDataDir();
        var t = Generations.Write(dir.Path, 136, Worlds.Now.AddMinutes(-30), files: TFiles(), tick: 90);
        Assert.That(t, Is.EqualTo(T));
        Worlds.Seed(Worlds.Server(dir.Path));
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static Dictionary<string, byte[]> TFiles()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["world.dat"] = [7],
            ["session.dat"] = [],
            ["world_cmds.dat"] = new byte[4],
            ["state.bin"] = BitConverter.GetBytes(90),
        };
        return files;
    }

    private string RequestPath => Path.Combine(dir.Path, "restore.request");
    private string SavedPath(string relative) => Path.Combine(dir.Path, "Saved", relative);
    private string HistoryPath(string name) => Path.Combine(dir.Path, "history", name);

    private static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    private void WriteRequest(string text) => File.WriteAllBytes(RequestPath, Bytes(text));

    private static Dictionary<string, byte[]> WorldFiles(Dictionary<string, byte[]> snapshot) =>
        snapshot.Where(kv => GenerationSet.IsWorldFile(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

    private Dictionary<string, byte[]> SavedWorld() => WorldFiles(Worlds.Snapshot(Path.Combine(dir.Path, "Saved")));

    private Dictionary<string, byte[]> GenerationWorld(string id) => WorldFiles(Worlds.Snapshot(HistoryPath(id)));

    private static void AssertSame(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        Assert.That(actual.Keys.OrderBy(k => k, StringComparer.Ordinal), Is.EqualTo(expected.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        foreach (var (path, data) in expected) Assert.That(actual[path], Is.EqualTo(data), path);
    }

    private List<GenerationManifest> Manifests()
    {
        var result = new List<GenerationManifest>();
        foreach (var d in Directory.GetDirectories(Path.Combine(dir.Path, "history")))
        {
            var name = Path.GetFileName(d);
            if (!GenerationId.Pattern.IsMatch(name)) continue;
            Assert.That(GenerationManifest.TryParse(File.ReadAllText(Path.Combine(d, "generation.toml")), name, out var m, out _), Is.True);
            result.Add(m!);
        }
        return result.OrderBy(m => m.Seq).ToList();
    }

    private List<GenerationManifest> Prerestores() => Manifests().Where(m => m.Kind == "prerestore").ToList();

    private string? HandledValue()
    {
        var path = Path.Combine(dir.Path, "history", "state.toml");
        if (!File.Exists(path)) return null;
        var root = Toml.ToModel(File.ReadAllText(path));
        return (string)root["envRestoreHandled"];
    }

    [Test]
    public void GoodRequest_ReplacesSaved_KeepsAPrerestoreWithTheWholeLog_RemovesTheRequest()
    {
        var before = SavedWorld();
        WriteRequest("id = \"000136-20261114T200015Z\"\nrequestedUtc = \"2026-11-14T21:05:44Z\"\n");

        var run = Generations.Start(dir.Path);

        AssertSame(GenerationWorld(T), SavedWorld());
        Assert.That(File.Exists(RequestPath), Is.False);
        var copy = Prerestores().Single();
        Assert.That(copy.Request, Is.EqualTo("2026-11-14T21:05:44Z " + T));
        AssertSame(before, GenerationWorld(copy.Id));
        var index = info.FindIndex(l => l.StartsWith("Rollback: kept the replaced state as generation " + copy.Id));
        var applied = info.FindIndex(l => l == $"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced.");
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        Assert.That(applied, Is.GreaterThan(index));
        var ev = run.History.StartEvents.Single(e => e.Kind == "rollback.applied");
        Assert.That(ev.Data["generation"], Is.EqualTo(T));
        Assert.That(ev.Data["tick"], Is.EqualTo("90"));
        Assert.That(ev.Data["prerestore"], Is.EqualTo(copy.Id));
    }

    [Test]
    public void SecondStart_ChangesNothing()
    {
        WriteRequest("id = \"136\"\nrequestedUtc = \"2026-11-14T21:05:44Z\"\n");
        Generations.Start(dir.Path);
        var snapshot = Worlds.Snapshot(dir.Path);

        Generations.Start(dir.Path);

        AssertSame(snapshot, Worlds.Snapshot(dir.Path));
    }

    [TestCase("../x")]
    [TestCase("missing")]
    [TestCase("staged")]
    [TestCase("damaged")]
    [TestCase("oversized")]
    [TestCase("noid")]
    [TestCase("nottoml")]
    public void BadRequest_IsKeptAsBad_WorldUntouched(string kind)
    {
        string shownId = kind, reason;
        switch (kind)
        {
            case "../x":
                WriteRequest("id = \"../x\"\n");
                reason = "\"../x\" is no generation id or number";
                break;
            case "missing":
                shownId = "999";
                WriteRequest("id = 999\n");
                reason = "generation 999 does not exist";
                break;
            case "staged":
                Generations.Write(dir.Path, 150, Worlds.Now.AddMinutes(-10), staged: true);
                shownId = "150";
                WriteRequest("id = 150\n");
                reason = "generation 150 does not exist";
                break;
            case "damaged":
                File.WriteAllBytes(HistoryPath(T + "/world.dat"), [8]);
                shownId = T;
                WriteRequest($"id = \"{T}\"\n");
                reason = $"generation {T} fails its check: world.dat has another SHA-256";
                break;
            case "oversized":
                shownId = "136";
                WriteRequest("id = \"136\"\n# " + new string('x', 1100) + "\n");
                reason = "the file is over 1 KiB";
                shownId = "";
                break;
            case "noid":
                WriteRequest("requestedBy = \"x\"\n");
                shownId = "";
                reason = "id is missing";
                break;
            default:
                WriteRequest("id = = =\n");
                shownId = "";
                reason = "the file does not parse";
                break;
        }
        var before = Worlds.Snapshot(Path.Combine(dir.Path, "Saved"));

        var run = Generations.Start(dir.Path);

        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(File.Exists(RequestPath + ".bad"), Is.True);
        Assert.That(errors, Does.Contain(
            $"Rollback: refused the request for \"{shownId}\": {reason}. Saved/ is unchanged. The request is kept as restore.request.bad."));
        var refused = run.History.StartEvents.Single(e => e.Kind == "rollback.refused");
        Assert.That(refused.Data["reason"], Is.EqualTo(reason));
        AssertSame(before, Worlds.Snapshot(Path.Combine(dir.Path, "Saved")));
        Assert.That(Prerestores(), Is.Empty);
    }

    [Test]
    public void Copy_NeverPrunesTheRestoreTarget_UnderATightBudget()
    {
        // T (tick 90) is the oldest recent generation. G claims 2 MiB, so the budget of 2 MiB has no room for the copy
        // until something is deleted. The room rule may delete G but never T.
        Generations.Write(dir.Path, 137, Worlds.Now.AddMinutes(-10), declaredBytes: 2 * 1024 * 1024);
        var settings = new HistorySettings
        {
            History = new HistoryOptions { KeepRecent = 3, KeepHourly = 0, KeepDaily = 0, MaxTotalMiB = 2 },
        };
        WriteRequest("id = \"136\"\nrequestedUtc = \"2026-11-14T21:05:44Z\"\n");

        var run = Generations.Start(dir.Path, settings: settings);

        Assert.That(Directory.Exists(HistoryPath(T)), Is.True);
        AssertSame(GenerationWorld(T), SavedWorld());
        Assert.That(Prerestores().Count, Is.EqualTo(1));
        var ev = run.History.StartEvents.Single(e => e.Kind == "rollback.applied");
        Assert.That(ev.Data["tick"], Is.EqualTo("90"));
        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
        Assert.That(ev.Data["lostTicks"], Is.EqualTo("60"), "the replaced state is at tick 150");
        Assert.That(ev.Text, Is.EqualTo($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
    }

    [Test]
    public void Copy_IsSkipped_WhenSavedEqualsAGeneration()
    {
        Generations.Start(dir.Path);
        Assert.That(Manifests().Any(m => m.Kind == "adopted"), Is.True);
        WriteRequest("id = \"136\"\n");

        var run = Generations.Start(dir.Path);

        Assert.That(Prerestores(), Is.Empty);
        Assert.That(info.Any(l => l.StartsWith("Rollback: kept the replaced state")), Is.False);
        var applied = run.History.StartEvents.Single(e => e.Kind == "rollback.applied");
        Assert.That(applied.Data["prerestore"], Is.EqualTo(""));
        Assert.That(applied.Data.ContainsKey("lostTicks"), Is.False, "no restore point, so no loss is known");
        Assert.That(applied.Text, Is.EqualTo($"Rollback: applied generation {T}. The world is at tick 90."));
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    [Test]
    public void SavedTooLargeToKeep_RefusesTheRequest()
    {
        WriteRequest("id = \"136\"\n");
        var before = Worlds.Snapshot(Path.Combine(dir.Path, "Saved"));

        Generations.Start(dir.Path, free: 1);

        Assert.That(errors.Any(l => l.StartsWith("Rollback: refused the request for \"") &&
                                    l.Contains("the current state cannot be kept as a restore point: the data volume has ")), Is.True);
        AssertSame(before, Worlds.Snapshot(Path.Combine(dir.Path, "Saved")));
    }

    [Test]
    public void TwoHandWrittenRequestsForOneTarget_EachKeepARestorePoint()
    {
        WriteRequest("id = \"136\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        var first = Prerestores().Single();
        Assert.That(first.Request, Is.EqualTo("2026-11-14T21:30:15Z " + T));

        File.WriteAllBytes(SavedPath("state.bin"), BitConverter.GetBytes(95));
        WriteRequest("id = \"136\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddDays(1));

        var all = Prerestores();
        Assert.That(all, Has.Count.EqualTo(2));
        var second = all.Single(m => m.Id != first.Id);
        Assert.That(second.Request, Is.EqualTo("2026-11-15T20:30:15Z " + T));
        Assert.That(BitConverter.ToInt32(GenerationWorld(second.Id)["state.bin"], 0), Is.EqualTo(95));
    }

    // X2 of the hard4 prober (hardening round 5). Two forms of one generation each rolled the world back: 136, then the
    // full id after play went on, with a restore point each. The record held the value as given, so the full id was new
    // to it. The forms of one generation are one value now (spec 3.4 step 4): a record of one holds the others, so the
    // full id, or the number with leading zeros, says it was handled and changes nothing. TwoHandWrittenRequestsFor-
    // OneTarget_EachKeepARestorePoint keeps the case of two rollbacks to one generation, each with its restore point.
    [TestCase("000136-20261114T200015Z")]
    [TestCase("0136")]
    public void MpRestore_AnotherFormOfAHandledValuesGeneration_IsAlreadyHandled(string other)
    {
        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));
        var first = Prerestores().Single();
        File.WriteAllBytes(SavedPath("state.bin"), BitConverter.GetBytes(95));
        info.Clear();

        Generations.Start(dir.Path, envRestore: other, utc: Worlds.Now.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(info, Does.Contain($"Rollback: MP_RESTORE={other} was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            Assert.That(SavedTick(), Is.EqualTo(95));
            Assert.That(Prerestores().Select(m => m.Id), Is.EqualTo(new[] { first.Id }), "restore points");
            Assert.That(File.Exists(RequestPath), Is.False, "a request for the other form");
            Assert.That(DecidedValues(), Is.EqualTo(new[] { "136" }));
        });
    }

    [Test]
    public void MpRestore_IsAppliedOnce_AndIgnoredAfter()
    {
        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));
        Assert.That(HandledValue(), Is.EqualTo("136"));
        Assert.That(Prerestores().Single().Request, Does.StartWith("2026-11-14T21:30:15Z"));
        var snapshot = Worlds.Snapshot(dir.Path);
        info.Clear();

        Generations.Start(dir.Path, envRestore: " 136 ", utc: Worlds.Now.AddHours(1));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
        AssertSame(snapshot, Worlds.Snapshot(dir.Path));
    }

    [Test]
    public void MpRestore_ThatIsRefused_IsRecordedAsGiven()
    {
        Generations.Start(dir.Path, envRestore: "999");

        Assert.That(errors.Any(l => l.StartsWith("Rollback: refused the request for \"999\": generation 999 does not exist. ")), Is.True);
        Assert.That(HandledValue(), Is.EqualTo("999"));
        errors.Clear();
        info.Clear();

        Generations.Start(dir.Path, envRestore: "999");

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=999 was already handled. Remove the variable."));
        Assert.That(errors.Any(l => l.StartsWith("Rollback: refused")), Is.False);
        Assert.That(File.Exists(RequestPath), Is.False);
    }

    [Test]
    public void MpRestore_WithARequestFilePresent_IsRecordedAndNeverAppliedLater()
    {
        Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteRequest("id = \"136\"\n");

        Generations.Start(dir.Path, envRestore: "140");

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
        Assert.That(HandledValue(), Is.EqualTo("140"));
        AssertSame(GenerationWorld(T), SavedWorld());
        info.Clear();

        Generations.Start(dir.Path, envRestore: "140");

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 was already handled. Remove the variable."));
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    // N3 of review-final.md. A value long enough to make restore.request exceed 1 KiB: step 5 refuses the request it
    // cannot parse (H13), and the value is recorded as handled then, so the next start only says so (H14).
    [Test]
    public void MpRestore_ThatMakesTheRequestOver1KiB_IsRefusedOnce_AndRecorded()
    {
        var value = new string('9', 1100);

        Generations.Start(dir.Path, envRestore: value);

        Assert.That(errors, Has.Some.StartWith("Rollback: refused the request for \"\": the file is over 1 KiB. "));
        Assert.That(HandledValue(), Is.EqualTo(value));
        errors.Clear();
        info.Clear();

        Generations.Start(dir.Path, envRestore: value);

        Assert.That(info, Does.Contain($"Rollback: MP_RESTORE={new string('9', 32)} was already handled. Remove the variable."));
        Assert.That(errors, Has.None.StartWith("Rollback: refused"));
        Assert.That(File.Exists(RequestPath), Is.False);
    }

    private void WriteEnvRequest(string id) =>
        File.WriteAllBytes(RequestPath, Bytes(StandaloneHistory.RequestText(
            new StandaloneHistory.RestoreRequestFile(id, null, "2026-11-14T21:00:00Z", "MP_RESTORE"))));

    // N3, the second part. A start that stopped between step 4 and the apply left the request step 4 wrote for the value.
    // The next start applies it, so H14 does not call the value ignored; the value is recorded when it is applied. The
    // request names the full id, as a build before the design pass hist-sm wrote it for 136: another form of the
    // value's generation, so it is the value's own request (hardening round 5).
    [Test]
    public void MpRestore_AfterAStopBetweenStep4AndTheApply_IsAppliedWithoutTheIgnoredLine()
    {
        WriteEnvRequest(T);

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));

        Assert.That(info, Has.None.Contains("is ignored because restore.request exists"));
        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
        Assert.That(HandledValue(), Is.EqualTo("136"));
        info.Clear();

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
    }

    // The file still wins over a value it was not written for: a request step 4 wrote for 136 and MP_RESTORE now 140.
    // Since hardening round 4 the request's value, as the request names it, is recorded too (here the full id, which a
    // build before the design pass hist-sm wrote in place of the value as given).
    [Test]
    public void MpRestore_WithARequestWrittenForAnotherValue_IsIgnored()
    {
        Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteEnvRequest(T);

        Generations.Start(dir.Path, envRestore: "140", utc: Worlds.Now.AddHours(1));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
        Assert.That(DecidedValues(), Is.EqualTo(new[] { "140", T }));
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    private const string StampedRequest = "id = \"136\"\nrequestedUtc = \"2026-11-14T21:05:44Z\"\nsource = \"command\"\n";

    // Hardening round 2, B1. The start refuses a confirmed rollback (no room for the restore point) and the rename to
    // restore.request.bad fails. A request left in place would be applied by a later start, after play went on; the
    // start deletes it instead, and H13 says so.
    [Test]
    public void RefusedRequest_WhoseRenameFails_IsDeleted_AndALaterStartDoesNotApplyIt()
    {
        WriteRequest(StampedRequest);
        var before = SavedWorld();

        // Operation 1 is the rename: the request is stamped, and a store that finds no room changes nothing.
        var run = Generations.Start(dir.Path, free: 1, failOnly: 1);

        var line = errors.Single(l => l.StartsWith("Rollback: refused the request for \"136\": "));
        Assert.That(line, Does.Contain(": the current state cannot be kept as a restore point: the data volume has "));
        Assert.That(line, Does.EndWith(" Saved/ is unchanged. The request is deleted, because renaming it to restore.request.bad " +
                                       "failed (IOException: injected failure at operation 1)."));
        Assert.That(run.History.StartEvents.Single(e => e.Kind == "rollback.refused").Text, Is.EqualTo(line));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(File.Exists(RequestPath + ".bad"), Is.False);
        AssertSame(before, SavedWorld());
        info.Clear();

        Generations.Start(dir.Path);

        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        AssertSame(before, SavedWorld());
        Assert.That(Prerestores(), Is.Empty);
    }

    // B1, when the request can be neither renamed nor deleted: the start stops and names the file, so the server never
    // runs on while the request waits.
    [Test]
    public void RefusedRequest_ThatCanBeNeitherRenamedNorDeleted_StopsTheStart()
    {
        WriteRequest(StampedRequest);
        var before = SavedWorld();

        var e = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path, free: 1, failFrom: 1))!;

        Assert.That(e.Message, Does.StartWith("Rollback: refused the request for \"136\": the current state cannot be kept as a restore point: "));
        Assert.That(e.Message, Does.EndWith(" Saved/ is unchanged. The request could not be renamed to restore.request.bad " +
                                            "(IOException: injected failure at operation 1) or deleted (IOException: injected failure at operation 2), " +
                                            "so the server does not start. Delete restore.request to start without the rollback, " +
                                            "or fix the error and start again to apply or refuse it."));
        Assert.That(errors, Has.None.StartWith("Rollback: refused"));
        Assert.That(File.Exists(RequestPath), Is.True);
        Assert.That(File.Exists(RequestPath + ".bad"), Is.False);
        AssertSame(before, SavedWorld());
    }

    // Hardening round 2, B2, and V5 of hist-sm-run/model.md. A refused MP_RESTORE value whose record fails. Recorded
    // nowhere, it would fire at a later restart that has room, after play went on (spec 3.4 step 4, risk M4). The start
    // used to set the request aside (restore.request.bad) and then record the value, and stopped when the record
    // failed; the next start then found the value in no record and no request on disk, wrote a new request and applied
    // the value that H13 had called refused (V5). Step 4 now records the value right after it writes the request and
    // before step 5 can refuse it, so a record that fails stops the start with nothing refused and the request in place.
    // The next start records the value and refuses the request; a later start only says the value was handled.
    [Test]
    public void RefusedMpRestore_WhoseRecordFails_StopsTheStart_AndALaterStartDoesNotApplyIt()
    {
        var before = SavedWorld();

        // Operation 1 writes the request and 2 writes history/state.toml. The copy has no room (free: 1), so step 5
        // would refuse the request after them.
        var e = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path, envRestore: "136", free: 1, failOnly: 2))!;

        Assert.That(e.Message, Is.EqualTo("Rollback: could not write history/state.toml: IOException: injected failure at operation 2. " +
                                          "Saved/ is unchanged. Fix the error, then start again to apply the rollback to generation " +
                                          "136, or delete restore.request and remove MP_RESTORE to start without it."));
        Assert.That(errors, Has.None.StartWith("Rollback: refused"));
        Assert.That(HandledValue(), Is.Null);
        Assert.That(File.Exists(RequestPath), Is.True);
        Assert.That(File.Exists(RequestPath + ".bad"), Is.False);
        AssertSame(before, SavedWorld());
        errors.Clear();

        Generations.Start(dir.Path, envRestore: "136", free: 1);

        Assert.That(errors, Has.Some.StartWith("Rollback: refused the request for \"136\": the current state cannot be kept as a restore point: "));
        Assert.That(HandledValue(), Is.EqualTo("136"));
        info.Clear();

        Generations.Start(dir.Path, envRestore: "136");

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        AssertSame(before, SavedWorld());
    }

    // The file operations of a start with MP_RESTORE=136 and nothing to repair, in order: 1 writes restore.request and
    // 2 records the value (step 4); the prerestore copy writes each file of Saved/'s set, then generation.toml, then
    // renames its directory; then the apply: the marker, the request's deletion, the first write of Saved/. The number
    // of the operation before the marker.
    private int FirstApplyOperation() =>
        2 + GenerationSet.FromSaved(Path.Combine(dir.Path, "Saved"), new List<GenerationSet.LeftOut>()).All.Count() + 2;

    private string MarkerPath => SavedPath(StandalonePersistence.IncompleteJoinPointMarker);

    // n2 of track-a-verify-code-r2.md and F-1 of the round 1 final review. The apply path recorded the value after the
    // marker "restoring <T>", so a record that failed left a rollback that the next start finished whatever the owner
    // did (HardAProbeR4Named.X1b). The record then moved before the marker, after the copy; since the design pass
    // hist-sm step 4 records the value right after it writes the request, before step 5 copies, refuses or writes the
    // marker (the late record let a refusal set the request aside before the value was recorded: V5 of
    // hist-sm-run/model.md). A failed record stops the start with no marker and no copy, Saved/ and the request as they
    // were, and a line that names both ways on. F-3 (HardAProbeR4Named.N2b): the next start applies the rollback once,
    // names its restore point in H11 and in rollback.applied, and makes one copy.
    [Test]
    public void MpRestore_WhoseRecordFails_StopsBeforeAnythingChanges_AndTheNextStartAppliesItOnce()
    {
        var before = SavedWorld();

        var e = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failName: "state.toml", utc: Worlds.Now.AddHours(1)))!;

        Assert.Multiple(() =>
        {
            Assert.That(e.Message, Is.EqualTo(
                "Rollback: could not write history/state.toml: IOException: injected failure at operation 2. Saved/ is " +
                "unchanged. Fix the error, then start again to apply the rollback to generation 136, or delete " +
                "restore.request and remove MP_RESTORE to start without it."));
            Assert.That(File.Exists(MarkerPath), Is.False, "the marker");
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
            Assert.That(HandledValue(), Is.Null);
            Assert.That(Prerestores(), Is.Empty, "restore points");
            AssertSame(before, SavedWorld());
        });
        info.Clear();

        var run = Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));

        var copy = Prerestores().Single();
        Assert.Multiple(() =>
        {
            Assert.That(info.Count(l => l.StartsWith("Rollback: applied")), Is.EqualTo(1), "applied lines");
            Assert.That(info, Does.Contain($"Rollback: kept the replaced state as generation {copy.Id} (prerestore, tick 150)."));
            Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
            Assert.That(run.History.StartEvents.Where(x => x.Kind == "rollback.applied").Select(x => x.Data["prerestore"]),
                Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            Assert.That(HandledValue(), Is.EqualTo("136"));
            Assert.That(File.Exists(RequestPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
            AssertSame(before, GenerationWorld(copy.Id));
        });
    }

    // F-1: the first way the n2 line gives to drop the rollback. With the request deleted and MP_RESTORE removed, the
    // next start changes nothing; no marker is left that would roll the world back.
    [Test]
    public void MpRestore_WhoseRecordFailsAtTheApply_IsDropped_WhenTheOwnerDeletesTheRequest()
    {
        var before = SavedWorld();
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failName: "state.toml", utc: Worlds.Now.AddHours(1)));
        File.Delete(RequestPath);
        info.Clear();

        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));

        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        AssertSame(before, SavedWorld());
    }

    // F-3 of the round 1 final review. A stop between the marker "restoring <T>" and the deletion of restore.request
    // (here the deletion fails) leaves both, with the value recorded. The next start finished the rollback at step 3,
    // then applied the request again at step 5 and announced it twice, both times with an empty prerestore field, after
    // "already handled". It now announces the rollback once, names the restore point, and writes nothing again. Since
    // hardening round 3 (V-1) step 3 announces it and deletes the request; step 4 still counts that request as the one
    // it wrote for the value, so no H14 follows.
    [Test]
    public void MpRestore_StoppedBetweenTheMarkerAndTheRequestsDeletion_IsAnnouncedOnce_WithItsRestorePoint()
    {
        var deletion = FirstApplyOperation() + 2;

        var e = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failOnly: deletion, utc: Worlds.Now.AddHours(1)))!;

        Assert.That(e.Message, Does.Contain($"injected failure at operation {deletion}"));
        Assert.That(File.Exists(MarkerPath), Is.True, "the marker");
        Assert.That(File.Exists(RequestPath), Is.True, "the request");
        Assert.That(HandledValue(), Is.EqualTo("136"));
        var copy = Prerestores().Single();
        info.Clear();

        var run = Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));

        Assert.Multiple(() =>
        {
            Assert.That(info.Count(l => l.StartsWith("Rollback: applied")), Is.EqualTo(1), "applied lines");
            Assert.That(info.Take(2), Is.EqualTo(new[] { H11(copy.Id), Applied }));
            Assert.That(info, Has.None.Contains("already handled"));
            Assert.That(HandledValue(), Is.EqualTo("136"));
            Assert.That(run.History.StartEvents.Where(x => x.Kind == "rollback.applied").Select(x => x.Data["prerestore"]),
                Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            Assert.That(File.Exists(RequestPath), Is.False);
            Assert.That(File.Exists(MarkerPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // ---- Hardening round 3: a rollback that step 3 finishes, and a marker that cannot be deleted ----

    private static readonly string Applied = $"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced.";
    // A rollback whose restore point is unknown keeps the short words.
    private static readonly string AppliedUnknown = $"Rollback: applied generation {T}. The world is at tick 90.";

    private static string H11(string copy) => $"Rollback: kept the replaced state as generation {copy} (prerestore, tick 150).";

    private const string UnknownRestorePoint =
        "Rollback: the restore point of this rollback is unknown, because its restore.request was gone when this start " +
        "finished it. saves lists the prerestore generations.";

    private static readonly string H33Start =
        $"History: the rollback to generation {T} that Saved/joinpoint.incomplete names is not finished, because " +
        "restore.request could not be deleted (";

    private static readonly string H33Pattern =
        $@"^History: the rollback to generation {T} that Saved/joinpoint\.incomplete names is not finished, because " +
        @"restore\.request could not be deleted \(IOException: injected failure at operation \d+\)\. The server does not " +
        @"start\. Fix the error, or delete restore\.request, then start again to finish the rollback\.$";

    // A start whose history the test keeps, also when the start stops: StartEvents of a stopped start are what it would
    // have raised. arm runs before the start, after the faults are set (to add a fault while the start runs).
    private (StandaloneHistory History, ServerStartException? Stop) Run(string? envRestore = null, string? failName = null,
        string? failDeleteName = null, int failOnly = 0, long? free = null, Action<StandaloneHistory>? arm = null)
    {
        StandaloneHistory? history = null;
        try
        {
            Generations.Start(dir.Path, envRestore: envRestore, failName: failName, failDeleteName: failDeleteName,
                failOnly: failOnly, free: free, utc: Worlds.Now.AddHours(1), started: h =>
                {
                    history = h;
                    arm?.Invoke(h);
                });
            return (history!, null);
        }
        catch (ServerStartException e)
        {
            return (history!, e);
        }
    }

    private static IEnumerable<string> AppliedRestorePoints(StandaloneHistory history) =>
        history.StartEvents.Where(e => e.Kind == "rollback.applied").Select(e => e.Data["prerestore"]);

    private int AppliedLines() => info.Count(l => l.StartsWith("Rollback: applied"));

    // B1 of hard2-run/verify-probe-r1.md (Hard2ProbeR1Named.S5 "h27") and V-1 of verify-code-r1.md. A confirmed
    // rollback whose start stops between the marker "restoring <T>" and the deletion of restore.request leaves both.
    // The next start finished the rollback at step 3 and held its announcement for step 5. With MP_RESTORE set and
    // history/state.toml damaged it stopped at H27 first: no line said that Saved/ now held T, and H27 ("A
    // restore.request exists, and the next start applies or refuses it either way") with the runbook ("To drop that
    // rollback too, delete restore.request as well") told the owner that deleting the request would drop a rollback
    // that had already happened. Step 3 now does what the stopped start left undone: it deletes the request, which
    // restore step 3 deletes right after the marker, finishes Saved/ and announces the rollback with its restore point
    // before anything else can stop the start. H27 then names no request, and the owner's way on runs on T without a
    // second announcement.
    [Test]
    public void RollbackFinishedAtStep3_ThenH27_IsAnnouncedBeforeTheStop_AndOnlyOnce()
    {
        WriteRequest(StampedRequest);
        var first = Run(failDeleteName: StandaloneHistory.RequestFileName);
        Assert.That(first.Stop?.Message, Does.StartWith(H33Start));
        Assert.That(File.Exists(MarkerPath), Is.True, "the marker after the first start");
        Assert.That(File.Exists(RequestPath), Is.True, "the request after the first start");
        Assert.That(AppliedLines(), Is.Zero);
        var copy = Prerestores().Single();
        File.WriteAllBytes(HistoryPath("state.toml"), []);
        info.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop?.Message, Is.EqualTo(
                "Rollback: MP_RESTORE=136 is set and history/state.toml holds no envRestoreHandled value. The start cannot " +
                "tell whether the value was already handled, so the server does not start. Remove MP_RESTORE to start " +
                "without applying it, or delete history/state.toml to have the next start handle the value as new."));
            Assert.That(info, Is.EqualTo(new[] { H11(copy.Id), Applied }), "the lines before the stop");
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            Assert.That(File.Exists(RequestPath), Is.False, "the request");
            Assert.That(File.Exists(MarkerPath), Is.False, "the marker");
            AssertSame(GenerationWorld(T), SavedWorld());
        });

        // The owner's way on: remove MP_RESTORE. No request is left to delete.
        var third = Run();

        Assert.That(third.Stop, Is.Null);
        Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines over the last two starts");
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    // B1, the "h14" case of the probe, and V3 (b) of hist-sm-run/model.md: the same stop, then a start with a new
    // MP_RESTORE value whose record cannot be written. Step 3 used to finish the rollback and delete its request first;
    // the record of the value as ignored then failed, and the next start, with neither the request nor the rollback on
    // disk, wrote a request for the value and applied it as a second rollback. Step 4 now decides and records the value
    // before step 3 changes anything, so the failed record stops the start with the marker, the request and Saved/ as
    // they were and nothing to announce. The line's way on (fix the error and start again) records the value as
    // ignored, finishes the rollback and announces it once; the value never rolls back.
    [Test]
    public void RollbackUnderWay_ThenAFailedRecordOfANewValue_StopsBeforeStep3_AndTheValueStaysIgnored()
    {
        Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteRequest(StampedRequest);
        var before = SavedWorld();
        Run(failDeleteName: StandaloneHistory.RequestFileName);
        var copy = Prerestores().Single();
        info.Clear();

        var second = Run(envRestore: "140", failName: "state.toml");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop?.Message, Is.EqualTo(
                "Rollback: could not write history/state.toml: IOException: injected failure at operation 1. Fix the " +
                "error or remove MP_RESTORE, then start again."));
            Assert.That(info, Is.Empty, "the lines before the stop");
            Assert.That(AppliedRestorePoints(second.History), Is.Empty, "rollback.applied");
            Assert.That(File.Exists(MarkerPath), Is.True, "the marker");
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
            AssertSame(before, SavedWorld());
        });

        var third = Run(envRestore: "140");

        Assert.Multiple(() =>
        {
            Assert.That(third.Stop, Is.Null);
            Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
            Assert.That(info, Does.Contain(H11(copy.Id)));
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines over the last two starts");
            Assert.That(HandledValue(), Is.EqualTo("140"));
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // A stop between the marker "restoring <T> <P>" and the request's deletion, then a start whose record is gone. Step 4
    // runs before step 3 changes anything, so it finds the request on disk: here it is the one step 4 wrote for the same
    // value, so the value is recorded and no H14 comes, and step 3 then deletes the request and finishes the rollback
    // once (the round 3 walk StartFaults 11000001, where the record was gone and a second request for the same value was
    // applied). The next test: another value finds the request on disk and is ignored (the file wins).
    [Test]
    public void RollbackFinishedAtStep3_ForTheValuesOwnRequest_RecordsTheValue_AndAppliesItOnce()
    {
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failOnly: FirstApplyOperation() + 2, utc: Worlds.Now.AddHours(1)));
        File.Delete(HistoryPath("state.toml"));
        info.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(info, Has.None.Contains("MP_RESTORE=136"));
            Assert.That(HandledValue(), Is.EqualTo("136"));
            Assert.That(File.Exists(RequestPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    [Test]
    public void RollbackFinishedAtStep3_WithAnotherMpRestoreValue_IgnoresTheValue()
    {
        Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteRequest(StampedRequest);
        Run(failDeleteName: StandaloneHistory.RequestFileName);
        info.Clear();

        var second = Run(envRestore: "140");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(HandledValue(), Is.EqualTo("140"));
            Assert.That(File.Exists(RequestPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // B1, a failed deletion of the request. Before, step 3 rewrote Saved/ to T, and step 5's deletion of the request
    // failed and stopped the start with H8 and no line about the rollback. Step 3 now deletes the request before it
    // writes Saved/, so a deletion that fails stops the start with Saved/ as it was and the marker in place, and the
    // next start finishes the rollback and announces it once, with its restore point. The stop was H8 until hardening
    // round 4: its reason said that writing Saved/ failed, and its way on, deleting the marker, made the next start
    // apply the request that was still on disk. It is H33 now, at restore step 3 and at start step 3.
    [Test]
    public void RollbackFinishedAtStep3_WhoseRequestCannotBeDeleted_StopsBeforeSavedChanges()
    {
        WriteRequest(StampedRequest);
        var before = SavedWorld();
        var first = Run(failDeleteName: StandaloneHistory.RequestFileName);
        Assert.That(first.Stop?.Message, Does.Match(H33Pattern), "restore step 3");
        var copy = Prerestores().Single();
        info.Clear();

        var second = Run(failDeleteName: StandaloneHistory.RequestFileName);

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop?.Message, Does.Match(H33Pattern), "start step 3");
            Assert.That(AppliedLines(), Is.Zero, "applied lines");
            Assert.That(AppliedRestorePoints(second.History), Is.Empty, "rollback.applied");
            AssertSame(before, SavedWorld());
            Assert.That(File.Exists(MarkerPath), Is.True, "the marker");
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
        });

        var third = Run();

        Assert.Multiple(() =>
        {
            Assert.That(third.Stop, Is.Null);
            Assert.That(info, Does.Contain(H11(copy.Id)));
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(AppliedRestorePoints(third.History), Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            Assert.That(File.Exists(RequestPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // B2 of verify-probe-r1.md (Hard2ProbeR1Named.S2, k = 9). The apply writes every file, sets the marker's word to
    // applied and cannot delete the marker. The start stopped with H8 ("Saved/ is unfinished") though Saved/ was whole
    // and held T, and the next start deleted the marker without a line, so no start announced the rollback or named its
    // restore point. The start now announces the rollback, then stops with H29, which says what Saved/ holds; a start
    // that cannot delete the marker either stops with H29 again and announces nothing; the next start deletes it.
    [Test]
    public void Apply_WhoseMarkerCannotBeDeleted_IsAnnouncedOnce_AndStopsWithH29()
    {
        WriteRequest(StampedRequest);
        const string marker = StandalonePersistence.IncompleteJoinPointMarker;

        var first = Run(failDeleteName: marker);

        var copy = Prerestores().Single();
        Assert.Multiple(() =>
        {
            Assert.That(first.Stop?.Message, Does.Match(
                $@"^History: Saved/ holds the world of generation {T}, and Saved/joinpoint\.incomplete could not be deleted " +
                @"\(IOException: injected failure at operation \d+\)\. The server does not start, because it does not " +
                @"load Saved/ while that file exists\. Fix the error or delete the file, then start again\.$"));
            Assert.That(info.Count(l => l == H11(copy.Id)), Is.EqualTo(1), "H11");
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(info.IndexOf(H11(copy.Id)), Is.LessThan(info.IndexOf(Applied)));
            Assert.That(AppliedRestorePoints(first.History), Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
            Assert.That(GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)).Word, Is.EqualTo(MarkerWord.Applied));
            Assert.That(File.Exists(RequestPath), Is.False, "the request");
        });
        info.Clear();

        var second = Run(failDeleteName: marker);

        Assert.That(second.Stop?.Message, Does.StartWith(
            $"History: Saved/ holds the world of generation {T}, and Saved/joinpoint.incomplete could not be deleted ("));
        Assert.That(info, Has.None.StartWith("Rollback:"));
        Assert.That(second.History.StartEvents, Is.Empty);

        var third = Run();

        Assert.That(third.Stop, Is.Null);
        Assert.That(info, Has.None.StartWith("Rollback:"));
        Assert.That(File.Exists(MarkerPath), Is.False);
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    // B2 where step 3 finishes the rollback: the stopped start left the marker "restoring <T>" and its request; the
    // next start finishes Saved/ and cannot delete the marker. It announces the rollback with the restore point the
    // request names, then stops with H29.
    [Test]
    public void RollbackFinishedAtStep3_WhoseMarkerCannotBeDeleted_IsAnnounced_AndStopsWithH29()
    {
        WriteRequest(StampedRequest);
        Run(failDeleteName: StandaloneHistory.RequestFileName);
        var copy = Prerestores().Single();
        info.Clear();

        var second = Run(failDeleteName: StandalonePersistence.IncompleteJoinPointMarker);

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop?.Message, Does.StartWith(
                $"History: Saved/ holds the world of generation {T}, and Saved/joinpoint.incomplete could not be deleted ("));
            Assert.That(info, Is.EqualTo(new[] { H11(copy.Id), Applied }));
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            Assert.That(File.Exists(RequestPath), Is.False, "the request");
            AssertSame(GenerationWorld(T), SavedWorld());
        });

        var third = Run();

        Assert.That(third.Stop, Is.Null);
        Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines over the last two starts");
    }

    // V-5 of verify-code-r1.md. A start that stops after it deleted restore.request and before its apply ended leaves
    // only the marker. The next start finished the rollback with an empty prerestore field and no H11, though the
    // stopped start had kept a restore point. Step 3 now names it from the marker "restoring <T> <P>", whose second field
    // is that restore point (V2 of hist-sm-run/model.md; round 3 took the newest entry of the index, which could belong
    // to an earlier rollback).
    [Test]
    public void RollbackFinishedAtStep3_AfterTheRequestWasDeleted_NamesTheRestorePoint()
    {
        var firstWrite = FirstApplyOperation() + 3;
        var e = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failOnly: firstWrite, utc: Worlds.Now.AddHours(1)))!;
        Assert.That(e.Message, Does.Contain($"injected failure at operation {firstWrite}"));
        Assert.That(File.Exists(MarkerPath), Is.True, "the marker");
        Assert.That(File.Exists(RequestPath), Is.False, "the request");
        var copy = Prerestores().Single();
        info.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info.Take(2), Is.EqualTo(new[] { H11(copy.Id), Applied }));
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { copy.Id }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // V-5, the other side, and V2 of hist-sm-run/model.md. The stopped start kept no restore point (Saved/ was
    // unfinished, H20). Step 3 looked for the restore point in the index (the newest entry, when it was a prerestore
    // generation for the same target) and said here that it was unknown; with an earlier rollback's copy for the same
    // target as the newest entry it named that copy, which holds a world this rollback did not replace (V2). The marker
    // now carries the restore point, "-" when the attempt kept none: step 3 names none, as restore step 4 does, and
    // rollback.applied has an empty prerestore field.
    [Test]
    public void RollbackFinishedAtStep3_AfterTheRequestWasDeleted_NamesNoRestorePoint_WhenTheAttemptKeptNone()
    {
        File.WriteAllBytes(MarkerPath, new byte[10]);
        // 1 writes the request, 2 records the value, 3 writes the marker, 4 deletes the request, 5 is the apply's
        // first write.
        var e = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failOnly: 5, utc: Worlds.Now.AddHours(1)))!;
        Assert.That(e.Message, Does.Contain("injected failure at operation 5"));
        Assert.That(errors, Does.Contain("Rollback: Saved/ was unfinished, so it is not kept as a restore point."));
        Assert.That(GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)),
            Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Restoring, T, "")));
        Assert.That(File.Exists(RequestPath), Is.False, "the request");
        Assert.That(Prerestores(), Is.Empty);
        info.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Has.None.StartWith("Rollback: kept the replaced state"));
            Assert.That(info, Has.None.EqualTo(UnknownRestorePoint));
            Assert.That(info.Count(l => l == AppliedUnknown), Is.EqualTo(1), "applied lines");
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { "" }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // A marker "restoring <id>" without the restore point field, as a build before the design pass hist-sm wrote it,
    // whose request is gone: the start cannot tell the restore point, so the line says that it is unknown.
    [Test]
    public void RollbackFinishedAtStep3_FromAMarkerWithoutTheRestorePointField_SaysTheRestorePointIsUnknown()
    {
        File.WriteAllBytes(MarkerPath, GenerationMarker.Encode(MarkerWord.Restoring, T));

        var run = Run();

        Assert.Multiple(() =>
        {
            Assert.That(run.Stop, Is.Null);
            Assert.That(info.Take(2), Is.EqualTo(new[] { UnknownRestorePoint, AppliedUnknown }));
            Assert.That(AppliedRestorePoints(run.History), Is.EqualTo(new[] { "" }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // ---- The design pass hist-sm: one test for each root cause of hist-sm-run/model.md, section 6 ----

    // V1 (N2 of the round 3 code review). The process stops right after the apply set the marker's word to applied,
    // before it deleted the marker. The announcement came after that deletion, and the next start deletes an applied
    // marker without a line, so no start announced the rollback. The apply now announces it between the word and the
    // deletion: the lines written before the process stopped hold it, and the next start adds none.
    [Test]
    public void Apply_StoppedRightAfterTheWordApplied_IsAnnouncedOnce()
    {
        WriteRequest(StampedRequest);
        var linesAtStop = -1;
        ServerLog.info = line =>
        {
            if (linesAtStop < 0 && crashing?.Files.Crashed == true) linesAtStop = info.Count;
            info.Add(line);
        };

        try
        {
            Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1), started: h =>
            {
                crashing = h;
                h.Files.Completed = (n, what, _) =>
                {
                    if (what == "set the word of") h.Files.CrashAfter = n;
                };
            });
        }
        catch (ServerStartException) { }
        var kept = linesAtStop < 0 ? info.ToList() : info.Take(linesAtStop).ToList();
        var copy = Prerestores().Single();
        crashing = null;
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(kept, Is.EqualTo(new[] { H11(copy.Id), Applied }), "the lines before the process stopped");
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Has.None.StartWith("Rollback:"), "the next start");
            Assert.That(File.Exists(MarkerPath), Is.False);
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    private StandaloneHistory? crashing;

    // V2 (B1 of the round 3 probe, N3 of its code review). Saved/ equals a generation, so the rollback keeps no copy,
    // and the newest generation is the restore point of an earlier rollback to the same target. A stop after the
    // request's deletion left only the marker, and the next start named that older restore point, which holds a world
    // this rollback did not replace. The marker now says that the rollback kept none.
    [Test]
    public void RollbackFinishedAtStep3_AfterACopylessAttempt_DoesNotNameAnEarlierRollbacksRestorePoint()
    {
        Generations.Start(dir.Path);
        var older = Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-5), kind: "prerestore",
            request: "2026-11-14T20:00:00Z " + T, files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteRequest(StampedRequest);
        info.Clear();

        // Saved/ is the adopted generation, so no copy: 1 writes the marker, 2 deletes the request, 3 is the apply's
        // first write.
        var first = Run(failOnly: 3);
        Assert.That(first.Stop?.Message, Does.StartWith("History: Saved/ is unfinished and cannot be completed: "));
        Assert.That(File.Exists(RequestPath), Is.False, "the request");
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Has.None.StartWith("Rollback: kept the replaced state"));
            Assert.That(info, Has.None.Contains(older));
            Assert.That(info, Does.Contain(AppliedUnknown));
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { "" }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // V3 (a). A rollback under way whose request restore step 3 had already deleted, then a new MP_RESTORE value. Step
    // 4 saw no request, wrote one for the value, and step 5 applied it right after step 3 finished the first rollback,
    // while a stop one operation earlier (before the request's deletion) made the same value ignored. The rollback
    // under way now beats the value as its request does: the value is recorded as ignored and never rolls back.
    [Test]
    public void RollbackUnderWayWithoutItsRequest_BeatsANewMpRestoreValue()
    {
        Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
        WriteRequest(StampedRequest);
        // The copy writes Saved/'s files and generation.toml and renames its directory; then the marker, the request's
        // deletion and the apply's first write.
        var firstWrite = GenerationSet.FromSaved(Path.Combine(dir.Path, "Saved"), new List<GenerationSet.LeftOut>()).All.Count() + 5;
        var first = Run(failOnly: firstWrite);
        Assert.That(first.Stop?.Message, Does.StartWith("History: Saved/ is unfinished and cannot be completed: "));
        Assert.That(File.Exists(MarkerPath), Is.True, "the marker");
        Assert.That(File.Exists(RequestPath), Is.False, "the request");
        var copy = Prerestores().Single();
        info.Clear();

        var second = Run(envRestore: "140");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Does.Contain(
                $"Rollback: MP_RESTORE=140 is ignored because a rollback to generation {T} is under way. Remove the variable."));
            Assert.That(info, Does.Contain(H11(copy.Id)));
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(HandledValue(), Is.EqualTo("140"));
            Assert.That(File.Exists(RequestPath), Is.False, "the request");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // V4 (note 4 of the round 2 probe). A start with MP_RESTORE=136 stopped before it recorded the value; the owner
    // removed the variable, and the next start applied the request step 4 had written and recorded the generation's
    // full id. Set again to 136, the variable no longer matched the record, and the server rolled back a second time.
    // Step 4 writes the value as given into the request, so the start without the variable records 136.
    [Test]
    public void MpRestore_AppliedWithoutTheVariable_IsRecordedAsGiven_AndNotAppliedAgain()
    {
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failName: "state.toml", utc: Worlds.Now.AddHours(1)));
        Assert.That(File.Exists(RequestPath), Is.True, "the request");

        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        Assert.That(info.Count(l => l == Applied), Is.EqualTo(1), "applied lines");
        Assert.That(HandledValue(), Is.EqualTo("136"));
        File.WriteAllBytes(SavedPath("state.bin"), BitConverter.GetBytes(95));
        info.Clear();

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(2));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        Assert.That(SavedTick(), Is.EqualTo(95));
    }

    // V6 (note 5 of the round 2 probe). The write of the marker "restoring" failed, and the start stopped with H8, which
    // says that Saved/ is unfinished and to delete the marker, though no marker existed and Saved/ was whole. The marker
    // is written through AtomicFile, so a failed write leaves none: the start says that Saved/ is unchanged, names the
    // copy it kept and the ways on, and the next start applies the rollback once with that restore point.
    [Test]
    public void Apply_WhoseMarkerCannotBeWritten_SaysSavedIsUnchanged_AndTheNextStartAppliesItOnce()
    {
        WriteRequest(StampedRequest);
        var before = SavedWorld();

        var first = Run(failName: StandalonePersistence.IncompleteJoinPointMarker);

        var copy = Prerestores().Single();
        Assert.Multiple(() =>
        {
            Assert.That(first.Stop?.Message, Does.Match(
                @"^Rollback: could not write Saved/joinpoint\.incomplete: IOException: injected failure at operation \d+\. " +
                $@"Saved/ is unchanged, and generation {copy.Id} \(prerestore, tick 150\) holds a copy of it\. Fix the " +
                @"error, then start again to apply the rollback to generation 136, or delete restore\.request to start " +
                @"without it\.$"));
            Assert.That(File.Exists(MarkerPath), Is.False, "the marker");
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
            AssertSame(before, SavedWorld());
        });
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info.Take(2), Is.EqualTo(new[] { H11(copy.Id), Applied }));
            Assert.That(Prerestores().Select(m => m.Id), Is.EqualTo(new[] { copy.Id }), "restore points");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // V7. The failed write of the request step 4 writes for MP_RESTORE stopped the start with a line that named no way
    // on. It names both now, and nothing was recorded, so starting again applies the value.
    [Test]
    public void MpRestore_WhoseRequestCannotBeWritten_NamesTheWaysOn()
    {
        var e = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failName: StandaloneHistory.RequestFileName))!;

        Assert.That(e.Message, Is.EqualTo(
            "Rollback: could not write restore.request for MP_RESTORE=136: IOException: injected failure at operation 1. " +
            "Fix the error and start again, or remove MP_RESTORE to start without the rollback."));
        Assert.That(HandledValue(), Is.Null);
        Assert.That(File.Exists(RequestPath), Is.False, "the request");

        Generations.Start(dir.Path, envRestore: "136");

        Assert.That(info.Count(l => l == Applied), Is.EqualTo(1), "applied lines");
        Assert.That(HandledValue(), Is.EqualTo("136"));
    }

    // ---- X1 of track-a-verify-probe-r3.md: a handled MP_RESTORE value never fires twice ----

    private int SavedTick() => BitConverter.ToInt32(File.ReadAllBytes(SavedPath("state.bin")), 0);

    // The probe's named case (HardAProbeR3Named.X1_AHandledMpRestore_FiresAgain_WhenStateTomlCannotBeRead) on this
    // fixture. MP_RESTORE=136 is applied and recorded. The variable stays set, as a container keeps it. Play goes on
    // (Saved/ moves to tick 95), and a restart says the value was handled. Then history/state.toml is damaged: mode 000
    // (a file the server's user cannot read), a handle that shares nothing, zero bytes, a TOML syntax error, or a table
    // without envRestoreHandled. Each of these read as "never handled", so the next start wrote a request and rolled the
    // world back to tick 90 again. The start now stops, changes nothing, and names the file and the two ways on.
    // "directory" is F-1 of the round 1 final review (HardAProbeR4Named.X1b): File.Exists is false for a directory, so
    // a directory at the path read as "never handled"; the start wrote a request, kept a restore point and wrote the
    // marker before its record failed, and the next start rolled the world back whatever the owner did.
    [TestCase("mode000")]
    [TestCase("locked")]
    [TestCase("empty")]
    [TestCase("syntax")]
    [TestCase("nokey")]
    [TestCase("directory")]
    public void HandledMpRestore_IsNotAppliedAgain_WhenStateTomlIsDamaged(string damage)
    {
        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));
        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
        Assert.That(HandledValue(), Is.EqualTo("136"));
        File.WriteAllBytes(SavedPath("state.bin"), BitConverter.GetBytes(95));
        info.Clear();
        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(2));
        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
        Assert.That(SavedTick(), Is.EqualTo(95));

        var state = HistoryPath("state.toml");
        IDisposable? hold = null;
        string problem;
        switch (damage)
        {
            case "mode000":
            case "locked":
                hold = Unreadable.Make(state, damage);
                problem = "cannot be read (";
                break;
            case "empty":
                File.WriteAllBytes(state, []);
                problem = "holds no envRestoreHandled value.";
                break;
            case "syntax":
                File.WriteAllText(state, "envRestoreHandled = \"136\nhandledUtc = \"2026-11-14T21:06:10Z\"\n");
                problem = "does not parse.";
                break;
            case "directory":
                File.Delete(state);
                Directory.CreateDirectory(state);
                problem = "is a directory.";
                break;
            default:
                File.WriteAllText(state, "handledUtc = \"2026-11-14T21:06:10Z\"\n");
                problem = "holds no envRestoreHandled value.";
                break;
        }
        info.Clear();
        errors.Clear();

        ServerStartException? stop = null;
        using (hold)
        {
            try { Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(3)); }
            catch (ServerStartException e) { stop = e; }
        }

        Assert.Multiple(() =>
        {
            Assert.That(info, Has.None.StartWith("Rollback: applied"), "the handled value rolled the world back again");
            Assert.That(SavedTick(), Is.EqualTo(95), "Saved/ after the start");
            Assert.That(File.Exists(RequestPath), Is.False, "a request for the handled value");
            Assert.That(Prerestores(), Has.Count.EqualTo(1), "restore points");
            Assert.That(stop?.Message, Does.StartWith("Rollback: MP_RESTORE=136 is set and history/state.toml " + problem));
            Assert.That(stop?.Message, Does.EndWith(
                " The start cannot tell whether the value was already handled, so the server does not start. Remove MP_RESTORE " +
                "to start without applying it, or delete history/state.toml to have the next start handle the value as new."));
            Assert.That(File.Exists(MarkerPath), Is.False, "the marker");
        });

        // The first way on: without MP_RESTORE the start goes on and changes nothing.
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(4));
        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        Assert.That(SavedTick(), Is.EqualTo(95));
    }

    // F-4 of the round 1 final review (HardAProbeR4Named.X1g). H27 said "Remove MP_RESTORE to start without a
    // rollback"; with a restore.request on disk (a start that stopped after step 4 wrote it, or an admin's confirmed
    // rollback) the start without the variable applies that request. The line now says what removing the variable does,
    // and that the request is applied or refused either way.
    [Test]
    public void H27_WithARequestOnDisk_SaysThatTheRequestIsAppliedEitherWay()
    {
        // A value handled earlier, then a record damaged by hand, and the request a stopped start left for 136.
        File.WriteAllText(HistoryPath("state.toml"), "envRestoreHandled = \"1\nhandled");
        WriteEnvRequest(T);

        var stop = Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(2)))!;

        Assert.That(stop.Message, Is.EqualTo(
            "Rollback: MP_RESTORE=136 is set and history/state.toml does not parse. The start cannot tell whether the value " +
            "was already handled, so the server does not start. Remove MP_RESTORE to start without applying it, or delete " +
            "history/state.toml to have the next start handle the value as new. A restore.request exists, and the next start " +
            "applies or refuses it either way."));
        Assert.That(info, Has.None.StartWith("Rollback: applied"));
        Assert.That(File.Exists(RequestPath), Is.True);

        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(3));

        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90, 0 game days 0 hours before the state it replaced."));
    }

    [Test]
    public void ReliabilityMarker_WithValidRequest_RestoresTheTarget()
    {
        File.WriteAllBytes(SavedPath("joinpoint.incomplete"), [1, 2, 3, 4]);
        WriteRequest("id = \"136\"\n");

        Generations.Start(dir.Path);

        Assert.That(errors, Does.Contain("Rollback: Saved/ was unfinished, so it is not kept as a restore point."));
        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90."));
        Assert.That(Prerestores(), Is.Empty);
        Assert.That(File.Exists(SavedPath("joinpoint.incomplete")), Is.False);
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    [TestCase("unreadable")]
    [TestCase("missing")]
    [TestCase("damaged")]
    public void UnfinishableMarker_WithValidRequest_RestoresWithoutARestorePoint(string kind)
    {
        switch (kind)
        {
            case "unreadable":
                File.WriteAllBytes(SavedPath("joinpoint.incomplete"), new byte[10]);
                break;
            case "missing":
                File.WriteAllBytes(SavedPath("joinpoint.incomplete"),
                    GenerationMarker.Encode(MarkerWord.Applying, "000999-20261114T200015Z"));
                break;
            default:
                var u = Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20),
                    files: new Dictionary<string, byte[]> { ["world.dat"] = [9] });
                File.WriteAllBytes(HistoryPath(u + "/world.dat"), [10]);
                File.WriteAllBytes(SavedPath("joinpoint.incomplete"), GenerationMarker.Encode(MarkerWord.Applying, u));
                break;
        }
        WriteRequest("id = \"136\"\n");

        Assert.DoesNotThrow(() => Generations.Start(dir.Path));

        Assert.That(errors, Does.Contain("Rollback: Saved/ was unfinished, so it is not kept as a restore point."));
        Assert.That(info, Does.Contain($"Rollback: applied generation {T}. The world is at tick 90."));
        Assert.That(Prerestores(), Is.Empty);
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    [Test]
    public void CutBin_ComesBackWithARestore()
    {
        File.WriteAllBytes(SavedPath("cut.bin"), new byte[8]);
        WriteRequest("id = \"136\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        var copy = Prerestores().Single();
        Assert.That(copy.Files.Any(f => f.Path == "cut.bin"), Is.True);
        Assert.That(File.Exists(SavedPath("cut.bin")), Is.False);

        // The load consumes cut.bin, so the check stops after the restore step.
        WriteRequest($"id = {copy.Seq}\n");
        var server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Worlds.Now.AddHours(2);
        new StandaloneHistory(server, dir.Path).PrepareForLoad(null);

        Assert.That(File.Exists(SavedPath("cut.bin")), Is.True);
    }

    [Test]
    public void RollbackToThePrerestore_BringsTheFirstStateBack()
    {
        var before = SavedWorld();
        WriteRequest("id = \"136\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        var copy = Prerestores().Single();

        WriteRequest($"id = \"{copy.Id}\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(2));

        AssertSame(before, SavedWorld());
    }

    [Test]
    public void FactionsToml_ComesBackWithTheGeneration()
    {
        File.WriteAllText(SavedPath("factions.toml"), "a = 1\n");
        var t2 = Generations.Write(dir.Path, 141, Worlds.Now.AddMinutes(-20), files: new Dictionary<string, byte[]>
        {
            ["world.dat"] = [7], ["session.dat"] = [], ["world_cmds.dat"] = new byte[4], ["state.bin"] = BitConverter.GetBytes(90),
            ["factions.toml"] = Bytes("a = 2\n"),
        });
        WriteRequest($"id = \"{t2}\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 2\n"));
        var copy = Prerestores().Single();

        WriteRequest($"id = \"{copy.Id}\"\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(2));

        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 1\n"));
    }

    [Test]
    public void HandWrittenRequest_WithBomCrlfAndANumber_IsApplied()
    {
        File.WriteAllBytes(RequestPath, [0xEF, 0xBB, 0xBF, .. Bytes("id = 136\r\n")]);
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        AssertSame(GenerationWorld(T), SavedWorld());

        var otherFiles = TFiles();
        otherFiles["world.dat"] = [9];
        var other = Generations.Write(dir.Path, 150, Worlds.Now.AddMinutes(-5), files: otherFiles);
        WriteRequest($"id = \" {other} \"\r\n");
        Generations.Start(dir.Path, utc: Worlds.Now.AddHours(2));
        AssertSame(GenerationWorld(other), SavedWorld());
    }

    [Test]
    public void MpRestoreValueWithANewline_WritesAReadableStateToml_AndRequest()
    {
        Generations.Start(dir.Path, envRestore: "13\n6");

        Assert.That(errors.Any(l => l.Contains("is no generation id or number")), Is.True);
        Assert.That(HandledValue(), Is.EqualTo("13\n6"));
        errors.Clear();
        info.Clear();

        Generations.Start(dir.Path, envRestore: "13\n6");

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=13?6 was already handled. Remove the variable."));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void RequestRestore_WritesTheFile()
    {
        var run = Generations.Start(dir.Path, utc: Worlds.Now.AddHours(1));
        var target = run.History.Resolve("136")!;
        Assert.That(target.Id, Is.EqualTo(T));
        Assert.That(run.History.Resolve("staged"), Is.Null);

        run.History.RequestRestore(target, "dylan", "command");

        var request = StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _)!;
        Assert.That(request.Id, Is.EqualTo(T));
        Assert.That(request.RequestedBy, Is.EqualTo("dylan"));
        Assert.That(request.RequestedUtc, Is.EqualTo("2026-11-14T21:30:15Z"));
        Assert.That(request.Source, Is.EqualTo("command"));
        Assert.That(run.History.RestoreRequested, Is.True);
        Assert.That(run.History.RequestRestore("999", "dylan"), Is.False);
    }

    // ---- Hardening round 4 ----

    // The values history/state.toml lists as decided (envRestoreDecided), in order; empty when the key is missing.
    private List<string> DecidedValues()
    {
        var root = Toml.ToModel(File.ReadAllText(HistoryPath("state.toml")));
        return root.TryGetValue("envRestoreDecided", out var list) ? ((Tomlyn.Model.TomlArray)list).Cast<string>().ToList() : [];
    }

    private string Write140()
    {
        var files = TFiles();
        files["world.dat"] = [9];
        return Generations.Write(dir.Path, 140, Worlds.Now.AddMinutes(-20), files: files, tick: 95);
    }

    // B1 of the hist-sm prober (HistSmProbeR1Named.B1_ALostValue_FiresAfterAStartWithoutTheVariableRecordsAnotherValue).
    // history/state.toml held one value. A start with MP_RESTORE=136 wrote its request and stopped before it recorded the
    // value. The owner set MP_RESTORE=140, which lost to that request and was recorded (H14: ignored), and the start
    // stopped at the marker's write (H30). As H14 said, the owner removed the variable: that start applied the request
    // for 136 and recorded 136 over 140. Set again, 140 counted as new and rolled the world back, though H14 and the
    // runbook said it never would. The record now holds every value a start decided, so 140 stays handled.
    [Test]
    public void ALostValue_StaysHandled_AfterAStartWithoutTheVariableRecordsAnotherValue()
    {
        Write140();
        // Operation 1 writes the request for 136; 2 would record it.
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failFrom: 2, utc: Worlds.Now.AddHours(1)));
        Assert.That(File.Exists(HistoryPath("state.toml")), Is.False, "nothing recorded");
        var second = Run(envRestore: "140", failName: StandalonePersistence.IncompleteJoinPointMarker);
        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
        Assert.That(second.Stop?.Message, Does.StartWith("Rollback: could not write Saved/joinpoint.incomplete: "));
        var third = Run();
        Assert.That(third.Stop, Is.Null);
        AssertSame(GenerationWorld(T), SavedWorld());
        info.Clear();

        var fourth = Run(envRestore: "140");

        Assert.Multiple(() =>
        {
            Assert.That(fourth.Stop, Is.Null);
            Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            AssertSame(GenerationWorld(T), SavedWorld());
            Assert.That(DecidedValues(), Is.EqualTo(new[] { "140", "136" }));
            Assert.That(HandledValue(), Is.EqualTo("136"), "envRestoreHandled, the newest value, which older builds read");
        });
    }

    // Found by the checker once values could be set again (hardening round 4). A start with MP_RESTORE=136 wrote the
    // request and could not record the value (H30). The owner then set 140, which lost to that request; step 5 applied
    // the request for 136 and, with a variable set, did not record 136, since a record of one value would have replaced
    // 140's. 136 set again was new and rolled back a second time; refused, it would have rolled back after H13 said it
    // was refused. The record holds every value now, so step 5 records the value of a request step 4 wrote whenever the
    // record lacks it.
    [TestCase(false)]
    [TestCase(true)]
    public void MpRestoreRequest_AppliedOrRefusedWhileAnotherValueIsSet_IsRecordedToo(bool refused)
    {
        Write140();
        var before = SavedWorld();
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failName: "state.toml", utc: Worlds.Now.AddHours(1)));
        Assert.That(File.Exists(RequestPath), Is.True, "the request for 136");

        Generations.Start(dir.Path, envRestore: "140", free: refused ? 1 : null, utc: Worlds.Now.AddHours(1));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 is ignored because restore.request exists. Remove the variable."));
        Assert.That(DecidedValues(), Is.EqualTo(new[] { "140", "136" }));
        if (refused) Assert.That(errors, Has.Some.StartWith("Rollback: refused the request for \"136\""));
        else AssertSame(GenerationWorld(T), SavedWorld());
        info.Clear();

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(2));

        Assert.Multiple(() =>
        {
            Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            AssertSame(refused ? before : GenerationWorld(T), SavedWorld());
        });
    }

    // The same record over two values that both rolled back: 136 set again after 140 rolled the world back to 140 was
    // new to a record that held 140 only, and rolled back a second time (I1).
    [Test]
    public void MpRestore_SetAgainAfterAnotherValue_IsStillHandled()
    {
        var g140 = Write140();
        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));
        Generations.Start(dir.Path, envRestore: "140", utc: Worlds.Now.AddHours(2));
        AssertSame(GenerationWorld(g140), SavedWorld());
        info.Clear();

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(3));

        Assert.Multiple(() =>
        {
            Assert.That(info, Does.Contain("Rollback: MP_RESTORE=136 was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            AssertSame(GenerationWorld(g140), SavedWorld());
            Assert.That(DecidedValues(), Is.EqualTo(new[] { "136", "140" }));
        });
    }

    // A record written before hardening round 4 has envRestoreHandled only. Its value stays handled, and the next record
    // keeps it in the list.
    [Test]
    public void StateTomlWithOneValue_KeepsThatValueHandled_AfterTheNextRecord()
    {
        Write140();
        File.WriteAllText(HistoryPath("state.toml"), "envRestoreHandled = \"140\"\nhandledUtc = \"2026-11-14T21:06:10Z\"\n");

        Generations.Start(dir.Path, envRestore: "136", utc: Worlds.Now.AddHours(1));

        Assert.That(DecidedValues(), Is.EqualTo(new[] { "140", "136" }));
        Assert.That(HandledValue(), Is.EqualTo("136"));
        info.Clear();

        Generations.Start(dir.Path, envRestore: "140", utc: Worlds.Now.AddHours(2));

        Assert.That(info, Does.Contain("Rollback: MP_RESTORE=140 was already handled. Remove the variable."));
        AssertSame(GenerationWorld(T), SavedWorld());
    }

    // An envRestoreDecided entry that is no list of strings was damaged or written by hand: with MP_RESTORE set the start
    // cannot tell which values were handled, so it stops with H27 as for any other damage (X1).
    [TestCase("envRestoreDecided = \"136\"\n")]
    [TestCase("envRestoreDecided = [\"136\", 140]\n")]
    public void StateTomlWithADamagedListOfValues_StopsWithH27(string entry)
    {
        File.WriteAllText(HistoryPath("state.toml"), "envRestoreHandled = \"136\"\n" + entry);
        var before = SavedWorld();

        var e = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path, envRestore: "140"))!;

        Assert.That(e.Message, Is.EqualTo(
            "Rollback: MP_RESTORE=140 is set and history/state.toml holds an envRestoreDecided entry that is not a list of " +
            "values. The start cannot tell whether the value was already handled, so the server does not start. Remove " +
            "MP_RESTORE to start without applying it, or delete history/state.toml to have the next start handle the value as new."));
        AssertSame(before, SavedWorld());
    }

    // The marker of a rollback names its restore point, and that generation left history/ before a start finished the
    // rollback (deleted by hand here, or damaged so that the index leaves it out). The start said that the restore point
    // was unknown "because its restore.request was gone when this start finished it", which was not the reason. It now
    // says which generation the marker named and that it is no longer a generation in history/.
    [Test]
    public void RollbackFinishedAtStep3_WhoseRestorePointLeftHistory_SaysSo()
    {
        var firstWrite = FirstApplyOperation() + 3;
        Assert.Throws<ServerStartException>(() =>
            Generations.Start(dir.Path, envRestore: "136", failOnly: firstWrite, utc: Worlds.Now.AddHours(1)));
        var copy = Prerestores().Single();
        Assert.That(GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)).Point, Is.EqualTo(copy.Id));
        Directory.Delete(HistoryPath(copy.Id), true);
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info.Take(2), Is.EqualTo(new[]
            {
                $"Rollback: the restore point of this rollback, generation {copy.Id}, is no longer a generation in history/. " +
                "saves lists the prerestore generations.",
                AppliedUnknown,
            }));
            Assert.That(AppliedRestorePoints(second.History), Is.EqualTo(new[] { "" }), "rollback.applied");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // H33, the second way on: the owner deletes restore.request, and the next start finishes the rollback from the marker
    // once, with the restore point the marker names.
    [Test]
    public void RollbackWhoseRequestCannotBeDeleted_IsFinishedOnce_WhenTheOwnerDeletesTheRequest()
    {
        WriteRequest(StampedRequest);
        var first = Run(failDeleteName: StandaloneHistory.RequestFileName);
        Assert.That(first.Stop?.Message, Does.Match(H33Pattern));
        var copy = Prerestores().Single();
        File.Delete(RequestPath);
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info.Where(l => l.StartsWith("Rollback:")), Is.EqualTo(new[] { H11(copy.Id), Applied }));
            Assert.That(Prerestores().Select(m => m.Id), Is.EqualTo(new[] { copy.Id }), "restore points");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // N1 of the hist-sm prober (HistSmProbeR1Named.F1). Step 4 records a value before step 3 finishes a join point that a
    // stopped start left (the marker "applying <J>", Saved/ partly written). A record that failed then said "Saved/ is
    // unchanged", true for this start while Saved/ was unfinished. The line now also says that the marker still marks
    // Saved/ unfinished; the way on (start again) finishes the join point and applies the rollback once.
    [Test]
    public void MpRestore_WhoseRecordFails_WhileAJoinPointIsUnfinished_SaysTheMarkerStays()
    {
        var j = Write140();
        File.WriteAllBytes(SavedPath("world.dat"), [9]);
        File.WriteAllBytes(MarkerPath, GenerationMarker.Encode(MarkerWord.Applying, j));

        var first = Run(envRestore: "136", failName: "state.toml");

        Assert.Multiple(() =>
        {
            Assert.That(first.Stop?.Message, Is.EqualTo(
                "Rollback: could not write history/state.toml: IOException: injected failure at operation 2. Saved/ is " +
                "unchanged, and Saved/joinpoint.incomplete still marks it unfinished. Fix the error, then start again to " +
                "apply the rollback to generation 136, or delete restore.request and remove MP_RESTORE to start without it."));
            Assert.That(GenerationMarker.Decode(File.ReadAllBytes(MarkerPath)).Id, Is.EqualTo(j));
        });
        info.Clear();
        errors.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(errors, Does.Contain($"History: Saved/ was being rewritten when the server stopped. Finished it from generation {j}."));
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // ---- Hardening round 5 ----

    // X1 of the hard4 prober (Hard4ProbeR1Named.X1). A start with MP_RESTORE set to the full id wrote its request and
    // could not record the value (H30). The owner set MP_RESTORE to the number of the same generation: the start took the
    // full id's request for the number's own (the clause for a request from a build before the design pass hist-sm),
    // applied it with no H14 and recorded the number only. Play went on, and the full id set again was new to the record
    // and rolled the world back a second time. The forms of one generation are one value now: the record of the number
    // holds the full id.
    [TestCase("136")]
    [TestCase("0136")]
    public void MpRestore_TheFullIdAgain_AfterTheNumberAppliedItsRequest_IsAlreadyHandled(string number)
    {
        var first = Run(envRestore: T, failName: "state.toml");
        Assert.That(first.Stop?.Message, Does.StartWith("Rollback: could not write history/state.toml: "));
        Assert.That(File.Exists(RequestPath), Is.True, "the request for the full id");
        var second = Run(envRestore: number);
        Assert.That(second.Stop, Is.Null);
        Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines after start 2");
        AssertSame(GenerationWorld(T), SavedWorld());
        File.WriteAllBytes(SavedPath("state.bin"), BitConverter.GetBytes(95));
        Run();
        info.Clear();

        var fourth = Run(envRestore: T);

        Assert.Multiple(() =>
        {
            Assert.That(fourth.Stop, Is.Null);
            Assert.That(info, Does.Contain($"Rollback: MP_RESTORE={T} was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            Assert.That(SavedTick(), Is.EqualTo(95), "Saved/ after play");
            Assert.That(File.Exists(RequestPath), Is.False, "a request for the full id");
        });
    }

    // X3 of the hard4 prober. The same first start; the owner set the number, and that start refused the full id's
    // request (no room for the restore point) and recorded the number only. The full id set again was new to the record
    // and rolled back, though H13 had called its request refused.
    [Test]
    public void MpRestore_TheFullIdAgain_AfterTheNumberRefusedItsRequest_IsAlreadyHandled()
    {
        var before = SavedWorld();
        var first = Run(envRestore: T, failName: "state.toml");
        Assert.That(first.Stop?.Message, Does.StartWith("Rollback: could not write history/state.toml: "));
        var second = Run(envRestore: "136", free: 1);
        Assert.That(second.Stop, Is.Null);
        Assert.That(errors, Has.Some.StartWith($"Rollback: refused the request for \"{T}\": the current state cannot be kept"));
        info.Clear();
        errors.Clear();

        var third = Run(envRestore: T);

        Assert.Multiple(() =>
        {
            Assert.That(third.Stop, Is.Null);
            Assert.That(info, Does.Contain($"Rollback: MP_RESTORE={T} was already handled. Remove the variable."));
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            AssertSame(before, SavedWorld());
        });
    }

    // A join point that a stopped start left: the marker "applying <J>" and Saved/ partly written.
    private string UnfinishedJoinPoint()
    {
        var j = Write140();
        File.WriteAllBytes(SavedPath("world.dat"), [9]);
        File.WriteAllBytes(MarkerPath, GenerationMarker.Encode(MarkerWord.Applying, j));
        return j;
    }

    private static string H6(string j) => $"History: Saved/ was being rewritten when the server stopped. Finished it from generation {j}.";

    // I6 of the hard4 prober (Hard4ProbeR1Named.T1b) and limit 10b of the hist-sm findings. Step 3 finished a join
    // point that a stopped start left (H6: Saved/ rewritten from J), and restore step 3 then could not write the marker
    // of the rollback that MP_RESTORE asked for. H30 said "Saved/ is unchanged", though this start had rewritten Saved/.
    // It now says that Saved/ is unchanged since this start finished it from J, the generation the H6 line before it
    // names. Starting again applies the rollback once.
    [Test]
    public void Apply_WhoseMarkerCannotBeWritten_AfterStep3FinishedAJoinPoint_SaysSavedIsUnchangedSinceThen()
    {
        var j = UnfinishedJoinPoint();

        // From the deletion of the join point's marker on (step 3 finished it), every operation on the marker fails.
        var first = Run(envRestore: "136", arm: h => h.Files.Completed = (_, what, path) =>
        {
            if (what == "delete" && Path.GetFileName(path) == StandalonePersistence.IncompleteJoinPointMarker)
                h.Files.FailName = StandalonePersistence.IncompleteJoinPointMarker;
        });

        Assert.Multiple(() =>
        {
            Assert.That(errors, Does.Contain(H6(j)));
            Assert.That(first.Stop?.Message, Does.Match(
                @"^Rollback: could not write Saved/joinpoint\.incomplete: IOException: injected failure at operation \d+\. " +
                $@"Saved/ is unchanged since this start finished it from generation {j}(, and generation \S+ \(prerestore, " +
                @"tick \d+\) holds a copy of it)?\. Fix the error, then start again to apply the rollback to generation 136, " +
                @"or delete restore\.request and remove MP_RESTORE to start without it\.$"));
            Assert.That(File.Exists(MarkerPath), Is.False, "the marker");
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
            AssertSame(GenerationWorld(j), SavedWorld());
        });
        info.Clear();

        var second = Run(envRestore: "136");

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // The same at restore step 1 (the T2 class of the hard4 prober): the request step 4 wrote for 136, whose record
    // failed, waits, and the owner removed the variable. Step 3 finished the join point, and the record of 136 then
    // failed. Starting again applies the rollback once.
    [Test]
    public void MpRestoreRequest_WhoseRecordFails_AfterStep3FinishedAJoinPoint_SaysSavedIsUnchangedSinceThen()
    {
        var j = UnfinishedJoinPoint();
        WriteEnvRequest("136");

        var first = Run(failName: "state.toml");

        Assert.Multiple(() =>
        {
            Assert.That(errors, Does.Contain(H6(j)));
            Assert.That(first.Stop?.Message, Does.Match(
                @"^Rollback: could not write history/state\.toml: IOException: injected failure at operation \d+\. " +
                $@"Saved/ is unchanged since this start finished it from generation {j}\. Fix the error, then start again " +
                @"to apply the rollback to generation 136, or delete restore\.request to start without it\.$"));
            Assert.That(File.Exists(RequestPath), Is.True, "the request");
            AssertSame(GenerationWorld(j), SavedWorld());
        });
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(AppliedLines(), Is.EqualTo(1), "applied lines");
            Assert.That(DecidedValues(), Is.EqualTo(new[] { "136" }));
            AssertSame(GenerationWorld(T), SavedWorld());
        });
    }

    // The same for H13's stop: a request that is refused after step 3 finished a join point, and that can be neither
    // renamed nor deleted. Deleting the request, as the line says, leads to a start that runs on J.
    [Test]
    public void RefusedRequest_ThatCanBeNeitherRenamedNorDeleted_AfterStep3FinishedAJoinPoint_SaysSavedIsUnchangedSinceThen()
    {
        var j = UnfinishedJoinPoint();
        WriteRequest("id = \"999\"\nrequestedUtc = \"2026-11-14T21:05:44Z\"\nsource = \"command\"\n");

        var first = Run(failName: StandaloneHistory.BadRequestFileName, failDeleteName: StandaloneHistory.RequestFileName);

        Assert.Multiple(() =>
        {
            Assert.That(errors, Does.Contain(H6(j)));
            Assert.That(first.Stop?.Message, Does.StartWith(
                $"Rollback: refused the request for \"999\": generation 999 does not exist. Saved/ is unchanged since this " +
                $"start finished it from generation {j}. The request could not be renamed to restore.request.bad ("));
            AssertSame(GenerationWorld(j), SavedWorld());
        });
        File.Delete(RequestPath);
        info.Clear();

        var second = Run();

        Assert.Multiple(() =>
        {
            Assert.That(second.Stop, Is.Null);
            Assert.That(info, Has.None.StartWith("Rollback: applied"));
            AssertSame(GenerationWorld(j), SavedWorld());
        });
    }
}
