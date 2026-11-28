using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class GuardTest
{
    private const string Version = "1.6.4871";
    private string temp = null!;
    private string steam = null!;
    private RunLayout layout = null!;
    private FakeProcessTable processes = null!;
    private static readonly DateTime Noon = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Local);

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-guard-" + Guid.NewGuid().ToString("N"));
        steam = Path.Combine(temp, "steam");
        Directory.CreateDirectory(steam);
        File.WriteAllText(Path.Combine(steam, "Version.txt"), "1.6.4871 rev590\n");
        layout = new RunLayout(Path.Combine(temp, "root"));
        Directory.CreateDirectory(layout.GameDir(Version));
        File.WriteAllText(Path.Combine(layout.GameDir(Version), "Version.txt"), "1.6.4871 rev590\n");
        File.WriteAllText(layout.ConfigPath, Toml());
        processes = new FakeProcessTable();
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private string Toml(string extra = "") => $"steamGame = '{steam}'\n{extra}";

    private HarnessConfig Config(string extra = "") => HarnessConfig.Parse(Toml(extra));

    private static GuardRequest Request(int instances = 2, bool windowed = false, int minutes = 8) =>
        new(instances, windowed, minutes, Version);

    private IReadOnlyList<string> Check(GuardRequest request, HarnessConfig? config, DateTime? now = null) =>
        Guard.Check(layout, config, request, processes, now ?? Noon);

    [Test]
    public void Check_AllowsAStaleCopyForAReplayMadeOnTheCopysVersion()
    {
        File.WriteAllText(Path.Combine(steam, "Version.txt"), "1.6.4900 rev600\n");

        var lines = Check(Request() with { ReplayGame = "1.6.4871 rev590" }, Config());

        lines.Should().NotContain(l => l.Contains("stale"));
    }

    [Test]
    public void Check_RefusesAStaleCopyForAReplayOfAnotherVersion()
    {
        File.WriteAllText(Path.Combine(steam, "Version.txt"), "1.6.4900 rev600\n");

        var lines = Check(Request() with { ReplayGame = "1.6.4800 rev1" }, Config());

        lines.Should().Contain(l => l.StartsWith("the game copy is stale", StringComparison.Ordinal));
    }

    [Test]
    public void Allows_AShortBatchRun() => Check(Request(), Config()).Should().BeEmpty();

    [Test]
    public void Refuses_WhenBusyFileExists()
    {
        File.WriteAllText(layout.BusyPath, "");
        Check(Request(), Config()).Should().Contain($"BUSY exists at {layout.BusyPath}");
    }

    [Test]
    public void Refuses_WithoutHarnessToml()
    {
        File.Delete(layout.ConfigPath);
        Check(Request(), null).Should().Equal($"harness.toml is missing at {layout.ConfigPath}");
    }

    [Test]
    public void Refuses_WhenABusyProcessRuns()
    {
        processes.Processes.Add(new ProcessInfo(7, "renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));
        Check(Request(), Config("busyProcesses = [\"renderjob\"]")).Should()
            .Equal("a busy process runs: renderjob (pid 7)");
    }

    // The default list is empty, so a harness.toml without the key names no busy process and reads only the game.
    [Test]
    public void Allows_AnyProcessWithTheDefaultBusyList()
    {
        processes.Processes.Add(new ProcessInfo(7, "renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));

        Check(Request(), Config()).Should().BeEmpty();

        processes.Reads.Should().Equal("named:RimWorldWin64");
    }

    [Test]
    public void Refuses_WhenAnotherRigsGameRuns()
    {
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", @"X:\other-rig\RimWorld\RimWorldWin64.exe",
            DateTime.UtcNow));
        processes.Processes.Add(new ProcessInfo(9, "rimworldwin64", null, DateTime.UtcNow));
        Check(Request(), Config()).Should().Equal(
            @"another rig's game runs: X:\other-rig\RimWorld\RimWorldWin64.exe (pid 8)",
            "another rig's game runs: unreadable image (pid 9)");
    }

    [Test]
    public void Refuses_WhileTheOwnersSteamGameRuns()
    {
        var image = Path.Combine(steam, "RimWorldWin64.exe");
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", image, DateTime.UtcNow));
        Check(Request(), Config()).Should().Equal($"the owner's game runs: {image}");
    }

    [Test]
    public void FindForeignGame_NamesTheOwnersGameAndTheOtherRigsGame()
    {
        var own = Path.Combine(steam, "RimWorldWin64.exe");
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", own, DateTime.UtcNow));
        Guard.FindForeignGame(layout, Config(), processes, null).Should().Be($"the owner's game runs: {own}");

        processes.Processes.Clear();
        processes.Processes.Add(new ProcessInfo(9, "RimWorldWin64", @"X:\other-rig\RimWorld\RimWorldWin64.exe",
            DateTime.UtcNow));
        Guard.FindForeignGame(layout, Config(), processes, null)
            .Should().Be(@"another rig's game runs: X:\other-rig\RimWorld\RimWorldWin64.exe (pid 9)");

        processes.Processes.Clear();
        Guard.FindForeignGame(layout, Config(), processes, null).Should().BeNull();
    }

    [Test]
    public void Allows_AHarnessGameUnderTheRoot()
    {
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), DateTime.UtcNow));
        Check(Request(), Config()).Should().BeEmpty();
    }

    [Test]
    public void Refuses_AMissingCopy()
    {
        Directory.Delete(layout.GameDir(Version), true);
        Check(Request(), Config()).Should().Equal($"the game copy is missing: {layout.GameDir(Version)}");
    }

    [Test]
    public void Refuses_AStaleGameCopy()
    {
        File.WriteAllText(Path.Combine(layout.GameDir(Version), "Version.txt"), "1.6.4800 rev1");
        Check(Request(), Config()).Should().Equal("the game copy is stale: copy 1.6.4800 rev1, Steam 1.6.4871 rev590");
    }

    [Test]
    public void Refuses_ACopyThatHoldsSteamAppId()
    {
        File.WriteAllText(Path.Combine(layout.GameDir(Version), "steam_appid.txt"), "294100");
        Check(Request(), Config()).Should().Equal("the game copy holds steam_appid.txt");
    }

    [Test]
    public void Refuses_MoreInstancesThanAllowed() =>
        Check(Request(2), Config("maxInstances = 1")).Should().Equal("2 instances asked, maxInstances is 1");

    [Test]
    public void Refuses_WindowedOutsideTheOwnerWindow()
    {
        Check(Request(windowed: true), Config()).Should().Equal("a windowed run needs the owner window (none)");
        Check(Request(windowed: true), Config("ownerWindow = \"20:00-23:00\""))
            .Should().Equal("a windowed run needs the owner window (20:00-23:00)");
    }

    [Test]
    public void Allows_WindowedInsideTheOwnerWindow()
    {
        var evening = new DateTime(2026, 11, 15, 21, 0, 0, DateTimeKind.Local);
        Check(Request(windowed: true), Config("ownerWindow = \"20:00-23:00\""), evening).Should().BeEmpty();
    }

    [Test]
    public void Refuses_ALongRunOutsideTheOwnerWindow()
    {
        Check(Request(minutes: 40), Config()).Should()
            .Equal("a run of 40 minutes needs the owner window (none); maxMinutes is 15");
        var evening = new DateTime(2026, 11, 15, 21, 0, 0, DateTimeKind.Local);
        Check(Request(minutes: 40), Config("ownerWindow = \"20:00-23:00\""), evening).Should().BeEmpty();
    }

    [Test]
    public void PlannedMinutes_OfTheDefaultRun_IsEight() => Guard.PlannedMinutes(18000).Should().Be(8);

    [Test]
    public void ForeignGameAlive_SeesTheOwnersGame()
    {
        processes.Processes.Add(new ProcessInfo(1, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), DateTime.UtcNow));
        Guard.ForeignGameAlive(layout, processes).Should().BeFalse();
        processes.Processes.Add(new ProcessInfo(2, "RimWorldWin64", Path.Combine(steam, "RimWorldWin64.exe"),
            DateTime.UtcNow));
        Guard.ForeignGameAlive(layout, processes).Should().BeTrue();
    }

    [Test]
    public void ForeignGameAlive_IgnoresTheRunsOwnProcessWhoseImageCannotBeReadAnymore()
    {
        // A game that the run just killed can still be listed with no readable image for a moment.
        var pidsFile = Path.Combine(Path.GetTempPath(), "mp-harness-pids-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(pidsFile,
                "a|7|" + Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe") + "|2026-11-16T09:00:00.0000000Z" + Environment.NewLine);
            processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, null));
            Guard.ForeignGameAlive(layout, processes).Should().BeTrue();
            Guard.ForeignGameAlive(layout, processes, pidsFile).Should().BeFalse();

            // The same kind of process with an id the run never started stays foreign.
            processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", null, null));
            Guard.ForeignGameAlive(layout, processes, pidsFile).Should().BeTrue();
        }
        finally
        {
            File.Delete(pidsFile);
        }
    }

    [Test]
    public void Check_ReadsBusyProcessesAndGamesByName()
    {
        processes.Processes.Add(new ProcessInfo(7, "renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));
        processes.Processes.Add(new ProcessInfo(8, "notepad", @"C:\x\notepad.exe", DateTime.UtcNow));

        Check(Request(), Config("busyProcesses = [\"renderjob\"]")).Should()
            .Equal("a busy process runs: renderjob (pid 7)");

        processes.Reads.Should().Equal("named:renderjob", "named:RimWorldWin64");
    }

    [Test]
    public void Check_ReadsAConfiguredBusyNameWithExeThroughNamed()
    {
        processes.Processes.Add(new ProcessInfo(7, "Renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));

        Check(Request(), Config("busyProcesses = [\"renderjob.exe\", \"other\"]")).Should()
            .Equal("a busy process runs: Renderjob (pid 7)");

        processes.Reads.Should().Equal("named:renderjob.exe", "named:other", "named:RimWorldWin64");
    }

    [Test]
    public void FindForeignGame_ReadsOnlyTheGameNameAndFindsAForeignGame()
    {
        processes.Processes.Add(new ProcessInfo(7, "renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));
        processes.Processes.Add(new ProcessInfo(9, "RimWorldWin64", @"X:\other-rig\RimWorld\RimWorldWin64.exe",
            DateTime.UtcNow));

        Guard.FindForeignGame(layout, Config(), processes, null)
            .Should().Be(@"another rig's game runs: X:\other-rig\RimWorld\RimWorldWin64.exe (pid 9)");

        processes.Reads.Should().Equal("named:RimWorldWin64");
    }

    [Test]
    public void ForeignGameAlive_ReadsOnlyTheGameName()
    {
        Guard.ForeignGameAlive(layout, processes).Should().BeFalse();
        Guard.ForeignGameAliveOf(layout, processes, Array.Empty<string>()).Should().BeFalse();

        processes.Reads.Should().Equal("named:RimWorldWin64", "named:RimWorldWin64");
    }

    private static readonly DateTime RowStart = new(2026, 11, 16, 9, 0, 0, DateTimeKind.Utc);

    /// Writes a pid file that lists one game row (pid 7) and returns its path.
    private string PidsListing7()
    {
        var path = Path.Combine(temp, "pids");
        File.WriteAllText(path, "a|7|" + Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe") + "|"
            + RowStart.ToString("O", System.Globalization.CultureInfo.InvariantCulture) + "\n");
        return path;
    }

    private IReadOnlyList<string> CheckWithOwn(string pids) =>
        Guard.Check(layout, Config(), Request(), processes, Noon, new[] { pids });

    private string? Foreign(string pids) => Guard.FindForeignGame(layout, Config(), processes, pids);

    [Test]
    public void OwnPid_ListedWithNullImage_IsTheRunsOwn()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart));

        CheckWithOwn(pids).Should().BeEmpty();
        Foreign(pids).Should().BeNull();
    }

    [Test]
    public void OwnPid_NotListed_WithNullImage_IsUnreadable()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", null, RowStart));

        CheckWithOwn(pids).Should().Equal("another rig's game runs: unreadable image (pid 8)");
        Foreign(pids).Should().Be("another rig's game runs: unreadable image (pid 8)");
    }

    [Test]
    public void OwnPid_ReusedForAGameWithAReadableImageOutsideTheRoot_IsForeign()
    {
        var pids = PidsListing7();
        var owners = Path.Combine(steam, "RimWorldWin64.exe");
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", owners, RowStart));

        CheckWithOwn(pids).Should().Equal($"the owner's game runs: {owners}");
        Foreign(pids).Should().Be($"the owner's game runs: {owners}");
    }

    [Test]
    public void OwnPid_ListedWithNullImageAndAStartTimeFiveSecondsOff_IsForeign()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart + TimeSpan.FromSeconds(5)));

        CheckWithOwn(pids).Should().Equal("another rig's game runs: unreadable image (pid 7)");
        Foreign(pids).Should().Be("another rig's game runs: unreadable image (pid 7)");
    }

    [Test]
    public void OwnPid_ListedWithNullImageAndAStartTimeFiveSecondsEarlier_IsForeign()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart - TimeSpan.FromSeconds(5)));

        CheckWithOwn(pids).Should().Equal("another rig's game runs: unreadable image (pid 7)");
        Foreign(pids).Should().Be("another rig's game runs: unreadable image (pid 7)");
    }

    [TestCase(1.5)]
    [TestCase(-1.5)]
    [TestCase(2)]
    [TestCase(-2)]
    public void OwnPid_ListedWithNullImageAndAStartTimeBeyondASecondOff_IsForeign(double seconds)
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart + TimeSpan.FromSeconds(seconds)));

        CheckWithOwn(pids).Should().Equal("another rig's game runs: unreadable image (pid 7)");
        Foreign(pids).Should().Be("another rig's game runs: unreadable image (pid 7)");
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void OwnPid_ListedWithNullImageAndAStartTimeExactlyASecondOff_IsTheRunsOwn(int seconds)
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart + TimeSpan.FromSeconds(seconds)));

        CheckWithOwn(pids).Should().BeEmpty();
        Foreign(pids).Should().BeNull();
    }

    [Test]
    public void Check_NamesABusyProcessOnceWhenTheConfigListsItTwice()
    {
        processes.Processes.Add(new ProcessInfo(7, "renderjob", @"C:\x\renderjob.exe", DateTime.UtcNow));

        Check(Request(), Config("busyProcesses = [\"renderjob\", \"Renderjob.exe\"]")).Should()
            .Equal("a busy process runs: renderjob (pid 7)");
    }

    [Test]
    public void Check_ListsBusyProcessesInTheOrderOfTheConfig()
    {
        processes.Processes.Add(new ProcessInfo(3, "zeta", @"C:\x\zeta.exe", DateTime.UtcNow));
        processes.Processes.Add(new ProcessInfo(4, "alpha", @"C:\x\alpha.exe", DateTime.UtcNow));

        Check(Request(), Config("busyProcesses = [\"alpha\", \"zeta\"]")).Should()
            .Equal("a busy process runs: alpha (pid 4)", "a busy process runs: zeta (pid 3)");
    }

    [Test]
    public void OwnPid_ListedWithNullImageAndAStartTimeWithinASecond_IsTheRunsOwn()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart - TimeSpan.FromMilliseconds(900)));

        CheckWithOwn(pids).Should().BeEmpty();
        Foreign(pids).Should().BeNull();
    }

    [Test]
    public void OwnPid_ListedWithNullImageAndNullStartTime_IsTheRunsOwn()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, null));

        CheckWithOwn(pids).Should().BeEmpty();
        Foreign(pids).Should().BeNull();
    }

    [Test]
    public void OwnPid_ListedWithAReadableImageUnderTheRoot_IsNeverForeign()
    {
        var pids = PidsListing7();
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), RowStart + TimeSpan.FromMinutes(3)));

        CheckWithOwn(pids).Should().BeEmpty();
        Foreign(pids).Should().BeNull();
    }

    // Two runs at once (design-parallel-rig.md section 7): the other batch slot's pid file, named by its slot record,
    // counts like the run's own, so a game of the other slot that has just been killed is not foreign.

    /// Writes locks\slot-<k>.txt naming a run folder whose pid file lists `row`, and returns the run's own pid file.
    private string OtherSlotListing(int slot, string row)
    {
        var otherRun = Path.Combine(layout.RunsDir, $"20261117-140000-s{slot}-pair-run");
        Directory.CreateDirectory(otherRun);
        File.WriteAllText(Path.Combine(otherRun, "pids"), row + "\n");
        Directory.CreateDirectory(layout.LocksDir);
        File.WriteAllText(layout.SlotRecordPath(slot), $"4242|2026-11-17T14:00:00.0000000Z|{otherRun}\n");
        var ownRun = Path.Combine(layout.RunsDir, "20261117-140010-s2-joinpoint");
        Directory.CreateDirectory(ownRun);
        return Path.Combine(ownRun, "pids");
    }

    private IReadOnlyList<string> SlotPids(string own, int ownSlot) =>
        new[] { own }.Concat(Guard.OtherSlotPids(layout, ownSlot, 2)).ToList();

    private static string Row(int pid, string image) =>
        $"a|{pid}|{image}|" + RowStart.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    [Test]
    public void OtherSlotsEndingGame_IsNotForeign()
    {
        var own = OtherSlotListing(1, Row(7, Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe")));
        processes.Processes.Add(new ProcessInfo(7, "RimWorldWin64", null, RowStart));

        Guard.OtherSlotPids(layout, 2, 2).Should().Equal(
            Path.Combine(layout.RunsDir, "20261117-140000-s1-pair-run", "pids"));
        Guard.FindForeignGameOf(layout, Config(), processes, SlotPids(own, 2)).Should().BeNull();
        Guard.ForeignGameAliveOf(layout, processes, SlotPids(own, 2)).Should().BeFalse();
        Guard.Check(layout, Config(), Request(), processes, Noon, SlotPids(own, 2)).Should().BeEmpty();

        // Without the other slot's file the same game is foreign, as today.
        Guard.FindForeignGameOf(layout, Config(), processes, new[] { own })
            .Should().Be("another rig's game runs: unreadable image (pid 7)");
    }

    [Test]
    public void OtherSlotPids_LeavesOutTheOwnSlotAndDefaultMode()
    {
        OtherSlotListing(1, Row(7, "x"));

        Guard.OtherSlotPids(layout, 1, 2).Should().BeEmpty();
        Guard.OtherSlotPids(layout, 0, 2).Should().HaveCount(1, "the exclusive slot counts every batch slot's games");
        Guard.OtherSlotPids(layout, 0, 1).Should().BeEmpty("concurrentRuns 1 reads no slot record");
    }

    [Test]
    public void OtherSlotsPidFile_NeverExemptsAReadableImageOutsideTheRoot()
    {
        var owners = Path.Combine(steam, "RimWorldWin64.exe");
        var own = OtherSlotListing(1, Row(8, owners));
        processes.Processes.Add(new ProcessInfo(8, "RimWorldWin64", owners, RowStart));

        Guard.FindForeignGameOf(layout, Config(), processes, SlotPids(own, 2))
            .Should().Be($"the owner's game runs: {owners}");
        Guard.Check(layout, Config(), Request(), processes, Noon, SlotPids(own, 2))
            .Should().Equal($"the owner's game runs: {owners}");
    }

    [Test]
    public void OtherSlotsPidFile_NeverExemptsAnUnlistedUnreadableGame()
    {
        var own = OtherSlotListing(1, Row(7, Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe")));
        processes.Processes.Add(new ProcessInfo(9, "RimWorldWin64", null, RowStart));

        Guard.FindForeignGameOf(layout, Config(), processes, SlotPids(own, 2))
            .Should().Be("another rig's game runs: unreadable image (pid 9)");
        Guard.ForeignGameAliveOf(layout, processes, SlotPids(own, 2)).Should().BeTrue();
    }
}
