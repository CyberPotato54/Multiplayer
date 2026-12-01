using Multiplayer.Common;
using Multiplayer.Server.Notes;

namespace Tests;

[TestFixture]
public class ChatLineKindTest
{
    private static readonly string[] Names = ["ann", "ben", "cid"];

    private static ChatLineKind Of(string msg) => ChatLineClassifier.Of(msg, Names);

    [TestCase("ann: hello")]
    [TestCase("ANN: hello")]
    [TestCase("ann: [Server] hi")]
    [TestCase("cid: [Back] Last visit 2 days ago.")]
    [TestCase("ben: Lag: not a lag line")]
    public void APlayerLine_IsPlayer(string msg) => Assert.That(Of(msg), Is.EqualTo(ChatLineKind.Player));

    [TestCase("dan: hi")]
    [TestCase("hello there")]
    [TestCase("")]
    [TestCase("ann hello")]
    [TestCase("[ann]: hi")]
    public void ALineFromNobodyInTheList_IsOther(string msg) => Assert.That(Of(msg), Is.EqualTo(ChatLineKind.Other));

    [Test]
    public void ANameWithMarkup_NeverMatchesAPlayerEvenWhenListed()
    {
        // Player names are [a-zA-Z0-9_]+, so a line that starts with a bracket is never a player line.
        Assert.That(ChatLineClassifier.Of("[Server] hi", ["[Server]"]), Is.EqualTo(ChatLineKind.Server));
        Assert.That(ChatLineClassifier.Of("[Server]: hi", ["[Server]"]), Is.EqualTo(ChatLineKind.Other));
    }

    [Test]
    public void ANullLineAndNoNames_AreOther()
    {
        Assert.That(ChatLineClassifier.Of(null!, Names), Is.EqualTo(ChatLineKind.Other));
        Assert.That(ChatLineClassifier.Of("ann: hi", []), Is.EqualTo(ChatLineKind.Other));
    }

    [TestCase("[Server] The server goes down in 5 minutes.")]
    [TestCase("[Server] rolling back to the save of 2026-11-30 18:00 UTC, asked by ann.")]
    public void APrefixedServerLine_IsServer(string msg) => Assert.That(Of(msg), Is.EqualTo(ChatLineKind.Server));

    [Test]
    public void TheOldUnprefixedRollbackLine_IsOther()
    {
        // The owner-safety stream rewrites this line to the "[Server] " form; until then it is not a server line.
        Assert.That(Of("Server: rolling back to the save of 2026-11-30 18:00 UTC, asked by ann."),
            Is.EqualTo(ChatLineKind.Other));
        Assert.That(Of("[server] lower case"), Is.EqualTo(ChatLineKind.Other));
        Assert.That(Of("[Server]no space"), Is.EqualTo(ChatLineKind.Other));
    }

    [TestCase("[Back] Last visit 2 days ago.", ChatLineKind.Back)]
    [TestCase("[Note, 3 hours ago] ben: x", ChatLineKind.Note)]
    [TestCase("Notes since you left (2):", ChatLineKind.Note)]
    [TestCase("[Mail, 1 hour ago] from cid: x", ChatLineKind.Mail)]
    [TestCase("Mail for you (1):", ChatLineKind.Mail)]
    [TestCase("Lag: pause at 600 ticks, wait 30 s, slowdown up to 50%, frame time up to 200%.", ChatLineKind.Lag)]
    [TestCase("The server no longer waits for you: you are 12 s behind. Your game catches up by itself.", ChatLineKind.Lag)]
    [TestCase("{name} is {n} ticks behind. The game runs at 50% speed until they catch up.", ChatLineKind.Lag)]
    [TestCase("Your game drifted from the server's at tick 5. The server reloads it now.", ChatLineKind.Heal)]
    [TestCase("Desync heal: ann is left as it is: x.", ChatLineKind.Heal)]
    [TestCase("[Distress] ben's colony is under attack: a raid. Ask in chat if you can help.", ChatLineKind.Social)]
    [TestCase("[Distress] ben's colony asks for help.", ChatLineKind.Social)]
    [TestCase("[Plan] In 1 hour: co-op night. In: ben, cid.", ChatLineKind.Social)]
    [TestCase("[Knock] ben would like to play.", ChatLineKind.Social)]
    [TestCase("[Board] 4 lines on the board. /board shows them.", ChatLineKind.Social)]
    [TestCase("[Chronicle] A quiet week: nobody was online.", ChatLineKind.Social)]
    [TestCase("Something else entirely.", ChatLineKind.Other)]
    [TestCase("[Unknown] a line", ChatLineKind.Other)]
    public void EachKnownLine_HasItsKind(string msg, ChatLineKind kind) => Assert.That(Of(msg), Is.EqualTo(kind));

