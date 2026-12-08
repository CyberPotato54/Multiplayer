using System.IO.Compression;
using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class SecondColonyTest
{
    private static readonly TimeSpan Quarter = TimeSpan.FromMilliseconds(250);

    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
        f.WriteSeed("mf", true, 16, 0);
    }

    [TearDown]
    public void TearDown()
    {
        f.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private static RunRequest Request(int ticks = 9000, string seed = "mf") => new("second-colony", seed, ticks, 3,
        StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false);

    private int RunSecondColony(string seed = "mf") => f.Run(Request(seed: seed));

    private string Text(params string[] args)
    {
        var output = new StringWriter();
        lastCode = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(f.Root).ToArray()), output);
        return output.ToString();
    }

    private int lastCode;

    private string SeedsPath(string name, string file) => Path.Combine(f.Root, "seeds", name, file);

    /// Writes server/Saved the way a server that holds maps 0 and 1 at tick 9000 would.
    private void WriteSaved(int tick = 9000)
    {
        using var sf = new SavedFixture();
        var zip = sf.In("saved.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var (entry, bytes) in new[]
                     {
                         ("info", SavedFixture.Info(tick, tick, 16)), ("world/000_save", new byte[] { 1, 2, 3 }),
                         ("world/000_cmds", SavedFixture.Cmds(0, 7)), ("maps/000_0_save", new byte[] { 4, 5 }),
                         ("maps/000_0_cmds", SavedFixture.Cmds(0, 8)), ("maps/000_1_save", new byte[] { 6 }),
                         ("maps/000_1_cmds", SavedFixture.Cmds(0, 9))
                     })
            {
                using var s = z.CreateEntry(entry).Open();
                s.Write(bytes, 0, bytes.Length);
            }
        }

        new StandalonePersistence(Path.Combine(f.RunDir, "server")).SeedFromSaveZip(zip);
    }

    private void BothMarkEnd()
    {
        f.Write("a", "mark name=end timer=9000");
        f.Write("b", "mark name=end timer=9000");
    }

    // B makes its colony when both play; after the console join point the end follows.
    private void ColonyThenJoinPoint(string? serverLine, Action? beforeEnd = null, int colonyMap = 1)
    {
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.Write("b", $"colony faction=17 map={colonyMap} tile=345 timer=1500");
        });
        f.When(() => f.Server != null && f.Server.Stdin.Contains("joinpoint"), () =>
        {
            if (serverLine != null) f.Server!.Emit(serverLine, false);
            beforeEnd?.Invoke();
            BothMarkEnd();
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    [Test]
    public void ConsoleAfterEvent_SendsOnceAfterTheDelay()
    {
        DateTime x = default;
        var counts = new List<(TimeSpan At, int Count)>();
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            x = f.Clock.UtcNow;
            f.Write("b", "colony faction=17 map=1 tile=345 timer=1500");
        });
        f.Each(TimeSpan.Zero, () => x != default && f.Server != null,
            () => counts.Add((f.Clock.UtcNow - x, f.Server!.Stdin.Count(l => l == "joinpoint"))));
        f.When(() => x != default && f.Clock.UtcNow - x >= TimeSpan.FromSeconds(12), () =>
        {
            f.ServerClock = 9000;
            BothMarkEnd();
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        RunSecondColony();

        counts.Where(c => c.At <= TimeSpan.FromSeconds(1.75)).Should().OnlyContain(c => c.Count == 0);
        var first = counts.First(c => c.Count > 0);
        first.At.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2)).And
            .BeLessThanOrEqualTo(TimeSpan.FromSeconds(2) + Quarter);
        first.Count.Should().Be(1);
        counts.Where(c => c.At >= first.At && c.At <= TimeSpan.FromSeconds(12)).Should()
            .OnlyContain(c => c.Count == 1);
        f.Out.ToString().Should().Contain("console joinpoint after b's colony");
    }

    // A row that rejoins B from a join point sent by ConsoleAfterEvent (dlc-mono1) needs the rig to log `sent` for it, as it
    // does for ConsoleAt; without it JoinOrderCheck.Done never holds and the `joinpoint-done` signal is never raised.
    [Test]
    public void ConsoleAfterEvent_OfAJoinPoint_CountsAsSentForTheJoinPointDoneSignal()
    {
        f.EditPlan = p => p with { JoinPointBeforeRejoin = true };
        var emitted = default(DateTime);
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.Write("b", "colony faction=17 map=1 tile=345 timer=1500");
        });
        f.When(() => f.Server != null && f.Server.Stdin.Contains("joinpoint"), () =>
        {
            emitted = f.Clock.UtcNow;
            f.Server!.Emit("Join point started at tick 9000 by HarnessA.", false);
            f.Server!.Emit("Join point completed at tick 9000", false);
        });
        f.When(() => emitted != default && f.Clock.UtcNow - emitted >= TimeSpan.FromSeconds(2), BothMarkEnd);
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        RunSecondColony();

        f.Out.ToString().Should().Contain("console joinpoint after b's colony").And.Contain("join point done signal");
    }

    [Test]
    public void ConsoleAfterEvent_SendsTheSecondJoinPointAfter45Seconds()
    {
        DateTime x = default;
        var sends = new List<TimeSpan>();
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            x = f.Clock.UtcNow;
            f.Write("b", "colony faction=17 map=1 tile=345 timer=1500");
        });
        f.Each(TimeSpan.Zero, () => x != default && f.Server != null, () =>
        {
            var count = f.Server!.Stdin.Count(l => l == "joinpoint");
            while (sends.Count < count) sends.Add(f.Clock.UtcNow - x);
        });
        f.When(() => x != default && f.Clock.UtcNow - x >= TimeSpan.FromSeconds(50), () =>
        {
            f.ServerClock = 9000;
            BothMarkEnd();
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        RunSecondColony();

        sends.Should().HaveCount(2);
        sends[0].Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(2)).And
            .BeLessThanOrEqualTo(TimeSpan.FromSeconds(2) + Quarter);
        sends[1].Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(45)).And
            .BeLessThanOrEqualTo(TimeSpan.FromSeconds(45) + Quarter);
    }

    [Test]
    public void RunCommand_RefusesASeedTheScenarioCannotCarry()
    {
        var text = Text("run", "second-colony");

        lastCode.Should().Be(3);
        text.Should().Contain("second-colony needs a seed with multifaction");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();

        // The next call passes every check and would build the real Windows context.
        Assume.That(!OperatingSystem.IsWindows());
        text = Text("run", "second-colony", "--seed", "mf");
        lastCode.Should().Be(3);
        text.Should().NotContain("second-colony needs a seed").And.Contain("run needs Windows");
    }

    [Test]
    public void RunCommand_MalformedColoniesEntry_IsAUsageError()
    {
        f.WriteSeed("bad", true, 16, 0);
        using (var zip = ZipFile.Open(SeedsPath("bad", "seed.zip"), ZipArchiveMode.Update))
        using (var w = new StreamWriter(zip.CreateEntry("harness/colonies.txt").Open()))
            w.Write("faction=x\n");

        var text = Text("run", "pair-run", "--seed", "bad");

        lastCode.Should().Be(3);
        text.Should().Contain("seed bad: harness/colonies.txt line 1");
    }

    [Test]
    public void RunCommand_OutSeedMustBePlain()
    {
        var text = Text("run", "second-colony", "--seed", "mf", "--out-seed", "../x");

        lastCode.Should().Be(3);
        text.Should().Contain("--out-seed needs a plain name, got '../x'");

        text = Text("run", "pair-run", "--out-seed", "x");
        lastCode.Should().Be(3);
        text.Should().Contain("--out-seed belongs to second-colony");
    }

    [Test]
    public void ExportedSeedText_LeavesOutTheGeneratedLines()
    {
        var info = new SeedInfo("two-colony", true, true, 16, new[] { 0, 1 },
            new[] { new SeedColony(16, 0), new SeedColony(17, 1) });
        var build = new BuildInfo("abc1234", "abc1234", "0.11.5+abc1234");
        var utc = new DateTime(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc);

        var text = SeedCommand.ExportedSeedText("two-colony", "mf", build, "1.6.4871 rev590", info, "run-folder", utc);

        var full = SeedCommand.SeedText("two-colony", build, "1.6.4871 rev590", info, utc)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Contain(full.Where(l => !l.StartsWith("seedString=") && !l.StartsWith("mapSize=")
                                               && !l.StartsWith("coverage=")));
        text.Should().NotContain("seedString").And.NotContain("mapSize").And.NotContain("coverage");
        lines.Should().Contain("from=mf").And.Contain("colonies=16:0,17:1").And.Contain("run=run-folder");
    }

    [Test]
    public void Pass_WritesTheSeed()
    {
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved());

        RunSecondColony().Should().Be(0);

        var zipPath = SeedsPath("two-colony", "seed.zip");
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            using var r = new StreamReader(zip.GetEntry("harness/colonies.txt")!.Open());
            r.ReadToEnd().Should().Be("faction=16 map=0\nfaction=17 map=1\n");
        }

        var text = File.ReadAllText(SeedsPath("two-colony", "seed.txt"));
        text.Should().Contain("from=mf").And.Contain("colonies=16:0,17:1")
            .And.Contain($"run={Path.GetFileName(f.RunDir)}");
        text.Should().NotContain("seedString");
        SeedInfo.FromZip("two-colony", zipPath).Colonies.Should().Equal(new SeedColony(16, 0), new SeedColony(17, 1));
        f.Out.ToString().Should().Contain("seed two-colony written:");
    }

    [Test]
    public void NoJoinPointAfterTheColony_IsErrorSeed()
    {
        ColonyThenJoinPoint(null, () => WriteSaved());

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("result").GetString().Should().Be("error");
        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Be("no join point completed after the colony (tick 1500)");
        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
    }

    [Test]
    public void JoinPointBeforeTheColony_DoesNotCount()
    {
        ColonyThenJoinPoint("Join point completed at tick 1499.", () => WriteSaved());

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
    }

    [Test]
    public void JoinPointAtTheColonysTimer_Counts()
    {
        ColonyThenJoinPoint("Join point completed at tick 1500.", () => WriteSaved());

        RunSecondColony().Should().Be(0);

        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeTrue();
    }

    [Test]
    public void ExportAtTheColonysTimer_Counts()
    {
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved(1500));

        RunSecondColony().Should().Be(0);

        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeTrue();
    }

    [Test]
    public void SeedTextThatCannotBeWritten_IsErrorSeedAndLeavesNoSeedZip()
    {
        // A directory where seed.txt goes makes the write after the zip's placement fail.
        Directory.CreateDirectory(SeedsPath("two-colony", "seed.txt"));
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved());

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
    }

    [Test]
    public void ExportBeforeTheColony_IsErrorSeedAndLeavesNoSeed()
    {
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved(1400));

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString()
            .Should().Be("the export holds tick 1400, before the colony (tick 1500)");
        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("two-colony", "seed.txt")).Should().BeFalse();
    }

    [Test]
    public void ExportWithoutTheColonysMap_IsErrorSeedAndLeavesNoSeed()
    {
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved(), colonyMap: 2);

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString()
            .Should().Be("the export holds maps 0,1 and lacks the colony's map 2");
        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
    }

    [Test]
    public void LateSeedFailure_RemovesTheSeedItReplaced()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SeedsPath("two-colony", "seed.zip"))!);
        File.WriteAllText(SeedsPath("two-colony", "seed.zip"), "old");
        File.WriteAllText(SeedsPath("two-colony", "seed.txt"), "old");
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved(1400));

        RunSecondColony().Should().Be(3);

        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("two-colony", "seed.txt")).Should().BeFalse();
    }

    [Test]
    public void FailureBeforeTheExport_KeepsTheSeedItWouldHaveReplaced()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SeedsPath("two-colony", "seed.zip"))!);
        File.WriteAllText(SeedsPath("two-colony", "seed.zip"), "old");
        ColonyThenJoinPoint(null, () => WriteSaved());

        RunSecondColony().Should().Be(3);

        File.ReadAllText(SeedsPath("two-colony", "seed.zip")).Should().Be("old");
    }

    [Test]
    public void SeedWithoutAMapSave_IsErrorSeed()
    {
        f.WriteSeed("nomap", true, 16);
        ColonyThenJoinPoint("Join point completed at tick 1502.", () => WriteSaved());

        RunSecondColony("nomap").Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Be("the input seed holds no map save");
    }

    [Test]
    public void Run_RefusesASeedTheScenarioCannotCarry_WithExit3AndNoRunFolder()
    {
        f.Run(Request(seed: "plain")).Should().Be(3);

        f.Out.ToString().Should().Contain("second-colony needs a seed with multifaction");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
    }

    [Test]
    public void UnexportableSaved_IsErrorSeed()
    {
        ColonyThenJoinPoint("Join point completed at tick 1502.", () =>
        {
            WriteSaved();
            File.WriteAllText(Path.Combine(f.RunDir, "server", "Saved", "joinpoint.incomplete"), "");
        });

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Contain("joinpoint.incomplete");
        File.Exists(SeedsPath("two-colony", "seed.zip")).Should().BeFalse();
    }

    [Test]
    public void NoColonyEvent_IsErrorSeed()
    {
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            BothMarkEnd();
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Be("b wrote no colony event");
    }

    [Test]
    public void ExistingSeedNeedsForce()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SeedsPath("two-colony", "seed.zip"))!);
        File.WriteAllText(SeedsPath("two-colony", "seed.zip"), "x");

        var text = Text("run", "second-colony", "--seed", "mf");
        lastCode.Should().Be(3);
        text.Should().Contain($"seed two-colony exists at {SeedsPath("two-colony", "seed.zip")}: pass --force to replace it");

        // The next call passes every check and would build the real Windows context.
        Assume.That(!OperatingSystem.IsWindows());
        text = Text("run", "second-colony", "--seed", "mf", "--force");
        text.Should().NotContain("exists at").And.Contain("run needs Windows");
    }

    [Test]
    public void Rig_UsesTheScenarioTimings()
    {
        f.ServerClock = 600;
        f.Each(TimeSpan.FromSeconds(10), () => f.BothPlay, () =>
        {
            f.Write("a", "beat");
            f.Write("b", "beat");
        });
        DateTime? bothPlayAt = null;
        f.Each(TimeSpan.Zero, () => f.BothPlay, () => bothPlayAt ??= f.Clock.UtcNow);
        // The rig signals the end right after the loop decided, so the first end signal marks when the hang fired.
        DateTime? endSignalAt = null;
        f.Each(TimeSpan.Zero, () => f.Signals("a").Contains("end"), () => endSignalAt ??= f.Clock.UtcNow);

        RunSecondColony().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("hang");
        Verdict().GetProperty("detail").GetString().Should().Contain("for 180 s");
        (endSignalAt!.Value - bothPlayAt!.Value).Should().BeGreaterThan(TimeSpan.FromSeconds(120))
            .And.BeLessThan(TimeSpan.FromSeconds(182));
    }
}
