using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class GenerationKeepsTest
{
    private const string Sample = "[keeps]\nauto-heal = \"000142-20261129T031500Z\"\nauto-pin = \"000139-20261128T200000Z\"\n";

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder recorder = null!;
    private ServerPlayer dylan = null!, anna = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        history = server.history!;
        server.running = true;
        console = new PrivateRecordingChatSource();
        dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);
        recorder = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private string KeepsFile => Path.Combine(dir.Path, "history", "keeps.toml");

    // Seqs 1 to 3 at ticks 50, 90 and 150.
    private void ThreeGenerations()
    {
        Generations.Write(dir.Path, 1, Worlds.Now.AddMinutes(1), tick: 50);
        Generations.Write(dir.Path, 2, Worlds.Now.AddMinutes(2), tick: 90);
        Generations.Write(dir.Path, 3, Worlds.Now.AddMinutes(3), tick: 150);
        history.LoadIndex();
    }

    private static string Id(int seq) => GenerationId.Format(seq, Worlds.Now.AddMinutes(seq));

    // ---- the sidecar text ----

    [Test]
    public void Parse_TheSample_GivesTwoEntries()
    {
        var keeps = GenerationKeeps.Parse(Sample, out var reason);
        Assert.That(reason, Is.Empty);
        Assert.That(keeps.Auto, Has.Count.EqualTo(2));
        Assert.That(keeps.Auto["auto-heal"], Is.EqualTo("000142-20261129T031500Z"));
        Assert.That(keeps.Owner, Is.Empty);
    }

    [TestCase("[keeps\nauto-heal = 1")]
    [TestCase("[keeps]\nauto-heal = \"nope\"\n")]
    [TestCase("[keeps]\nauto-heal = 5\n")]
    [TestCase("[keeps]\nraid = \"000142-20261129T031500Z\"\n")]
    [TestCase("[owner]\nauto-pin = \"000142-20261129T031500Z\"\n")]
    [TestCase("[keeps]\nauto-heal = \"000142-20261129T031500Z\"\nauto-heal = \"000143-20261129T031500Z\"\n")]
    [TestCase("[keeps]\nauto-heal = \"000142-20261129T031500Z\"\n[owner]\nauto-heal = \"000142-20261129T031500Z\"\n")]
    [TestCase("keeps = 4\n")]
    public void Parse_BadText_GivesAnEmptySetAndAReason(string text)
    {
        var keeps = GenerationKeeps.Parse(text, out var reason);
        Assert.That(keeps.IsEmpty, Is.True);
        Assert.That(reason, Is.Not.Empty);
    }

    [Test]
    public void Parse_OverSixteenKiB_GivesAnEmptySetAndAReason()
    {
        var text = Sample + "# " + new string('x', HistoryLimits.KeepsFileMaxBytes) + "\n";
        var keeps = GenerationKeeps.Parse(text, out var reason);
        Assert.That(keeps.IsEmpty, Is.True);
        Assert.That(reason, Does.Contain("16 KiB"));
    }

    [Test]
    public void ToToml_RoundTrips_AndIsSorted()
    {
        var keeps = new GenerationKeeps(
            new Dictionary<string, string> { ["auto-pin"] = Id(1), ["auto-heal"] = Id(2) },
            new Dictionary<string, string> { ["before-raid"] = Id(3), ["alpha"] = Id(4) });
        var text = keeps.ToToml();

        Assert.That(text.IndexOf("auto-heal", StringComparison.Ordinal), Is.LessThan(text.IndexOf("auto-pin", StringComparison.Ordinal)));
        Assert.That(text.IndexOf("alpha", StringComparison.Ordinal), Is.LessThan(text.IndexOf("before-raid", StringComparison.Ordinal)));
        var back = GenerationKeeps.Parse(text, out var reason);
        Assert.That(reason, Is.Empty);
        Assert.That(back.ToToml(), Is.EqualTo(text));
        Assert.That(back.Auto["auto-heal"], Is.EqualTo(Id(2)));
        Assert.That(back.Owner["alpha"], Is.EqualTo(Id(4)));
    }

    // ---- retention ----

    private static GenerationInfo Info(int seq, string keep = "") =>
        new(Id(seq), seq, "joinpoint", Worlds.Now.AddMinutes(seq), 100, HistoryLimits.MiB, "", "", "", "", "", keep);

    [Test]
    public void Tiers_GiveKToTheFiveNewestOwnerKeeps_AndAToEveryAutoKeep()
    {
        var options = new HistoryOptions { KeepRecent = 1, KeepHourly = 0, KeepDaily = 0 };
        var all = new List<GenerationInfo>();
        for (var seq = 1; seq <= 6; seq++) all.Add(Info(seq, "own" + seq));
        all.Add(Info(7, "auto-heal"));
        all.Add(Info(8, "auto-pin"));
        all.Add(Info(9, "auto-upgrade"));
        all.Add(Info(10));

        var tiers = GenerationRetention.Tiers(all, options);

        Assert.That(tiers[Id(1)], Is.EqualTo(""), "the sixth owner keep falls out of K");
        for (var seq = 2; seq <= 6; seq++) Assert.That(tiers[Id(seq)], Is.EqualTo("K"), "seq " + seq);
        foreach (var seq in new[] { 7, 8, 9 }) Assert.That(tiers[Id(seq)], Is.EqualTo("A"), "seq " + seq);
        Assert.That(tiers[Id(10)], Is.EqualTo("R"));
    }

    [Test]
    public void Plan_NeverListsAKeep_ForDeletion()
    {
        var options = new HistoryOptions { KeepRecent = 1, KeepHourly = 0, KeepDaily = 0 };
        var all = new List<GenerationInfo>
        {
            Info(1, "auto-heal"), Info(2, "auto-pin"), Info(3, "auto-upgrade"), Info(4), Info(5), Info(6),
        };

        var after = GenerationRetention.Plan(all, null, Worlds.Now.AddHours(1), options, 0, null);
        Assert.That(after.DeleteAfter, Is.EquivalentTo(new[] { Id(4), Id(5) }));

        var first = GenerationRetention.Plan(all, 1000, Worlds.Now.AddHours(1), options, 0, null);
        foreach (var id in new[] { Id(1), Id(2), Id(3) })
            Assert.That(first.DeleteFirst.Concat(first.DeleteAfter), Does.Not.Contain(id));
    }

    // ---- KeepAuto ----

    [Test]
    public void KeepAuto_KeepsTheNewestGenerationAtOrBeforeTheTick_AndRaisesOnce()
    {
        ThreeGenerations();

        Assert.That(history.KeepAuto("auto-heal", 100, "heal"), Is.EqualTo(KeepOutcome.Kept));

        var kept = history.List().Single(g => g.Keep.Contains("auto-heal"));
        Assert.That(kept.Seq, Is.EqualTo(2));
        Assert.That(kept.Tiers, Does.Contain("A"));
        var ev = recorder.Events.Single(e => e.Kind == "rollback.kept");
        Assert.That(ev.Text, Is.EqualTo("Kept generation 2 as \"auto-heal\" before a heal (tick 90)."));
        Assert.That(ev.Data["generation"], Is.EqualTo(Id(2)));
        Assert.That(ev.Data["label"], Is.EqualTo("auto-heal"));
        Assert.That(ev.Data["tick"], Is.EqualTo("90"));
        Assert.That(ev.Data["why"], Is.EqualTo("heal"));
        Assert.That(info, Does.Contain("Kept generation 2 as \"auto-heal\" before a heal (tick 90)."));
        Assert.That(File.ReadAllText(KeepsFile), Does.Contain("auto-heal = \"" + Id(2) + "\""));

        Assert.That(history.KeepAuto("auto-heal", 100, "heal"), Is.EqualTo(KeepOutcome.Already));
        Assert.That(recorder.Events.Count(e => e.Kind == "rollback.kept"), Is.EqualTo(1));
    }

    [Test]
    public void KeepAuto_WithMaxValue_KeepsTheNewest_AndTheLabelsAreIndependent()
    {
        ThreeGenerations();
        history.KeepAuto("auto-heal", 100, "heal");

        Assert.That(history.KeepAuto("auto-pin", int.MaxValue, "pin"), Is.EqualTo(KeepOutcome.Kept));

        Assert.That(history.List().Single(g => g.Keep.Contains("auto-pin")).Seq, Is.EqualTo(3));
        Assert.That(history.List().Single(g => g.Keep.Contains("auto-heal")).Seq, Is.EqualTo(2));
        Assert.That(recorder.Events.Last(e => e.Kind == "rollback.kept").Text,
            Is.EqualTo("Kept generation 3 as \"auto-pin\" before a mod re-pin (tick 150)."));
    }

    [Test]
    public void KeepAuto_AutoHeal_StaysInsideTheStormWindow_AndMovesAfterIt()
    {
        ThreeGenerations();
        history.KeepAuto("auto-heal", 100, "heal");
        Assert.That(history.List().Single(g => g.Keep.Contains("auto-heal")).Seq, Is.EqualTo(2));

        Assert.That(history.KeepAuto("auto-heal", 200, "heal"), Is.EqualTo(KeepOutcome.Held));
        Assert.That(history.List().Single(g => g.Keep.Contains("auto-heal")).Seq, Is.EqualTo(2));

        server.UtcNow = () => Worlds.Now.AddMinutes(2 + DesyncSettings.Default.StormMinutes + 1);
        Assert.That(history.KeepAuto("auto-heal", 200, "heal"), Is.EqualTo(KeepOutcome.Kept));
        Assert.That(history.List().Single(g => g.Keep.Contains("auto-heal")).Seq, Is.EqualTo(3));
    }

    [Test]
    public void KeepAuto_DoesNothing_WithNoGeneration_HistoryOff_OrBootstrapMode()
    {
        Assert.That(history.KeepAuto("auto-heal", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.NoGeneration));

        ThreeGenerations();
        HistoryTestSettings.Change(server, h => h with { History = h.History with { Enabled = false } });
        Assert.That(history.KeepAuto("auto-heal", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.Off));
        HistoryTestSettings.Change(server, h => h with { History = h.History with { Enabled = true } });

        server.BootstrapMode = true;
        Assert.That(history.KeepAuto("auto-heal", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.Off));
        server.BootstrapMode = false;

        Assert.That(history.KeepAuto("raid", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.Off));
        Assert.That(recorder.Events.Where(e => e.Kind == "rollback.kept"), Is.Empty);
        Assert.That(File.Exists(KeepsFile), Is.False);
    }

    [Test]
    public void KeepAuto_NeverThrows_WhenTheWriteFails()
    {
        ThreeGenerations();
        history.Files.FailName = "keeps.toml";

        Assert.That(history.KeepAuto("auto-heal", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.Off));
        Assert.That(history.List().All(g => g.Keep.Length == 0), Is.True);
        Assert.That(recorder.Events.Where(e => e.Kind == "rollback.kept"), Is.Empty);
    }

    // ---- reading it back ----

    [Test]
    public void List_ShowsTheKeep_AndResolveLabelFindsIt_AfterARestart()
    {
        ThreeGenerations();
        history.KeepAuto("auto-heal", 100, "heal");
        history.KeepOwner("before-raid");

        history.LoadIndex();

        var heal = history.ResolveLabel("auto-heal")!;
        Assert.That(heal.Seq, Is.EqualTo(2));
        Assert.That(heal.Keep, Is.EqualTo("auto-heal"));
        var named = history.ResolveLabel("before-raid")!;
        Assert.That(named.Seq, Is.EqualTo(3));
        Assert.That(named.Label, Is.Empty);
        Assert.That(named.Tiers, Does.Contain("K"));
    }

    [Test]
    public void LoadIndex_DropsAnEntryWhoseGenerationIsGone_AndLogsItOnce()
    {
        ThreeGenerations();
        var errors = new List<string>();
        ServerLog.error = errors.Add;
        File.WriteAllText(KeepsFile, "[keeps]\nauto-heal = \"" + Id(2) + "\"\nauto-pin = \"000099-20261129T031500Z\"\n");

        history.LoadIndex();

        Assert.That(history.ResolveLabel("auto-heal")!.Seq, Is.EqualTo(2));
        Assert.That(history.ResolveLabel("auto-pin"), Is.Null);
        Assert.That(errors, Is.EqualTo(new[] { "History: keeps.toml names generation 000099-20261129T031500Z, which is gone." }));
    }

    [Test]
    public void ABadSidecar_IsMovedToDotBad_BeforeTheNextKeepWritesANewOne()
    {
        ThreeGenerations();
        File.WriteAllText(KeepsFile, "[keeps\nauto-heal = 1");
        history.LoadIndex();

        Assert.That(File.Exists(KeepsFile), Is.False);
        Assert.That(File.ReadAllText(KeepsFile + ".bad"), Is.EqualTo("[keeps\nauto-heal = 1"));
        Assert.That(history.KeepAuto("auto-heal", int.MaxValue, "heal"), Is.EqualTo(KeepOutcome.Kept));
        Assert.That(File.ReadAllText(KeepsFile + ".bad"), Is.EqualTo("[keeps\nauto-heal = 1"), "the bad copy is not overwritten");
    }

    [Test]
    public void ASecondBadSidecar_DoesNotOverwriteTheFirstBadCopy()
    {
        ThreeGenerations();
        File.WriteAllText(KeepsFile, "first bad [");
        history.LoadIndex();
        File.WriteAllText(KeepsFile, "second bad [");
        history.LoadIndex();

        Assert.That(File.ReadAllText(KeepsFile + ".bad"), Is.EqualTo("first bad ["));
        Assert.That(File.ReadAllText(KeepsFile + ".bad2"), Is.EqualTo("second bad ["));
    }

    [Test]
    public void ASixthBadSidecar_ReplacesTheLastCopy_AndKeepsTheFirstFour()
    {
        ThreeGenerations();
        for (var n = 1; n <= 6; n++)
        {
            File.WriteAllText(KeepsFile, $"bad {n} [");
            history.LoadIndex();
        }

        Assert.That(File.ReadAllText(KeepsFile + ".bad"), Is.EqualTo("bad 1 ["));
        Assert.That(File.ReadAllText(KeepsFile + ".bad2"), Is.EqualTo("bad 2 ["));
        Assert.That(File.ReadAllText(KeepsFile + ".bad3"), Is.EqualTo("bad 3 ["));
        Assert.That(File.ReadAllText(KeepsFile + ".bad4"), Is.EqualTo("bad 4 ["));
        Assert.That(File.ReadAllText(KeepsFile + ".bad5"), Is.EqualTo("bad 6 ["), "the fifth copy is the one that is replaced");
        Assert.That(File.Exists(KeepsFile + ".bad6"), Is.False);
    }

    [Test]
    public void LoadIndex_IgnoresABadSidecar()
    {
        ThreeGenerations();
        File.WriteAllText(KeepsFile, "[keeps]\nraid = \"" + Id(2) + "\"\n");
        history.LoadIndex();
        Assert.That(history.List().All(g => g.Keep.Length == 0), Is.True);
    }

    // ---- checkpoint latest ----

    [Test]
    public void CheckpointLatest_NamesTheNewestGeneration_FromTheConsole_AndForAnAdmin()
    {
        ThreeGenerations();

        Run(console, "checkpoint latest before-pin");

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Is.EqualTo(new[] { "Generation 3 is now the checkpoint \"before-pin\"." }));
        var g = history.ResolveLabel("before-pin")!;
        Assert.That((g.Seq, g.Label, g.Keep), Is.EqualTo((3, "", "before-pin")));
        Assert.That(g.Tiers, Does.Contain("K"));

        Run(dylan, "checkpoint latest second");
        Assert.That(AccountTestPlayers.Conn(dylan).ChatMessages, Does.Contain("Generation 3 is now the checkpoint \"second\"."));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void CheckpointLatest_AutoLabel_WorksFromTheConsole_AndIsRefusedForAPlayer()
    {
        ThreeGenerations();

        Run(console, "checkpoint latest auto-upgrade");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Generation 3 is now the checkpoint \"auto-upgrade\"." }));
        Assert.That(history.ResolveLabel("auto-upgrade")!.Tiers, Does.Contain("A"));
        Assert.That(recorder.Events.Single(e => e.Kind == "rollback.kept").Data["why"], Is.EqualTo("upgrade"));

        Run(dylan, "checkpoint latest auto-pin");
        Run(dylan, "checkpoint auto-heal");
        var chat = AccountTestPlayers.Conn(dylan).ChatMessages;
        Assert.That(chat, Does.Contain("The label \"auto-pin\" is kept for the server. Pick another label."));
        Assert.That(chat, Does.Contain("The label \"auto-heal\" is kept for the server. Pick another label."));
        Assert.That(history.ResolveLabel("auto-pin"), Is.Null);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void CheckpointLatest_Refusals()
    {
        Run(console, "checkpoint latest");
        Run(console, "checkpoint latest a b");
        Run(console, "checkpoint latest 1x");
        Run(console, "checkpoint latest raid");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Usage: checkpoint <label> | checkpoint latest <label>",
            "Usage: checkpoint <label> | checkpoint latest <label>",
            "A label is 1 to 24 characters: a letter first, then letters, digits, _ and -.",
            "There is no generation to name.",
        }));

        console.Failures.Clear();
        ThreeGenerations();
        Run(console, "checkpoint latest raid");
        Run(console, "checkpoint latest raid");
        Assert.That(console.Failures, Is.EqualTo(new[] { "The label \"raid\" is already used by generation 3. Pick another label." }));
        Assert.That(anna.IsAdmin, Is.False);
        Run(anna, "checkpoint latest other");
        Assert.That(history.ResolveLabel("other"), Is.Null);
    }

    // ---- saves ----

    [Test]
    public void Saves_ShowsTheKeepAndTheTierLetter()
    {
        ThreeGenerations();
        history.KeepAuto("auto-heal", 100, "heal");

        Run(console, "saves");

        Assert.That(console.Messages.Single(m => m.StartsWith("2  ")), Does.Contain("A").And.EndWith("  [auto-heal]"));
        Assert.That(console.Messages.Last(), Does.EndWith("K checkpoint, A auto-kept, ! issuer differed from the desync reference, M other mods."));
    }
}