    [Test]
    public void ThePrefixConstants_AreTheExactPrefixes()
    {
        Assert.That(ChatPrefixes.Server, Is.EqualTo("[Server] "));
        Assert.That(ChatPrefixes.Back, Is.EqualTo("[Back] "));
        Assert.That(ChatPrefixes.Distress, Is.EqualTo("[Distress] "));
        Assert.That(ChatPrefixes.Plan, Is.EqualTo("[Plan] "));
        Assert.That(ChatPrefixes.Knock, Is.EqualTo("[Knock] "));
        Assert.That(ChatPrefixes.Board, Is.EqualTo("[Board] "));
        Assert.That(ChatPrefixes.Chronicle, Is.EqualTo("[Chronicle] "));
    }

    [Test]
    public void EachPrefixConstant_ClassifiesALineBuiltFromIt()
    {
        Assert.That(Of(ChatPrefixes.Server + "x"), Is.EqualTo(ChatLineKind.Server));
        Assert.That(Of(ChatPrefixes.Back + "x"), Is.EqualTo(ChatLineKind.Back));
        foreach (var prefix in new[]
                 {
                     ChatPrefixes.Distress, ChatPrefixes.Plan, ChatPrefixes.Knock, ChatPrefixes.Board,
                     ChatPrefixes.Chronicle
                 })
            Assert.That(Of(prefix + "x"), Is.EqualTo(ChatLineKind.Social), prefix);
    }

    // ---- IsAwayLine ----

    [TestCase("[Back] Last visit 2 days ago.", true)]
    [TestCase("[Note, 3 hours ago] ben: x", true)]
    [TestCase("Notes since you left (2):", true)]
    [TestCase("[Mail, 1 hour ago] from cid: x", true)]
    [TestCase("Mail for you (1):", true)]
    [TestCase("[Plan] In 1 hour: co-op night. In: ben, cid.", true)]
    [TestCase("[Board] 4 lines on the board. /board shows them.", true)]
    [TestCase("[Distress] ben's colony asks for help.", false)]
    [TestCase("[Knock] ben would like to play.", false)]
    [TestCase("[Chronicle] A quiet week: nobody was online.", false)]
    [TestCase("[Server] The server goes down in 5 minutes.", false)]
    [TestCase("Lag: pause at 600 ticks.", false)]
    [TestCase("Desync heal: ann is left as it is: x.", false)]
    [TestCase("ann: hello", false)]
    [TestCase("Something else entirely.", false)]
    public void IsAwayLine_IsTrueOnlyForTheJoinLines(string msg, bool away) =>
        Assert.That(ChatLineClassifier.IsAwayLine(msg, Of(msg)), Is.EqualTo(away));

    [Test]
    public void IsAwayLine_WorksFromTheKindAndThePrefixOnly()
    {
        Assert.That(ChatLineClassifier.IsAwayLine("x", ChatLineKind.Back), Is.True);
        Assert.That(ChatLineClassifier.IsAwayLine("x", ChatLineKind.Note), Is.True);
        Assert.That(ChatLineClassifier.IsAwayLine("x", ChatLineKind.Mail), Is.True);
        Assert.That(ChatLineClassifier.IsAwayLine("x", ChatLineKind.Social), Is.False);
        Assert.That(ChatLineClassifier.IsAwayLine(ChatPrefixes.Plan + "x", ChatLineKind.Social), Is.True);
        Assert.That(ChatLineClassifier.IsAwayLine(ChatPrefixes.Board + "x", ChatLineKind.Social), Is.True);
        // A Plan prefix on a line of another kind does not make it an away line.
        Assert.That(ChatLineClassifier.IsAwayLine(ChatPrefixes.Plan + "x", ChatLineKind.Other), Is.False);
        Assert.That(ChatLineClassifier.IsAwayLine(ChatPrefixes.Plan + "x", ChatLineKind.Player), Is.False);
        Assert.That(ChatLineClassifier.IsAwayLine(null!, ChatLineKind.Social), Is.False);
    }

    // ---- Contract tests: the server's own texts classify as the kind the client relies on ----

    private static readonly DateTime T0 = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void MailTexts_AreNoteAndMail()
    {
        Assert.That(Of(MailTexts.NoteJoinLine("3 h ago", "ben", "x")), Is.EqualTo(ChatLineKind.Note));
        Assert.That(Of(MailTexts.NotesSinceHeader(2)), Is.EqualTo(ChatLineKind.Note));
        Assert.That(Of(MailTexts.MailJoinLine("1 h ago", "cid", "x")), Is.EqualTo(ChatLineKind.Mail));
        Assert.That(Of(MailTexts.MailForYouHeader(1)), Is.EqualTo(ChatLineKind.Mail));
    }

