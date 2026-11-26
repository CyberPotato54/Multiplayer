using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class BuildInstallTest
{
    private const string Version = "1.6.4871";
    private string temp = null!;
    private RunLayout layout = null!;
    private FakeProcessTable processes = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-install-" + Guid.NewGuid().ToString("N"));
        layout = new RunLayout(temp);
        processes = new FakeProcessTable();
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private void MakeBuild(string sha)
    {
        var dir = layout.BuildDir(sha);
        Directory.CreateDirectory(Path.Combine(dir, "mod", "AssembliesCustom"));
        File.WriteAllText(Path.Combine(dir, "mod", "AssembliesCustom", "Multiplayer.dll"), "dll");
        File.WriteAllText(Path.Combine(dir, "build.txt"),
            $"sha={sha}\nshort={sha}\nmodVersion=0.11.5+{sha}\nbuilt=2026-11-15\n");
    }

    [Test]
    public void Install_CopiesTheModAndWritesTheMarker()
    {
        MakeBuild("abc1234");
        var old = layout.ModDir(Version);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "stale.txt"), "x");

        BuildInstall.Install(layout, "abc1234", Version, processes).Should().BeNull();

        File.Exists(Path.Combine(old, "stale.txt")).Should().BeFalse();
        File.ReadAllText(Path.Combine(old, "AssembliesCustom", "Multiplayer.dll")).Should().Be("dll");
        var installed = InstalledBuild.Read(old);
        installed.Should().NotBeNull();
        installed!.Sha.Should().Be("abc1234");
        installed.ModVersion.Should().Be("0.11.5+abc1234");
        BuildInfo.Read(layout.BuildDir("abc1234"))!.ModVersion.Should().Be("0.11.5+abc1234");
    }

    [Test]
    public void Install_RefusesWhileAHarnessGameRuns()
    {
        MakeBuild("abc1234");
        processes.Processes.Add(new ProcessInfo(55, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), DateTime.UtcNow));
        BuildInstall.Install(layout, "abc1234", Version, processes).Should().Be("a harness game runs (pid 55)");
        Directory.Exists(layout.ModDir(Version)).Should().BeFalse();
    }

    [Test]
    public void Install_IgnoresAGameWithNoReadableImage()
    {
        MakeBuild("abc1234");
        processes.Processes.Add(new ProcessInfo(55, "RimWorldWin64", null, null));

        BuildInstall.Install(layout, "abc1234", Version, processes).Should().BeNull();
    }

    // prepare-build, the verb (design-parallel-rig.md section 8).

    private void WriteConfig(string extra)
    {
        var steam = Path.Combine(temp, "steam");
        Directory.CreateDirectory(steam);
        File.WriteAllText(Path.Combine(steam, "Version.txt"), "1.6.4871 rev590\n");
        File.WriteAllText(layout.ConfigPath, $"steamGame = '{steam}'\n{extra}");
    }

    private (int Code, string Text) PrepareBuild(string sha)
    {
        var output = new StringWriter();
        var args = HarnessArgs.Parse(new[] { "prepare-build", sha, "--root", temp });
        var code = HarnessStatus.PrepareBuild(args, output);
        return (code, output.ToString());
    }

    [Test]
    public void PrepareBuild_IsRefusedWhileASlotIsHeld_WithTwoConcurrentRuns()
    {
        MakeBuild("abc1234");
        WriteConfig("concurrentRuns = 2\n");

        using (RunSlots.TryTake(layout, SlotKind.Batch, 2, out _))
        {
            var (code, text) = PrepareBuild("abc1234");

            code.Should().Be(4, text);
            text.Should().Contain($"refused: a run holds harness.lock ({layout.LockPath})");
            Directory.Exists(layout.ModDir(Version)).Should().BeFalse();
        }

        using (RunSlots.TryTake(layout, SlotKind.Exclusive, 2, out _))
            PrepareBuild("abc1234").Code.Should().Be(4);

        PrepareBuild("abc1234").Code.Should().Be(0);
        InstalledBuild.Read(layout.ModDir(Version))!.Sha.Should().Be("abc1234");
    }

    [Test]
    public void PrepareBuild_WithOneConcurrentRun_TakesNoLock()
    {
        MakeBuild("abc1234");
        WriteConfig("");
        using var today = RunLock.TryAcquire(layout.LockPath);

        var (code, text) = PrepareBuild("abc1234");

        code.Should().Be(0, text);
        InstalledBuild.Read(layout.ModDir(Version))!.Sha.Should().Be("abc1234");
        Directory.Exists(layout.LocksDir).Should().BeFalse();
    }

    [Test]
    public void Install_RefusesAMissingBuild()
    {
        BuildInstall.Install(layout, "nope", Version, processes).Should().Be($"no build at {layout.BuildDir("nope")}");
        MakeBuild("half");
        File.Delete(Path.Combine(layout.BuildDir("half"), "build.txt"));
        BuildInstall.Install(layout, "half", Version, processes).Should().Be($"no build at {layout.BuildDir("half")}");
    }
}
