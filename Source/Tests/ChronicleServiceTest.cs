using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class ChronicleServiceTest
{
    private const int BenColony = 11, CidColony = 12, Spectators = 99;

    // The rig starts on Wednesday 2026-11-18 12:00 UTC; the first Sunday 18:00 after it is 2026-11-22.
    private static readonly DateTime SundayDue = new(2026, 11, 22, 18, 0, 0, DateTimeKind.Utc);

    private NotesRig rig = null!;
    private FactionMemory memory = null!;

    private void Start(string? settings = null)
    {
        rig = new NotesRig(settings);
        rig.Start();
        BootModules();
    }

    private void BootModules()
    {
        rig.Server.worldData.spectatorFactionId = Spectators;
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        memory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        rig.Server.factionMemory = memory;
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    [TearDown]
    public void TearDown() => rig?.Dispose();

    private SocialService Service => SocialModule.For(rig.Server)!;
    private ChronicleService Chronicle => Service.Chronicle!;

    private ServerPlayer Online(string name, int colony = BenColony)
    {
        var player = rig.Join(name);
        player.FactionId = colony;
        memory.AddMember(name, name, colony, "test");
        rig.Second();
        return player;
    }

    private void RestartModules()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        rig.Restart();
        BootModules();
    }

    /// <summary>Moves the clock to just before the instant and counts the second that reaches it.</summary>
    private void ReachTime(DateTime instant)
    {
        rig.Now = instant.AddSeconds(-1);
        rig.Second();
    }

    private IEnumerable<ServerEvent> Weekly => rig.Events.Events.Where(e => e.Kind == "chronicle.weekly");

    private static List<string> Raw(ServerPlayer player) =>
        NotesRig.Lines(player).Where(l => l.Raw).Select(l => l.Msg).ToList();

    // ---- the schedule ----

    [Test]
    public void TheFirstStart_WritesNoChronicle_ForAWeekThatIsRunning()
    {
        Start();
        Online("ben");
        rig.Second(5);
        Assert.That(Weekly, Is.Empty);
        Assert.That(Chronicle.Chronicles, Is.Empty);
    }

    [Test]
    public void TheChronicle_IsWrittenOnceAtTheConfiguredHour_ToThePlayersOnline_AndRaisedForDiscord()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid", CidColony);

        ReachTime(SundayDue);

        var lines = Raw(cid).Where(l => l.StartsWith("[Chronicle] ")).ToList();
        Assert.That(lines.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(lines[0], Does.StartWith("[Chronicle] Week ending Sun 22 Nov. 2 players"));
        Assert.That(Raw(ben).Where(l => l.StartsWith("[Chronicle] ")).ToList(), Is.EqualTo(lines));
        var e = Weekly.Single();
        Assert.That(e.Text, Does.StartWith("Week ending Sun 22 Nov.").And.Not.Contain("[Chronicle]"));
        Assert.That(e.Text.Length, Is.LessThanOrEqualTo(500));

        rig.Second(10);
        Assert.That(Weekly.Count(), Is.EqualTo(1), "not twice");
        Assert.That(Raw(cid).Count(l => l.StartsWith("[Chronicle] Week ending")), Is.EqualTo(1));
    }

    [Test]
    public void AtTheSecondBeforeTheHour_NothingIsWritten()
    {
        Start();
        Online("ben");
        rig.Now = SundayDue.AddSeconds(-3);
        rig.Second();
        Assert.That(Weekly, Is.Empty);
    }

    [Test]
    public void TheConfiguredDayAndHour_AreUsed()
    {
        Start("[social]\nchronicleDay = \"wed\"\nchronicleHourUtc = 13\n");
        Online("ben");
        ReachTime(new DateTime(2026, 11, 18, 13, 0, 0, DateTimeKind.Utc));
        Assert.That(Weekly.Count(), Is.EqualTo(1));
        Assert.That(Weekly.Single().Text, Does.StartWith("Week ending Wed 18 Nov."));
    }

    [Test]
    public void NotTwiceAcrossARestart()
    {
        Start();
        Online("ben");
        ReachTime(SundayDue);
        Assert.That(Chronicle.Chronicles.Count, Is.EqualTo(1));

        RestartModules();
        Online("ben");
        rig.Second(5);

        Assert.That(Weekly, Is.Empty, "the new server raised nothing");
        Assert.That(Chronicle.Chronicles.Count, Is.EqualTo(1), "and kept the one it had");
    }

    [Test]
    public void AServerThatWasDownAtTheHour_WritesItAtItsNextStart_OnceInTheSameWeek()
    {
        Start();
        Online("ben");
        RestartModules();
        rig.Now = new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc);
        Online("ben");

        Assert.That(Weekly.Count(), Is.EqualTo(1));
        Assert.That(Weekly.Single().Text, Does.StartWith("Week ending Sun 22 Nov."));

        RestartModules();
        Online("ben");
        rig.Second(3);
        Assert.That(Weekly, Is.Empty);
    }

    [Test]
    public void ARunningServer_WritesOneEveryWeek_AndKeepsTheLastFour()
    {
        Start();
        Online("ben");
        for (var week = 0; week < 6; week++) ReachTime(SundayDue.AddDays(7 * week));

        Assert.That(Weekly.Count(), Is.EqualTo(6));
        Assert.That(Chronicle.Chronicles.Count, Is.EqualTo(ChronicleService.KeepChronicles));
        Assert.That(Chronicle.Chronicles[^1], Does.Contain("Week ending Sun 27 Dec."));
    }

    // ---- the counters ----

    [Test]
    public void TheWeek_CountsPlayersJoinsHoursThreatsFallenPlayDatesBoardLinesAndRollbacks()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid", CidColony);
        rig.Server.events.Raise("player.joined", "ben joined.", "ben");
        rig.Server.events.Raise("player.joined", "cid joined.", "cid");
        rig.Say(ben, "distress raid 100");
        rig.Say(ben, "distress siege 200");
        rig.Say(cid, "distress raid 300");
        rig.Say(ben, "report death 5");
        rig.Say(ben, "report death 6");
        rig.Server.events.Raise("board.posted", "x", "ben");
        rig.Server.events.Raise("plan.reminder", "x", data: new Dictionary<string, string> { ["kind"] = "start" });
        rig.Server.events.Raise("plan.reminder", "x", data: new Dictionary<string, string> { ["kind"] = "hour" });
        rig.Server.events.Raise("rollback.applied", "x");
        rig.Second(3600);

        ReachTime(SundayDue);

        var text = Chronicle.Chronicles.Single().Split('\n');
        Assert.That(text[0], Does.StartWith("[Chronicle] Week ending Sun 22 Nov. 2 players, 2 joins, 2 h played."));
        Assert.That(text[1], Does.Contain("Under attack: ").And.Contain("ben's colony 2 times (1 raid, 1 siege)")
            .And.Contain("cid's colony once"));
        Assert.That(text[2], Is.EqualTo("[Chronicle] Fallen: 2 colonists (ben's colony 2)."));
        Assert.That(text[3], Is.EqualTo("[Chronicle] 1 play date held, 1 board line, the world was rolled back once."));
    }

    [Test]
    public void TheWeek_IsResetAfterTheChronicle_AndAQuietWeekReadsQuiet()
    {
        Start();
        var ben = Online("ben");
        rig.Say(ben, "distress raid 100");
        ReachTime(SundayDue);
        rig.Leave(ben);

        ReachTime(SundayDue.AddDays(7));

        Assert.That(Chronicle.Chronicles[^1], Is.EqualTo("[Chronicle] A quiet week: nobody was online."));
    }

    [Test]
    public void TheCounters_SurviveARestart()
    {
        Start();
        var ben = Online("ben");
        rig.Say(ben, "distress raid 100");
        rig.Say(ben, "report death 9");
        rig.Server.events.Raise("board.posted", "x");
        rig.Second(120);
        RestartModules();
        Online("ben");

        ReachTime(SundayDue);

        var text = Chronicle.Chronicles.Single().Split('\n');
        Assert.That(text[0], Does.Contain("1 player").And.Contain("min played"));
        Assert.That(text.Any(l => l.Contains("Under attack: ")), Is.True);
        Assert.That(text.Any(l => l.StartsWith("[Chronicle] Fallen: 1 colonist")), Is.True);
        Assert.That(text.Any(l => l.Contains("1 board line")), Is.True);
    }

    // ---- /chronicle and the page ----

    [Test]
    public void TheCommand_WithNoChronicle_SaysWhenTheFirstComes_AndShowsTheWeekSoFar()
    {
        Start();
        var ben = Online("ben");

        rig.Say(ben, "chronicle");

        var lines = NotesRig.Lines(ben).Select(l => l.Msg).ToList();
        Assert.That(lines, Does.Contain("No chronicle yet. The first one comes on Sun at 18:00 UTC."));
        Assert.That(lines, Does.Contain("The week so far:"));
        Assert.That(lines.Any(l => l.StartsWith("[Chronicle] Week ending")), Is.True);
    }

    [Test]
    public void TheCommand_AfterAChronicle_ShowsItAndTheWeekSoFar()
    {
        Start();
        var ben = Online("ben");
        ReachTime(SundayDue);
        var written = Chronicle.Chronicles.Single().Split('\n');

        rig.Say(ben, "chronicle");

        var lines = NotesRig.Lines(ben).Select(l => l.Msg).ToList();
        var from = lines.LastIndexOf("The week so far:");
        Assert.That(from, Is.GreaterThan(0));
        Assert.That(lines.Skip(from - written.Length).Take(written.Length), Is.EqualTo(written));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void ThePage_IsEmptyBeforeTheFirstChronicle_ThenHasShortRowsWithNoPrefix()
    {
        Start();
        var ben = Online("ben");
        var none = Chronicle.Rows(ben);
        Assert.That(none, Has.Count.EqualTo(1));
        Assert.That((none[0].f0, none[0].f1, none[0].f2, none[0].f3), Is.EqualTo(("", "empty", "Sun", "18")));
        Assert.That(PageModule.For(rig.Server)!.Has(PageKind.Chronicle), Is.True);

        ReachTime(SundayDue);
        var rows = Chronicle.Rows(ben);

        Assert.That(rows.Count, Is.GreaterThan(2));
        Assert.That(rows[0].f0, Does.StartWith("Week ending Sun 22 Nov."));
        Assert.That(rows.Any(r => r.f0 == "The week so far:"), Is.True);
        Assert.That(rows.Any(r => r.f0.Contains("[Chronicle]")), Is.False);
        foreach (var row in rows) Assert.That(System.Text.Encoding.UTF8.GetByteCount(row.f0), Is.LessThanOrEqualTo(PageRow_MaxBytes));
    }

    private const int PageRow_MaxBytes = 120;

    // ---- the file ----

    [Test]
    public void ADamagedFile_IsSetAside_AndTheChronicleStartsEmpty()
    {
        Start();
        Online("ben");
        ReachTime(SundayDue);
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        File.WriteAllText(rig.Dir.File(SocialFile.FileName), "version = 1\n[chronicle]\njoins = \"many\"\n");

        rig.Restart();
        BootModules();

        Assert.That(Chronicle.Chronicles, Is.Empty);
        Assert.That(File.Exists(rig.Dir.File(SocialFile.FileName + ".bad")), Is.True);
    }

    [Test]
    public void TheChronicles_AreAtMost1200BytesEach_InTheFile()
    {
        Start();
        var ben = Online("ben");
        for (var i = 0; i < 40; i++) Chronicle.OnEvent(new ServerEvent { Kind = "player.joined" });
        ReachTime(SundayDue);
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(Chronicle.Chronicles.Single()), Is.LessThanOrEqualTo(ChronicleRules.MaxChronicleBytes));
        Assert.That(ben, Is.Not.Null);
    }

    [Test]
    public void ABootThatCountedNothing_WritesNoFileAtStop()
    {
        Start();
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        Assert.That(File.Exists(rig.Dir.File(SocialFile.FileName)), Is.False);
    }

    [Test]
    public void AHostedGame_HasNoChronicleCommand()
    {
        Start();
        var hosted = TestServers.Hosted("host");
        SocialModule.AfterLoad(new ServerHost(hosted, rig.Dir.Path, []));
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("chronicle", out _), Is.False);
    }

    [Test]
    public void NoLiteralChroniclePrefix_IsInTheServerSocialFolder()
    {
        Start();
        var common = Path.GetDirectoryName(ClientSource.CommonFile("Social/ChronicleRules.cs"))!;
        var server = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(common))!, "Server", "Social");
        foreach (var file in Directory.GetFiles(server, "*.cs"))
            Assert.That(File.ReadAllText(file), Does.Not.Contain("\"[Chronicle] "), file);
    }

    [Test]
    public void TheFiredTime_IsSavedInTheSameSecondAsTheWeeklyPost()
    {
        Start();
        Online("ben");
        rig.Second(11);
        File.Delete(rig.Dir.File(SocialFile.FileName));

        ReachTime(SundayDue);

        var text = File.ReadAllText(rig.Dir.File(SocialFile.FileName));
        Assert.That(text, Does.Contain("fired = \"2026-11-22T18:00:00Z\""));
    }

    [Test]
    public void ReadingTheWeekSoFar_AndThePage_TakeNothingFromTheGate()
    {
        Start();
        var ben = Online("ben");
        rig.Say(ben, "report death 7");

        rig.Say(ben, "chronicle");
        Chronicle.Rows(ben);

        Assert.That(Service.Gate.TakeWeek().Fallen(BenColony), Is.EqualTo(1), "still in the gate: a read did not drain it");
    }
}
