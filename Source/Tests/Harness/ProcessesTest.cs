using System.Text.RegularExpressions;
using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class ProcessesTest
{
    private string temp = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-proc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private static string SleepBinary => File.Exists("/bin/sleep") ? "/bin/sleep" : "/usr/bin/sleep";

    private string CopySleepUnderRoot()
    {
        var bin = Path.Combine(temp, "bin");
        Directory.CreateDirectory(bin);
        var copy = Path.Combine(bin, "sleep");
        File.Copy(SleepBinary, copy);
        File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                   | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                                   | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        return copy;
    }

    private static void KillQuietly(IChildProcess child)
    {
        child.Kill();
        child.WaitForExit(TimeSpan.FromSeconds(5));
        child.Dispose();
    }

    [Test]
    public void PidFile_RoundTrips()
    {
        var path = Path.Combine(temp, "pids");
        var file = new PidFile(path);
        var a = new FakeChild("/x/a.exe", new DateTime(2026, 11, 15, 9, 30, 1, 123, DateTimeKind.Utc));
        var b = new FakeChild("/x/b|odd.exe", new DateTime(2026, 11, 15, 9, 31, 2, DateTimeKind.Utc));

        file.Add("a", a);
        file.Add("server", b);

        PidFile.Read(path).Should().Equal(
            new PidRow("a", a.Id, a.ImagePath, a.StartTimeUtc),
            new PidRow("server", b.Id, b.ImagePath, b.StartTimeUtc));
        PidFile.Read(Path.Combine(temp, "missing")).Should().BeEmpty();
    }

    [Test]
    public void RunLock_IsExclusive()
    {
        var path = Path.Combine(temp, "harness.lock");
        var first = RunLock.TryAcquire(path);
        first.Should().NotBeNull();

        RunLock.TryAcquire(path).Should().BeNull();

        first!.Dispose();
        var again = RunLock.TryAcquire(path);
        again.Should().NotBeNull();
        again!.Dispose();
    }

    [Test]
    public void Clean_EndsAProcessWhoseIdImageAndStartTimeMatch()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = new ProcessRunner().Start(CopySleepUnderRoot(), new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var pids = Path.Combine(temp, "pids");
            new PidFile(pids).Add("a", child);

            var lines = Cleaner.Clean(new SystemProcessTable(), PidFile.Read(pids), temp);

            lines.Should().Equal($"ended a pid {child.Id}");
            child.WaitForExit(TimeSpan.FromSeconds(5)).Should().BeTrue();
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void Clean_SkipsAReusedId()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = new ProcessRunner().Start(CopySleepUnderRoot(), new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var row = new PidRow("a", child.Id, child.ImagePath, child.StartTimeUtc - TimeSpan.FromHours(1));

            var lines = Cleaner.Clean(new SystemProcessTable(), new[] { row }, temp);

            lines.Should().ContainSingle().Which.Should().EndWith("started at a different time (id reused)");
            child.HasExited.Should().BeFalse();
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void Clean_SkipsAProcessOutsideTheRoot()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = new ProcessRunner().Start(SleepBinary, new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var row = new PidRow("a", child.Id, child.ImagePath, child.StartTimeUtc);

            var lines = Cleaner.Clean(new SystemProcessTable(), new[] { row }, temp);

            lines.Should().ContainSingle().Which.Should().EndWith("outside the root");
            child.HasExited.Should().BeFalse();
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void Clean_ReportsGoneAndDifferingImages()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(7, "x", "/other/x", new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc)));
        var start = new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);

        var lines = Cleaner.Clean(table,
            new[] { new PidRow("g", 6, "/r/x", start), new PidRow("i", 7, "/r/x", start) }, "/r");

        lines.Should().Equal("skipped g pid 6: gone", "skipped i pid 7: image differs");
        table.Killed.Should().BeEmpty();
    }

    [TestCase("RimWorldWin64", "RimWorldWin64", true)]
    [TestCase("rimworldwin64", "RimWorldWin64", true)]
    [TestCase("RimWorldWin64.exe", "RimWorldWin64", true)]
    [TestCase("RIMWORLDWIN64.EXE", "RimWorldWin64", true)]
    [TestCase("RimWorldWin64", "RimWorldWin64.exe", true)]
    [TestCase("RimWorldWin32", "RimWorldWin64", false)]
    [TestCase("RimWorldWin64x", "RimWorldWin64", false)]
    [TestCase("RimWorldWin64", "RimWorldWin64x", false)]
    [TestCase("RimWorld", "RimWorldWin64", false)]
    public void ProcessNames_Same_IgnoresCaseAndATrailingExe(string asked, string actual, bool expected) =>
        ProcessNames.Same(asked, actual).Should().Be(expected);

    private IChildProcess StartSleep() =>
        new ProcessRunner().Start(CopySleepUnderRoot(), new[] { "30" }, new Dictionary<string, string>(), null);

    [Test]
    public void SystemProcessTable_Named_FindsTheChildWithImageAndStartTime()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = StartSleep();
        try
        {
            var found = new SystemProcessTable().Named("sleep").Single(p => p.Id == child.Id);

            found.Name.Should().Be("sleep");
            found.ImagePath.Should().Be(child.ImagePath);
            found.StartTimeUtc.Should().NotBeNull();
            (found.StartTimeUtc!.Value - child.StartTimeUtc).Duration().Should().BeLessThan(TimeSpan.FromSeconds(1));
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void SystemProcessTable_ById_ReturnsNullForAnIdNoProcessHolds()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var pidMax = int.Parse(File.ReadAllText("/proc/sys/kernel/pid_max").Trim());

        new SystemProcessTable().ById(pidMax + 1).Should().BeNull();
    }

    [Test]
    public void SystemProcessTable_Collect_SkipsAProcessThatEndsWhileItIsRead()
    {
        var processes = new[]
        {
            System.Diagnostics.Process.GetCurrentProcess(), System.Diagnostics.Process.GetCurrentProcess(),
            System.Diagnostics.Process.GetCurrentProcess(),
        };
        var calls = 0;

        var found = SystemProcessTable.Collect(processes, _ =>
        {
            if (++calls == 2) throw new InvalidOperationException("ended");
            return new ProcessInfo(calls, "x", null, null);
        });

        found.Select(p => p.Id).Should().Equal(1, 3);
    }

    [Test]
    public void SystemProcessTable_Named_IgnoresCaseAndATrailingExe()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = StartSleep();
        try
        {
            var table = new SystemProcessTable();
            table.Named("SLEEP").Select(p => p.Id).Should().Contain(child.Id);
            table.Named("sleep.exe").Select(p => p.Id).Should().Contain(child.Id);
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void SystemProcessTable_Named_ReturnsNothingForAnUnusedName()
    {
        new SystemProcessTable().Named("no-such-process-" + Guid.NewGuid().ToString("N")).Should().BeEmpty();
    }

    [Test]
    public void SystemProcessTable_ById_FindsTheChildAndReturnsNullAfterItExited()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = StartSleep();
        var table = new SystemProcessTable();
        try
        {
            var found = table.ById(child.Id);

            found.Should().NotBeNull();
            found!.Id.Should().Be(child.Id);
            found.ImagePath.Should().Be(child.ImagePath);
            found.StartTimeUtc.Should().NotBeNull();
        }
        finally { KillQuietly(child); }

        table.ById(child.Id).Should().BeNull();
    }

    private static readonly DateTime RowStart = new(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);

    // A process whose image cannot be read gets its own line (A204: run 225 read as a path mismatch).
    [Test]
    public void Clean_ReportsAnUnreadableImageApartFromADifferingOne()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", null, RowStart));
        table.Processes.Add(new ProcessInfo(6, "x", "/other/x", RowStart));

        Cleaner.Clean(table, new[] { new PidRow("u", 5, "/r/x", RowStart), new PidRow("d", 6, "/r/x", RowStart) }, "/r")
            .Should().Equal("skipped u pid 5: image unreadable", "skipped d pid 6: image differs");
        table.Killed.Should().BeEmpty();
    }

    [Test]
    public void Clean_NamesAReusedIdByTheReasonTheSelftestLooksFor()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/r/x", RowStart + TimeSpan.FromHours(1)));

        Cleaner.ReusedId.Should().Be("started at a different time (id reused)");
        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/r/x", RowStart) }, "/r")
            .Should().Equal("skipped a pid 5: " + Cleaner.ReusedId);
    }

    [Test]
    public void Clean_ReadsEachRowByIdOnly()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/r/x", RowStart));

        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/r/x", RowStart), new PidRow("b", 6, "/r/x", RowStart) }, "/r")
            .Should().Equal("ended a pid 5", "skipped b pid 6: gone");

        table.Reads.Should().Equal("id:5", "id:6");
    }

    [Test]
    public void Clean_SkipsAnImageOutsideTheRootAndATimeOffByMoreThanASecond()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/o/x", RowStart));
        table.Processes.Add(new ProcessInfo(6, "x", "/r/x", RowStart + TimeSpan.FromSeconds(5)));
        table.Processes.Add(new ProcessInfo(7, "x", "/r/x", null));
        table.Processes.Add(new ProcessInfo(8, "x", "/r/x", RowStart + TimeSpan.FromMilliseconds(900)));

        var lines = Cleaner.Clean(table, new[]
        {
            new PidRow("o", 5, "/o/x", RowStart), new PidRow("t", 6, "/r/x", RowStart),
            new PidRow("n", 7, "/r/x", RowStart), new PidRow("c", 8, "/r/x", RowStart),
        }, "/r");

        lines.Should().Equal("skipped o pid 5: outside the root",
            "skipped t pid 6: started at a different time (id reused)",
            "skipped n pid 7: started at a different time (id reused)", "ended c pid 8");
        table.Killed.Should().Equal(8);
    }

    [Test]
    public void FakeTable_RunsOnReadInsideNamedAndById()
    {
        var table = new FakeProcessTable();
        var calls = 0;
        table.OnRead = () => calls++;

        table.Named("x");
        table.ById(1);

        calls.Should().Be(2);
    }

    [Test]
    public void Clean_SkipsAProcessThatStartedLongBeforeTheRowsTime()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/r/x", RowStart - TimeSpan.FromSeconds(5)));

        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/r/x", RowStart) }, "/r")
            .Should().Equal("skipped a pid 5: started at a different time (id reused)");
        table.Killed.Should().BeEmpty();
    }

    [Test]
    public void Clean_EndsAProcessStartedExactlyASecondFromTheRowsTime()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/r/x", RowStart + TimeSpan.FromSeconds(1)));
        table.Processes.Add(new ProcessInfo(6, "x", "/r/x", RowStart - TimeSpan.FromSeconds(1)));

        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/r/x", RowStart), new PidRow("b", 6, "/r/x", RowStart) }, "/r")
            .Should().Equal("ended a pid 5", "ended b pid 6");
    }

    [Test]
    public void Clean_IgnoresTheCaseOfTheRootInTheImagePath()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/R/x", RowStart));

        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/R/x", RowStart) }, "/r")
            .Should().Equal("ended a pid 5");
    }

    [Test]
    public void Clean_ReportsGoneWhenTheKillFails()
    {
        var table = new FakeProcessTable();
        table.Processes.Add(new ProcessInfo(5, "x", "/r/x", RowStart));
        table.KillRefused.Add(5);

        Cleaner.Clean(table, new[] { new PidRow("a", 5, "/r/x", RowStart) }, "/r")
            .Should().Equal("skipped a pid 5: gone");
    }

    [Test]
    public void ProcessRunner_ImagePath_IsTheResolvedPath()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = new ProcessRunner().Start("/bin/sleep", new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var live = new SystemProcessTable().ById(child.Id)!;

            child.ImagePath.Should().Be(live.ImagePath);
        }
        finally { KillQuietly(child); }
    }

    /// A runner whose first reads answer no image, as the OS does for a moment after a start (on Linux Process.Start
    /// returns once the child is past exec, and /proc/<pid>/maps lists the new binary a little later).
    private static ProcessRunner RunnerWithALateImage(int emptyReads, Action? onRead = null)
    {
        var reads = 0;
        return new ProcessRunner(process =>
        {
            onRead?.Invoke();
            return ++reads <= emptyReads ? null : ProcessRunner.ReadImage(process);
        });
    }

    /// A link to the copied sleep, so the path the child is started by differs from the path the OS resolves. The
    /// link is named sleep too, since a multicall binary picks its applet by that name.
    private string LinkToSleepUnderRoot()
    {
        var link = Path.Combine(temp, "link", "sleep");
        Directory.CreateDirectory(Path.Combine(temp, "link"));
        File.CreateSymbolicLink(link, CopySleepUnderRoot());
        return link;
    }

    [Test]
    public void ProcessRunner_Start_WaitsForAnImageTheOsDoesNotReportYet()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var link = LinkToSleepUnderRoot();
        var reads = 0;

        var child = RunnerWithALateImage(3, () => reads++).Start(link, new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var live = new SystemProcessTable().ById(child.Id)!;

            live.ImagePath.Should().NotBeNull().And.NotBe(link);
            child.ImagePath.Should().Be(live.ImagePath);
            reads.Should().BeGreaterThanOrEqualTo(4);
        }
        finally { KillQuietly(child); }
    }

    // CI run 225 (A204): Clean answered "image differs" for a child it had just started. This case plays the half a
    // fake reader can play: the row held the started path. The other half, a live read with no image right after
    // Start, cannot be forced from a test; it cannot happen once Start has seen the image, because the kernel maps the
    // binary before anything else and the mapping stays.
    [Test]
    public void Clean_EndsAChildWhoseImageTheOsDidNotReportAtFirst()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var child = RunnerWithALateImage(3).Start(LinkToSleepUnderRoot(), new[] { "30" }, new Dictionary<string, string>(), null);
        try
        {
            var pids = Path.Combine(temp, "pids");
            new PidFile(pids).Add("a", child);

            var lines = Cleaner.Clean(new SystemProcessTable(), PidFile.Read(pids), temp);

            lines.Should().Equal($"ended a pid {child.Id}");
            child.WaitForExit(TimeSpan.FromSeconds(5)).Should().BeTrue();
        }
        finally { KillQuietly(child); }
    }

    [Test]
    public void ProcessRunner_Start_DoesNotWaitForTheImageOfAChildThatExited()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var copy = CopySleepUnderRoot();
        var reads = 0;
        // The first read comes back once the child has exited, so a second read means Start went on waiting.
        var runner = new ProcessRunner(process =>
        {
            process.WaitForExit(TimeSpan.FromSeconds(10));
            reads++;
            return null;
        });

        var child = runner.Start(copy, new[] { "0" }, new Dictionary<string, string>(), null);
        try
        {
            reads.Should().Be(1);
            child.ImagePath.Should().Be(copy);
        }
        finally { KillQuietly(child); }
    }

    // A Process object keeps the module list of its first read. The shell's image is read first; after the exec the
    // same object has to report the new image, or a wait on an empty first read never ends before its timeout.
    [Test]
    public void ProcessRunner_ReadImage_ReadsAfreshOnEachCall()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux only");
        var copy = CopySleepUnderRoot();
        var info = new System.Diagnostics.ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardInput = true };
        foreach (var arg in new[] { "-c", "read line; exec \"$0\" 30", copy }) info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        try
        {
            var bound = TimeSpan.FromSeconds(10);
            string? Await(Func<string?, bool> wanted) => StartedImage.Wait(
                () => ProcessRunner.ReadImage(process) is { } image && wanted(image) ? image : null,
                () => process.HasExited, new SystemClock(), bound, StartedImage.Poll);

            var shell = Await(_ => true);
            shell.Should().NotBeNull().And.NotBe(copy);

            process.StandardInput.WriteLine("go");

            Await(image => image != shell).Should().Be(copy);
        }
        finally
        {
            process.Kill(true);
            process.WaitForExit(TimeSpan.FromSeconds(5));
        }
    }

    private static readonly TimeSpan ImagePoll = TimeSpan.FromMilliseconds(5);

    [Test]
    public void StartedImage_Wait_ReturnsTheFirstImageAndSleepsBetweenReads()
    {
        var clock = new FakeClock();
        var answers = new Queue<string?>(new[] { null, null, "/r/x", "/r/late" });

        StartedImage.Wait(answers.Dequeue, () => false, clock, TimeSpan.FromSeconds(5), ImagePoll).Should().Be("/r/x");

        answers.Should().Equal("/r/late");
        clock.Sleeps.Should().Be(2);
    }

    [Test]
    public void StartedImage_Wait_DoesNotSleepWhenTheImageIsThereAtOnce()
    {
        var clock = new FakeClock();

        StartedImage.Wait(() => "/r/x", () => false, clock, TimeSpan.FromSeconds(5), ImagePoll).Should().Be("/r/x");

        clock.Sleeps.Should().Be(0);
    }

    [Test]
    public void StartedImage_Wait_GivesUpWhenTheProcessHasExited()
    {
        var clock = new FakeClock();
        var reads = 0;

        StartedImage.Wait(() => { reads++; return null; }, () => true, clock, TimeSpan.FromSeconds(5), ImagePoll)
            .Should().BeNull();

        reads.Should().Be(1);
        clock.Sleeps.Should().Be(0);
    }

    [Test]
    public void StartedImage_Wait_GivesUpAtTheTimeout()
    {
        var clock = new FakeClock();
        var start = clock.UtcNow;
        var reads = 0;

        StartedImage.Wait(() => { reads++; return null; }, () => false, clock, TimeSpan.FromMilliseconds(20), ImagePoll)
            .Should().BeNull();

        reads.Should().Be(5);
        (clock.UtcNow - start).Should().Be(TimeSpan.FromMilliseconds(20));
    }

    [Test]
    public void StartedImage_Wait_ReadsOnceWithNoTimeout()
    {
        var clock = new FakeClock();
        var reads = 0;

        StartedImage.Wait(() => { reads++; return null; }, () => false, clock, TimeSpan.Zero, ImagePoll)
            .Should().BeNull();
        StartedImage.Wait(() => "/r/x", () => false, clock, TimeSpan.Zero, ImagePoll).Should().Be("/r/x");

        reads.Should().Be(1);
        clock.Sleeps.Should().Be(0);
    }

    // On Windows Start reads the image once, as before A204: the runtime retries that read itself, and a pid row
    // written later would leave a starting game unlisted for another run's foreign game look.
    [Test]
    public void StartedImage_TimeoutOn_WaitsOffWindowsOnly()
    {
        StartedImage.TimeoutOn(windows: true).Should().Be(TimeSpan.Zero);
        StartedImage.TimeoutOn(windows: false).Should().Be(TimeSpan.FromSeconds(5));
        StartedImage.Timeout.Should().Be(StartedImage.TimeoutOn(OperatingSystem.IsWindows()));
    }

    [Test]
    public void StartedImage_Wait_TakesAnImageReadAtTheTimeout()
    {
        var clock = new FakeClock();
        var answers = new Queue<string?>(new[] { null, null, null, null, "/r/x" });

        StartedImage.Wait(answers.Dequeue, () => false, clock, TimeSpan.FromMilliseconds(20), ImagePoll)
            .Should().Be("/r/x");
    }

    [Test]
    public void LogTail_ReturnsCompleteLinesOnly()
    {
        var path = Path.Combine(temp, "log.txt");
        var tail = new LogTail(path);
        tail.ReadNew().Should().BeEmpty();

        File.WriteAllText(path, "a\nb");
        tail.ReadNew().Should().Equal("a");

        File.AppendAllText(path, "c\n");
        tail.ReadNew().Should().Equal("bc");
    }

    [Test]
    public void LogTail_FromEnd_SkipsTheLinesAlreadyThere()
    {
        var path = Path.Combine(temp, "log.txt");
        File.WriteAllText(path, "old\n");
        var tail = new LogTail(path, fromEnd: true);

        File.AppendAllText(path, "new\n");

        tail.ReadNew().Should().Equal("new");
    }

    private ServerProcess StartServer(FakeProcessRunner runner, FakeChild child, out string logPath)
    {
        logPath = Path.Combine(temp, "server", "server.log");
        return ServerProcess.Start(runner, "/builds/x/server/Server.exe", "/data", logPath,
            new PidFile(Path.Combine(temp, "pids")));
    }

    [Test]
    public void ServerProcess_StampsLinesAndHoldsStdin()
    {
        var child = new FakeChild();
        child.OnStdin = line => new[] { "echo " + line };
        var runner = new FakeProcessRunner((_, _) => child);
        using var server = StartServer(runner, child, out var logPath);

        server.Send("status");
        child.Emit("boom", true);

        var log = File.ReadAllLines(logPath);
        log.Should().Contain(l => Regex.IsMatch(l, @"^\d\d:\d\d:\d\d\.\d{3} > status$"));
        log.Should().Contain(l => Regex.IsMatch(l, @"^\d\d:\d\d:\d\d\.\d{3} echo status$"));
        log.Should().Contain(l => Regex.IsMatch(l, @"^\d\d:\d\d:\d\d\.\d{3} ERR boom$"));
        child.Stdin.Should().Equal("status");
        var start = runner.Starts.Should().ContainSingle().Subject;
        start.Env.Should().Contain("MP_REQUIRE_SETTINGS", "1");
        start.Env.Should().Contain("MP_SERVER_DATA", "/data");
        start.Remove.Should().Equal("MP_RESTORE", "MP_CTL_SOCKET");
    }

    [Test]
    public void ServerProcess_Drain_ReturnsLinesInOrderOnce()
    {
        var child = new FakeChild();
        using var server = StartServer(new FakeProcessRunner((_, _) => child), child, out _);

        child.Emit("x", false);
        child.Emit("Loaded state from Saved/ directory (1 maps) at tick 0", false);
        child.Emit("y", false);

        var lines = server.Drain();
        lines.Select(l => l.Text).Should().Equal("x", "Loaded state from Saved/ directory (1 maps) at tick 0", "y");
        lines.Should().OnlyContain(l => !l.IsError);
        server.Drain().Should().BeEmpty();
    }

    [Test]
    public void ServerProcess_Stop_ReturnsTrueWhenTheServerExits()
    {
        var child = new FakeChild();
        child.OnStdin = line =>
        {
            if (line == "stop") child.Exit(0);
            return Array.Empty<string>();
        };
        using var server = StartServer(new FakeProcessRunner((_, _) => child), child, out _);
        var clock = new FakeClock();
        var before = clock.UtcNow;

        server.Stop(clock, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250)).Should().BeTrue();

        child.Killed.Should().BeFalse();
        (clock.UtcNow - before).Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [Test]
    public void ServerProcess_Stop_KillsAfterTheGrace()
    {
        var child = new FakeChild();
        using var server = StartServer(new FakeProcessRunner((_, _) => child), child, out _);
        var clock = new FakeClock();
        var before = clock.UtcNow;

        server.Stop(clock, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250)).Should().BeFalse();

        child.Killed.Should().BeTrue();
        (clock.UtcNow - before).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(20));
    }

    private (InstanceSpec Spec, string HarnessDir) GameSpec()
    {
        var harness = Path.Combine(temp, "run", "a", "harness");
        Directory.CreateDirectory(harness);
        var spec = new InstanceSpec("a", Path.Combine(temp, "run", "a", "data"), "Alice", "127.0.0.1:30512",
            Path.Combine(harness, "plan.txt"), LaunchMode.Batch);
        return (spec, harness);
    }

    [Test]
    public void GameProcess_PassesTheLaunchLine_ReadsEventsAndSignals()
    {
        var (spec, harness) = GameSpec();
        var profile = new LaunchProfile("1.6.4871 rev590", Path.Combine(temp, "game", "RimWorldWin64.exe"));
        var child = new FakeChild();
        var runner = new FakeProcessRunner((_, _) => child);

        using var game = GameProcess.Start(runner, profile, spec, new PidFile(Path.Combine(temp, "pids")), "BelowNormal", 0xF);

        var start = runner.Starts.Should().ContainSingle().Subject;
        start.Exe.Should().Be(profile.Executable);
        start.Args.Should().Equal(profile.Arguments(spec));
        start.Remove.Should().Equal("MultiplayerRestartConnect");
        child.AppliedPriority.Should().Be("BelowNormal");
        child.AppliedAffinity.Should().Be(0xF);

        var events = Path.Combine(harness, "events.log");
        File.WriteAllText(events, "2026-11-15T09:30:00.000Z boot\n2026-11-15T09:30:01.000Z playing timer=0\n");
        game.ReadEvents().Select(e => e.Name).Should().Equal("boot", "playing");
        game.ReadEvents().Should().BeEmpty();

        File.AppendAllText(events, "not an event line\n");
        game.ReadEvents().Should().BeEmpty();
        game.BadLines.Should().Be(1);

        game.Signal("end");
        File.ReadAllLines(Path.Combine(harness, "signals.txt")).Should().Equal("end");
    }

    [Test]
    public void GameProcess_Resumed_SkipsTheOldEvents()
    {
        var (spec, harness) = GameSpec();
        var events = Path.Combine(harness, "events.log");
        File.WriteAllText(events, "2026-11-15T09:30:00.000Z boot\n2026-11-15T09:30:01.000Z playing timer=0\n" +
                                  "2026-11-15T09:30:02.000Z done\n");
        var profile = new LaunchProfile("1.6", Path.Combine(temp, "game", "RimWorldWin64.exe"));
        var runner = new FakeProcessRunner((_, _) => new FakeChild());

        using var game = GameProcess.Start(runner, profile, spec, new PidFile(Path.Combine(temp, "pids")), "Normal", 0,
            resumeEvents: true);

        game.ReadEvents().Should().BeEmpty();
        File.AppendAllText(events, "2026-11-15T09:31:00.000Z boot\n");
        game.ReadEvents().Select(e => e.Name).Should().Equal("boot");
    }

    [Test]
    public void PruneRuns_KeepsRunTxtAndVerdictOfOldPassingRuns()
    {
        var layout = new RunLayout(temp);
        var oldPass = MakeRun(layout, "20261101-100000-smoke", "pass");
        var oldDesync = MakeRun(layout, "20261101-110000-smoke", "desync");
        var newPass = MakeRun(layout, "20261114-100000-smoke", "pass");

        var lines = Cleaner.PruneRuns(layout, new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc), TimeSpan.FromDays(7));

        lines.Should().Equal("pruned 20261101-100000-smoke");
        Directory.GetFileSystemEntries(oldPass).Select(Path.GetFileName).OrderBy(n => n).Should()
            .Equal("run.txt", "verdict.json");
        Directory.GetFileSystemEntries(oldDesync).Should().HaveCount(4);
        Directory.GetFileSystemEntries(newPass).Should().HaveCount(4);
    }

    private static string MakeRun(RunLayout layout, string name, string result)
    {
        var dir = Path.Combine(layout.RunsDir, name);
        Directory.CreateDirectory(Path.Combine(dir, "server"));
        File.WriteAllText(Path.Combine(dir, "run.txt"), "run");
        File.WriteAllText(Path.Combine(dir, "verdict.json"), "{ \"result\": \"" + result + "\" }");
        File.WriteAllText(Path.Combine(dir, "pids"), "");
        return dir;
    }

    [Test]
    public void CleanVerb_RefusesWhileTheLockIsHeld_AndPrintsLinesOtherwise()
    {
        var root = Path.Combine(temp, "root");
        var layout = new RunLayout(root);
        var run = MakeRun(layout, "20261114-100000-smoke", "pass");
        File.WriteAllText(Path.Combine(run, "pids"), "a|999999|/nowhere/x|2026-11-15T09:30:00.0000000Z\n");

        using (RunLock.TryAcquire(layout.LockPath))
        {
            var refused = new StringWriter();
            HarnessMain.Run(new[] { "clean", "--root", root }, refused).Should().Be(ExitCodes.Refused);
        }

        var output = new StringWriter();
        HarnessMain.Run(new[] { "clean", "--root", root }, output).Should().Be(ExitCodes.Pass);
        output.ToString().Should().Contain("skipped a pid 999999: gone");
    }

    // clean keeps today's exclusive harness.lock, so it never ends a live batch slot's processes
    // (design-parallel-rig.md section 10).
    [Test]
    public void Clean_IsRefusedWhileABatchSlotIsHeld()
    {
        var root = Path.Combine(temp, "root");
        var layout = new RunLayout(root);

        using (RunSlots.TryTake(layout, SlotKind.Batch, 2, out _))
        {
            var refused = new StringWriter();
            HarnessMain.Run(new[] { "clean", "--root", root }, refused).Should().Be(ExitCodes.Refused);
            refused.ToString().Should().Contain("is held by a running harness");
        }

        HarnessMain.Run(new[] { "clean", "--root", root }, new StringWriter()).Should().Be(ExitCodes.Pass);
    }
}
