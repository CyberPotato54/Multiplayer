using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Util;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class ConfigAndLayoutTest
{
    [Test]
    public void Config_Parse_ReadsEveryKey()
    {
        var config = HarnessConfig.Parse(@"
steamGame = 'E:\Games\RimWorld'
maxInstances = 3
priority = ""Idle""
affinity = 15
maxMinutes = 30
ownerWindow = ""20:00-23:30""
busyProcesses = [""renderjob"", ""blender""]
");

        config.SteamGame.Should().Be(@"E:\Games\RimWorld");
        config.MaxInstances.Should().Be(3);
        config.Priority.Should().Be("Idle");
        config.Affinity.Should().Be(15);
        config.MaxMinutes.Should().Be(30);
        config.OwnerWindow.Should().NotBeNull();
        config.OwnerWindow!.From.Should().Be(new TimeSpan(20, 0, 0));
        config.OwnerWindow.To.Should().Be(new TimeSpan(23, 30, 0));
        config.BusyProcesses.Should().Equal("renderjob", "blender");
    }

    // The defaults name no machine: Steam's own install folder and no busy process.
    [Test]
    public void Config_Parse_UsesTheRecommendedDefaults()
    {
        foreach (var config in new[] { HarnessConfig.Parse(""), HarnessConfig.Parse(HarnessConfig.Template) })
        {
            config.SteamGame.Should().Be(@"C:\Program Files (x86)\Steam\steamapps\common\RimWorld");
            config.MaxInstances.Should().Be(2);
            config.Priority.Should().Be("BelowNormal");
            config.Affinity.Should().Be(0);
            config.MaxMinutes.Should().Be(15);
            config.OwnerWindow.Should().BeNull();
            config.BusyProcesses.Should().BeEmpty();
        }

        HarnessConfig.Template.Split('\n').Should().Contain("busyProcesses = []");
    }

    // A local harness.toml keeps its own values over the defaults.
    [Test]
    public void Config_Parse_LocalValuesReplaceTheDefaults()
    {
        var config = HarnessConfig.Parse("steamGame = 'E:\\Games\\Steam\\steamapps\\common\\RimWorld'\n" +
                                         "busyProcesses = [\"renderjob\"]\n");

        config.SteamGame.Should().Be(@"E:\Games\Steam\steamapps\common\RimWorld");
        config.BusyProcesses.Should().Equal("renderjob");
    }

    [TestCase("colour = 1", "colour")]
    [TestCase("priority = \"High\"", "priority")]
    [TestCase("maxInstances = 0", "maxInstances")]
    [TestCase("ownerWindow = \"8-9\"", "ownerWindow")]
    public void Config_Parse_RejectsUnknownKeysAndBadValues(string toml, string key)
    {
        var act = () => HarnessConfig.Parse(toml);

        act.Should().Throw<HarnessConfigException>().Which.Message.Should().Contain(key);
    }

    [Test]
    public void Config_Parse_ReadsConcurrentRuns()
    {
        HarnessConfig.Parse("concurrentRuns = 2\n").ConcurrentRuns.Should().Be(2);
        HarnessConfig.Parse("concurrentRuns = 1\n").ConcurrentRuns.Should().Be(1);
    }

    // The template carries a comment line for the key and no live key, so a fresh harness.toml stays readable by every
    // harness build (older builds refuse the key).
    [Test]
    public void Config_Parse_ConcurrentRunsDefaultsToOne()
    {
        HarnessConfig.Parse("").ConcurrentRuns.Should().Be(1);
        HarnessConfig.Parse(HarnessConfig.Template).ConcurrentRuns.Should().Be(1);
        HarnessConfig.Template.Split('\n').Should().Contain(l => l.StartsWith("# Runs that may run at the same time"))
            .And.NotContain(l => l.TrimStart().StartsWith("concurrentRuns", StringComparison.Ordinal));
    }

    // A slower machine scales the phase limits of the rig (Night 1 rig B boots in 47 s against rig A's 13 s).
    [TestCase("", 1.0)]
    [TestCase("phaseScale = 1", 1.0)]
    [TestCase("phaseScale = 1.0", 1.0)]
    [TestCase("phaseScale = 2", 2.0)]
    [TestCase("phaseScale = 2.5", 2.5)]
    [TestCase("phaseScale = 5", 5.0)]
    public void Config_Parse_ReadsPhaseScale(string toml, double expected)
    {
        HarnessConfig.Parse(toml).PhaseScale.Should().Be(expected);
    }

    // As concurrentRuns: a comment line for the key and no live key, so a fresh harness.toml stays readable by every
    // harness build.
    [Test]
    public void Config_Parse_PhaseScaleDefaultsToOne_AndTheTemplateHasNoLiveKey()
    {
        HarnessConfig.Parse(HarnessConfig.Template).PhaseScale.Should().Be(1.0);
        HarnessConfig.Template.Split('\n').Should().Contain(l => l.StartsWith("# Multiplies the phase limits"))
            .And.NotContain(l => l.TrimStart().StartsWith("phaseScale", StringComparison.Ordinal));
    }

    [TestCase("phaseScale = 0.99")]
    [TestCase("phaseScale = 5.01")]
    [TestCase("phaseScale = 0")]
    [TestCase("phaseScale = -2")]
    [TestCase("phaseScale = \"2\"")]
    [TestCase("phaseScale = true")]
    public void Config_Parse_RejectsPhaseScaleOutsideOneToFive(string toml)
    {
        var act = () => HarnessConfig.Parse(toml);

        act.Should().Throw<HarnessConfigException>().WithMessage("phaseScale must be a number from 1 to 5");
    }

    [Test]
    public void RigTimings_Scaled_MultipliesThePhaseWindowAndSlowBudgetOnly()
    {
        var scaled = RigTimings.Default.Scaled(2.5);

        scaled.Phase.Should().Be(TimeSpan.FromSeconds(300));
        scaled.Window.Should().Be(TimeSpan.FromSeconds(300));
        scaled.BudgetFactor.Should().Be(RigTimings.Default.BudgetFactor * 2.5);
        scaled.Should().Be(RigTimings.Default with { Phase = scaled.Phase, Window = scaled.Window, BudgetFactor = scaled.BudgetFactor });
        RigTimings.Default.Scaled(1.0).Should().Be(RigTimings.Default);
    }

    [Test]
    public void RigTimings_Scaled_GivesTheSlowLimitOfAScaleFiveRigFifteenTimesThePlannedMinutes()
    {
        // dlc-mono3 planned 21 minutes; the factor 3 gave 63 and the scale 5 rig (B joining 9.5 minutes late) passed it.
        const double planned = 21;
        (RigTimings.Default.Scaled(1.0).BudgetFactor * planned).Should().Be(63);
        (RigTimings.Default.Scaled(5.0).BudgetFactor * planned).Should().Be(315);
        (RigTimings.Default.Scaled(3.0).BudgetFactor * planned).Should().BeGreaterThan(63 + 9.5 * 2);
    }

    [TestCase("concurrentRuns = 0")]
    [TestCase("concurrentRuns = 3")]
    [TestCase("concurrentRuns = \"2\"")]
    public void Config_Parse_RejectsConcurrentRunsOtherThanOneAndTwo(string toml)
    {
        var act = () => HarnessConfig.Parse(toml);

        act.Should().Throw<HarnessConfigException>().WithMessage("concurrentRuns must be 1 or 2");
    }

    [Test]
    public void Config_Load_ReturnsNullForAMissingFile()
    {
        HarnessConfig.Load(Path.Combine(Path.GetTempPath(), "mp-harness-no-such-" + Guid.NewGuid() + ".toml"))
            .Should().BeNull();
    }

    [Test]
    public void OwnerWindow_CrossesMidnight()
    {
        var night = OwnerWindow.Parse("22:00-02:00")!;
        night.Contains(new DateTime(2026, 1, 1, 23, 30, 0)).Should().BeTrue();
        night.Contains(new DateTime(2026, 1, 1, 1, 0, 0)).Should().BeTrue();
        night.Contains(new DateTime(2026, 1, 1, 12, 0, 0)).Should().BeFalse();

        var day = OwnerWindow.Parse("09:00-17:00")!;
        day.Contains(new DateTime(2026, 1, 1, 9, 0, 0)).Should().BeTrue();
        day.Contains(new DateTime(2026, 1, 1, 17, 0, 0)).Should().BeFalse();

        OwnerWindow.Parse("").Should().BeNull();
    }

    [Test]
    public void Layout_FollowsTheSpec()
    {
        var layout = new RunLayout("/r");

        layout.GameDir("1.6.4871").Should().Be(Path.Combine("/r", "game", "1.6.4871"));
        layout.ModDir("1.6.4871").Should().Be(Path.Combine("/r", "game", "1.6.4871", "Mods", "Multiplayer"));
        layout.BuildDir("82e07e4").Should().Be(Path.Combine("/r", "builds", "82e07e4"));
        layout.SeedZip("plain").Should().Be(Path.Combine("/r", "seeds", "plain", "seed.zip"));
        layout.SeedText("plain").Should().Be(Path.Combine("/r", "seeds", "plain", "seed.txt"));
        layout.ConfigPath.Should().Be(Path.Combine("/r", "harness.toml"));
        layout.BusyPath.Should().Be(Path.Combine("/r", "BUSY"));
        layout.LockPath.Should().Be(Path.Combine("/r", "harness.lock"));
        layout.RunsDir.Should().Be(Path.Combine("/r", "runs"));
        RunLayout.HarnessDir(Path.Combine("/r", "runs", "x"), "a")
            .Should().Be(Path.Combine("/r", "runs", "x", "a", "harness"));
    }

    [Test]
    public void Layout_NewRunDir_UsesUtcAndTheScenario()
    {
        var root = Path.Combine(Path.GetTempPath(), "mp-harness-test-" + Guid.NewGuid());
        try
        {
            var dir = new RunLayout(root).NewRunDir(new DateTime(2026, 11, 15, 9, 30, 5, DateTimeKind.Utc), "pair-run");

            dir.Should().EndWith("20261115-093005-pair-run");
            Directory.Exists(dir).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void Layout_LockFilesLiveInLocks()
    {
        var layout = new RunLayout("/r");
        var locks = Path.Combine("/r", "locks");

        layout.LocksDir.Should().Be(locks);
        layout.SlotLockPath(1).Should().Be(Path.Combine(locks, "slot-1.lock"));
        layout.SlotLockPath(2).Should().Be(Path.Combine(locks, "slot-2.lock"));
        layout.SlotRecordPath(2).Should().Be(Path.Combine(locks, "slot-2.txt"));
        layout.RegistryLockPath.Should().Be(Path.Combine(locks, "registry.lock"));
        layout.RegistrySessionPath.Should().Be(Path.Combine(locks, "registry.session"));
        layout.SeedLockPath("econ-ab").Should().Be(Path.Combine(locks, "seed-econ-ab.lock"));
        layout.LockPath.Should().Be(Path.Combine("/r", "harness.lock"));
    }

    [Test]
    public void Layout_NewRunDir_CarriesTheSlotTag()
    {
        var root = Path.Combine(Path.GetTempPath(), "mp-harness-test-" + Guid.NewGuid());
        try
        {
            var layout = new RunLayout(root);
            var at = new DateTime(2026, 11, 15, 9, 30, 5, DateTimeKind.Utc);

            var tagged = layout.NewRunDir(at, "pair-run", "s2");
            var plain = layout.NewRunDir(at, "pair-run", null);

            Path.GetFileName(tagged).Should().Be("20261115-093005-s2-pair-run");
            Directory.Exists(tagged).Should().BeTrue();
            Path.GetFileName(plain).Should().Be("20261115-093005-pair-run");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void Args_Parse_BuildTakesAValue()
    {
        var args = HarnessArgs.Parse(new[] { "run", "pair-run", "--build", "abc1234", "--exclusive" });

        args.Positional.Should().Equal("pair-run");
        args.Option("build").Should().Be("abc1234");
        args.Flag("exclusive").Should().BeTrue();
    }

    [TestCase("two-colony", true)]
    [TestCase("", false)]
    [TestCase("a/b", false)]
    [TestCase("a\\b", false)]
    [TestCase("a:b", false)]
    [TestCase("..", false)]
    [TestCase("x..y", false)]
    public void IsPlainName(string name, bool expected) =>
        RunLayout.IsPlainName(name).Should().Be(expected);

    [Test]
    public void Layout_VersionFolder_IsTheFirstToken()
    {
        RunLayout.VersionFolder("1.6.4871 rev590\r\n").Should().Be("1.6.4871");
    }

    [Test]
    public void Args_Parse_ReadsVerbPositionalsOptionsAndFlags()
    {
        var args = HarnessArgs.Parse(new[] { "run", "pair-run", "--ticks", "600", "--mixed", "--root", "/x" });

        args.Verb.Should().Be("run");
        args.Positional.Should().Equal("pair-run");
        args.IntOption("ticks", 0).Should().Be(600);
        args.IntOption("speed", 7).Should().Be(7);
        args.Flag("mixed").Should().BeTrue();
        args.Flag("windowed").Should().BeFalse();
        args.Root.Should().Be("/x");
        args.UnknownFlags(new[] { "windowed" }).Should().Equal("mixed");

        var act = () => HarnessArgs.Parse(new[] { "run", "--ticks" });
        act.Should().Throw<ArgumentException>();

        HarnessArgs.Parse(Array.Empty<string>()).Verb.Should().Be("help");
        var bad = () => HarnessArgs.Parse(new[] { "run", "--ticks", "many" }).IntOption("ticks", 0);
        bad.Should().Throw<FormatException>();
    }

    [Test]
    public void Args_Root_IsAbsoluteAndCanonical()
    {
        var dotted = Path.Combine(Path.GetTempPath(), "a", ".", "b", "..", "c");
        HarnessArgs.Parse(new[] { "run", "--root", dotted }).Root
            .Should().Be(Path.Combine(Path.GetTempPath(), "a", "c"));
        HarnessArgs.Parse(new[] { "run", "--root", "rel" }).Root.Should().Be(Path.GetFullPath("rel"));
    }

    [Test]
    public void Args_EmptyRoot_IsAFormatError()
    {
        var act = () => HarnessArgs.Parse(new[] { "run", "--root", "" }).Root;
        act.Should().Throw<FormatException>().WithMessage("--root needs a path");
    }

    [Test]
    public void Args_BlankRoot_IsAFormatError()
    {
        var act = () => HarnessArgs.Parse(new[] { "run", "--root", "   " }).Root;
        act.Should().Throw<FormatException>().WithMessage("--root needs a path");
    }

    [Test]
    public void Args_BlankRootEnvironment_IsAFormatError()
    {
        var old = Environment.GetEnvironmentVariable("MP_HARNESS_ROOT");
        try
        {
            Environment.SetEnvironmentVariable("MP_HARNESS_ROOT", "  ");
            var act = () => HarnessArgs.Parse(new[] { "run" }).Root;
            act.Should().Throw<FormatException>().WithMessage("MP_HARNESS_ROOT needs a path");
        }
        finally { Environment.SetEnvironmentVariable("MP_HARNESS_ROOT", old); }
    }

    [Test]
    public void Layout_InstalledRoot_IsThreeFoldersAboveABuildsHarnessFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "some-root");
        var harness = Path.Combine(root, "builds", "abc1234", "harness");

        RunLayout.InstalledRoot(harness).Should().Be(root);
        RunLayout.InstalledRoot(harness + Path.DirectorySeparatorChar).Should().Be(root);
        RunLayout.InstalledRoot(Path.Combine(root, "builds", "abc1234", "server")).Should().BeNull();
        RunLayout.InstalledRoot(Path.Combine(root, "other", "abc1234", "harness")).Should().BeNull();
        RunLayout.InstalledRoot(TestContext.CurrentContext.TestDirectory).Should().BeNull();
    }

    [Test]
    public void Layout_DefaultRoot_IsInTheUsersProfileFolder()
    {
        RunLayout.DefaultRoot.Should().Be(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "rwmp-harness"));
        RunLayout.DefaultRootIn(Path.Combine(Path.GetTempPath(), "p"))
            .Should().Be(Path.Combine(Path.GetTempPath(), "p", "rwmp-harness"));
    }

    [TestCase("")]
    [TestCase("  ")]
    public void Layout_DefaultRootIn_AnEmptyProfileFolderIsAFormatError(string profile)
    {
        var act = () => RunLayout.DefaultRootIn(profile);

        act.Should().Throw<FormatException>().WithMessage("no harness root: give --root or set MP_HARNESS_ROOT");
    }

    [Test]
    public void Args_ResolveRoot_TakesOptionThenEnvironmentThenTheBuildThenTheDefault()
    {
        var temp = Path.GetTempPath();
        var installed = Path.Combine(temp, "r", "builds", "abc1234", "harness");
        var elsewhere = Path.Combine(temp, "dev", "bin");

        HarnessArgs.ResolveRoot(Path.Combine(temp, "o"), Path.Combine(temp, "e"), installed)
            .Should().Be(Path.Combine(temp, "o"));
        HarnessArgs.ResolveRoot(null, Path.Combine(temp, "e"), installed).Should().Be(Path.Combine(temp, "e"));
        HarnessArgs.ResolveRoot(null, null, installed).Should().Be(Path.Combine(temp, "r"));
        HarnessArgs.ResolveRoot(null, null, elsewhere).Should().Be(RunLayout.DefaultRoot);
    }

    [Test]
    public void Args_Root_ReadsTheEnvironment()
    {
        var old = Environment.GetEnvironmentVariable("MP_HARNESS_ROOT");
        var root = Path.Combine(Path.GetTempPath(), "env-root");
        try
        {
            Environment.SetEnvironmentVariable("MP_HARNESS_ROOT", root);
            HarnessArgs.Parse(new[] { "run" }).Root.Should().Be(root);
            HarnessArgs.Parse(new[] { "run", "--root", Path.Combine(root, "x") }).Root
                .Should().Be(Path.Combine(root, "x"));
            Environment.SetEnvironmentVariable("MP_HARNESS_ROOT", null);
            HarnessArgs.Parse(new[] { "run" }).Root.Should().Be(RunLayout.DefaultRoot);
        }
        finally { Environment.SetEnvironmentVariable("MP_HARNESS_ROOT", old); }
    }

    [Test]
    public void Main_BlankRoot_PrintsTheErrorAndReturnsError()
    {
        var writer = new StringWriter();

        HarnessMain.Run(new[] { "clean", "--root", "   " }, writer).Should().Be(3);

        writer.ToString().Should().Contain("--root needs a path");
    }

    [Test]
    public void Main_EmptyRoot_PrintsTheErrorAndReturnsError()
    {
        var writer = new StringWriter();

        HarnessMain.Run(new[] { "clean", "--root", "" }, writer).Should().Be(3);

        writer.ToString().Should().Contain("--root needs a path");
    }

    [Test]
    public void Main_UnknownVerb_PrintsUsageAndReturnsError()
    {
        var writer = new StringWriter();

        HarnessMain.Run(new[] { "fly" }, writer).Should().Be(3);

        writer.ToString().Should().StartWith("usage: mp-harness <verb>");
    }

    [Test]
    public void Main_Help_ReturnsPass()
    {
        var writer = new StringWriter();

        HarnessMain.Run(Array.Empty<string>(), writer).Should().Be(ExitCodes.Pass);

        writer.ToString().Should().StartWith("usage: mp-harness <verb>");
    }

    [Test]
    public void DebugMode_WritesTheTwoKeys()
    {
        var on = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report,
            DebugMode: true));
        var off = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report));

        on.Should().Contain("debugMode = true\n").And.Contain("devModeScope = \"Everyone\"\n");
        on.Should().NotContain("debugMode = false");
        off.Should().Contain("debugMode = false\n").And.NotContain("devModeScope");
        off.Should().NotContain("debugMode = true");
    }

    [Test]
    public void DebugMode_TheServerReadsBothKeys()
    {
        var read = TomlSettings.Parse(ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report, DebugMode: true)));

        read.debugMode.Should().BeTrue();
        read.devModeScope.Should().Be(DevModeScope.Everyone);
    }

    [Test]
    public void Toml_WithoutTimeControl_IsUnchanged()
    {
        var text = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report));

        text.Should().Be("gameName = \"Harness\"\ndirect = true\ndirectAddress = \"127.0.0.1:30512\"\nlan = false\n" +
                         "hasPassword = false\nmultifaction = true\nasyncTime = true\ndebugMode = false\n" +
                         "pauseOnJoin = false\nautosaveInterval = 0.0\nautosaveUnit = \"Days\"\n" +
                         "standaloneDesyncCheck = \"Report\"\n");
    }

    [Test]
    public void Toml_WithLowestWins_WritesOneKeyAfterTheDesyncCheck()
    {
        var text = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report,
            TimeControl: "LowestWins", ExtraToml: "[lag]\nwaitSeconds = 20\n"));

        text.Split("timeControl = \"LowestWins\"").Length.Should().Be(2);
        var key = text.IndexOf("timeControl = \"LowestWins\"", StringComparison.Ordinal);
        key.Should().BeGreaterThan(text.IndexOf("standaloneDesyncCheck", StringComparison.Ordinal));
        key.Should().BeLessThan(text.IndexOf("[lag]", StringComparison.Ordinal));
    }

    [Test]
    public void Toml_WithAnUnknownTimeControl_Throws()
    {
        var act = () => ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report, TimeControl: "Bogus"));

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void Toml_WithTimeControl_ParsesBackThroughTheServerSettings()
    {
        var plain = TomlSettings.Parse(ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report)));
        var read = TomlSettings.Parse(ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report, TimeControl: "LowestWins")));

        read.timeControl.Should().Be(TimeControl.LowestWins);
        read.multifaction.Should().Be(plain.multifaction);
        read.asyncTime.Should().Be(plain.asyncTime);
        read.debugMode.Should().Be(plain.debugMode);
        read.pauseOnJoin.Should().Be(plain.pauseOnJoin);
        read.directAddress.Should().Be(plain.directAddress);
    }

    [Test]
    public void SeedFacts_LivesInTheSeedsFolder()
    {
        new RunLayout("/r").SeedFacts("x").Should().Be(Path.Combine("/r", "seeds", "x", "facts.txt"));
    }

    private static ServerSettingsSpec Spec(bool? heal = null, int perHour = 0, string? extra = null, int autosave = 0) =>
        new(30512, true, true, StandaloneDesyncCheck.Log, ExtraToml: extra, ServerAutosaveMinutes: autosave,
            DesyncHeal: heal, HealsPerHour: perHour);

    [Test]
    public void Toml_WithTheHealSwitch_AppendsTheDesyncTable()
    {
        ServerSettingsWriter.Toml(Spec(false)).Should().EndWith("[desync]\nheal = false\n");
        ServerSettingsWriter.Toml(Spec(true)).Should().EndWith("[desync]\nheal = true\n");
    }

    [Test]
    public void Toml_WithoutTheSwitch_IsUnchanged()
    {
        foreach (var spec in new[]
                 {
                     Spec(), Spec(extra: "[lag]\nwaitSeconds = 20\n"), Spec(autosave: 2),
                     Spec(extra: "[lag]\nwaitSeconds = 20\n", autosave: 2), Spec(perHour: 3)
                 })
            ServerSettingsWriter.Toml(spec).Should().NotContain("[desync]").And.NotContain("heal");
        ServerSettingsWriter.Toml(Spec()).Should().Be(ServerSettingsWriter.Toml(
            new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Log)));
    }

    [Test]
    public void Toml_HealsPerHour_IsWrittenWhenSet() =>
        ServerSettingsWriter.Toml(Spec(true, 3)).Should().EndWith("[desync]\nheal = true\nhealsPerHour = 3\n");

    [Test]
    public void Toml_RefusesExtraTomlThatHoldsTheDesyncTable()
    {
        var act = () => ServerSettingsWriter.Toml(Spec(false, extra: "[desync]\nheal = true\n"));

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void Toml_TheDesyncTable_FollowsTheHistoryTable()
    {
        var text = ServerSettingsWriter.Toml(Spec(false, autosave: 2));

        text.Should().EndWith("[history]\nautosaveMinutes = 2\n[desync]\nheal = false\n");
    }
}
