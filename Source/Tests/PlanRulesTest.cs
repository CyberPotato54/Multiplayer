using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class PlanRulesTest
{
    // 2026-11-29 is a Sunday.
    private static readonly DateTime Now = new(2026, 11, 29, 12, 30, 45, DateTimeKind.Utc);

    private static PlanWhen Parse(string line) => PlanRules.ParseWhen(line.Split(' ', StringSplitOptions.RemoveEmptyEntries), Now);

    [TestCase("in 3h", "2026-11-29 15:30")]
    [TestCase("in 90m", "2026-11-29 14:00")]
    [TestCase("IN 1H note", "2026-11-29 13:30")]
    [TestCase("sat 20:00", "2026-12-05 20:00")]
    [TestCase("sun 13:00", "2026-11-29 13:00")]
    [TestCase("sun 12:30", "2026-12-06 12:30")]
    [TestCase("sun 11:00", "2026-12-06 11:00")]
    [TestCase("mon 8:15", "2026-11-30 08:15")]
    [TestCase("2026-12-05 20:00", "2026-12-05 20:00")]
    [TestCase("2026-11-29 12:31", "2026-11-29 12:31")]
    [TestCase("in 336h", "2026-12-13 12:30")]
    public void ParseWhen_AcceptsTheForms(string line, string expected)
    {
        var when = Parse(line);
        Assert.That(when.Ok, Is.True, when.Error.ToString());
        Assert.That(when.StartUtc.ToString("yyyy-MM-dd HH:mm"), Is.EqualTo(expected));
        Assert.That(when.StartUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(when.Used, Is.EqualTo(2));
    }

    [TestCase("", PlanWhenError.Empty)]
    [TestCase("in 0m", PlanWhenError.Syntax)]
    [TestCase("in 0h", PlanWhenError.Syntax)]
    [TestCase("in", PlanWhenError.Syntax)]
    [TestCase("in 3", PlanWhenError.Syntax)]
    [TestCase("in 3d", PlanWhenError.Syntax)]
    [TestCase("in -3h", PlanWhenError.Syntax)]
    [TestCase("in 999999m", PlanWhenError.Syntax)]
    [TestCase("sat 25:00", PlanWhenError.Syntax)]
    [TestCase("sat 20:60", PlanWhenError.Syntax)]
    [TestCase("sat 2000", PlanWhenError.Syntax)]
    [TestCase("sat", PlanWhenError.Syntax)]
    [TestCase("funday 20:00", PlanWhenError.Syntax)]
    [TestCase("tomorrow 20:00", PlanWhenError.Syntax)]
    [TestCase("2026-13-05 20:00", PlanWhenError.Syntax)]
    [TestCase("2026-12-05", PlanWhenError.Syntax)]
    [TestCase("2026-11-29 12:30", PlanWhenError.Past)]
    [TestCase("2026-11-29 10:00", PlanWhenError.Past)]
    [TestCase("2026-11-01 20:00", PlanWhenError.Past)]
    [TestCase("in 337h", PlanWhenError.TooFar)]
    [TestCase("2027-01-05 20:00", PlanWhenError.TooFar)]
    public void ParseWhen_Refuses(string line, PlanWhenError error)
    {
        var when = Parse(line);
        Assert.That(when.Ok, Is.False);
        Assert.That(when.Error, Is.EqualTo(error));
    }

    [Test]
    public void ParseWhen_RefusesNullAndBlank()
    {
        Assert.That(PlanRules.ParseWhen(null!, Now).Error, Is.EqualTo(PlanWhenError.Empty));
        Assert.That(PlanRules.ParseWhen(new[] { " " }, Now).Error, Is.EqualTo(PlanWhenError.Empty));
    }

    [Test]
    public void TheNote_IsCutAt60_AndCleaned()
    {
        var note = PlanRules.CleanNote("<b>co-op</b> night\n" + new string('x', 100));
        Assert.That(note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(note, Does.Not.Contain("<").And.Not.Contain("\n"));
        Assert.That(PlanRules.CleanNote(null), Is.EqualTo(""));
    }

    private static Plan MakePlan(DateTime? start = null, DateTime? created = null) =>
        PlanRules.Create(1, start ?? Now.AddHours(3), created ?? Now, "co-op night", "ben", "ben");

    [Test]
    public void TheCreator_IsIn()
    {
        var plan = MakePlan();
        Assert.That(plan.AnswerOf("ben"), Is.EqualTo(PlanAnswer.In));
        Assert.That(plan.NamesWith(PlanAnswer.In), Is.EqualTo(new[] { "ben" }));
        Assert.That(plan.Note, Is.EqualTo("co-op night"));
    }

    [Test]
    public void Answer_ChangesOneAccount_BetweenInAndOutAndUnanswered()
    {
        var plan = MakePlan();
        Assert.That(plan.AnswerOf("cid"), Is.EqualTo(PlanAnswer.Unanswered));

        PlanRules.Answer(plan, "cid", "cid", PlanAnswer.In);
        Assert.That(plan.AnswerOf("cid"), Is.EqualTo(PlanAnswer.In));
        PlanRules.Answer(plan, "cid", "Cid", PlanAnswer.Out);
        Assert.That(plan.AnswerOf("cid"), Is.EqualTo(PlanAnswer.Out));
        Assert.That(plan.NamesWith(PlanAnswer.In), Is.EqualTo(new[] { "ben" }));
        Assert.That(plan.NamesWith(PlanAnswer.Out), Is.EqualTo(new[] { "Cid" }));
        PlanRules.Answer(plan, "cid", "Cid", PlanAnswer.Unanswered);
        Assert.That(plan.AnswerOf("cid"), Is.EqualTo(PlanAnswer.Unanswered));
        Assert.That(plan.AnswerOf("ben"), Is.EqualTo(PlanAnswer.In));
    }

    [Test]
    public void TheAnswers_AreCapped()
    {
        var plan = MakePlan();
        for (var i = 0; i < 100; i++) PlanRules.Answer(plan, "a" + i, "a" + i, PlanAnswer.In);
        Assert.That(plan.Responses, Has.Count.EqualTo(PlanRules.MaxResponses));
        Assert.That(PlanRules.Answer(plan, "late", "late", PlanAnswer.In), Is.False);
        Assert.That(PlanRules.Answer(plan, "ben", "ben", PlanAnswer.Out), Is.True, "an old answer can change");
    }

    [Test]
    public void TheHourReminder_IsDueFromSixtyMinutesBefore_UntilTheStart_Once()
    {
        var plan = MakePlan(Now.AddHours(3));
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(119)), Is.EqualTo(ReminderKind.None));
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(120)), Is.EqualTo(ReminderKind.Hour));
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(179)), Is.EqualTo(ReminderKind.Hour));

        PlanRules.MarkSent(plan, ReminderKind.Hour);
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(150)), Is.EqualTo(ReminderKind.None));
    }

    [Test]
    public void TheStartReminder_IsDueAtTheStart_Once_AndNotLongAfter()
    {
        var plan = MakePlan(Now.AddHours(3));
        var start = plan.StartUtc;
        Assert.That(PlanRules.ReminderDue(plan, start), Is.EqualTo(ReminderKind.Start));
        Assert.That(PlanRules.ReminderDue(plan, start.AddMinutes(29)), Is.EqualTo(ReminderKind.Start));
        Assert.That(PlanRules.ReminderDue(plan, start.AddMinutes(30)), Is.EqualTo(ReminderKind.None), "a server that was down");

        PlanRules.MarkSent(plan, ReminderKind.Start);
        Assert.That(PlanRules.ReminderDue(plan, start), Is.EqualTo(ReminderKind.None));
        Assert.That(plan.HourSent, Is.True, "the start settles the hour too");
    }

    [Test]
    public void AServerDownThroughTheHour_SendsTheStartAndNotALateHour()
    {
        var plan = MakePlan(Now.AddHours(3));
        Assert.That(PlanRules.ReminderDue(plan, plan.StartUtc.AddMinutes(5)), Is.EqualTo(ReminderKind.Start));
    }

    [Test]
    public void APlanMadeWithUnderAnHourToGo_GetsOnlyTheStart()
    {
        var plan = MakePlan(Now.AddMinutes(40));
        Assert.That(plan.HourSent, Is.True);
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(5)), Is.EqualTo(ReminderKind.None));
        Assert.That(PlanRules.ReminderDue(plan, Now.AddMinutes(40)), Is.EqualTo(ReminderKind.Start));
    }

    [Test]
    public void APlanMadeWithExactlyAnHourToGo_StillGetsTheHour()
    {
        var plan = MakePlan(Now.AddMinutes(60));
        Assert.That(plan.HourSent, Is.False);
        Assert.That(PlanRules.ReminderDue(plan, Now), Is.EqualTo(ReminderKind.Hour));
    }

    [Test]
    public void AnExpiredPlan_IsOneThatStartedSixHoursAgo()
    {
        var plan = MakePlan(Now.AddHours(1));
        Assert.That(PlanRules.Expired(plan, plan.StartUtc.AddHours(6).AddSeconds(-1)), Is.False);
        Assert.That(PlanRules.Expired(plan, plan.StartUtc.AddHours(6)), Is.True);
        Assert.That(PlanRules.Expired(plan, Now), Is.False);
    }

    [Test]
    public void Next_IsTheFirstPlanThatHasNotStarted()
    {
        var a = PlanRules.Create(1, Now.AddHours(5), Now, "a", "ben", "ben");
        var b = PlanRules.Create(2, Now.AddHours(2), Now, "b", "ben", "ben");
        var started = PlanRules.Create(3, Now.AddMinutes(-10), Now.AddHours(-2), "c", "ben", "ben");
        Assert.That(PlanRules.Next(new[] { a, b, started }, Now), Is.SameAs(b));
        Assert.That(PlanRules.Next(new[] { started }, Now), Is.Null);
        Assert.That(PlanRules.Next(Array.Empty<Plan>(), Now), Is.Null);
    }

    // ---- texts ----

    private static readonly DateTime Sat = new(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);

    [Test]
    public void TheJoinLine_IsTheExactSentence()
    {
        var now = new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc);
        var ben = new[] { "ben", "cid" };
        Assert.That(PlanTexts.JoinLine(now, Sat, "co-op night", ben, true),
            Is.EqualTo("[Plan] Sat 5 Dec 20:00 UTC (in 2 days): co-op night. In: ben, cid. You have not answered: /in or /out."));
        Assert.That(PlanTexts.JoinLine(now, Sat, "co-op night", ben, false),
            Is.EqualTo("[Plan] Sat 5 Dec 20:00 UTC (in 2 days): co-op night. In: ben, cid."));
    }

    [Test]
    public void TheReminderLines_AreTheExactSentences()
    {
        var ben = new[] { "ben", "cid" };
        Assert.That(PlanTexts.HourReminder("co-op night", ben), Is.EqualTo("[Plan] In 1 hour: co-op night. In: ben, cid."));
        Assert.That(PlanTexts.StartReminder("co-op night", ben), Is.EqualTo("[Plan] Starting now: co-op night. In: ben, cid."));
        Assert.That(PlanTexts.StartReminder("", Array.Empty<string>()), Is.EqualTo("[Plan] Starting now: play date. In: nobody."));
    }

    [TestCase(30, "now")]
    [TestCase(60, "in 1 min")]
    [TestCase(40 * 60, "in 40 min")]
    [TestCase(59 * 60 + 59, "in 1 h")]
    [TestCase(59 * 60 + 20, "in 59 min")]
    [TestCase(2 * 3600 + 59 * 60 + 59, "in 3 h")]
    [TestCase(3600, "in 1 h")]
    [TestCase(3 * 3600 + 5, "in 3 h")]
    [TestCase(23 * 3600, "in 23 h")]
    [TestCase(24 * 3600, "in 1 day")]
    [TestCase(2 * 86400 + 100, "in 2 days")]
    [TestCase(-5, "now")]
    public void TheRelativeTime_UsesTheWordsOfTheDesign(int seconds, string expected)
    {
        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(PlanTexts.Relative(now, now.AddSeconds(seconds)), Is.EqualTo(expected));
    }

    [Test]
    public void TheReplies_AreTheExactSentences()
    {
        var now = new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc);
        Assert.That(PlanTexts.Set(now, Sat, 1),
            Is.EqualTo("Play date set: Sat 5 Dec 20:00 UTC (in 2 days). 1 in. Friends answer with /in or /out."));
        Assert.That(PlanTexts.YouAreIn(now, Sat), Is.EqualTo("You are in for Sat 5 Dec 20:00 UTC (in 2 days)."));
        Assert.That(PlanTexts.YouAreOut(now, Sat), Is.EqualTo("You are out for Sat 5 Dec 20:00 UTC (in 2 days)."));
        Assert.That(PlanTexts.ListLine(2, now, Sat, "x", new[] { "ben" }),
            Is.EqualTo("[Plan] 2: Sat 5 Dec 20:00 UTC (in 2 days): x. In: ben."));
    }

    [Test]
    public void TheLines_AreBuiltFromThePrefixConstant()
    {
        var names = new[] { "ben" };
        foreach (var line in new[]
                 {
                     PlanTexts.JoinLine(Sat, Sat, "x", names, true), PlanTexts.ListLine(1, Sat, Sat, "x", names),
                     PlanTexts.HourReminder("x", names), PlanTexts.StartReminder("x", names)
                 })
            Assert.That(line, Does.StartWith(ChatPrefixes.Plan));
    }

    [TestCase("tr-TR")]
    [TestCase("ar-SA")]
    [TestCase("fa-IR")]
    [TestCase("th-TH")]
    [TestCase("de-DE")]
    public void ParseWhen_AndTheTexts_DoNotDependOnTheCulture(string culture)
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture);
            Assert.That(Parse("in 3h").StartUtc.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo("2026-11-29 15:30"));
            Assert.That(Parse("SAT 20:00").StartUtc.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo("2026-12-05 20:00"));
            Assert.That(Parse("2026-12-05 20:00").Ok, Is.True);
            Assert.That(Parse("IN 90M").Ok, Is.True, "an upper case letter, as in Turkish i");
            Assert.That(PlanTexts.When(new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc)), Is.EqualTo("Sat 5 Dec 20:00 UTC"));
            Assert.That(PlanTexts.JoinLine(Now, new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc), "n", new[] { "ben" }, false), Does.Contain("Sat 5 Dec 20:00 UTC"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }
    }

    [Test]
    public void APlanMadeAtThirtySecondsPastTheMinute_WithAnHourToGo_StillGetsItsHourReminder()
    {
        var at = new DateTime(2026, 11, 29, 12, 30, 30, DateTimeKind.Utc);
        var when = PlanRules.ParseWhen(new[] { "in", "1h" }, at);
        var plan = PlanRules.Create(1, when.StartUtc, at, "x", "ben", "ben");

        Assert.That(plan.HourSent, Is.False);
        Assert.That(PlanRules.ReminderDue(plan, at), Is.EqualTo(ReminderKind.Hour));
        Assert.That(PlanRules.Create(2, at.AddMinutes(59), at, "x", "ben", "ben").HourSent, Is.True);
    }
}
