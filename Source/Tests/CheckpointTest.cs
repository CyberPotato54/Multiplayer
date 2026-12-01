using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class CheckpointTest
{
    private const long MiB = HistoryLimits.MiB;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private PrivateRecordingChatSource console = null!;
    private ServerPlayer dylan = null!, anna = null!, alice = null!;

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
        alice = TestServers.AddPlayingPlayer(server, "alice");
        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));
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

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private GenerationInfo Gen(int seq) => history.List().Single(g => g.Seq == seq);

    private void SetHistory(Func<HistoryOptions, HistoryOptions> change) =>
        HistoryTestSettings.Change(server, h => h with { History = change(h.History) });

    // The issuer of the running join point uploads a world, as Worlds.JoinPoint does after the start.
    private void Upload(byte world = 21)
    {
        var issuer = server.GetPlayer(server.worldData.JoinPointIssuerId!.Value)!;
        server.worldData.tmpMapCmds!.GetOrAddNew(ScheduledCommand.Global).Add(Worlds.Cmd(server.gameTimer));
        ((ServerPlayingState)issuer.conn.StateObj!).HandleWorldDataUpload(
            new ByteReader(Worlds.Upload([world, 21, 22], [4], (0, [30]))));
    }

    private static string Id(int seq) => GenerationId.Format(seq, Worlds.Now.AddMinutes(seq));

    // ---- the label rules ----

    [Test]
    public void Label_Normalize_AcceptsLowerCaseAndTrimsAndLowers()
    {
        Assert.That(CheckpointLabel.Normalize("Before-Raid "), Is.EqualTo("before-raid"));
        Assert.That(CheckpointLabel.Normalize("a"), Is.EqualTo("a"));
        Assert.That(CheckpointLabel.Normalize("x_1"), Is.EqualTo("x_1"));
        var longest = "a" + new string('b', 23);
        Assert.That(CheckpointLabel.Normalize(longest), Is.EqualTo(longest));
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("1abc")]
    [TestCase("-a")]
    [TestCase("../x")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    [TestCase("/etc")]
    [TestCase("C:x")]
    [TestCase("a b")]
    [TestCase("a.b")]
    [TestCase("abcdefghijklmnopqrstuvwxy")]
    [TestCase("é")]
    [TestCase("a\nb")]
    [TestCase("a\0b")]
    [TestCase("a‮b")]
    public void Label_Normalize_RefusesPathsAndOddText(string text)
    {
        Assert.That(CheckpointLabel.Normalize(text), Is.Null);
    }

    [Test]
    public void Label_Normalize_RefusesNull()
    {
        Assert.That(CheckpointLabel.Normalize(null), Is.Null);
    }

    [Test]
    public void Label_Reserved_WordsAreRefused()
    {
        foreach (var word in new[] { "latest", "list", "remove", "confirm", "none" })
            Assert.That(CheckpointLabel.IsReserved(word), Is.True, word);
        Assert.That(CheckpointLabel.IsReserved("raid"), Is.False);
    }

    // ---- the manifest ----

    private static GenerationManifest Manifest(string label = "") =>
        new(1, Id(1), 1, "joinpoint", false, Worlds.Now, 100, "", "", MpVersion.Version, "", "", 1,
            [new ManifestFile("world.dat", 1, HistoryText.Sha256Hex([1]))], label);

    [Test]
    public void Manifest_Unlabelled_WritesNoLabelLine_AndIsByteIdenticalToBefore()
    {
        var id = Generations.Write(dir.Path, 1, Worlds.Now);
        var text = File.ReadAllText(Path.Combine(dir.Path, "history", id, GenerationManifest.FileName));
        Assert.That(text, Does.Not.Contain("label"));

        var withDefault = new GenerationManifest(1, Id(1), 1, "joinpoint", false, Worlds.Now, 100, "", "", MpVersion.Version,
            "", "", 1, [new ManifestFile("world.dat", 1, HistoryText.Sha256Hex([1]))]);
        Assert.That(Manifest().ToToml(), Is.EqualTo(withDefault.ToToml()));
        Assert.That(Manifest().ToToml(), Does.Not.Contain("label"));
    }

    [Test]
    public void Manifest_Labelled_RoundTrips()
    {
        var toml = Manifest("before-raid").ToToml();
        Assert.That(GenerationManifest.TryParse(toml, Id(1), out var parsed, out var reason), Is.True, reason);
        Assert.That(parsed!.Label, Is.EqualTo("before-raid"));
        Assert.That(toml.IndexOf("label = ", StringComparison.Ordinal),
            Is.GreaterThan(toml.IndexOf("bytes = ", StringComparison.Ordinal))
                .And.LessThan(toml.IndexOf("[[file]]", StringComparison.Ordinal)));
    }

    [TestCase("latest")]
    [TestCase("list")]
    [TestCase("remove")]
    [TestCase("confirm")]
    [TestCase("none")]
    public void Manifest_WithAReservedWordAsLabel_ReadsAsUnlabelled(string word)
    {
        var toml = Manifest().ToToml().Replace("[[file]]", $"label = \"{word}\"\n\n[[file]]");
        Assert.That(GenerationManifest.TryParse(toml, Id(1), out var parsed, out var reason), Is.True, reason);
        Assert.That(parsed!.Label, Is.EqualTo(""));
    }

    [Test]
    public void Manifest_FromTheOldWriter_ReadsAsUnlabelled()
    {
        Assert.That(GenerationManifest.TryParse(Manifest().ToToml(), Id(1), out var parsed, out _), Is.True);
        Assert.That(parsed!.Label, Is.EqualTo(""));
    }

    [TestCase("label = \"../x\"")]
    [TestCase("label = 5")]
    [TestCase("label = \"\"")]
    public void Manifest_WithABadLabelLine_ReadsAsUnlabelled_AndStillParses(string line)
    {
        var toml = Manifest().ToToml().Replace("[[file]]", line + "\n\n[[file]]");
        Assert.That(GenerationManifest.TryParse(toml, Id(1), out var parsed, out var reason), Is.True, reason);
        Assert.That(parsed!.Label, Is.EqualTo(""));
    }

    [Test]
    public void ALabelledGeneration_IsReadBackFromDisk_AlongsideAnUnlabelledOne()
    {
        Generations.Write(dir.Path, 1, Worlds.Now);
        Generations.Write(dir.Path, 2, Worlds.Now.AddMinutes(1), label: "raid");
        history.LoadIndex();
        Assert.That(history.List().Select(g => g.Label), Is.EqualTo(new[] { "raid", "" }));
        Assert.That(history.List().Select(g => g.Tiers), Is.EqualTo(new[] { "R K", "R H D" }));
    }

    // ---- tier K ----

    [Test]
    public void Tier_K_MarksTheFiveNewestLabelled()
    {
        for (var seq = 1; seq <= 10; seq++)
            Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), label: seq <= 7 ? "l" + seq : "");
        history.LoadIndex();

        foreach (var g in history.List())
        {
            var hasK = g.Tiers.Split(' ').Contains("K");
            Assert.That(hasK, Is.EqualTo(g.Seq is >= 3 and <= 7), $"seq {g.Seq}");
        }
    }

    [Test]
    public void Tier_K_KeepsALabelledGenerationThatNoOtherTierKeeps()
    {
        SetHistory(h => h with { KeepRecent = 2, KeepHourly = 0, KeepDaily = 0 });
        Generations.Write(dir.Path, 1, Worlds.Now.AddMinutes(1), label: "old");
        for (var seq = 2; seq <= 11; seq++) Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq));
        history.LoadIndex();

        server.gameTimer = 500;
        Worlds.JoinPoint(server, alice, [50, 21, 22], (0, [30]));

        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 12, 11, 1 }));
    }

    [Test]
    public void Tier_K_DoesNotProtectFromTheBudget()
    {
        SetHistory(h => h with { MaxTotalMiB = 128 });
        for (var seq = 1; seq <= 5; seq++)
            Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), declaredBytes: 26 * MiB, label: "l" + seq);
        history.LoadIndex();

        server.gameTimer = 500;
        Worlds.JoinPoint(server, alice, [50, 21, 22], (0, [30]));

        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 5, 4, 3, 2, 1 }));
        Assert.That(history.LastStagedReason, Does.Contain("budget"));
    }

    private static GenerationInfo Info(int seq, string label) =>
        new(Id(seq), seq, "joinpoint", Worlds.Now.AddMinutes(seq), 100, MiB, "", "", "", "", label);

    [Test]
    public void Plan_TheNextLabelledMemberCountsForK()
    {
        var options = new HistoryOptions { KeepRecent = 2, KeepHourly = 0, KeepDaily = 0 };
        var five = Enumerable.Range(1, 5).Select(i => Info(i, "l" + i)).ToList();

        var plain = GenerationRetention.Plan(five, 1000, Worlds.Now.AddHours(1), options, 0, null);
        Assert.That(plain.DeleteFirst.Concat(plain.DeleteAfter), Is.Empty);

        var sixth = GenerationRetention.Plan(five, 1000, Worlds.Now.AddHours(1), options, 0, null, "joinpoint", "l6");
        // The oldest labelled member loses K when the sixth is counted; it has no other tier, so it goes.
        Assert.That(sixth.DeleteFirst.Concat(sixth.DeleteAfter), Is.EqualTo(new[] { Id(1) }));
    }

    // ---- resolving ----

    [Test]
    public void Resolve_ByLabel_GivesTheNewestWithThatLabel_AndStagedNeverResolves()
    {
        Generations.Write(dir.Path, 1, Worlds.Now.AddMinutes(1), label: "raid");
        Generations.Write(dir.Path, 2, Worlds.Now.AddMinutes(2), label: "other");
        Generations.Write(dir.Path, 3, Worlds.Now.AddMinutes(3), label: "raid");
        Generations.Write(dir.Path, 4, Worlds.Now.AddMinutes(4), label: "staged", staged: true);
        history.LoadIndex();

        Assert.That(history.ResolveLabel("raid")!.Seq, Is.EqualTo(3));
        Assert.That(history.ResolveLabel("RAID")!.Seq, Is.EqualTo(3));
        Assert.That(history.ResolveLabel("staged"), Is.Null);
        Assert.That(history.ResolveLabel("../x"), Is.Null);
        Assert.That(history.ResolveLabel("12"), Is.Null);
        Assert.That(history.ResolveLabel(""), Is.Null);
    }

    // ---- the command ----

    [Test]
    public void Checkpoint_StartsAJoinPoint_WithTheCommandCause_AndStoresTheLabel()
    {
        Run(console, "checkpoint raid");

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Is.EqualTo(new[] { "Checkpoint \"raid\" started. It is kept when the join point is written." }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Command));

        Upload();

        var g = history.List()[0];
        Assert.That(g.Label, Is.EqualTo("raid"));
        Assert.That(g.Kind, Is.EqualTo("joinpoint"));
        Assert.That(g.Seq, Is.EqualTo(1));
        Assert.That(Chat(dylan), Does.Contain("Server: checkpoint \"raid\" saved as generation 1."));
        Assert.That(info, Does.Contain("Server: checkpoint \"raid\" saved as generation 1."));
        Assert.That(File.ReadAllText(Path.Combine(dir.Path, "history", g.Id, GenerationManifest.FileName)),
            Does.Contain("label = \"raid\""));
    }

    [Test]
    public void Checkpoint_IsLowerCased()
    {
        Run(console, "checkpoint Before-Raid");
        Upload();
        Assert.That(history.List()[0].Label, Is.EqualTo("before-raid"));
    }

    [Test]
    public void Checkpoint_BadArguments_AreRefusedWithTheExactTexts()
    {
        Run(console, "checkpoint");
        Run(console, "checkpoint a b");
        Run(console, "checkpoint 1x");
        Run(console, "checkpoint ../x");
        Run(console, "checkpoint latest");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Usage: checkpoint <label> | checkpoint latest <label>",
            "Usage: checkpoint <label> | checkpoint latest <label>",
            "A label is 1 to 24 characters: a letter first, then letters, digits, _ and -.",
            "A label is 1 to 24 characters: a letter first, then letters, digits, _ and -.",
            "Usage: checkpoint <label> | checkpoint latest <label>",
        }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        console.Failures.Clear();
        Generations.Write(dir.Path, 4, Worlds.Now, label: "raid");
        history.LoadIndex();
        Run(console, "checkpoint raid");
        Assert.That(console.Failures, Is.EqualTo(new[] { "The label \"raid\" is already used by generation 4. Pick another label." }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        console.Failures.Clear();
        Run(console, "checkpoint one");
        Run(console, "checkpoint two");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages.Last(), Is.EqualTo("Join point creation already in progress."));
    }

    [Test]
    public void Checkpoint_WithHistoryOff_OrNoWorld_IsRefused()
    {
        SetHistory(h => h with { Enabled = false });
        Run(console, "checkpoint raid");
        Assert.That(console.Failures, Is.EqualTo(new[] { "History is off, so there is nowhere to keep a checkpoint." }));

        SetHistory(h => h with { Enabled = true });
        console.Failures.Clear();
        server.BootstrapMode = true;
        Run(console, "checkpoint raid");
        Assert.That(console.Failures, Is.EqualTo(new[] { "There is no world to checkpoint." }));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void Checkpoint_AFullBudget_SaysNotKept()
    {
        SetHistory(h => h with { MaxTotalMiB = 128 });
        for (var seq = 1; seq <= 5; seq++)
            Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), declaredBytes: 26 * MiB, label: "l" + seq);
        history.LoadIndex();

        Run(console, "checkpoint raid");
        Upload();

        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 5, 4, 3, 2, 1 }));
        Assert.That(Chat(dylan), Does.Contain(
            "Server: checkpoint \"raid\" was not kept as a generation: history/ would exceed its budget of 128 MiB."));
    }

    [Test]
    public void Checkpoint_AnAbortedJoinPoint_SaysSo_AndClearsTheLabel()
    {
        Run(console, "checkpoint raid");
        server.worldData.AbortJoinPointCreation();

        Assert.That(Chat(dylan), Does.Contain("Server: checkpoint \"raid\" was not made: the join point was aborted."));

        Run(console, "joinpoint");
        Upload();
        Assert.That(history.List()[0].Label, Is.EqualTo(""));
        Assert.That(Chat(dylan).Count(m => m.StartsWith("Server: checkpoint")), Is.EqualTo(1));
    }

    [Test]
    public void Checkpoint_AFailedWrite_KeepsTheLabelForTheRetry()
    {
        Run(console, "checkpoint raid");
        history.Files.FailFrom = history.Files.Operations + 1;
        Upload();
        history.Files.FailFrom = 0;

        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.List(), Is.Empty);
        var chatLine = Chat(dylan).Single(m => m.StartsWith("Server: checkpoint"));
        Assert.That(chatLine, Does.StartWith("Server: checkpoint \"raid\" could not be stored yet").And.EndWith(". The server tries again."));
        Assert.That(chatLine, Does.Not.Contain(dir.Path), "players get no message text, which can hold a path");
        Assert.That(chatLine.Substring("Server: ".Length), Does.Not.Contain(": "),"players get at most the exception type");
        Assert.That(info.Any(l => l.StartsWith("Server: checkpoint \"raid\" could not be stored yet: ")), Is.True, "the log keeps the reason");

        Assert.That(server.worldData.RetryJoinPointWrite(server.gameTimer, "test"), Is.True);
        Assert.That(history.List().Single().Label, Is.EqualTo("raid"));
        Assert.That(Chat(dylan).Count(m => m.StartsWith("Server: checkpoint")), Is.EqualTo(1));
    }

    [Test]
    public void Checkpoint_IsAdminOrConsoleOnly()
    {
        Run(anna, "checkpoint raid");
        Assert.That(Chat(anna).Count(m => m.Contains("No permission")), Is.EqualTo(1));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        Run(dylan, "checkpoint raid");
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    // ---- saves and rollback ----

    private void TwoGenerations()
    {
        server.gameTimer = 100;
        Worlds.JoinPoint(server, alice, [21, 21, 22], (0, [30]));
        server.gameTimer = 200;
        Worlds.JoinPointLabelled(server, alice, "raid", [22, 21, 22], (0, [30]));
        server.gameTimer = 300;
    }

    [Test]
    public void Saves_ShowsTheLabel_AndTheKFlag()
    {
        TwoGenerations();

        Run(console, "saves");

        Assert.That(console.Messages[1], Does.EndWith("  R K  [raid]"));
        Assert.That(console.Messages[2], Does.EndWith("  R H D"));
        Assert.That(console.Messages[^1], Is.EqualTo(
            "Flags: R recent, H hourly, D daily, P restore point, K checkpoint, A auto-kept, ! issuer differed from the desync reference, M other mods."));
    }

    [Test]
    public void Rollback_ByLabel_ResolvesAndPreviewNamesTheLabel()
    {
        TwoGenerations();
        var g = Gen(2);

        Run(console, "rollback raid");

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages[0], Does.StartWith($"Generation 2 [raid] ({g.Id}): "));
        Assert.That(File.Exists(Path.Combine(dir.Path, "restore.request")), Is.False);

        Run(console, "rollback raid confirm");

        var request = File.ReadAllText(Path.Combine(dir.Path, "restore.request"));
        Assert.That(request, Does.Contain(g.Id));
        Assert.That(request, Does.Not.Contain("raid"));
    }

    [Test]
    public void Rollback_OfAnUnlabelledGeneration_HasTheOldPreviewLine()
    {
        TwoGenerations();
        var g = Gen(1);
        Run(console, "rollback 1");
        Assert.That(console.Messages[0], Does.StartWith($"Generation 1 ({g.Id}): "));
    }

    [Test]
    public void Rollback_ByUnknownLabel_SaysNoGeneration()
    {
        TwoGenerations();
        Run(console, "rollback nosuch");
        Assert.That(console.Failures, Is.EqualTo(new[] { "No generation \"nosuch\". Use saves to list them." }));
    }

    [TestCase("../x")]
    [TestCase("a/b")]
    [TestCase("/etc/passwd")]
    public void Rollback_ByAPathLikeArgument_IsRefusedAsNoGeneration(string argument)
    {
        TwoGenerations();
        var before = Worlds.Snapshot(dir.Path).Keys.ToList();

        Run(console, "rollback " + argument + " confirm");

        Assert.That(console.Failures, Is.EqualTo(new[] { $"No generation \"{HistoryText.Clean(argument)}\". Use saves to list them." }));
        Assert.That(Worlds.Snapshot(dir.Path).Keys, Is.EquivalentTo(before));
        Assert.That(File.Exists(Path.Combine(dir.Path, "restore.request")), Is.False);
    }

    [Test]
    public void RestoreRequest_WithALabel_IsStillRefused()
    {
        TwoGenerations();
        // restore.request names a generation id; Resolve, which a request goes through, never reads a label.
        Assert.That(history.Resolve("raid"), Is.Null);
    }
}
