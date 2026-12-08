using System.IO.Compression;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The refusals of `mp-harness run` that end before any process starts (S1 minors). Every case ends with exit 3 on
/// any OS, because the refusals come before the check for Windows.
[TestFixture]
public class RunCommandRefusalsTest
{
    // An empty root holds no harness.toml, so a refusal that regresses ends in 'run needs Windows' or a missing
    // install and never reaches the registry.
    private string emptyRoot = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        emptyRoot = Path.Combine(Path.GetTempPath(), "mp-refusals-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyRoot);
        layout = new RunLayout(emptyRoot);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(emptyRoot, true);
        }
        catch (IOException)
        {
        }
    }

    private (int Code, string Text) Run(params string[] args)
    {
        var output = new StringWriter();
        var code = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(emptyRoot).ToArray()), output);
        return (code, output.ToString());
    }

    private RunRequest RequestOf(params string[] args)
    {
        RunRequest? seen = null;
        var output = new StringWriter();
        var code = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(emptyRoot).ToArray()), output,
            r => seen = r);

        code.Should().Be(0, output.ToString());
        return seen!;
    }

    // Night 1 row 17 ran pair-long without --checkpoints and measured neither "checkpoints equal" nor M9's checkpoint
    // part: the run command itself takes 30,000 when the flag is absent.
    [Test]
    public void PairLong_RequestCarriesTheDefaultCheckpoints()
    {
        RequestOf("run", "pair-long").Checkpoints.Should().Be(30000);
        RequestOf("run", "pair-long", "--checkpoints", "60000").Checkpoints.Should().Be(60000);
        RequestOf("run", "pair-run").Checkpoints.Should().Be(0);
    }

    // --exclusive and --build belong to the run verb: an empty root then stops at the missing harness.toml (Windows)
    // or the OS check, never at the flag.
    [Test]
    public void Run_KnowsExclusive()
    {
        var (code, text) = Run("run", "pair-run", "--exclusive", "--build", "abc1234");

        code.Should().NotBe(0);
        text.Should().NotContain("unknown flag").And.NotContain("usage:");
    }

    // Item 8a: --server-autosave M is a run option of the rig scenarios.
    [Test]
    public void Run_KnowsServerAutosave()
    {
        var (code, text) = Run("run", "pair-run", "--server-autosave", "2");

        code.Should().NotBe(0);
        text.Should().NotContain("unknown flag").And.NotContain("usage:").And.NotContain("--server-autosave");
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("121")]
    public void ServerAutosave_NeedsOneTo120Minutes(string value)
    {
        var (code, text) = Run("run", "pair-run", "--server-autosave", value);

        code.Should().Be(3);
        text.Should().Contain("--server-autosave needs 1 to 120 minutes");
    }

    [TestCase("hosted")]
    [TestCase("replay-twice")]
    public void ServerAutosave_AppliesToRigScenarios(string scenario)
    {
        var (code, text) = Run("run", scenario, "--server-autosave", "2");

        code.Should().Be(3);
        text.Should().Contain("--server-autosave applies to rig scenarios");
    }

    [TestCase("auto", DesyncTableChoice.Auto)]
    [TestCase("on", DesyncTableChoice.On)]
    [TestCase("off", DesyncTableChoice.Off)]
    public void DesyncTable_ReachesTheRequest(string value, DesyncTableChoice expected)
    {
        RequestOf("run", "pair-run", "--desync-table", value).DesyncTable.Should().Be(expected);
        RequestOf("run", "pair-run").DesyncTable.Should().Be(DesyncTableChoice.Auto);
    }

    [Test]
    public void DesyncTable_RefusesOtherValues()
    {
        var (code, text) = Run("run", "pair-run", "--desync-table", "maybe");

        code.Should().Be(3);
        text.Should().Contain("--desync-table needs auto, on or off");
    }

    [TestCase("hosted")]
    [TestCase("replay-twice")]
    public void DesyncTable_AppliesToRigScenarios(string scenario)
    {
        var (code, text) = Run("run", scenario, "--desync-table", "on");

        code.Should().Be(3);
        text.Should().Contain("--desync-table applies to rig scenarios");
    }

    [Test]
    public void FaultHeal_RefusesReportMode_AndTheDefaultMode()
    {
        var (code, text) = Run("run", "fault-heal", "--mode", "Report");
        code.Should().Be(3);
        text.Should().Contain("fault-heal needs --mode Log: the healer acts only while standaloneDesyncCheck is Log");

        var (code2, text2) = Run("run", "fault-heal");
        code2.Should().Be(3);
        text2.Should().Contain("fault-heal needs --mode Log");
    }

    [Test]
    public void FaultHeal_WithModeLog_IsAccepted()
    {
        var request = RequestOf("run", "fault-heal", "--mode", "Log");

        request.Mode.Should().Be(StandaloneDesyncCheck.Log);
    }

    // --culture-b <name> starts instance B under another culture (the rig's culture rows).
    [Test]
    public void Run_KnowsCultureB()
    {
        var (code, text) = Run("run", "pair-run", "--culture-b", "de-DE");

        code.Should().NotBe(0);
        text.Should().NotContain("unknown flag").And.NotContain("usage:").And.NotContain("--culture-b");
        RequestOf("run", "pair-run", "--culture-b", "de-DE").CultureB.Should().Be("de-DE");
        RequestOf("run", "pair-run").CultureB.Should().BeNull();
    }

    [TestCase("hosted")]
    [TestCase("replay-twice")]
    public void CultureB_AppliesToRigScenarios(string scenario)
    {
        var (code, text) = Run("run", scenario, "--culture-b", "de-DE");

        code.Should().Be(3);
        text.Should().Contain("--culture-b applies to rig scenarios");
    }

    [Test]
    public void CultureB_NeedsAKnownCulture()
    {
        // The premise: the name is not one of the cultures the runtime lists, whatever ICU does with unknown names.
        System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.AllCultures)
            .Select(c => c.Name).Should().NotContain("xx-NOPE");

        var (code, text) = Run("run", "pair-run", "--culture-b", "xx-NOPE");

        code.Should().Be(3);
        text.Should().Contain("--culture-b needs a culture name such as de-DE");
    }

    // hosted and replay-twice do not read --build, so they refuse it instead of running another build in silence.
    [TestCase("hosted")]
    [TestCase("replay-twice")]
    public void Build_AppliesToRigScenarios(string scenario)
    {
        var (code, text) = Run("run", scenario, "--build", "abc1234");

        code.Should().Be(3);
        text.Should().Contain("--build applies to rig scenarios");
    }

    [TestCase("--checkpoints", "6000")]
    [TestCase("--sample", "300")]
    [TestCase("--no-digest", null)]
    public void ReplayTwice_RefusesTheDigestAndCheckpointOptions(string option, string? value)
    {
        var args = new List<string> { "run", ReplayTwice.Name, option };
        if (value != null) args.Add(value);

        var (code, text) = Run(args.ToArray());

        code.Should().Be(3);
        text.Should().Contain($"{option} does not apply to {ReplayTwice.Name}");
    }

    [TestCase("--checkpoints", "6000", "--checkpoints does not apply to hosted")]
    [TestCase("--mode", "Log", "--mode does not apply to hosted")]
    [TestCase("--password", null, "--password does not apply to hosted")]
    public void Hosted_RefusesTheRigOnlyOptions(string option, string? value, string text)
    {
        var args = new List<string> { "run", "hosted", option };
        if (value != null) args.Add(value);

        var (code, output) = Run(args.ToArray());

        code.Should().Be(3);
        output.Should().Contain(text);
    }

    [Test]
    public void SaveSeed_BelongsToHosted()
    {
        var (code, text) = Run("run", "pair-run", "--save-seed", "x");

        code.Should().Be(3);
        text.Should().Contain("--save-seed belongs to hosted");
    }

    [Test]
    public void ReplayTwice_RefusesDevMode()
    {
        var (code, text) = Run("run", ReplayTwice.Name, "--devmode", "a");

        code.Should().Be(3);
        text.Should().Contain("--devmode applies to rig scenarios");
    }

    [Test]
    public void FaultState_RefusesNoDigest()
    {
        var (code, text) = Run("run", "fault-state", "--no-digest");

        code.Should().Be(3);
        text.Should().Contain("--no-digest does not apply to fault-state");
    }

    [TestCase("20000", "18000", "17999")]
    [TestCase("3000", "5999", "5998")]
    [TestCase("6000", "6000", "5999")]
    public void FaultState_RefusesASampleThatLeavesNoSampledTimerAfterTheFault(string sample, string ticks,
        string last)
    {
        var (code, text) = Run("run", "fault-state", "--sample", sample, "--ticks", ticks);

        code.Should().Be(3);
        text.Should().Contain($"--sample {sample} leaves no sampled timer from 3001 to {last}");
    }

    [TestCase("1", "3000")]
    [TestCase("1", "3001")]
    public void FaultState_RefusesARunThatEndsBeforeATimerAfterTheFault(string sample, string ticks)
    {
        var (code, text) = Run("run", "fault-state", "--sample", sample, "--ticks", ticks);

        code.Should().Be(3);
        text.Should().Contain("fault-state needs --ticks above 3001");
    }

    [TestCase(18000, 600)]
    [TestCase(18001, 18000)]
    [TestCase(6000, 3001)]
    [TestCase(3002, 1)]
    public void FaultStateSampleRule_AcceptsASampledTimerAfterTheFault(int ticks, int sample)
    {
        Scenarios.FaultStateSampleRefusal(ticks, sample).Should().BeNull();
    }

    [Test]
    public void FaultStateSampleRule_NamesTheLastSampledTimer()
    {
        Scenarios.FaultStateSampleRefusal(5999, 3000).Should()
            .Be("--sample 3000 leaves no sampled timer from 3001 to 5998: fault-state needs one after its fault at 3000");
    }

    [Test]
    public void OutSeedThatExists_IsRefusedAlsoWhenTheInputSeedIsMissing()
    {
        Directory.CreateDirectory(Path.Combine(emptyRoot, "seeds", "two-colony"));
        File.WriteAllText(layout.SeedZip("two-colony"), "x");

        var (code, text) = Run("run", "second-colony", "--seed", "nope");

        code.Should().Be(3);
        text.Should().Contain($"seed two-colony exists at {layout.SeedZip("two-colony")}: pass --force to replace it");
    }

    [Test]
    public void SeedWithAnInvalidInfoEntry_IsARefusalWithExit3()
    {
        var path = layout.SeedZip("badinfo");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("info").Open()))
            w.Write("this is no xml");

        var (code, text) = Run("run", "pair-run", "--seed", "badinfo");

        code.Should().Be(3);
        text.Should().Contain("seed badinfo: ");
    }

    [TestCase("mode000")]
    [TestCase("locked")]
    public void SeedZipThatCannotBeRead_IsARefusalWithExit3(string how)
    {
        var path = layout.SeedZip("locked");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        using var _ = Unreadable.Make(path, how);

        var (code, text) = Run("run", "pair-run", "--seed", "locked");

        code.Should().Be(3);
        text.Should().Contain("seed locked: ");
    }

    // A seed with async time and multifaction whose zip names one map, so it holds one colony.
    private void WriteOneColonySeed(string name)
    {
        var path = layout.SeedZip(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var info = ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = 11, multifaction = true, asyncTime = true,
            sections = [new ReplaySection(0, 0)]
        });
        foreach (var (entry, bytes) in new[] { ("info", info), ("world/000_save", new byte[] { 1 }),
                     ("maps/000_0_save", new byte[] { 1 }) })
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes, 0, bytes.Length);
        }
    }

    // A two-colony seed: async time, multifaction, two maps and a colonies entry.
    private void WriteTwoColonySeed(string name)
    {
        var path = layout.SeedZip(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var info = ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = 11, multifaction = true, asyncTime = true,
            sections = [new ReplaySection(0, 9119)]
        });
        foreach (var (entry, bytes) in new[]
                 {
                     ("info", info), ("world/000_save", new byte[] { 1 }), ("maps/000_0_save", new byte[] { 1 }),
                     ("maps/000_1_save", new byte[] { 1 }),
                     (SavedExport.ColoniesEntry,
                         System.Text.Encoding.UTF8.GetBytes(
                             "faction=11 map=0" + (char)10 + "faction=16 map=1" + (char)10))
                 })
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes, 0, bytes.Length);
        }
    }

    [Test]
    public void TheSoakCommandLine_PassesEveryRefusalOnATwoColonySeed()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("on Windows the run starts; the refusals are the point here");
        WriteTwoColonySeed("two-colony");

        var (code, text) = Run("run", "solo-cycles", "--seed", "two-colony", "--cycles", "28", "--stretch", "18000",
            "--restart-every", "4", "--kill-every", "8", "--idle-gap", "60@14", "--sample", "6000");

        text.Should().Contain("run needs Windows");
        code.Should().Be(3);
    }

    [TestCase("vl1")]
    [TestCase("vl14v")]
    public void Vl_WithoutDebugMode_IsRefused(string scenario)
    {
        var (code, text) = Run("run", scenario);

        code.Should().Be(3);
        text.Should().Contain($"{scenario} needs --debugmode");
    }

    [Test]
    public void Vl_WithDebugMode_TakesTheLeadInTicksAndRefusesTheFlagsItDoesNotUse()
    {
        var request = RequestOf("run", "vl1", "--debugmode");
        request.Ticks.Should().Be(6600);
        request.DebugMode.Should().BeTrue();

        var (code, text) = Run("run", "vl1", "--debugmode", "--checkpoints", "6000");
        code.Should().Be(3);
        text.Should().Contain("--checkpoints does not apply to vl1");
        (code, text) = Run("run", "vl1", "--debugmode", "--devmode", "a");
        code.Should().Be(3);
        text.Should().Contain("--devmode does not apply to vl1");
        (code, text) = Run("run", "vl1", "--debugmode", "--ticks", "6000");
        code.Should().Be(3);
        text.Should().Contain("vl1 needs --ticks of at least 6600");
    }

    [Test]
    public void Vl12_NeedsTheMixedLaunch()
    {
        foreach (var flags in new[] { Array.Empty<string>(), new[] { "--windowed" } })
        {
            var (code, text) = Run(["run", "vl12", "--debugmode", .. flags]);
            code.Should().Be(3);
            text.Should().Contain("vl12 needs a windowed A and a batch B: run it with --mixed");
        }

        var request = RequestOf("run", "vl12", "--debugmode", "--mixed");
        request.ModeA.Should().Be(LaunchMode.Windowed);
        request.ModeB.Should().Be(LaunchMode.Batch);
        request.Ticks.Should().Be(6600);
        RequestOf("run", "vl1", "--debugmode").ModeA.Should().Be(LaunchMode.Batch);
    }

    [Test]
    public void DlcAno4_NeedsAWindowedA()
    {
        var (code, text) = Run("run", "dlc-ano4", "--debugmode");
        code.Should().Be(3);
        text.Should().Contain("dlc-ano4 needs a windowed A (a batch camera's view rect holds no cell): run it with --mixed");

        DlcScenarios.ModeRefusal("dlc-ano4", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
        DlcScenarios.ModeRefusal("dlc-ano4", LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull();
        DlcScenarios.ModeRefusal("dlc-ano4", LaunchMode.Batch, LaunchMode.Batch).Should().NotBeNull();
        // The monolith gizmo rows refuse a batch A too (DlcScenariosTest.ModeRefusal_TheGizmoRowsNeedAWindowedA).
        string[] gizmoRows = ["dlc-guard-off", "dlc-guard-on", "dlc-mono-end", DlcScenarios.UnsafeReload];
        // dlc-bio1-return is windowed-only too (A8 of rig round 1: caravan-enter builds float menu options), and so is dlc-anim (sweep 1205 P77).
        foreach (var row in DlcScenarios.Names.Where(n => n != "dlc-ano4" && n != "dlc-bio1-return" && n != "dlc-anim" && !gizmoRows.Contains(n)))
            DlcScenarios.ModeRefusal(row, LaunchMode.Batch, LaunchMode.Batch).Should().BeNull(row);
    }

    [Test]
    public void SoloNeedsTwoColonies()
    {
        WriteOneColonySeed("mf");

        var (code, text) = Run("run", "solo-cycles", "--seed", "mf");

        code.Should().Be(3);
        text.Should().Contain("solo-cycles needs a seed with async time, multifaction and two colonies");
    }

    [TestCase("offline-hold")]
    [TestCase("hold-refuse-restart")]
    [TestCase("pair-speeds")]
    [TestCase("pair-churn")]
    [TestCase("pair-lag")]
    [TestCase("pair-long")]
    public void EveryNewScenarioNeedsTwoColonies(string scenario)
    {
        WriteOneColonySeed("mf");

        var (code, text) = Run("run", scenario, "--seed", "mf");

        code.Should().Be(3);
        text.Should().Contain($"{scenario} needs a seed with async time, multifaction and two colonies");
    }

    [Test]
    public void OptionBelongsToItsScenario()
    {
        var (code, text) = Run("run", "pair-run", "--cycles", "3");
        code.Should().Be(3);
        text.Should().Contain("--cycles belongs to solo-cycles");

        (code, text) = Run("run", "stock-read", "--solo");
        code.Should().Be(3);
        text.Should().Contain("--solo belongs to pods-usable and caravan-delivery");
    }

    [TestCase("--stretch", "6000")]
    [TestCase("--gap", "30")]
    [TestCase("--restart-every", "2")]
    [TestCase("--kill-every", "8")]
    [TestCase("--idle-gap", "60@14")]
    [TestCase("--trade", null)]
    public void SoloCyclesOptions_BelongToSoloCycles(string option, string? value)
    {
        var args = new List<string> { "run", "pair-run", option };
        if (value != null) args.Add(value);

        var (code, text) = Run(args.ToArray());

        code.Should().Be(3);
        text.Should().Contain($"{option} belongs to solo-cycles");
    }

    [TestCase("--factions", "Owned")]
    [TestCase("--hold", "off")]
    [TestCase("--autosave", "off")]
    public void SoloSettingOptions_BelongToTheSoloScenarios(string option, string value)
    {
        var (code, text) = Run("run", "pair-run", option, value);

        code.Should().Be(3);
        text.Should().Contain($"{option} belongs to the solo and pair scenarios and pods-usable --solo");
    }

    [Test]
    public void SpeedB_BelongsToPodsUsableSolo()
    {
        var (code, text) = Run("run", "pair-run", "--speed-b", "1");
        code.Should().Be(3);
        text.Should().Contain("--speed-b belongs to pods-usable");

        (code, text) = Run("run", "pods-usable", "--speed-b", "1");
        code.Should().Be(3);
        text.Should().Contain("--speed-b needs --solo");
    }

    [Test]
    public void Trade_IsRefusedOnSoloCyclesUntilTheEconomyRows()
    {
        var (code, text) = Run("run", "solo-cycles", "--trade");

        code.Should().Be(3);
        text.Should().Contain("--trade needs the economy rows of the solo plan (Task 11b)");
    }

    [TestCase("--factions", "Fixed", "--factions needs Remember or Owned")]
    [TestCase("--hold", "maybe", "--hold needs on or off")]
    [TestCase("--autosave", "week", "--autosave needs day, off or a number of minutes")]
    [TestCase("--autosave", "0", "--autosave needs day, off or a number of minutes")]
    [TestCase("--ticks", "9000", "--ticks does not apply to solo-cycles")]
    [TestCase("--stretch", "1000", "--stretch needs at least 4200")]
    [TestCase("--cycles", "0", "--cycles needs a positive number")]
    [TestCase("--idle-gap", "sixty", "--idle-gap needs <minutes>@<gap>")]
    [TestCase("--idle-gap", "60@9", "--idle-gap names gap 9, the run has gaps 1 to 4")]
    [TestCase("--checkpoints", "6000", "--checkpoints does not apply to solo-cycles")]
    public void SoloCyclesOptionValues_AreChecked(string option, string value, string expected)
    {
        var (code, text) = Run("run", "solo-cycles", option, value);

        code.Should().Be(3);
        text.Should().Contain(expected);
    }

    [TestCase("offline-hold")]
    [TestCase("hold-refuse-restart")]
    [TestCase("pair-churn")]
    public void CheckpointsFlag_IsRefusedWhereAPlanLeaves(string scenario)
    {
        var (code, text) = Run("run", scenario, "--checkpoints", "6000");

        code.Should().Be(3);
        text.Should().Contain($"--checkpoints does not apply to {scenario}");
    }

    [Test]
    public void FixedFrameScenario_RefusesTooFewTicks()
    {
        var (code, text) = Run("run", "offline-hold", "--ticks", "9000");

        code.Should().Be(3);
        text.Should().Contain("offline-hold needs --ticks of at least 18000");
    }
}
