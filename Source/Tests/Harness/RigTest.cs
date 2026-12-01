using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public partial class RigTest
{
    private const string Width = "Screenmanager Resolution Width_h182942802";
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TenSeconds = TimeSpan.FromSeconds(10);

    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private void BothMarkEnd(int tick)
    {
        f.Write("a", $"mark name=end timer={tick}");
        f.Write("b", $"mark name=end timer={tick}");
    }

    private void PairRunEnds()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    private sealed class FixedStats : IProcessStats
    {
        public ProcessStat? Read(int pid) => new ProcessStat(1000, 2000, 1);
    }

    /// A pair run that plays for the given fake time before both roles mark the end, so the rig's one-minute looks at
    /// the disk fall inside it.
    private void PairRunEndsAfter(TimeSpan playing)
    {
        var start = f.Clock.UtcNow;
        f.Each(TenSeconds, () => f.BothPlay && f.ServerClock < 18000, () =>
        {
            f.ServerClock += 30;
            f.Block = Recordings.CleanBlock.Replace("lastReferenceTick=17970",
                $"lastReferenceTick={f.ServerClock - 30}");
            f.Write("a", "beat");
            f.Write("b", "beat");
        });
        f.When(() => f.BothPlay && f.Clock.UtcNow - start >= playing, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    [Test]
    public void LongRun_StopsWhenTheDriveRunsLow()
    {
        f.LongRun = true;
        f.FreeBytes = _ => 10L << 30;
        f.When(() => f.BothPlay, () => f.Write("a", "beat"));

        f.Run();

        f.Out.ToString().Should().Contain("end Stopped").And.Contain("GB free on").And.Contain("limit 50 GB");
    }

    /// Kills the mutant that turns the long-run guard in Rig.DiskStop into `< 0`: the run lasts three fake minutes, so
    /// a rule that looked at the drive would end it as Stopped.
    [Test]
    public void ShortRun_IgnoresTheDrive_EvenWhenItLastsPastTheMinuteLook()
    {
        var looks = 0;
        f.FreeBytes = _ =>
        {
            looks++;
            return 10L << 30;
        };
        PairRunEndsAfter(TimeSpan.FromMinutes(3));

        f.Run().Should().Be(0);

        f.Out.ToString().Should().NotContain("end Stopped");
        looks.Should().Be(0);
    }

    /// Kills the mutant that drops the one-minute interval of Rig.DiskStop: the drive is read no earlier than a minute
    /// into the run and at most once a minute after that.
    [Test]
    public void LongRun_WithRoomOnTheDrive_RunsToItsEnd_AndLooksAtTheDriveOnceAMinute()
    {
        var start = f.Clock.UtcNow;
        var looks = new List<TimeSpan>();
        f.LongRun = true;
        f.FreeBytes = _ =>
        {
            looks.Add(f.Clock.UtcNow - start);
            return 500L << 30;
        };
        PairRunEndsAfter(TimeSpan.FromMinutes(4));

        f.Run().Should().Be(0);

        f.Out.ToString().Should().NotContain("end Stopped");
        looks.Should().HaveCountGreaterThanOrEqualTo(2);
        looks.Should().HaveCountLessThanOrEqualTo(6);
        looks[0].Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(1));
        for (var i = 1; i < looks.Count; i++)
            (looks[i] - looks[i - 1]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(1));
    }

    [Test]
    public void PairRun_WithStats_WritesResourcesCsvAndTheVerdictBlocks()
    {
        f.Stats = new FixedStats();
        PairRunEnds();

        f.Run().Should().Be(0);

        var csv = File.ReadAllLines(Path.Combine(f.RunDir, "resources.csv"));
        csv[0].Should().Be(ResourceSampler.CsvHeader);
        csv.Should().Contain(l => l.Contains(",process,server,1,"));
        csv.Should().Contain(l => l.Contains(",dir,server/Saved,"));
        csv.Should().Contain(l => l.Contains(",dir,server/history,"));
        // The fake run is shorter than one sampling interval, so only the server (running at the first pass) has a row.
        var resources = Verdict().GetProperty("resources");
        resources.GetProperty("processes").EnumerateArray().Select(p => p.GetProperty("role").GetString())
            .Should().Contain("server");
        resources.GetProperty("dirs").GetArrayLength().Should().Be(2);
        Verdict().GetProperty("worldBytes").GetArrayLength().Should().Be(0);
    }

    /// Figures that depend on the pid and on the minutes since the fixture's clock started, so a sample taken for
    /// the wrong process or at the wrong time shows in the verdict.
    private sealed class PidStats(FakeClock clock, DateTime origin) : IProcessStats
    {
        public ProcessStat? Read(int pid)
        {
            var minute = (long)(clock.UtcNow - origin).TotalMinutes;
            return new ProcessStat(pid * 1_000_000L + minute * 10, pid * 1_000L + minute, 1);
        }
    }

    private static string TimingLine(int tick, string cause, string issuer, int upload, long bytes, int write) =>
        $"Timing: join point at tick {tick} ({cause}, issuer {issuer}): upload after {upload} ms, " +
        $"world bytes {bytes}, write {write} ms (ok).";

    [Test]
    public void LongPairRun_SamplesBothRolesAndTheServer_AndRecordsJoinPointsAndWorldBytes()
    {
        var origin = f.Clock.UtcNow;
        f.Stats = new PidStats(f.Clock, origin);
        f.Timings = RigTimings.Default with { BudgetFactor = 100 };
        DateTime? playedAt = null;
        f.Each(TenSeconds, () => f.BothPlay && f.Game("a") is { HasExited: false }, () =>
        {
            playedAt ??= f.Clock.UtcNow;
            f.ServerClock += 30;
            f.Block = Recordings.CleanBlock.Replace("lastReferenceTick=17970",
                $"lastReferenceTick={f.ServerClock - 30}");
            f.Write("a", "beat");
            f.Write("b", "beat");
        });
        // The first join point a minute after both play, the second 20 minutes in.
        f.When(() => playedAt != null && f.Clock.UtcNow - playedAt >= TimeSpan.FromMinutes(1), () =>
        {
            f.Server!.Emit("Join point started at tick 1800 by HarnessA.", false);
            f.Server.Emit(TimingLine(1800, "manual", "HarnessA", 1200, 4567890, 90), false);
        });
        f.When(() => playedAt != null && f.Clock.UtcNow - playedAt >= TimeSpan.FromMinutes(20), () =>
        {
            f.Server!.Emit("Join point started at tick 3600 by HarnessB.", false);
            f.Server.Emit(TimingLine(3600, "autosave", "HarnessB", 1300, 5000001, 95), false);
        });
        f.When(() => playedAt != null && f.Clock.UtcNow - playedAt >= TimeSpan.FromMinutes(35), () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(0, f.Out.ToString());

        var verdict = Verdict();
        var sizes = verdict.GetProperty("worldBytes").EnumerateArray().ToList();
        sizes.Should().HaveCount(2);
        sizes[0].GetProperty("tick").GetInt32().Should().Be(1800);
        sizes[0].GetProperty("cause").GetString().Should().Be("manual");
        sizes[0].GetProperty("issuer").GetString().Should().Be("HarnessA");
        sizes[0].GetProperty("bytes").GetInt64().Should().Be(4567890);
        sizes[0].GetProperty("uploadMs").GetInt64().Should().Be(1200);
        sizes[0].GetProperty("writeMs").GetInt64().Should().Be(90);
        sizes[0].GetProperty("result").GetString().Should().Be("ok");
        sizes[1].GetProperty("tick").GetInt32().Should().Be(3600);
        sizes[1].GetProperty("bytes").GetInt64().Should().Be(5000001);

        var processes = verdict.GetProperty("resources").GetProperty("processes").EnumerateArray().ToList();
        foreach (var (role, pid) in new[] { ("a", f.Game("a")!.Id), ("b", f.Game("b")!.Id), ("server", f.Server!.Id) })
        {
            var row = processes.Single(p => p.GetProperty("role").GetString() == role);
            row.GetProperty("process").GetInt32().Should().Be(1);
            var baseline = row.GetProperty("baseline");
            baseline.ValueKind.Should().Be(JsonValueKind.Object, role);
            baseline.GetProperty("privateBytes").GetInt64().Should().BeInRange(pid * 1000L, pid * 1000L + 6, role);
            var early = row.GetProperty("firstTen").GetProperty("workingSet").GetInt64() - pid * 1_000_000L;
            var late = row.GetProperty("lastTen").GetProperty("workingSet").GetInt64() - pid * 1_000_000L;
            // The first join point was a minute in: its ten minutes are minutes 1 to 11 of the run (about 60 to 110),
            // not the second join point's. The last ten minutes end near minute 35.
            early.Should().BeInRange(10, 150, role);
            late.Should().BeGreaterThan(200, role);
            row.GetProperty("workingSetRatio").GetDouble().Should().BeApproximately(
                (pid * 1_000_000d + late) / (pid * 1_000_000d + early), 1e-4, role);
        }
    }

    [Test]
    public void PairRun_WithoutStats_HasNoResourcesBlock()
    {
        PairRunEnds();

        f.Run().Should().Be(0);

        File.Exists(Path.Combine(f.RunDir, "resources.csv")).Should().BeFalse();
        Verdict().GetProperty("resources").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void PairRun_StartsBAfterAPlays_PollsBeforeStop_AndPasses()
    {
        PairRunEnds();

        f.Run().Should().Be(0);

        f.Journal.IndexOf("start b").Should().BeGreaterThan(f.Journal.IndexOf("wrote a playing"));
        f.Server!.Stdin.TakeLast(3).Should().Equal("status", "syncstats", "stop");
        f.Signals("a").Should().Contain("end");
        f.Signals("b").Should().Contain("end");
        Verdict().GetProperty("result").GetString().Should().Be("pass");
        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain("scenario=pair-run").And.Contain("registry=unchanged");
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().Contain("standaloneDesyncCheck = \"Report\"");
        File.Exists(Path.Combine(f.RunDir, "a", "Config", "ModsConfig.xml")).Should().BeTrue();
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
        var output = f.Out.ToString();
        output.Should().Contain("a playing at tick 0 (join)").And.Contain("b playing at tick 0 (join)");
    }

    [Test]
    public void ServerAutosave_ReachesTheServerSettings()
    {
        PairRunEnds();

        f.Run(new RunRequest("pair-run", "plain", 18000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false) { ServerAutosaveMinutes = 2 }).Should().Be(0);

        var toml = File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"));
        toml.Should().EndWith("[history]\nautosaveMinutes = 2\n").And.Contain("autosaveInterval = 0.0");
        SettingsFile.Read(toml).Tables.History.History.AutosaveMinutes.Should().Be(2);
    }

    private string SettingsAfterRun(StandaloneDesyncCheck mode, bool marker, DesyncTableChoice choice = DesyncTableChoice.Auto)
    {
        if (marker)
            File.WriteAllBytes(Path.Combine(f.Root, "builds", "abc1234", "server", "Multiplayer.Server.dll"),
                System.Text.Encoding.Unicode.GetBytes("healsPerHour"));
        PairRunEnds();

        f.Run(new RunRequest("pair-run", "plain", 18000, 3, mode, LaunchMode.Batch, LaunchMode.Batch, false)
            { DesyncTable = choice });

        return File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"));
    }

    [Test]
    public void LogRun_OnAServerThatKnowsTheDesyncTable_WritesHealFalse()
    {
        SettingsAfterRun(StandaloneDesyncCheck.Log, true).Should().EndWith("[desync]\nheal = false\n");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("desyncTable=known\n");
    }

    [Test]
    public void LogRun_OnAServerWithoutTheTable_WritesNoDesyncTable()
    {
        SettingsAfterRun(StandaloneDesyncCheck.Log, false).Should().NotContain("[desync]");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("desyncTable=absent\n");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ReportRun_WritesNoDesyncTable(bool marker)
    {
        SettingsAfterRun(StandaloneDesyncCheck.Report, marker).Should().NotContain("[desync]");
    }

    [Test]
    public void DesyncTableOn_WritesHealFalse_WithoutTheMarker()
    {
        SettingsAfterRun(StandaloneDesyncCheck.Log, false, DesyncTableChoice.On).Should().EndWith("[desync]\nheal = false\n");
        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain("desyncTable=known\n").And.Contain("desyncTableChoice=on\n");
    }

    [Test]
    public void DesyncTableOff_WritesNothing_EvenWithTheMarker()
    {
        SettingsAfterRun(StandaloneDesyncCheck.Log, true, DesyncTableChoice.Off).Should().NotContain("[desync]");
        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain("desyncTable=absent\n").And.Contain("desyncTableChoice=off\n");
    }

    [Test]
    public void WithoutServerAutosave_TheSettingsHoldNoHistoryTable()
    {
        PairRunEnds();

        f.Run().Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml")).Should().NotContain("[history]");
    }

    [Test]
    public void EventLines_AreNotCountedAsServerLines()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.Server!.Emit("Desync reported by HarnessB at tick 3000.", false);
            f.Server.Emit("Event desync.reported: Desync reported by HarnessB at tick 3000.", false);
        });

        var code = f.Run();

        code.Should().Be(1);
        f.LastRig!.LastFacts!.ServerLines.Should().Equal("Desync reported by HarnessB at tick 3000.");
        Verdict().GetProperty("reason").GetString().Should().Be("client");
    }

    [Test]
    public void Evidence_CopiesDesyncsAndStatusJson_NotHistory()
    {
        f.When(() => f.BothPlay, () =>
        {
            var server = Path.Combine(f.RunDir, "server");
            Directory.CreateDirectory(Path.Combine(server, "desyncs", "x"));
            File.WriteAllText(Path.Combine(server, "desyncs", "x", "a.txt"), "one");
            File.WriteAllText(Path.Combine(server, "status.json"), "{}");
            Directory.CreateDirectory(Path.Combine(server, "history", "g1"));
            File.WriteAllText(Path.Combine(server, "history", "g1", "w.txt"), "world");
            f.Server!.Emit("Desync reported by HarnessB at tick 3000.", false);
        });

        f.Run().Should().Be(1);

        var evidence = Path.Combine(f.RunDir, "evidence");
        File.Exists(Path.Combine(evidence, "desyncs", "x", "a.txt")).Should().BeTrue();
        File.Exists(Path.Combine(evidence, "status.json")).Should().BeTrue();
        Directory.Exists(Path.Combine(evidence, "history")).Should().BeFalse();
        var serverFiles = File.ReadAllLines(Path.Combine(f.RunDir, "run.txt"))
            .Single(l => l.StartsWith("serverFiles=", StringComparison.Ordinal));
        serverFiles.Should().Contain("desyncs").And.Contain("history").And.Contain("status.json");
    }

    [Test]
    public void InstanceExitWithoutQuit_EndsTheRunAsError()
    {
        f.When(() => f.BothPlay, () => f.Game("a")!.Exit(1));

        f.Run().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("crash");
        Verdict().GetProperty("detail").GetString().Should().Be("a exited with code 1");
    }

    [Test]
    public void DiffersLine_EndsTheRunWithDesync()
    {
        f.When(() => f.BothPlay, () => f.Server!.Emit(
            "Standalone desync check: HarnessB differs from reference HarnessA in the window starting at tick 3000: " +
            "Wrong random state for the world.", false));

        f.Run().Should().Be(1);

        Verdict().GetProperty("reason").GetString().Should().Be("monitor");
        File.Exists(Path.Combine(f.RunDir, "evidence", "server.log")).Should().BeTrue();
    }

    [Test]
    public void BootVersionMismatch_IsAnError()
    {
        var fresh = new RigFixture();
        try
        {
            fresh.Plays("b");
            fresh.OnStart("a", () => fresh.Write("a", "boot version=0.11.5+fffffff mode=batch"));

            fresh.Run().Should().Be(3);

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(fresh.RunDir, "verdict.json")));
            doc.RootElement.GetProperty("reason").GetString().Should().Be("version");
        }
        finally
        {
            fresh.Dispose();
        }
    }

    [Test]
    public void BlockingWindow_EndsTheRunAsError()
    {
        var fresh = new RigFixture();
        try
        {
            fresh.Plays("b");
            fresh.OnStart("a", () => fresh.Write("a", "boot version=" + RigFixture.Version + " mode=batch"));
            fresh.Each(Second, () => fresh.Game("a") is { HasExited: false },
                () => fresh.Write("a", "window type=GamePasswordWindow"));

            fresh.Run().Should().Be(3);

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(fresh.RunDir, "verdict.json")));
            doc.RootElement.GetProperty("reason").GetString().Should().Be("window");
            doc.RootElement.GetProperty("detail").GetString().Should().StartWith("a: GamePasswordWindow for ");
        }
        finally
        {
            fresh.Dispose();
        }
    }

    [Test]
    public void BlockingWindow_DetailNamesTheBlockerNotTheConnectingWindow()
    {
        var fresh = new RigFixture();
        try
        {
            fresh.Plays("b");
            fresh.OnStart("a", () => fresh.Write("a", "boot version=" + RigFixture.Version + " mode=batch"));
            fresh.Each(Second, () => fresh.Game("a") is { HasExited: false },
                () =>
                {
                    fresh.Write("a", "window type=ConnectingWindow");
                    fresh.Write("a", "window type=LoginWindow");
                });

            fresh.Run().Should().Be(3);

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(fresh.RunDir, "verdict.json")));
            doc.RootElement.GetProperty("reason").GetString().Should().Be("window");
            doc.RootElement.GetProperty("detail").GetString().Should().StartWith("a: LoginWindow for ");
        }
        finally
        {
            fresh.Dispose();
        }
    }

    // Night 1 rig B: phaseScale in harness.toml multiplies the phase limit, and run.txt records the scale.
    [Test]
    public void PhaseScale_MultipliesThePhaseLimitAndIsRecordedInRunTxt()
    {
        var fresh = new RigFixture();
        try
        {
            fresh.AddConfig("phaseScale = 2\n");
            fresh.OnStart("a", () => fresh.Write("a", "boot version=" + RigFixture.Version + " mode=batch"));

            fresh.Run().Should().Be(3);

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(fresh.RunDir, "verdict.json")));
            doc.RootElement.GetProperty("reason").GetString().Should().Be("start");
            doc.RootElement.GetProperty("detail").GetString().Should().Be("a did not reach playing within 240 s");
            File.ReadAllText(Path.Combine(fresh.RunDir, "run.txt")).Should().Contain("phaseScale=2\n");
        }
        finally
        {
            fresh.Dispose();
        }
    }

    [Test]
    public void PhaseScale_DefaultIsOneAndIsRecordedInRunTxt()
    {
        PairRunEnds();
        f.Run().Should().Be(0, f.Out.ToString());

        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("phaseScale=1\n");
    }

    // The 120 s window limit counts from a window's first sighting, so with a long phase limit it can fire while the
    // blocking window has been up for less time than the connecting window behind it. The detail still names the blocker.
    [Test]
    public void BlockingWindow_DetailNamesTheBlockerWhenTheWindowLimitFiresFirst()
    {
        var fresh = new RigFixture();
        try
        {
            fresh.Timings = RigTimings.Default with { Phase = TimeSpan.FromSeconds(600) };
            fresh.Plays("b");
            fresh.OnStart("a", () => fresh.Write("a", "boot version=" + RigFixture.Version + " mode=batch"));
            var ticks = 0;
            fresh.Each(Second, () => fresh.Game("a") is { HasExited: false },
                () =>
                {
                    fresh.Write("a", "window type=ConnectingWindow");
                    if (++ticks > 5)
                        fresh.Write("a", "window type=LoginWindow");
                });

            fresh.Run().Should().Be(3);

            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(fresh.RunDir, "verdict.json")));
            doc.RootElement.GetProperty("reason").GetString().Should().Be("window");
            doc.RootElement.GetProperty("detail").GetString().Should().StartWith("a: LoginWindow for ");
        }
        finally
        {
            fresh.Dispose();
        }
    }

    [Test]
    public void GuardRefusal_ReturnsFour()
    {
        File.WriteAllText(f.Layout.BusyPath, "");

        f.Run().Should().Be(4);

        var runs = Path.Combine(f.Root, "runs");
        (!Directory.Exists(runs) || Directory.GetFileSystemEntries(runs).Length == 0).Should().BeTrue();
    }

    [Test]
    public void Hang_WhenAnInstanceStopsBeating()
    {
        f.Each(TenSeconds, () => f.BothPlay, () =>
        {
            f.ServerClock += 530;
            f.Write("a", "beat");
        });

        f.Run().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("hang");
        Verdict().GetProperty("detail").GetString().Should().Be("b: no beat for 60 s while the server clock moved");
        // Both roles still played when the run ended, so their spans close at the last server clock the rig read.
        var played = f.LastRig!.LastFacts!.Played!;
        played.Should().HaveCount(2).And.OnlyContain(s => s.To > s.From && s.To <= f.ServerClock);
        played[0].To.Should().Be(played[1].To);
    }

    [Test]
    public void Hang_WhenTheClockStandsWithBothPlaying()
    {
        f.ServerClock = 600;
        f.Each(Second, () => f.BothPlay, () => f.Server!.Emit(
            "Simulation paused because some players are too far behind: HarnessB", false));
        f.Each(TenSeconds, () => f.BothPlay, () =>
        {
            f.Write("a", "beat");
            f.Write("b", "beat");
        });

        f.Run().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("hang");
        Verdict().GetProperty("detail").GetString()
            .Should().Be("the server clock stood at 600 for 60 s; too far behind: b");
    }

    [Test]
    public void Paused_WhenTheReferenceOpinionStandsWhileTheClockMoves()
    {
        f.Block = Recordings.CleanBlock.Replace("lastReferenceTick=17970", "lastReferenceTick=600");
        f.Each(TenSeconds, () => f.BothPlay, () =>
        {
            f.ServerClock += 530;
            f.Write("a", "beat");
            f.Write("b", "beat");
        });

        f.Run().Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Be("coverage,paused");
        Verdict().GetProperty("detail").GetString()
            .Should().StartWith("the last reference opinion stood at 600 for 60 s while the clock moved to ");
    }

    [Test]
    public void UnparsedPoll_IsLoggedAndSkipped()
    {
        var withoutEnd = string.Join("\n",
            Recordings.CleanBlock.Split('\n').Where(l => !l.StartsWith("syncstats end", StringComparison.Ordinal)));
        f.Block = withoutEnd;
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Be("coverage");
        File.ReadAllLines(Path.Combine(f.RunDir, "server", "syncstats.log"))
            .Should().Contain(l => l.StartsWith("# unparsed epoch=1 tick=18000", StringComparison.Ordinal));
        var coverage = Verdict().GetProperty("coverage").EnumerateArray().Select(e => e.GetString()).ToList();
        coverage.Should().Contain("no syncstats poll in epoch 1").And.Contain("no final syncstats poll");
    }

    [Test]
    public void JoinPoint_SendsTheConsoleCommandOnceAtItsTick()
    {
        var ended = false;
        f.Each(TenSeconds, () => f.BothPlay, () =>
        {
            if (f.ServerClock < 5400)
            {
                f.ServerClock += 600;
                f.Block = Recordings.CleanBlock.Replace("lastReferenceTick=17970",
                    $"lastReferenceTick={f.ServerClock - 30}");
                f.Write("a", "beat");
                f.Write("b", "beat");
            }
            else if (!ended)
            {
                ended = true;
                BothMarkEnd(5400);
            }
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        var code = f.Run(new RunRequest("joinpoint", "plain", 5400, 3, StandaloneDesyncCheck.Report,
            LaunchMode.Batch, LaunchMode.Batch, false));

        code.Should().Be(0);
        var stdin = f.Server!.Stdin;
        stdin.Count(l => l == "joinpoint").Should().Be(2);
        var first = stdin.IndexOf("joinpoint");
        var firstAt1800 = f.StatusAnswers.First(a => a.Clock >= 1800).StdinIndex;
        var firstAt3600 = f.StatusAnswers.First(a => a.Clock >= 3600).StdinIndex;
        first.Should().BeGreaterThan(firstAt1800).And.BeLessThan(firstAt3600);
        var output = f.Out.ToString();
        output.Should().Contain("console joinpoint for tick 1800 at clock ")
            .And.Contain("console joinpoint for tick 3600 at clock ");
    }

    [Test]
    public void ConsoleAfterEvent_SendsOnceAfterTheDelay()
    {
        var stallAt = (DateTime?)null;
        f.Each(TimeSpan.FromMilliseconds(250), () => f.BothPlay && stallAt == null, () =>
        {
            stallAt = f.Clock.UtcNow;
            f.Write("a", "stall seconds=30 timer=6000");
        });
        var sentAt = new List<TimeSpan>();
        f.Each(TimeSpan.FromMilliseconds(250), () => stallAt != null && f.Server!.Stdin.Count(l => l == "joinpoint") > sentAt.Count,
            () => sentAt.Add(f.Clock.UtcNow - stallAt!.Value));
        f.When(() => stallAt != null && f.Clock.UtcNow - stallAt.Value >= TenSeconds, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        var code = f.Run(new RunRequest("lag-joinpoint", "plain", 18000, 3, StandaloneDesyncCheck.Report,
            LaunchMode.Batch, LaunchMode.Batch, false));

        code.Should().Be(0);

        f.Server!.Stdin.Count(l => l == "joinpoint").Should().Be(1);
        sentAt.Should().ContainSingle();
        sentAt[0].Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1)).And
            .BeLessThanOrEqualTo(TimeSpan.FromSeconds(1.25));
    }

    // Plan U Task 6 (dlc-unsafe-reload): once both roles hold the mark, the rig writes the server's settings.toml again
    // with the new allowUnsafeActions and sends `reload` to the console, once. Before B's mark nothing changes.
    [Test]
    public void ReloadSettingsAfterMark_RewritesTheSettingsAndSendsReloadOnce_AfterBothRolesMark()
    {
        f.EditPlan = p => p with
        {
            Settings = p.Settings with { AllowUnsafeActions = true },
            Actions = [new ReloadSettingsAfterMark("unsafe-off", AllowUnsafeActions: false)],
        };
        string SettingsPath() => Path.Combine(f.RunDir, "server", "settings.toml");
        DateTime? aMarked = null;
        var reloadsBeforeB = -1;
        string? tomlBeforeB = null;
        f.When(() => f.BothPlay, () =>
        {
            aMarked = f.Clock.UtcNow;
            f.Write("a", "mark name=unsafe-off timer=6000");
        });
        f.When(() => aMarked != null && f.Clock.UtcNow - aMarked.Value >= TimeSpan.FromSeconds(2), () =>
        {
            reloadsBeforeB = f.Server!.Stdin.Count(l => l == "reload");
            tomlBeforeB = File.ReadAllText(SettingsPath());
            f.Write("b", "mark name=unsafe-off timer=6000");
        });
        f.When(() => f.Server?.Stdin.Contains("reload") == true, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(0, f.Out.ToString());

        reloadsBeforeB.Should().Be(0);
        tomlBeforeB.Should().Contain("allowUnsafeActions = true\n");
        f.Server!.Stdin.Count(l => l == "reload").Should().Be(1);
        var toml = File.ReadAllText(SettingsPath());
        toml.Should().NotContain("allowUnsafeActions");
        toml.Should().Contain("debugMode = ").And.Contain("standaloneDesyncCheck = ");
        f.Out.ToString().Should().Contain("settings.toml: allowUnsafeActions = false, then console reload after mark unsafe-off");
    }

    private string OwnersGameImage => Path.Combine(f.SteamGame, "RimWorldWin64.exe");

    [Test]
    public void OwnersGameAppearingInTheLoop_StopsBothInstancesAtOnceAndRestoresTheValues()
    {
        DateTime appeared = default;
        f.When(() => f.BothPlay, () =>
        {
            appeared = f.Clock.UtcNow;
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });

        f.Run().Should().Be(2);

        (f.Clock.UtcNow - appeared).Should().BeLessThan(TimeSpan.FromSeconds(5));
        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        f.Game("a")!.Stdin.Should().BeEmpty();
        f.Prefs.Values[Width].Should().Be(3440);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run")
            .And.NotContain("not restored");
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("inconclusive");
        verdict.GetProperty("reason").GetString().Should().Be("owners-game");
        verdict.GetProperty("detail").GetString().Should().Be($"the owner's game runs: {OwnersGameImage}");
    }

    [Test]
    public void OwnersGameAppearingWhileTheInstancesLoad_EndsTheRunBeforeBStarts()
    {
        f.When(() => f.Starts("a") > 0, () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });

        f.Run().Should().Be(2);

        f.Starts("b").Should().Be(0);
        f.Game("a")!.Killed.Should().BeTrue();
        f.Prefs.Values[Width].Should().Be(3440);
        Verdict().GetProperty("reason").GetString().Should().Be("owners-game");
    }

    [Test]
    public void AnotherRigsGameAppearing_EndsTheRunTheSameWay()
    {
        f.When(() => f.BothPlay, () =>
            f.Table.Processes.Add(new ProcessInfo(98, "RimWorldWin64", @"X:\other-rig\RimWorld\RimWorldWin64.exe",
                f.Clock.UtcNow)));

        f.Run().Should().Be(2);

        Verdict().GetProperty("detail").GetString()
            .Should().Be(@"another rig's game runs: X:\other-rig\RimWorld\RimWorldWin64.exe (pid 98)");
    }

    [Test]
    public void RunCommand_DevModeAndFuzz()
    {
        string Text(params string[] args)
        {
            var output = new StringWriter();
            lastCode = RunCommand.Execute(HarnessArgs.Parse(args), output);
            return output.ToString();
        }

        Text("run", "pair-run", "--devmode", "c").Should().Contain("--devmode needs a, b or ab");
        lastCode.Should().Be(3);
        Text("run", "pair-run", "--debugmode").Should()
            .Contain("--debugmode applies to hosted and the economy scenarios");
        lastCode.Should().Be(3);
        Text("run", "hosted", "--devmode", "a").Should().Contain("--devmode applies to rig scenarios");
        lastCode.Should().Be(3);
        Text("run", "pair-run", "--fuzz").Should().Contain("--fuzz belongs to slice S2");
        lastCode.Should().Be(3);
        // An empty root stops a Windows run at the missing harness.toml, before any real process or registry access.
        var emptyRoot = Path.Combine(Path.GetTempPath(), "harness-devmode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyRoot);
        try
        {
            Text("run", "pair-run", "--devmode", "ab", "--root", emptyRoot)
                .Should().NotContain("--devmode needs").And.NotContain("belongs to slice");
        }
        finally
        {
            Directory.Delete(emptyRoot, true);
        }
    }

    private int lastCode;

    [Test]
    public void RunCommand_AcceptsSampleAndRefusesBadUses()
    {
        var output = new StringWriter();
        RunCommand.Execute(HarnessArgs.Parse(new[] { "run", "pair-run", "--sample", "0" }), output).Should().Be(3);
        output.ToString().Should().Contain("--sample needs a positive number");

        output = new StringWriter();
        RunCommand.Execute(HarnessArgs.Parse(new[] { "run", "aa", "--no-digest" }), output).Should().Be(3);
        output.ToString().Should().Contain("--no-digest does not apply to aa");

        output = new StringWriter();
        RunCommand.Execute(HarnessArgs.Parse(new[] { "run", "hook-one-sided", "--no-digest" }), output).Should().Be(3);
        output.ToString().Should().Contain("--no-digest does not apply to hook-one-sided");
    }

    [Test]
    public void RunCommand_RefusesBadCheckpoints()
    {
        var output = new StringWriter();
        RunCommand.Execute(HarnessArgs.Parse(new[] { "run", "pair-run", "--checkpoints", "0" }), output).Should().Be(3);
        output.ToString().Should().Contain("--checkpoints needs a positive number");

        output = new StringWriter();
        HarnessMain.Run(new[] { "run", "pair-run", "--checkpoints" }, output).Should().Be(3);
        output.ToString().Should().Contain("--checkpoints needs a value");

        output = new StringWriter();
        var emptyRoot = Path.Combine(Path.GetTempPath(), "harness-bad-checkpoints-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyRoot);
        try
        {
            var code = RunCommand.Execute(
                HarnessArgs.Parse(new[] { "run", "pair-run", "--checkpoints", "6000", "--root", emptyRoot }), output);
            output.ToString().Should().NotContain("belongs to slice").And.NotContain("--checkpoints needs");
            if (OperatingSystem.IsWindows())
            {
                code.Should().Be(4);
                output.ToString().Should().Contain("refused: harness.toml is missing");
            }
            else
            {
                code.Should().Be(3);
                output.ToString().Should().Contain("run needs Windows");
            }
        }
        finally
        {
            Directory.Delete(emptyRoot, true);
        }
    }

    private static void WriteSha(string runDir, string role, int tick, params string[] lines)
    {
        var dir = Path.Combine(runDir, role, "harness");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"save-{tick}.sha"), string.Join("\n", lines) + "\n");
    }

    private static void WriteTrustedH2(string root, string mod)
    {
        var dir = Path.Combine(root, "runs", "20260101-000000-replay");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "verdict.json"),
            "{\"schema\":2,\"scenario\":\"replay-h2\",\"result\":\"pass\",\"build\":{\"mod\":\"" + mod + "\"}}");
    }

    private static RunRequest CheckpointRequest() => Request("pair-run") with { Checkpoints = 6000 };

    // Plan A holds the two checkpoint tick steps as steps 2 and 3; plan B as steps 2 and 4 (its speed steps sit between).
    private void CheckpointRun(Action<string> files, bool trusted)
    {
        string? runDir = null;
        f.When(() => f.BothPlay, () =>
        {
            runDir = f.RunDir;
            if (trusted) WriteTrustedH2(f.Root, "abc1234");
            files(runDir);
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            f.Write("a", "step n=2 verb=savehash tick=6000");
            f.Write("a", "step n=3 verb=savehash tick=12000");
            f.Write("b", "step n=2 verb=savehash tick=6000");
            f.Write("b", "step n=4 verb=savehash tick=12000");
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
        checkpointRunDir = () => runDir!;
    }

    private Func<string> checkpointRunDir = () => "";

    private JsonElement VerdictOf(string runDir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(runDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    [Test]
    public void Checkpoints_AreComparedAtTheEnd()
    {
        CheckpointRun(dir =>
        {
            WriteSha(dir, "a", 6000, "game/info 11", "world/grid 22", "session 33");
            WriteSha(dir, "b", 6000, "game/info 11", "world/grid 99", "session 33");
            WriteSha(dir, "a", 12000, "game/info 11");
            WriteSha(dir, "b", 12000, "game/info 11");
        }, true);

        f.Run(CheckpointRequest()).Should().Be(1);

        var v = VerdictOf(checkpointRunDir());
        v.GetProperty("result").GetString().Should().Be("desync");
        v.GetProperty("reason").GetString().Should().Be("checkpoint");
        v.GetProperty("findings").EnumerateArray().Select(x => x.GetString()).Should().Contain("checkpoint 6000: world/grid");
        var items = v.GetProperty("checkpoints").GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("tick").GetInt32()).Should().Equal(6000, 12000);
        items[1].GetProperty("equal").GetBoolean().Should().BeTrue();
        v.GetProperty("checkpoints").GetProperty("trusted").GetBoolean().Should().BeTrue();
        v.GetProperty("evidence").EnumerateArray().Select(x => x.GetString()).Should()
            .Contain("a/save-6000.sha").And.Contain("b/save-6000.sha");
    }

    [Test]
    public void Checkpoints_Untrusted_AreInconclusive()
    {
        CheckpointRun(dir =>
        {
            WriteSha(dir, "a", 6000, "world/grid 22");
            WriteSha(dir, "b", 6000, "world/grid 99");
        }, false);

        f.Run(CheckpointRequest()).Should().Be(2);

        VerdictOf(checkpointRunDir()).GetProperty("reason").GetString().Should().Be("checkpoint-untrusted");
    }

    [Test]
    public void Checkpoints_UnfinishedHashAfterTheEndMark_IsAPlanError()
    {
        CheckpointRun(dir =>
        {
            WriteSha(dir, "a", 6000, "game/info 11");
            WriteSha(dir, "b", 6000, "game/info 11");
        }, true);
        f.When(() => f.Signals("a").Contains("end") && f.Signals("b").Contains("end"), () =>
        {
            f.Write("a", "hookerror text=savehash 17999: not finished after 15 s");
            f.Write("b", "hookerror text=savehash 17999: not finished after 15 s");
        });

        f.Run(CheckpointRequest()).Should().Be(3);

        var v = VerdictOf(checkpointRunDir());
        v.GetProperty("result").GetString().Should().Be("error");
        v.GetProperty("reason").GetString().Should().Be("plan");
        v.GetProperty("detail").GetString().Should().Contain("savehash 17999: not finished after 15 s");
    }

    [Test]
    public void Checkpoints_OneSidedFile_IsMissing()
    {
        CheckpointRun(dir => WriteSha(dir, "a", 6000, "world/grid 22"), true);

        f.Run(CheckpointRequest()).Should().Be(2);

        var v = VerdictOf(checkpointRunDir());
        v.GetProperty("reason").GetString().Should().Be("checkpoint-missing");
        var items = v.GetProperty("checkpoints").GetProperty("items").EnumerateArray().ToList();
        items.Should().ContainSingle();
        items[0].GetProperty("missing").GetString().Should().Be("b");
    }

    private static RunRequest Request(string scenario) => new(scenario, "plain", 18000, 3,
        StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false);

    [Test]
    public void PairRun_WithDigests_PassesAndCountsTheTicks()
    {
        f.DefaultDigestLine = false;
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            for (var t = 100; t <= 110; t++)
                foreach (var role in new[] { "a", "b" })
                    f.WriteDigest(role, $"t={t} w={t}:7 m0={t}:9 ids={t}:20");
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(0);

        Verdict().GetProperty("digest").GetProperty("comparedTicks").GetInt32().Should().Be(11);
    }

    [Test]
    public void DigestDifference_EndsTheRunWithDesyncDigest()
    {
        f.DefaultDigestLine = false;
        DateTime? written = null;
        DateTime? ended = null;
        f.When(() => f.BothPlay, () =>
        {
            f.WriteDigest("a", "t=100 w=100:7 m0=600:9 ids=100:20");
            f.WriteDigest("b", "t=100 w=100:7 m0=600:8 ids=100:20");
            written = f.Clock.UtcNow;
        });
        f.When(() => f.Signals("a").Contains("end") && f.Signals("b").Contains("end"), () => ended = f.Clock.UtcNow);
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(1);

        (ended!.Value - written!.Value).Should().BeLessThan(TimeSpan.FromSeconds(2));
        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("desync");
        v.GetProperty("reason").GetString().Should().Be("digest");
        v.GetProperty("digest").GetProperty("firstDiff").GetProperty("tick").GetInt32().Should().Be(100);
        f.Signals("a").Should().Contain("end");
        f.Signals("b").Should().Contain("end");
    }

    [Test]
    public void SkippedFaultStep_IsAPlanError()
    {
        f.When(() => f.BothPlay, () => f.Write("b", "skip n=3 verb=fault-state tick=3000 timer=3105"));
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run(Request("fault-state")).Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("plan");
        Verdict().GetProperty("detail").GetString().Should().Be("b skipped fault-state at tick 3000");
    }

    [Test]
    public void HookError_IsAPlanError()
    {
        f.When(() => f.BothPlay, () => f.Write("a", "hookerror text=boom"));
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("plan");
        Verdict().GetProperty("detail").GetString().Should().Be("a tick hook: boom");
    }

    private void FaultStateRun(bool bRunsIt)
    {
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            if (bRunsIt) f.Write("b", "step n=1 verb=fault-state ok=true");
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    [Test]
    public void TickStepThatNeverRan_IsAPlanError()
    {
        FaultStateRun(false);

        f.Run(Request("fault-state")).Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("plan");
        Verdict().GetProperty("detail").GetString()
            .Should().Be("b never ran tick step 1 (fault-state at tick 3000)");
    }

    [Test]
    public void TickStepThatRan_PassesTheRule()
    {
        FaultStateRun(true);

        f.Run(Request("fault-state")).Should().Be(0);
    }

    [Test]
    public void SkipOfAnotherVerb_IsNoError()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.Write("b", "skip n=5 verb=mark tick=10 timer=20");
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(0);
    }

    [Test]
    public void RestartThatKillsTheServer_EndsAsStopped()
    {
        f.When(() => f.Server != null, () =>
        {
            var inner = f.Server!.OnStdin!;
            f.Server.OnStdin = line => line == "stop" ? Array.Empty<string>() : inner(line);
        });
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.LoadedTick = 9000;
            f.Write("a", "mark name=restart timer=9000");
            f.Write("b", "mark name=restart timer=9000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run(Request("restart")).Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Contain("stopped");
        Verdict().GetProperty("detail").GetString().Should()
            .Be("the server did not stop within 20 s at the restart; its command log may be cut, so a repeated " +
                "timer would compare two histories");
        f.ServerStarts.Should().Be(1);
    }

    [Test]
    public void RunFiles_RecordTheDigestSettings()
    {
        PairRunEnds();

        f.Run();

        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain($"digestA={Path.Combine(f.RunDir, "a", "harness", "digest.log")}")
            .And.Contain("sampleA=600")
            .And.Contain($"digestB={Path.Combine(f.RunDir, "b", "harness", "digest.log")}")
            .And.Contain("sampleB=600");
    }

    [Test]
    public void RunFiles_ShowOffForTheSampleOfARoleWithoutADigest()
    {
        PairRunEnds();

        f.Run(Request("hook-one-sided"));

        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain("sampleA=600").And.Contain("digestB=off").And.Contain("sampleB=off");
    }

    [Test]
    public void DevMode_ShowsInThePlanAndTheVerdictProfile()
    {
        PairRunEnds();

        f.Run(Request("pair-run") with { DevMode = "a" }).Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "a", "harness", "plan.txt"))
            .Should().Contain("when playing do devmode 1");
        File.ReadAllText(Path.Combine(f.RunDir, "b", "harness", "plan.txt")).Should().NotContain("devmode");
        var devMode = Verdict().GetProperty("profile").GetProperty("devMode");
        devMode.GetProperty("a").GetBoolean().Should().BeTrue();
        devMode.GetProperty("b").GetBoolean().Should().BeFalse();
    }

    [Test]
    public void MalformedSaveIgnoreList_EndsTheCheckpointRunAsAPlanError()
    {
        File.WriteAllText(Path.Combine(f.ExeDir, SaveIgnoreList.FileName), "no bar in this line\n");
        CheckpointRun(dir =>
        {
            WriteSha(dir, "a", 6000, "world/grid 22");
            WriteSha(dir, "b", 6000, "world/grid 99");
        }, true);

        f.Run(CheckpointRequest()).Should().Be(3);

        var v = VerdictOf(checkpointRunDir());
        v.GetProperty("result").GetString().Should().Be("error");
        v.GetProperty("reason").GetString().Should().Be("plan");
        v.GetProperty("detail").GetString().Should().Be("save-ignore.txt: line 1: expected '<why> | <regex>'");
    }

    [Test]
    public void OwnersGameAppearingInTheGraceLoop_KillsEveryProcessAtOnceAndRestoresTheValues()
    {
        // The instances ignore the end signal, so the grace loop runs for its full 20 s unless the game is noticed.
        DateTime appeared = default;
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.When(() => f.Signals("a").Contains("end") && f.Signals("b").Contains("end"), () =>
        {
            appeared = f.Clock.UtcNow;
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });
        DateTime killed = default;
        f.When(() => f.Game("a") is { Killed: true }, () => killed = f.Clock.UtcNow);

        f.Run();

        (killed - appeared).Should().BeLessThan(TimeSpan.FromSeconds(10));
        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        var verdict = VerdictOf(f.RunDir);
        verdict.GetProperty("result").GetString().Should().Be("inconclusive");
        verdict.GetProperty("reason").GetString().Should().Be("owners-game");
        f.Server!.Stdin.Should().NotContain("stop");
        f.Prefs.Values[Width].Should().Be(3440);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run");
    }

    [Test]
    public void RunCommand_RefusesAnUnknownScenarioAndAnUnknownFlag()
    {
        foreach (var args in new[] { new[] { "run", "nope" }, new[] { "run", "pair-run", "--bogus" }, new[] { "run" } })
        {
            var output = new StringWriter();

            RunCommand.Execute(HarnessArgs.Parse(args), output).Should().Be(3);
            output.ToString().Should().Contain("usage: mp-harness run");
        }
    }

    [Test]
    public void RunCommand_AcceptsTheRejoinAndRestartScenarios()
    {
        foreach (var scenario in new[] { "rejoin", "restart" })
        {
            var output = new StringWriter();

            var code = RunCommand.Execute(HarnessArgs.Parse(new[] { "run", scenario, "--ticks", "0" }), output);

            code.Should().Be(3);
            output.ToString().Should().Contain("--ticks needs a positive number").And.NotContain("unknown scenario");
        }
    }
}