    [Test]
    public void JournalDigestLines_AreBack()
    {
        var entries = new List<JournalEntry>
        {
            new(T0.AddMinutes(-60), "started", "", "build-a"),
            new(T0.AddMinutes(-20), "joined", "ben", ""),
            new(T0.AddMinutes(-10), "rollback", "", ""),
            new(T0.AddMinutes(-5), "mods", "", ""),
            new(T0.AddMinutes(-3), "started", "", "build-b"),
        };

        var lines = JournalDigest.Lines(entries, T0.AddMinutes(-90), T0.AddMinutes(30), "ann");

        Assert.That(lines.Count, Is.EqualTo(3), "the last visit, who played and what changed");
        foreach (var (text, _) in lines)
            Assert.That(Of(text), Is.EqualTo(ChatLineKind.Back), text);
    }

    [Test]
    public void SocialTexts_DistressLines_AreSocial()
    {
        Assert.That(Of(Multiplayer.Common.Social.SocialTexts.DistressLine("ben's colony", Multiplayer.Common.Social.ColonyReportKind.Raid)),
            Is.EqualTo(ChatLineKind.Social));
        Assert.That(Of(Multiplayer.Common.Social.SocialTexts.DistressManual("ben's colony")), Is.EqualTo(ChatLineKind.Social));
    }

