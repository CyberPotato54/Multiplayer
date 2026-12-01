using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class PlanCommandsTest
{
    private NotesRig rig = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    private ServerPlayer Online(string name, bool admin = false)
    {
        var player = rig.Join(name, admin);
        rig.Second();
        return player;
    }

    private SocialService Service => SocialModule.For(rig.Server)!;
    private string FilePath => rig.Dir.File(SocialFile.FileName);

    private void RestartModule()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    private static List<string> Raw(ServerPlayer player) =>
        NotesRig.Lines(player).Where(l => l.Raw).Select(l => l.Msg).ToList();

    private static string Last(ServerPlayer player) => NotesRig.LastText(player);

    // ---- create and list ----

    [Test]
    public void APlan_IsMade_WithTheCreatorIn_AndTheExactReply()
    {
        var ben = Online("ben");

        rig.Say(ben, "plan in 3h co-op night");

        Assert.That(Last(ben), Does.StartWith("Play date set: ").And.EndWith("(in 3 h). 1 in. Friends answer with /in or /out."));
        var plan = Service.Plans!.Open.Single();
        Assert.That(plan.Note, Is.EqualTo("co-op night"));
        Assert.That(plan.AnswerOf("ben"), Is.EqualTo(PlanAnswer.In));
        Assert.That(plan.StartUtc, Is.EqualTo(rig.Now.AddHours(3).AddSeconds(-rig.Now.Second)));
    }

    [Test]
    public void AWeekdayAndADate_AreMade_InUtc()
    {
        var ben = Online("ben");
        // The rig starts on Wednesday 2026-11-18.
        rig.Say(ben, "plan sat 20:00 raid night");
        rig.Say(ben, "plan 2026-11-27 20:00");
        Assert.That(Service.Plans!.Open.Select(p => p.StartUtc.ToString("yyyy-MM-dd HH:mm")),
            Is.EqualTo(new[] { "2026-11-21 20:00", "2026-11-27 20:00" }));
    }

    [TestCase("plan", "No play dates are planned. /plan in 2h co-op night makes one.")]
    public void ListingWithNone_SaysSo(string line, string expected)
    {
        var ben = Online("ben");
        rig.Say(ben, line);
        Assert.That(Last(ben), Is.EqualTo(expected));
    }

    [Test]
    public void ThePlanList_NumbersTheOpenPlans_ByStart()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "plan in 5h later one");
        rig.Say(ben, "plan in 2h sooner one");

        rig.Say(cid, "plan");

        var lines = Raw(cid);
        Assert.That(lines, Has.Count.EqualTo(2));
        Assert.That(lines[0], Does.StartWith("[Plan] 1: ").And.Contain("sooner one").And.Contain("(in 2 h)"));
        Assert.That(lines[1], Does.StartWith("[Plan] 2: ").And.Contain("later one"));
    }

    [TestCase("plan in 0m", "I did not understand the time. Try in 3h, in 90m, sat 20:00 or 2026-12-05 20:00 (UTC).")]
    [TestCase("plan tomorrow 20:00", "I did not understand the time. Try in 3h, in 90m, sat 20:00 or 2026-12-05 20:00 (UTC).")]
    [TestCase("plan 2026-01-01 20:00", "That time is not ahead of now.")]
    [TestCase("plan in 400h", "A play date can be at most 14 days ahead.")]
    public void ABadTime_IsRefused_WithNothingMade(string line, string expected)
    {
        var ben = Online("ben");
        rig.Say(ben, line);
        Assert.That(Last(ben), Is.EqualTo(expected));
        Assert.That(Service.Plans!.Count, Is.EqualTo(0));
    }

    [Test]
    public void AtMostFiveOpenPlans()
    {
        var makers = new[] { Online("ben"), Online("cid"), Online("dee") };
        for (var i = 1; i <= 5; i++) rig.Say(makers[(i - 1) / 2], $"plan in {i}h n{i}");
        var late = Online("eve");
        rig.Say(late, "plan in 9h n6");

        Assert.That(Last(late), Is.EqualTo(PlanTexts.TooMany));
        Assert.That(Service.Plans!.Count, Is.EqualTo(5));
    }

    [Test]
    public void TheNote_IsCleanedAndCutAt60()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h <size=99>" + new string('x', 100));
        var note = Service.Plans!.Open.Single().Note;
        Assert.That(note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(note, Does.Not.Contain("<"));
    }

    [Test]
    public void TheConsole_CannotMakeAPlan_ButCanList()
    {
        rig.Say(rig.Console, "plan in 2h x");
        Assert.That(Service.Plans!.Count, Is.EqualTo(0));
        rig.Say(rig.Console, "plan");
        Assert.That(rig.Console.Messages.Last(), Is.EqualTo(PlanTexts.NoPlans));
    }

    // ---- answers ----

    [Test]
    public void InAndOut_AnswerTheNextPlan_OrANumberedOne()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "plan in 2h first");
        rig.Say(ben, "plan in 5h second");

        rig.Say(cid, "in");
        Assert.That(Last(cid), Does.StartWith("You are in for ").And.EndWith("(in 2 h)."));
        rig.Say(cid, "out 2");
        Assert.That(Last(cid), Does.StartWith("You are out for ").And.EndWith("(in 5 h)."));

        var open = Service.Plans!.Open;
        Assert.That(open[0].AnswerOf("cid"), Is.EqualTo(PlanAnswer.In));
        Assert.That(open[1].AnswerOf("cid"), Is.EqualTo(PlanAnswer.Out));

        rig.Say(cid, "out");
        Assert.That(open[0].AnswerOf("cid"), Is.EqualTo(PlanAnswer.Out), "an answer can change");
    }

    [Test]
    public void InAndOut_WithNothingToAnswer_OrABadNumber_Say_So()
    {
        var cid = Online("cid");
        rig.Say(cid, "in");
        Assert.That(Last(cid), Is.EqualTo(PlanTexts.NothingToAnswer));
        rig.Say(cid, "in 3");
        Assert.That(Last(cid), Is.EqualTo(PlanTexts.NoSuchPlan));
        rig.Say(cid, "in x");
        Assert.That(Last(cid), Is.EqualTo(PlanTexts.NoSuchPlan));
    }

    // ---- cancel ----

    [Test]
    public void TheCreator_AndAnAdmin_CanCancel_OthersCannot()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var root = Online("root", admin: true);
        rig.Say(ben, "plan in 2h a");
        rig.Say(ben, "plan in 3h b");

        rig.Say(cid, "plan cancel 1");
        Assert.That(Last(cid), Is.EqualTo(PlanTexts.CancelDenied));
        Assert.That(Service.Plans!.Count, Is.EqualTo(2));

        rig.Say(ben, "plan cancel 1");
        Assert.That(Last(ben), Is.EqualTo(PlanTexts.Cancelled));
        Assert.That(Service.Plans!.Open.Single().Note, Is.EqualTo("b"));

        rig.Say(root, "plan cancel");
        Assert.That(Last(root), Is.EqualTo(PlanTexts.Cancelled));
        Assert.That(Service.Plans!.Count, Is.EqualTo(0));

        rig.Say(ben, "plan cancel 5");
        Assert.That(Last(ben), Is.EqualTo(PlanTexts.NoSuchPlan));
    }

    // ---- join lines ----

    [Test]
    public void AtJoin_ThePlansAreShown_WithTheUnansweredSentenceOnlyForAnUnansweredViewer()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 50h co-op night");
        var cid = Online("cid");
        rig.Say(cid, "in");
        var viewer = Online("dee");

        var lines = Raw(viewer).Where(l => l.StartsWith("[Plan] ")).ToList();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.Contain("(in 2 days)").And.Contain(": co-op night. In: ben, cid.").And.EndWith(
            " You have not answered: /in or /out."));
    }

    [Test]
    public void AnAnsweredViewer_GetsNoUnansweredSentence()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 50h co-op night");
        Service.SendPlans(ben);
        var line = Raw(ben).Last(l => l.StartsWith("[Plan] "));
        Assert.That(line, Does.Not.Contain("You have not answered"));
    }

    [Test]
    public void AtMostThreePlans_AreShownAtJoin_AndNotOnesThatStarted()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var fay = Online("fay");
        var makers = new[] { ben, ben, cid, cid, fay };
        for (var i = 1; i <= 5; i++) rig.Say(makers[i - 1], $"plan in {i + 1}h n{i}");

        var dee = Online("dee");
        Assert.That(Raw(dee).Count(l => l.StartsWith("[Plan] ") && l.Contains(" UTC (")), Is.EqualTo(3));

        rig.Now = rig.Now.AddHours(3);
        var eve = Online("eve");
        var shown = Raw(eve).Where(l => l.StartsWith("[Plan] ") && l.Contains(" UTC (")).ToList();
        Assert.That(shown, Has.Count.EqualTo(3));
        Assert.That(shown.Any(l => l.Contains("n1.") || l.Contains("n2.")), Is.False, "started");
        Assert.That(shown.Any(l => l.Contains("n5.")), Is.True);
    }

    // ---- reminders ----

    [Test]
    public void TheHourAndTheStartReminders_GoToThePlayers_OnceEach_AndRaiseEvents()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "plan in 2h co-op night");
        rig.Say(cid, "in");
        var start = Service.Plans!.Open.Single().StartUtc;

        rig.Now = start.AddMinutes(-61).AddSeconds(-1);
        rig.Second();
        Assert.That(Raw(cid).Any(l => l.Contains("In 1 hour")), Is.False);

        rig.Now = start.AddMinutes(-60).AddSeconds(-1);
        rig.Second();
        Assert.That(Raw(cid).Count(l => l == "[Plan] In 1 hour: co-op night. In: ben, cid."), Is.EqualTo(1));
        rig.Second(5);
        Assert.That(Raw(cid).Count(l => l.Contains("In 1 hour")), Is.EqualTo(1), "once");

        rig.Now = start.AddSeconds(-1);
        rig.Second();
        Assert.That(Raw(ben).Count(l => l == "[Plan] Starting now: co-op night. In: ben, cid."), Is.EqualTo(1));
        rig.Second(5);
        Assert.That(Raw(ben).Count(l => l.Contains("Starting now")), Is.EqualTo(1));

        var reminders = rig.Events.Events.Where(e => e.Kind == "plan.reminder").ToList();
        Assert.That(reminders.Select(e => e.Data["kind"]), Is.EqualTo(new[] { "hour", "start" }));
    }

    [Test]
    public void Reminders_AreNotRepeatedAfterARestart()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h co-op night");
        var start = Service.Plans!.Open.Single().StartUtc;
        rig.Now = start.AddMinutes(-59);
        rig.Second();
        Assert.That(rig.Events.Kinds.Count(k => k == "plan.reminder"), Is.EqualTo(1));

        RestartModule();
        var again = Online("ben");
        rig.Now = start.AddMinutes(-58);
        rig.Second(3);

        Assert.That(Service.Plans!.Count, Is.EqualTo(1), "the plan survived");
        Assert.That(Service.Plans.Open.Single().HourSent, Is.True);
        Assert.That(rig.Events.Kinds.Count(k => k == "plan.reminder"), Is.EqualTo(0), "no repeat on the new server");
        Assert.That(Raw(again).Any(l => l.Contains("In 1 hour")), Is.False);
    }

    [Test]
    public void APlanMadeWithUnderAnHourToGo_GetsOnlyTheStartReminder()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 30m quick one");
        var start = Service.Plans!.Open.Single().StartUtc;

        rig.Now = start.AddMinutes(-10);
        rig.Second();
        Assert.That(Raw(ben).Any(l => l.Contains("In 1 hour")), Is.False);

        rig.Now = start;
        rig.Second();
        Assert.That(Raw(ben).Count(l => l.StartsWith("[Plan] Starting now")), Is.EqualTo(1));
    }

    [Test]
    public void APlan_IsRemoved_SixHoursAfterItsStart()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h x");
        var start = Service.Plans!.Open.Single().StartUtc;

        rig.Now = start.AddHours(6).AddSeconds(-2);
        rig.Second();
        Assert.That(Service.Plans.Count, Is.EqualTo(1));
        rig.Second(2);
        Assert.That(Service.Plans.Count, Is.EqualTo(0));
    }

    // ---- events and the file ----

    [Test]
    public void TheEvents_CarryOnlyTheCleanedNote_AndTheTime()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h co-op night");
        rig.Say(ben, "plan cancel");

        var created = rig.Events.Events.Single(e => e.Kind == "plan.created");
        var cancelled = rig.Events.Events.Single(e => e.Kind == "plan.cancelled");
        Assert.That(created.Text, Does.StartWith("ben planned a play date: ").And.EndWith("co-op night."));
        Assert.That(cancelled.Text, Does.StartWith("ben cancelled the play date of "));
        Assert.That(created.Data.Keys, Is.EqualTo(new[] { "when" }));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void ThePlans_SurviveARestart_WithTheirAnswers()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "plan in 2h co-op night");
        rig.Say(cid, "out");

        RestartModule();

        var plan = Service.Plans!.Open.Single();
        Assert.That(plan.Note, Is.EqualTo("co-op night"));
        Assert.That(plan.AnswerOf("ben"), Is.EqualTo(PlanAnswer.In));
        Assert.That(plan.AnswerOf("cid"), Is.EqualTo(PlanAnswer.Out));
        Assert.That(plan.CreatorKey, Is.EqualTo("ben"));
    }

    [Test]
    public void TheFile_IsWrittenSecret()
    {
        var seen = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = seen.Add;
        try
        {
            var ben = Online("ben");
            rig.Say(ben, "plan in 2h x");
            Service.File!.Store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(seen.Single(), Does.EndWith("social.toml.tmp"));
    }

    [Test]
    public void TheFile_HasMode600_OnLinux()
    {
        Assume.That(OperatingSystem.IsLinux());
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = ServerFileMode.RestrictToOwner;
        try
        {
            var ben = Online("ben");
            rig.Say(ben, "plan in 2h x");
            Service.File!.Store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(File.GetUnixFileMode(FilePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void ADamagedFile_IsSetAside_AndThePlansStartEmpty()
    {
        File.WriteAllText(FilePath, "version = 1\n[[plan]]\nid = 1\nstart = \"nope\"\n");
        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        Assert.That(Service.Plans!.Count, Is.EqualTo(0));
        Assert.That(File.Exists(FilePath + ".bad"), Is.True);
    }

    [Test]
    public void NoLiteralPlanPrefix_IsInTheServerSocialFolder()
    {
        var root = Path.GetDirectoryName(ClientSource.CommonFile("Social/PlanRules.cs"))!;
        var server = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(root))!, "Server", "Social");
        foreach (var file in Directory.GetFiles(server, "*.cs"))
            Assert.That(File.ReadAllText(file), Does.Not.Contain("\"[Plan] "), file);
    }

    // ---- limits ----

    [Test]
    public void AnAccount_HasAtMostTwoOpenPlans()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h a");
        rig.Say(ben, "plan in 3h b");
        rig.Say(ben, "plan in 4h c");

        Assert.That(Last(ben), Is.EqualTo(PlanTexts.TooManyOwn));
        Assert.That(Service.Plans!.Count, Is.EqualTo(2));
    }

    [Test]
    public void ACreateAndCancelLoop_IsStopped_AndRaisesAtMostThreeOfEachEvent()
    {
        var ben = Online("ben");
        for (var i = 0; i < 20; i++)
        {
            rig.Say(ben, "plan in 2h loop");
            rig.Say(ben, "plan cancel");
        }

        Assert.That(rig.Events.Kinds.Count(k => k == "plan.created"), Is.EqualTo(PlanRules.CreatesPerHour));
        Assert.That(rig.Events.Kinds.Count(k => k == "plan.cancelled"), Is.LessThanOrEqualTo(PlanRules.CancelsPerHour));
        Assert.That(Last(ben), Is.EqualTo(PlanTexts.TooOften).Or.EqualTo(PlanTexts.NoSuchPlan));
    }

    [Test]
    public void TheFourthCreateInAnHour_IsRefused_AndTheHourSlidesOff()
    {
        var ben = Online("ben");
        for (var i = 0; i < 3; i++)
        {
            rig.Say(ben, "plan in 5h x");
            rig.Say(ben, "plan cancel");
        }

        rig.Say(ben, "plan in 5h x");
        Assert.That(Last(ben), Is.EqualTo(PlanTexts.TooOften));

        rig.Second(3600);
        rig.Say(ben, "plan in 5h x");
        Assert.That(Last(ben), Does.StartWith("Play date set: "));
    }

    [Test]
    public void TheCancelLimit_IsPerAccount_AnAdminHasItsOwn()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var root = Online("root", admin: true);
        for (var i = 0; i < 3; i++)
        {
            rig.Say(ben, "plan in 5h x");
            rig.Say(cid, "plan in 6h y");
            rig.Say(root, "plan cancel");
        }

        Assert.That(rig.Events.Kinds.Count(k => k == "plan.cancelled"), Is.GreaterThan(0));
        rig.Say(root, "plan cancel");
        Assert.That(rig.Events.Kinds.Count(k => k == "plan.cancelled"), Is.LessThanOrEqualTo(PlanRules.CancelsPerHour));
    }

    // ---- hostile text ----

    [Test]
    public void AHostileNote_ReachesTheDiscordBody_WithNoMention_NoMarkup_AndNoControlCharacter()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h @everyone <@123456789012345678> <#999> \u0007 [x](http://y) co-op");

        var created = rig.Events.Events.Single(e => e.Kind == "plan.created");
        var message = Multiplayer.Server.Ops.WebhookMessage.From(created, "Test");
        using var doc = System.Text.Json.JsonDocument.Parse(Multiplayer.Server.Ops.WebhookFormat.Discord(message));

        var content = doc.RootElement.GetProperty("content").GetString()!;
        Assert.That(doc.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.EqualTo(0));
        Assert.That(doc.RootElement.GetProperty("allowed_mentions").TryGetProperty("users", out _), Is.False);
        Assert.That(content, Does.Not.Contain("<@123456789012345678>"), "user mention");
        Assert.That(content, Does.Not.Contain("<#999>"), "channel mention");
        Assert.That(content.Any(char.IsControl), Is.False, "a control character");
        Assert.That(content, Does.Not.Contain("[x](http"));
        Assert.That(created.Text, Does.Not.Contain("<").And.Not.Contain(">"));
    }

    [Test]
    public void APlanSpam_ByManyAccounts_IsBoundedByTheFivePlanCap()
    {
        for (var i = 0; i < 12; i++)
        {
            var p = Online("spam" + i);
            rig.Say(p, "plan in 3h x");
        }

        Assert.That(Service.Plans!.Count, Is.EqualTo(5));
        Assert.That(rig.Events.Kinds.Count(k => k == "plan.created"), Is.EqualTo(5));
    }

    // ---- reminders ping the friends who said in ----

    private const string Id = "123456789012345678";
    private const string OtherId = "987654321098765432";
    private const string ThirdId = "555555555555555555";

    private void Link(ServerPlayer player, string id)
    {
        rig.Say(player, "discord " + id);
        rig.Say(rig.Console, "discord approve " + player.Username);
    }

    [Test]
    public void TheReminderEvent_CarriesTheKeysOfEveryoneWhoIsIn_AndOnlyApprovedLinksBecomeIds()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var dee = Online("dee");
        var eve = Online("eve");
        Link(ben, Id);
        Link(cid, OtherId);
        rig.Say(dee, "discord " + ThirdId);   // asked, not approved
        rig.Say(ben, "plan in 2h co-op night");
        rig.Say(cid, "out");
        rig.Say(dee, "in");
        rig.Say(eve, "in");
        var start = Service.Plans!.Open.Single().StartUtc;

        rig.Now = start.AddMinutes(-60).AddSeconds(-1);
        rig.Second();

        var e = rig.Events.Events.Single(x => x.Kind == "plan.reminder");
        var list = (MentionList)e.Attachment!;
        Assert.That(list.AccountKeys, Is.EquivalentTo(new[] { "ben", "dee", "eve" }));
        Assert.That(Service.Mentions(e), Is.EqualTo(new[] { Id }), "cid is out, dee is not approved, eve has no link");
        Assert.That(e.Text + string.Join(",", e.Data.Values), Does.Not.Contain(Id));
    }

    [Test]
    public void AtMostTenIds_AreMentioned_ForAReminder()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h big night");
        var plan = Service.Plans!.Open.Single();
        for (var i = 0; i < 14; i++)
        {
            var p = Online("f" + i);
            Link(p, "1" + i.ToString("D17"));
            rig.Say(p, "in");
        }

        rig.Now = plan.StartUtc.AddMinutes(-60).AddSeconds(-1);
        rig.Second();

        var e = rig.Events.Events.Single(x => x.Kind == "plan.reminder");
        Assert.That(Service.Mentions(e)!.Count, Is.EqualTo(10));
    }

    [Test]
    public void TheFlag_IsSavedAtOnce_NotAfterTheTenSecondCountdown()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h x");
        var plan = Service.Plans!.Open.Single();
        rig.Second(11);
        File.Delete(FilePath);

        rig.Now = plan.StartUtc.AddMinutes(-60).AddSeconds(-1);
        rig.Second();

        Assert.That(File.Exists(FilePath), Is.True, "written in the same second");
        Assert.That(File.ReadAllText(FilePath), Does.Contain("hour = true"));
    }

    [Test]
    public void APlanWithAllItsAnswers_SaysSo_NotNoSuchPlan()
    {
        var ben = Online("ben");
        rig.Say(ben, "plan in 2h x");
        var plan = Service.Plans!.Open.Single();
        for (var i = 0; i < PlanRules.MaxResponses; i++) PlanRules.Answer(plan, "z" + i, "z" + i, PlanAnswer.In);
        var late = Online("late");

        rig.Say(late, "in");

        Assert.That(Last(late), Is.EqualTo(PlanTexts.Full));
    }

    [Test]
    public void TheShrink_DropsAnswersFirst_TheMakersNever_ThenThePlanThatStartsFirst()
    {
        var file = new SocialFile(rig.Dir.File("shrink.toml"));
        var store = new PlanStore(file);
        var now = rig.Now;
        var a = store.Add(now.AddHours(5), now, "later", "ben", "ben")!;
        var b = store.Add(now.AddHours(2), now, "sooner", "cid", "cid")!;
        PlanRules.Answer(a, "x", "x", PlanAnswer.In);
        PlanRules.Answer(a, "y", "y", PlanAnswer.Out);

        Assert.That(store.Shrink(), Is.True);
        Assert.That(a.Responses.Select(r => r.Key), Is.EqualTo(new[] { "ben", "x" }));
        Assert.That(store.Shrink(), Is.True);
        Assert.That(a.Responses.Select(r => r.Key), Is.EqualTo(new[] { "ben" }));
        Assert.That(store.Shrink(), Is.True);
        Assert.That(store.Open.Select(p => p.Note), Is.EqualTo(new[] { "later" }), "the plan that starts first went");
        Assert.That(store.Shrink(), Is.True);
        Assert.That(store.Shrink(), Is.False);
        Assert.That(b.Note, Is.EqualTo("sooner"));
    }

    [Test]
    public void ThePlanSection_IsRegisteredBeforeTheBoardAndTheChronicle_SoItShrinksFirst()
    {
        var text = File.ReadAllText(ClientSource.CommonFile("../Server/Modules/SocialModule.cs"));
        Assert.That(text.IndexOf("new PlanStore(file)", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("new BoardStore(file)", StringComparison.Ordinal)));
        Assert.That(text.IndexOf("new BoardStore(file)", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("new ChronicleService(", StringComparison.Ordinal)));
    }
}
