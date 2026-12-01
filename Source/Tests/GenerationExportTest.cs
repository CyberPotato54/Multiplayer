using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class GenerationExportTest
{
    private const long MiB = HistoryLimits.MiB;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private List<string> errors = null!;
    private PrivateRecordingChatSource console = null!;
    private ServerPlayer dylan = null!;
    private readonly byte[] secret = Enumerable.Range(1, 32).Select(i => (byte)(i * 7 + 3)).ToArray();

    private sealed class NamedConsole : RecordingChatSource, INamedChatSource
    {
        public string SourceName => "control";
    }

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = new TempDataDir();
        Build(null);
    }

    private void Build(long? free)
    {
        server = Worlds.WithHistory(dir.Path, free);
        history = server.history!;
        server.running = true;
        server.exporter = new GenerationExporter();
        console = new PrivateRecordingChatSource();
        dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string ExportsDir => Path.Combine(dir.Path, "exports");

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private static Dictionary<string, byte[]> ThreeFiles() => new()
    {
        ["world.dat"] = [1, 2, 3, 4],
        ["session.dat"] = [5, 6],
        ["maps/map-0.dat"] = [7, 8, 9],
    };

    private string WriteGeneration(int seq, string label = "", IReadOnlyDictionary<string, byte[]>? files = null)
    {
        var id = Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), files: files ?? ThreeFiles(), label: label);
        history.LoadIndex();
        return id;
    }

    private void WriteLiveFiles(bool modPin = true)
    {
        File.WriteAllText(Path.Combine(dir.Path, "settings.toml"), "[history]\nenabled = true\n");
        File.WriteAllText(Path.Combine(dir.Path, "players.toml"), "VERIFIER-MARKER-9137\n");
        File.WriteAllText(Path.Combine(dir.Path, "mailbox.toml"), "# mail\n");
        File.WriteAllBytes(Path.Combine(dir.Path, "server-secret.bin"), secret);
        File.WriteAllText(Path.Combine(dir.Path, "modlist-planned.xml"), "<ModsConfigData/>");
        File.WriteAllText(Path.Combine(dir.Path, "modlist-planned.xml.tmp"), "leftover");
        if (modPin)
        {
            File.WriteAllBytes(Path.Combine(dir.Path, "modpin.bin"), [9, 9, 9]);
            File.WriteAllText(Path.Combine(dir.Path, "modpin.build"), "abc1234");
        }
    }

    // PrepareExport, a real GenerationExporter.Start, the wait for its outcome, ReleaseExportHold.
    private ExportOutcome ExportNow(GenerationInfo target)
    {
        var refusal = history.PrepareExport(target, out var plan);
        Assert.That(refusal, Is.Null);
        using var done = new ManualResetEventSlim();
        ExportOutcome? outcome = null;
        server.exporter!.Start(plan!, o =>
        {
            outcome = o;
            done.Set();
        });
        Assert.That(done.Wait(TimeSpan.FromSeconds(10)), Is.True, "the export thread did not finish");
        history.ReleaseExportHold(target.Id);
        return outcome!;
    }

    private static Dictionary<string, byte[]> ReadArchive(string path, out List<TarEntry> entries)
    {
        var result = new Dictionary<string, byte[]>();
        entries = [];
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new TarReader(gzip);
        while (reader.GetNextEntry() is { } entry)
        {
            var ms = new MemoryStream();
            entry.DataStream?.CopyTo(ms);
            result[entry.Name] = ms.ToArray();
            entries.Add(entry);
        }
        return result;
    }

    // Drains the server queue until the completion line of the export reaches the console.
    private void DrainUntilDone(PrivateRecordingChatSource source)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until)
        {
            server.queue.RunQueue(ServerLog.Error);
            if (source.Messages.Any(m => m.StartsWith("Export of generation") && !m.Contains("started"))) return;
            Thread.Sleep(10);
        }
        Assert.Fail("the export did not complete");
    }

    // ---- names and rules ----

    [Test]
    public void Names_ArchiveNameIsFromTheIdOnly()
    {
        var id = GenerationId.Format(7, Worlds.Now);
        Assert.That(GenerationExport.ArchiveName(id), Is.EqualTo(id + ".tar.gz"));
        foreach (var bad in new[] { "../x", "a/b", "", "12", "a\\b", id + "/..", "/etc/passwd" })
            Assert.Throws<ArgumentException>(() => GenerationExport.ArchiveName(bad), bad);
    }

    [Test]
    public void Names_IsArchiveName_MatchesOnlyOurFiles()
    {
        var id = GenerationId.Format(7, Worlds.Now);
        Assert.That(GenerationExport.IsArchiveName(id + ".tar.gz"), Is.True);
        foreach (var other in new[] { "last.json", "x.tar.gz", id + ".tar.gz.tmp", id + ".zip", "../" + id + ".tar.gz" })
            Assert.That(GenerationExport.IsArchiveName(other), Is.False, other);
    }

    private static string ArchiveOf(int seq) => GenerationId.Format(seq, Worlds.Now.AddMinutes(seq)) + ".tar.gz";

    [Test]
    public void ToDelete_KeepsTheJustWrittenAndTheNewestOthers_AndLeavesForeignNamesAlone()
    {
        var names = Enumerable.Range(1, 6).Select(ArchiveOf).ToList();
        var written = names[5];
        var list = names.Select((n, i) => (n, Worlds.Now.AddMinutes(i))).ToList();
        list.Add(("notes.txt", Worlds.Now.AddDays(-9)));
        list.Add(("last.json", Worlds.Now.AddDays(-9)));
        Assert.That(GenerationExport.ToDelete(list, written, 3), Is.EqualTo(new[] { names[2], names[1], names[0] }));
        Assert.That(GenerationExport.ToDelete(list.Take(3).ToList(), names[2], 3), Is.Empty);
        Assert.That(GenerationExport.ToDelete(list.Take(2).ToList(), names[1], 3), Is.Empty);
    }

    [Test]
    public void ToDelete_NeverListsTheJustWritten_EvenWhenItIsTheOldestByTimeAndName()
    {
        var old = ArchiveOf(5);
        var others = new[] { 8, 9, 10 }.Select(i => (ArchiveOf(i), Worlds.Now.AddMinutes(i))).ToList();
        var all = others.Append((old, Worlds.Now.AddMinutes(1))).ToList();
        Assert.That(GenerationExport.ToDelete(all, old, 3), Is.EqualTo(new[] { ArchiveOf(8) }));
    }

    [Test]
    public void FailureReason_UsesFixedWordsAndTheTypeNever_TheMessage()
    {
        Assert.That(GenerationExport.FailureReason(new FileNotFoundException("/data/secret/x")), Is.EqualTo("a file of the export vanished"));
        Assert.That(GenerationExport.FailureReason(new DirectoryNotFoundException("/data/x")), Is.EqualTo("a file of the export vanished"));
        // The disk-full codes depend on the platform; FailureReason_SaysDiskFullOnlyForTheCodeOfTheRunningPlatform and
        // IsDiskFull_UsesTheCodesOfTheOwnPlatformOnly cover them.
        Assert.That(GenerationExport.FailureReason(new IOException("/data/path broke", 5)), Is.EqualTo("could not write the export (IOException)"));
        Assert.That(GenerationExport.FailureReason(new InvalidOperationException("/data/p")), Is.EqualTo("could not write the export (InvalidOperationException)"));
        Assert.That(GenerationExport.FailureReason(new UnauthorizedAccessException("/data/p")), Is.EqualTo("the folder cannot be written"));
    }

    [Test]
    public void Room_RefusesUnderTheFloor_AndAcceptsAtIt()
    {
        var floor = 512 * MiB;
        Assert.That(GenerationExport.RoomProblem(floor + 10 * MiB, 10 * MiB, 512), Is.Null);
        Assert.That(GenerationExport.RoomProblem(floor + 10 * MiB - 1, 10 * MiB, 512),
            Is.EqualTo("Not enough free space for the export: 522 MiB free, it needs up to 10 MiB and the floor is 512 MiB."));
        Assert.That(GenerationExport.RoomProblem(null, long.MaxValue, 512), Is.Null);
    }

    // ---- the archive ----

    [Test]
    public void Export_WritesTheArchive_WithTheGenerationAndTheLiveFiles()
    {
        var id = WriteGeneration(1);
        WriteLiveFiles();

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        var archive = Path.Combine(ExportsDir, id + ".tar.gz");
        Assert.That(File.Exists(archive), Is.True);
        Assert.That(new FileInfo(archive).Length, Is.EqualTo(outcome.ArchiveBytes));

        var content = ReadArchive(archive, out var entries);
        Assert.That(content.Keys, Is.EquivalentTo(new[]
        {
            id + "/generation.toml", id + "/world.dat", id + "/session.dat", id + "/maps/map-0.dat",
            "data/settings.toml", "data/players.toml", "data/mailbox.toml", "data/modpin.bin", "data/modpin.build",
            "data/server-secret.bin", "data/modlist-planned.xml",
        }));
        Assert.That(content[id + "/world.dat"], Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        Assert.That(content[id + "/session.dat"], Is.EqualTo(new byte[] { 5, 6 }));
        Assert.That(content[id + "/maps/map-0.dat"], Is.EqualTo(new byte[] { 7, 8, 9 }));
        Assert.That(content["data/server-secret.bin"], Is.EqualTo(secret));
        Assert.That(content["data/modpin.bin"], Is.EqualTo(new byte[] { 9, 9, 9 }));
        Assert.That(content[id + "/generation.toml"],
            Is.EqualTo(File.ReadAllBytes(Path.Combine(dir.Path, "history", id, "generation.toml"))));
        Assert.That(Encoding.UTF8.GetString(content["data/players.toml"]), Is.EqualTo("VERIFIER-MARKER-9137\n"));
        Assert.That(entries.Select(e => ((PosixTarEntry)e).UserName ?? ""), Has.All.EqualTo(""));
        Assert.That(entries.Select(e => e.Mode), Has.All.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void Export_FileMode_Is600_AndTheFolderIs700()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        var id = WriteGeneration(1);
        WriteLiveFiles();

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        Assert.That(File.GetUnixFileMode(Path.Combine(ExportsDir, id + ".tar.gz")),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        Assert.That(File.GetUnixFileMode(Path.Combine(ExportsDir, "last.json")),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        Assert.That(File.GetUnixFileMode(ExportsDir),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
    }

    [Test]
    public void Export_AFolderMadeWiderByHand_IsTightened()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        Directory.CreateDirectory(ExportsDir);
        File.SetUnixFileMode(ExportsDir, (UnixFileMode)0b111_111_111);
        WriteGeneration(1);

        Assert.That(ExportNow(history.List()[0]).Ok, Is.True);

        Assert.That(File.GetUnixFileMode(ExportsDir),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
    }

    [Test]
    public void Export_NeverContainsAnythingOutsideTheLayout()
    {
        var longest = new Dictionary<string, byte[]>
        {
            ["world.dat"] = [1],
            ["aaaa/bbbb/cccc/dddd.dat"] = [2],
        };
        var id = WriteGeneration(1, files: longest);
        WriteLiveFiles();

        Assert.That(ExportNow(history.List()[0]).Ok, Is.True);

        var content = ReadArchive(Path.Combine(ExportsDir, id + ".tar.gz"), out _);
        foreach (var name in content.Keys)
        {
            Assert.That(name, Does.Not.StartWith("/"), name);
            Assert.That(name, Does.Not.Contain(".."), name);
            Assert.That(name, Does.Not.Contain("\\"), name);
            Assert.That(name.StartsWith(id + "/") || name.StartsWith("data/"), Is.True, name);
        }
        Assert.That(content.Keys, Does.Contain(id + "/aaaa/bbbb/cccc/dddd.dat"));
    }

    [Test]
    public void Export_WithACorruptedGenerationFile_FailsAndLeavesNoArchive()
    {
        var id = WriteGeneration(1);
        File.WriteAllBytes(Path.Combine(dir.Path, "history", id, "world.dat"), [1, 2, 3, 99]);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.False);
        Assert.That(outcome.Reason, Is.EqualTo("world.dat has another SHA-256"));
        Assert.That(Directory.GetFiles(ExportsDir).Select(Path.GetFileName), Is.EqualTo(new[] { "last.json" }));
        Assert.That(File.ReadAllText(Path.Combine(ExportsDir, "last.json")), Does.Contain("\"result\":\"fail\"").And.Contain("\"bytes\":0"));
    }

    [Test]
    public void Export_AMissingLiveFile_IsSimplyLeftOut()
    {
        var id = WriteGeneration(1);
        WriteLiveFiles(modPin: false);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        var content = ReadArchive(Path.Combine(ExportsDir, id + ".tar.gz"), out _);
        Assert.That(content.Keys, Does.Not.Contain("data/modpin.bin"));
        Assert.That(content.Keys, Does.Not.Contain("data/modpin.build"));
        Assert.That(content.Keys, Does.Contain("data/settings.toml"));
    }

    [Test]
    public void Export_KeepsTheThreeNewest()
    {
        File.WriteAllText(Path.Combine(dir.Path, "settings.toml"), "x");
        Directory.CreateDirectory(ExportsDir);
        File.WriteAllText(Path.Combine(ExportsDir, "keep.txt"), "mine");
        var ids = Enumerable.Range(1, 4).Select(i => WriteGeneration(i)).ToList();

        foreach (var seq in new[] { 1, 2, 3, 4 })
            Assert.That(ExportNow(history.List().Single(g => g.Seq == seq)).Ok, Is.True);

        var archives = Directory.GetFiles(ExportsDir, "*.tar.gz").Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.That(archives, Is.EqualTo(new[] { ids[1] + ".tar.gz", ids[2] + ".tar.gz", ids[3] + ".tar.gz" }));
        Assert.That(File.ReadAllText(Path.Combine(ExportsDir, "keep.txt")), Is.EqualTo("mine"));
    }

    [Test]
    public void Export_LastJson_HasTheShapeThatRwmpCheckReads()
    {
        var id = WriteGeneration(1);
        var outcome = ExportNow(history.List()[0]);

        var text = File.ReadAllText(Path.Combine(ExportsDir, "last.json"));
        Assert.That(Regex.IsMatch(text, "\"result\"[ \t]*:[ \t]*\"ok\""), Is.True);
        Assert.That(Regex.Match(text, "\"time\"[ \t]*:[ \t]*([0-9]+)").Groups[1].Value, Has.Length.GreaterThan(5));
        Assert.That(Regex.Match(text, "\"id\":\"([^\"]+)\"").Groups[1].Value, Is.EqualTo(id));
        Assert.That(Regex.Match(text, "\"tick\":([0-9]+)").Groups[1].Value, Is.EqualTo("100"));
        Assert.That(long.Parse(Regex.Match(text, "\"bytes\":([0-9]+)").Groups[1].Value),
            Is.EqualTo(new FileInfo(Path.Combine(ExportsDir, id + ".tar.gz")).Length).And.EqualTo(outcome.ArchiveBytes));
    }

    [Test]
    public void Export_HoldsTheGeneration_AgainstAPrune()
    {
        HistoryTestSettings.Change(server, h => h with { History = h.History with { KeepRecent = 2, KeepHourly = 0, KeepDaily = 0 } });
        for (var seq = 1; seq <= 3; seq++) WriteGeneration(seq);
        var target = history.List().Single(g => g.Seq == 1);

        Assert.That(history.PrepareExport(target, out var plan), Is.Null);
        Assert.That(plan, Is.Not.Null);

        server.gameTimer = 500;
        Worlds.JoinPoint(server, dylan, [50, 21, 22], (0, [30]));
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 4, 3, 1 }));

        history.ReleaseExportHold(target.Id);
        Worlds.JoinPoint(server, dylan, [51, 21, 22], (0, [30]));
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 5, 4 }));
    }

    [Test]
    public void Export_HoldsTheGeneration_AgainstAPruneThatTheBudgetForces()
    {
        // Only the recent tier, so every generation is a candidate that room can free, the oldest first. The volume has
        // 10 MiB free and a write needs 16 MiB more than twice its size, so the first deletion makes the room.
        HistoryTestSettings.Change(server, h => h with
        {
            History = h.History with { MinFreeMiB = 0, KeepHourly = 0, KeepDaily = 0 },
        });
        for (var seq = 1; seq <= 3; seq++)
            Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), declaredBytes: 45 * MiB);
        history.LoadIndex();
        var target = history.List().Single(g => g.Seq == 1);
        Assert.That(history.PrepareExport(target, out _), Is.Null);
        history.FreeBytes = _ => 10 * MiB;

        server.gameTimer = 500;
        Worlds.JoinPoint(server, dylan, [50, 21, 22], (0, [30]));

        // Without the hold the oldest generation is the first one the budget frees; with it the next one goes.
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 4, 3, 1 }));
    }

    private void SetArchive(int seq, int minutes)
    {
        Directory.CreateDirectory(ExportsDir);
        var path = Path.Combine(ExportsDir, ArchiveOf(seq));
        File.WriteAllText(path, "old");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-minutes));
    }

    [Test]
    public void Export_AnOlderGeneration_WithThreeNewerArchives_KeepsTheNewOne_AndDropsTheOldestOther()
    {
        SetArchive(8, 30);
        SetArchive(9, 20);
        SetArchive(10, 10);
        for (var seq = 1; seq <= 5; seq++) WriteGeneration(seq);
        var five = history.List().Single(g => g.Seq == 5).Id + ".tar.gz";

        var outcome = ExportNow(history.List().Single(g => g.Seq == 5));

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        var names = Directory.GetFiles(ExportsDir, "*.tar.gz").Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.That(names, Is.EqualTo(new[] { five, ArchiveOf(9), ArchiveOf(10) }.OrderBy(n => n)));
        Assert.That(File.Exists(Path.Combine(ExportsDir, ArchiveOf(8))), Is.False);
    }

    [Test]
    public void Export_DeletesAStaleTemp_OfItsOwnName_AndLeavesOtherTempsAlone()
    {
        var id = WriteGeneration(1);
        Directory.CreateDirectory(ExportsDir);
        File.WriteAllText(Path.Combine(ExportsDir, ArchiveOf(7) + ".tmp"), "stale");
        File.WriteAllText(Path.Combine(ExportsDir, "mine.tmp"), "keep");

        Assert.That(ExportNow(history.List()[0]).Ok, Is.True);

        Assert.That(File.Exists(Path.Combine(ExportsDir, ArchiveOf(7) + ".tmp")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(ExportsDir, "mine.tmp")), Is.EqualTo("keep"));
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz")), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz.tmp")), Is.False);
    }

    [Test]
    public void Export_WhenTheTrimFails_StillSucceeds_AndSaysSo()
    {
        server.exporter = new GenerationExporter
        {
            ListFiles = (d, pattern) => pattern == "*.tar.gz" ? throw new DirectoryNotFoundException(d) : Directory.GetFiles(d, pattern),
        };
        var id = WriteGeneration(1);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        Assert.That(outcome.Note, Is.EqualTo("old archives could not be trimmed"));
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz")), Is.True);
        var last = File.ReadAllText(Path.Combine(ExportsDir, "last.json"));
        Assert.That(last, Does.Contain("\"result\":\"ok\"").And.Contain("\"note\":\"old archives could not be trimmed\""));
        Assert.That(last, Does.Not.Contain(dir.Path));
    }

    [Test]
    public void Export_WhenTheListingThrowsSomethingElse_ReportsAFailedOutcome_AndTheThreadSurvives()
    {
        server.exporter = new GenerationExporter
        {
            ListFiles = (_, _) => throw new InvalidOperationException(dir.Path + "/secret"),
        };
        WriteGeneration(1);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.False);
        Assert.That(outcome.Reason, Is.EqualTo("could not write the export (InvalidOperationException)"));
        Assert.That(outcome.Reason, Does.Not.Contain(dir.Path));
    }

    [Test]
    public void Export_WhenTheCallbackThrows_TheThreadDoesNotCrashTheProcess()
    {
        WriteGeneration(1);
        var target = history.List()[0];
        Assert.That(history.PrepareExport(target, out var plan), Is.Null);
        using var called = new ManualResetEventSlim();
        server.exporter!.Start(plan!, _ =>
        {
            called.Set();
            throw new InvalidOperationException("boom");
        });
        Assert.That(called.Wait(TimeSpan.FromSeconds(10)), Is.True);
        Thread.Sleep(300);   // an unhandled exception on the export thread would have ended the test host by now
        history.ReleaseExportHold(target.Id);
        Assert.That(ExportNow(history.List()[0]).Ok, Is.True);
    }

    [Test]
    public void Export_ALiveFileOverTheCap_IsNamedInTheOutcome_TheLog_AndLastJson()
    {
        var id = WriteGeneration(1);
        WriteLiveFiles();
        File.WriteAllBytes(Path.Combine(dir.Path, "players.toml"), new byte[HistoryLimits.MaxExportLiveFileBytes + 1]);

        Run(console, "saves export");
        DrainUntilDone(console);

        Assert.That(console.Messages[1], Does.Contain("Note: left out (over 1 MiB): players.toml."));
        Assert.That(info.Any(l => l.StartsWith("History: exported generation") && l.Contains("players.toml")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(ExportsDir, "last.json")),
            Does.Contain("\"result\":\"ok\"").And.Contain("players.toml"));
        var content = ReadArchive(Path.Combine(ExportsDir, id + ".tar.gz"), out _);
        Assert.That(content.Keys, Does.Not.Contain("data/players.toml"));
        Assert.That(content.Keys, Does.Contain("data/settings.toml"));
    }

    // ---- the command ----

    [TestCase("saves export")]
    [TestCase("saves export latest")]
    [TestCase("saves export 1")]
    [TestCase("saves export raid")]
    public void Command_Export_LatestAndNumberAndLabel(string line)
    {
        WriteGeneration(1, label: "raid");
        WriteLiveFiles();
        var id = history.List()[0].Id;

        Run(console, line);

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages[0],
            Is.EqualTo($"Export of generation 1 started. It is written to exports/{id}.tar.gz in the data folder."));
        DrainUntilDone(console);
        Assert.That(console.Messages[1], Does.StartWith($"Export of generation 1 written: exports/{id}.tar.gz ("));
        Assert.That(console.Messages[1], Does.EndWith(" MiB)."));
        Assert.That(info.Any(l => l.StartsWith($"History: exported generation {id} (")), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz")), Is.True);
    }

    [Test]
    public void Command_Export_FromANamedControlChannel_IsAllowed()
    {
        WriteGeneration(1);
        var control = new NamedConsole();
        Run(control, "saves export");
        Assert.That(control.Messages[0], Does.StartWith("Export of generation 1 started."));
        var until = DateTime.UtcNow.AddSeconds(10);
        while (control.Messages.Count < 2 && DateTime.UtcNow < until)
        {
            server.queue.RunQueue(ServerLog.Error);
            Thread.Sleep(10);
        }
        Assert.That(control.Messages[1], Does.StartWith("Export of generation 1 written: "));
    }

    [Test]
    public void Command_Export_AFailedExport_SaysSoWithTheReason_AndReleasesTheHold()
    {
        var id = WriteGeneration(1);
        File.WriteAllBytes(Path.Combine(dir.Path, "history", id, "world.dat"), [1, 2, 3, 99]);

        Run(console, "saves export");
        DrainUntilDone(console);

        Assert.That(console.Messages[1], Is.EqualTo("Export of generation 1 failed: world.dat has another SHA-256."));
        Assert.That(errors, Does.Contain($"History: the export of generation {id} failed: world.dat has another SHA-256."));
        Run(console, "saves export");
        Assert.That(console.Failures, Is.Empty, "the hold was released, so a second export starts");
        DrainUntilDone(console);
    }

    [Test]
    public void Command_Export_Refusals()
    {
        WriteGeneration(1);
        var dylanChat = Chat(dylan).Count;
        Run(dylan, "saves export");
        Assert.That(Chat(dylan).Skip(dylanChat).Any(m => m.Contains("saves export runs from the console or the control channel.")),
            Is.True);
        Assert.That(Directory.Exists(ExportsDir), Is.False);

        foreach (var bad in new[] { "../x", "a/b", "/etc/passwd", "C:\\x" })
            Run(console, "saves export " + bad);
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "No generation \"../x\". Use saves to list them.",
            "No generation \"a/b\". Use saves to list them.",
            "No generation \"/etc/passwd\". Use saves to list them.",
            "No generation \"C:\\x\". Use saves to list them.",
        }));
        Assert.That(Directory.Exists(ExportsDir), Is.False);

        console.Failures.Clear();
        Run(console, "saves export 99");
        Run(console, "saves export 1 2");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "No generation \"99\". Use saves to list them.",
            "Usage: saves [page] | saves export [n|latest|label]",
        }));
    }

    [Test]
    public void Command_Export_WhileOneRuns_IsRefused()
    {
        WriteGeneration(1);
        Assert.That(history.PrepareExport(history.List()[0], out _), Is.Null);

        Run(console, "saves export");

        Assert.That(console.Failures, Is.EqualTo(new[] { "An export is already running." }));
        Assert.That(Directory.Exists(ExportsDir), Is.False);
    }

    [Test]
    public void Command_Export_WithoutAGeneration_OrWithoutAnExporter_IsRefused()
    {
        Run(console, "saves export");
        Assert.That(console.Failures, Is.EqualTo(new[] { "There is no generation to export." }));

        WriteGeneration(1);
        server.exporter = null;
        console.Failures.Clear();
        Run(console, "saves export");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Exports are not available on this server." }));
    }

    [Test]
    public void Command_Export_WithoutRoom_SaysSoWithTheNumbers()
    {
        dir.Dispose();
        dir = new TempDataDir();
        Build(100 * MiB);
        WriteGeneration(1);

        Run(console, "saves export");

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Not enough free space for the export: 100 MiB free, it needs up to 1 MiB and the floor is 512 MiB.",
        }));
        Assert.That(Directory.Exists(ExportsDir), Is.False);
        // The refusal took no hold: with room, the next export starts.
        history.FreeBytes = _ => 10_000 * MiB;
        Run(console, "saves export");
        Assert.That(console.Failures, Has.Count.EqualTo(1));
        DrainUntilDone(console);
    }

    [Test]
    public void Command_Export_NeverPrintsAnythingSecret()
    {
        WriteGeneration(1);
        WriteLiveFiles();

        Run(console, "saves export");
        DrainUntilDone(console);

        var everything = string.Join("\n", console.Messages.Concat(info).Concat(errors).Concat(Chat(dylan)));
        Assert.That(everything, Does.Not.Contain(dir.Path));
        Assert.That(everything, Does.Not.Contain("VERIFIER-MARKER-9137"));
        Assert.That(everything, Does.Not.Contain(Convert.ToHexString(secret)).IgnoreCase);
        Assert.That(everything, Does.Not.Contain(Convert.ToBase64String(secret)));
        Assert.That(everything, Does.Not.Contain("server-secret"));
    }

    [Test]
    public void Command_Saves_UsageStillWorks()
    {
        WriteGeneration(1);
        Run(console, "saves");
        Run(console, "saves 1");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages[0], Does.StartWith("Saves: 1 generations"));

        Run(console, "saves x");
        Run(console, "saves export 1 2");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Usage: saves [page] | saves export [n|latest|label]",
            "Usage: saves [page] | saves export [n|latest|label]",
        }));
    }

    [TestCase(GenerationExport.ExportPlatform.Linux, 28, true)]
    [TestCase(GenerationExport.ExportPlatform.Linux, 39, false)]     // ENOTEMPTY
    [TestCase(GenerationExport.ExportPlatform.Linux, 112, false)]    // EHOSTDOWN
    [TestCase(GenerationExport.ExportPlatform.Linux, unchecked((int)0x80070070), false)]
    [TestCase(GenerationExport.ExportPlatform.Windows, unchecked((int)0x80070070), true)]
    [TestCase(GenerationExport.ExportPlatform.Windows, unchecked((int)0x80070027), true)]
    [TestCase(GenerationExport.ExportPlatform.Windows, 112, true)]
    [TestCase(GenerationExport.ExportPlatform.Windows, 39, true)]
    [TestCase(GenerationExport.ExportPlatform.Windows, 28, false)]
    [TestCase(GenerationExport.ExportPlatform.Windows, unchecked((int)0x80070005), false)]
    [TestCase(GenerationExport.ExportPlatform.Windows, unchecked((int)0x80040070), false)]
    [TestCase(GenerationExport.ExportPlatform.Unknown, 28, false)]
    [TestCase(GenerationExport.ExportPlatform.Unknown, 112, false)]
    [TestCase(GenerationExport.ExportPlatform.Unknown, unchecked((int)0x80070070), false)]
    public void IsDiskFull_UsesTheCodesOfTheOwnPlatformOnly(GenerationExport.ExportPlatform platform, int hResult, bool full)
    {
        Assert.That(GenerationExport.IsDiskFull(hResult, platform), Is.EqualTo(full));
    }

    [Test]
    public void FailureReason_SaysDiskFullOnlyForTheCodeOfTheRunningPlatform()
    {
        var platform = GenerationExport.CurrentPlatform();
        var own = platform == GenerationExport.ExportPlatform.Windows ? unchecked((int)0x80070070) : 28;
        var foreign = platform == GenerationExport.ExportPlatform.Windows ? 28 : 112;

        Assert.That(GenerationExport.FailureReason(new IOException("x", foreign)), Is.EqualTo("could not write the export (IOException)"));
        Assert.That(GenerationExport.FailureReason(new IOException("x", own)),
            Is.EqualTo(platform == GenerationExport.ExportPlatform.Unknown ? "could not write the export (IOException)" : "the disk is full"));
    }

    private static readonly string[] OldNames =
    [
        "000001-20250101T000000Z.tar.gz", "000002-20250102T000000Z.tar.gz",
        "000003-20250103T000000Z.tar.gz", "000004-20250104T000000Z.tar.gz",
    ];

    private void MakeOld(string name, int day, bool asFolder = false)
    {
        Directory.CreateDirectory(ExportsDir);
        var path = Path.Combine(ExportsDir, name);
        var when = new DateTime(2025, 1, day, 0, 0, 0, DateTimeKind.Utc);
        if (asFolder)
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "keep.txt"), "x");
            Directory.SetLastWriteTimeUtc(path, when);
        }
        else
        {
            File.WriteAllText(path, "old");
            File.SetLastWriteTimeUtc(path, when);
        }
    }

    [Test]
    public void Export_WhenAnOldArchiveCannotBeDeleted_StillSucceeds_AndNamesItInTheNote()
    {
        // A folder with an archive's name cannot be deleted like a file. The listing hands it over as a file would be.
        MakeOld(OldNames[0], 1, asFolder: true);
        for (var i = 1; i < 4; i++) MakeOld(OldNames[i], i + 1);
        server.exporter = new GenerationExporter
        {
            ListFiles = (d, pattern) => pattern == "*.tar.gz"
                ? Directory.GetFiles(d, pattern).Append(Path.Combine(d, OldNames[0])).ToArray()
                : Directory.GetFiles(d, pattern),
        };
        var id = WriteGeneration(1);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        Assert.That(outcome.Note, Is.EqualTo($"old archives could not be trimmed (could not delete {OldNames[0]})"));
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz")), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[1])), Is.False, "the other old archive was deleted");
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[2])), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[3])), Is.True);
        var last = File.ReadAllText(Path.Combine(ExportsDir, "last.json"));
        Assert.That(last, Does.Contain("\"result\":\"ok\"").And.Contain(OldNames[0]));
        Assert.That(last, Does.Not.Contain(dir.Path));
        Assert.That(outcome.Note, Does.Not.Contain(dir.Path));
    }

    [Test]
    public void Export_WhenEveryDeleteWorks_HasNoNote()
    {
        for (var i = 0; i < 4; i++) MakeOld(OldNames[i], i + 1);
        WriteGeneration(1);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        Assert.That(outcome.Note, Is.Empty);
        Assert.That(Directory.GetFiles(ExportsDir, "*.tar.gz"), Has.Length.EqualTo(3));
    }

    [Test]
    public void Trim_NeverDeletesALinkWithAnArchiveName()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("symlinks are made on Linux in this test");
        var outside = Path.Combine(dir.Path, "outside.bin");
        File.WriteAllText(outside, "not an export");
        Directory.CreateDirectory(ExportsDir);
        var link = Path.Combine(ExportsDir, OldNames[0]);
        File.CreateSymbolicLink(link, outside);
        for (var i = 1; i < 4; i++) MakeOld(OldNames[i], i + 1);
        var id = WriteGeneration(1);

        var outcome = ExportNow(history.List()[0]);

        Assert.That(outcome.Ok, Is.True, outcome.Reason);
        Assert.That(outcome.Note, Is.Empty);
        Assert.That(new FileInfo(link).LinkTarget, Is.EqualTo(outside), "the link is still there");
        Assert.That(File.ReadAllText(outside), Is.EqualTo("not an export"));
        // The link is neither counted nor deleted: of the three real old archives the oldest goes, and two stay.
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[1])), Is.False);
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[2])), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, OldNames[3])), Is.True);
        Assert.That(File.Exists(Path.Combine(ExportsDir, id + ".tar.gz")), Is.True);
    }
}