    [Test]
    public void PlanTexts_Lines_AreSocial()
    {
        var now = new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc);
        var start = now.AddDays(2);
        var names = new[] { "ben", "cid" };
        var join = Multiplayer.Common.Social.PlanTexts.JoinLine(now, start, "co-op night", names, true);
        Assert.That(Of(join), Is.EqualTo(ChatLineKind.Social));
        Assert.That(Of(Multiplayer.Common.Social.PlanTexts.HourReminder("co-op night", names)), Is.EqualTo(ChatLineKind.Social));
        Assert.That(Of(Multiplayer.Common.Social.PlanTexts.StartReminder("co-op night", names)), Is.EqualTo(ChatLineKind.Social));
        Assert.That(ChatLineClassifier.IsAwayLine(join, ChatLineKind.Social), Is.True);
    }

    [Test]
    public void KnockText_IsSocial()
    {
        Assert.That(Of(Multiplayer.Common.Social.SocialTexts.KnockLine("ben", "let's raid")), Is.EqualTo(ChatLineKind.Social));
        Assert.That(Of(Multiplayer.Common.Social.SocialTexts.KnockLine("ben", "")), Is.EqualTo(ChatLineKind.Social));
    }

    [Test]
    public void BoardTexts_Lines_AreSocial()
    {
        var list = Multiplayer.Common.Social.BoardTexts.ListLine(1, "ben's colony", Multiplayer.Common.Social.BoardKind.Need, "300 steel", "2 days ago", false);
        var join = Multiplayer.Common.Social.BoardTexts.JoinLine(4);
        Assert.That(Of(list), Is.EqualTo(ChatLineKind.Social));
        Assert.That(Of(join), Is.EqualTo(ChatLineKind.Social));
        Assert.That(ChatLineClassifier.IsAwayLine(join, ChatLineKind.Social), Is.True);
    }

    [Test]
    public void ChronicleTexts_Lines_AreSocial_AndNotAway()
    {
        var week = new Multiplayer.Common.Social.ChronicleWeek { EndUtc = T0, Players = 2, Joins = 3, SecondsPlayed = 7200, Rollbacks = 1 };
        week.Fallen[1] = 1;
        week.Threats[1] = new[] { 2, 0, 0, 0, 0, 0 };
        var lines = Multiplayer.Common.Social.ChronicleRules.Render(week, id => "ben's colony");
        Assert.That(lines.Count, Is.GreaterThanOrEqualTo(3));
        foreach (var line in lines.Append(Multiplayer.Common.ChatPrefixes.Chronicle + Multiplayer.Common.Social.ChronicleTexts.Quiet))
        {
            Assert.That(Of(line), Is.EqualTo(ChatLineKind.Social), line);
            Assert.That(ChatLineClassifier.IsAwayLine(line, ChatLineKind.Social), Is.False, line);
        }
    }

    [Test]
    public void DriftHealTexts_Reload_IsHeal() =>
        Assert.That(Of(DriftHealTexts.Reload(5)), Is.EqualTo(ChatLineKind.Heal));

    [Test]
    public void TheSlowPlayerLine_IsLag()
    {
        Assert.That(Of(LagTexts.L427("ann", 45.5f, 60)), Is.EqualTo(ChatLineKind.Lag));
        Assert.That(Of(LagTexts.L427("Ann Two", 120f, 5)), Is.EqualTo(ChatLineKind.Lag));
        Assert.That(Of("ann: " + LagTexts.L427("ben", 45.5f, 60)), Is.EqualTo(ChatLineKind.Player));
    }

    [Test]
    public void LiveNoteAndMailLines_AreOther_SoTheAwayCollectorSkipsThem()
    {
        foreach (var line in new[] { MailTexts.NoteLiveLine("ben", "x"), MailTexts.MailLiveLine("cid", "x") })
        {
            Assert.That(Of(line), Is.EqualTo(ChatLineKind.Other), line);
            Assert.That(ChatLineClassifier.IsAwayLine(line, Of(line)), Is.False, line);
        }
        Assert.That(Of("[Note] ben: x"), Is.EqualTo(ChatLineKind.Other));
        Assert.That(Of("[Mail] from cid: x"), Is.EqualTo(ChatLineKind.Other));
    }

    [Test]
    public void LagTexts_AreLag()
    {
        Assert.That(Of(LagTexts.L426("ann", 40, 50)), Is.EqualTo(ChatLineKind.Lag));
        Assert.That(Of(LagTexts.R1(12)), Is.EqualTo(ChatLineKind.Lag));
    }

    [Test]
    public void ShutdownCountdownAnnouncement_IsServer()
    {
        // The default announcement is the line players read in chat: it is sent through SendChat, which the detail log shows.
        using var capture = new DetailCapture();
        var server = TestServers.Standalone();
        try
        {
            server.UtcNow = () => T0;
            var countdown = new ShutdownCountdown(server, () => 30);

            countdown.Start(300, ShutdownMode.Warn, "", "console");

            var chat = capture.Lines.Where(l => l.StartsWith("[Chat] ")).Select(l => l["[Chat] ".Length..]).ToList();
            Assert.That(chat, Is.Not.Empty);
            foreach (var line in chat)
                Assert.That(Of(line), Is.EqualTo(ChatLineKind.Server), line);
        }
        finally
        {
            MultiplayerServer.instance = null;
        }
    }

    [Test]
    public void TheHealStormHeldLine_IsServer() =>
        Assert.That(Of(OwnerSafetyTexts.StormHeld), Is.EqualTo(ChatLineKind.Server));

    [Test]
    public void TheRollbackAnnouncement_IsServer() =>
        Assert.That(Of(OwnerSafetyTexts.RollbackChat("2026-11-14 20:30 UTC", "dylan", 200)), Is.EqualTo(ChatLineKind.Server));

    [Test]
    public void IsAlertLine_IsTrueForDistressKnockAndTheTwoReminders_Only()
    {
        var names = new[] { "ben" };
        var start = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.SocialTexts.DistressLine("ben's colony", Multiplayer.Common.Social.ColonyReportKind.Raid), ChatLineKind.Social), Is.True);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.SocialTexts.DistressManual("ben's colony"), ChatLineKind.Social), Is.True);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.SocialTexts.KnockLine("ben", ""), ChatLineKind.Social), Is.True);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.PlanTexts.HourReminder("x", names), ChatLineKind.Social), Is.True);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.PlanTexts.StartReminder("x", names), ChatLineKind.Social), Is.True);

        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.PlanTexts.JoinLine(start, start.AddDays(1), "x", names, true), ChatLineKind.Social), Is.False, "a plan at join");
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.PlanTexts.ListLine(1, start, start.AddDays(1), "x", names), ChatLineKind.Social), Is.False);
        Assert.That(ChatLineClassifier.IsAlertLine(Multiplayer.Common.Social.BoardTexts.JoinLine(3), ChatLineKind.Social), Is.False);
        Assert.That(ChatLineClassifier.IsAlertLine(ChatPrefixes.Chronicle + "A quiet week: nobody was online.", ChatLineKind.Social), Is.False);
        Assert.That(ChatLineClassifier.IsAlertLine("ben: [Distress] fake", ChatLineKind.Player), Is.False, "a player line is never an alert here");
        Assert.That(ChatLineClassifier.IsAlertLine(ChatPrefixes.Distress + "x", ChatLineKind.Other), Is.False, "only a classified social line");
        Assert.That(ChatLineClassifier.IsAlertLine(null, ChatLineKind.Social), Is.False);
    }
}
