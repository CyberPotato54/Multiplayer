using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Social;

namespace Tests;

/// <summary>The summary mail of a sit, the colony.sitter_ended event that carries it and the counts of the reports.</summary>
[TestFixture]
[NonParallelizable]
public class SitterMailTest
{
    private NotesRig rig = null!;
    private FactionMemory memory = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
        rig.Server.worldData.mapCmds[ScheduledCommand.Global] = [];
        rig.Server.worldData.spectatorFactionId = 9;
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        memory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "Ann", 17, "test");
        memory.AddMember("ben", "Ben", 17, "test");
        memory.AddMember("sam", "Sam", 20, "test");
        rig.Server.factionMemory = memory;
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    private MailboxStore Store => NotesModule.For(rig.Server)!.Store;

    private static Dictionary<string, string> Data(string faction = "17", string colony = "Ann and Ben's colony",
        string sitter = "Sam", string minutes = "370", string reason = "owner_back", string by = "", string threats = "2",
        string fallen = "1", string taken = "1") => new()
    {
        ["faction"] = faction, ["colony"] = colony, ["sitter"] = sitter, ["minutes"] = minutes, ["reason"] = reason,
        ["by"] = by, ["threats"] = threats, ["fallen"] = fallen, ["taken"] = taken
    };

    private void Ended(Dictionary<string, string> data) =>
        rig.Server.events.Raise("colony.sitter_ended", "text", "Sam", data);

    // ---- The mail ----

    [Test]
    public void AnEndedSit_MailsEveryMemberExceptTheSitter_FromTheServer()
    {
        Ended(Data());

        var mails = Store.Mails;
        Assert.That(mails.Select(m => m.ToKey), Is.EquivalentTo(new[] { "ann", "ben" }));
        Assert.That(mails.All(m => m.FromKey == MailboxStore.ConsoleKey && m.FromName == MailboxStore.ConsoleName), Is.True);
        Assert.That(mails.Select(m => m.Text).Distinct().Single(),
            Is.EqualTo("Sam ran Ann and Ben's colony for 6 h 10 m (a member was back). Reported by the colony's machines: " +
                       "2 threats and 1 death. Your History tab has the rest."));
        Assert.That(mails.All(m => m.Unread), Is.True);
    }

    [Test]
    public void ASitterWhoIsAlsoListedAsAMember_GetsNoMail()
    {
        memory.AddMember("sam", "Sam", 17, "test");

        Ended(Data());

        Assert.That(Store.Mails.Select(m => m.ToKey), Is.EquivalentTo(new[] { "ann", "ben" }));
    }

    [Test]
    public void ALoneOwner_GetsOneMail()
    {
        memory.RemoveMember("ben", "Ben", 17, "test");

        Ended(Data());

        Assert.That(Store.Mails, Has.Count.EqualTo(1));
        Assert.That(Store.Mails[0].ToKey, Is.EqualTo("ann"));
    }

    [TestCase("expired", "time ran out")]
    [TestCase("owner_back", "a member was back")]
    [TestCase("admin", "an admin ended it")]
    [TestCase("sitter", "Sam ended it")]
    [TestCase("no_members", "no members were left")]
    [TestCase("disabled", "sitters were turned off")]
    public void TheReasonWords(string reason, string words)
    {
        Ended(Data(reason: reason));

        Assert.That(Store.Mails[0].Text, Does.Contain($"({words})"));
    }

    [Test]
    public void AMemberWhoEndedIt_IsNamed()
    {
        Ended(Data(reason: "member", by: "Ben"));

        Assert.That(Store.Mails[0].Text, Does.Contain("(Ben ended it)"));
    }

    [Test]
    public void NothingReported_SaysNothing()
    {
        Ended(Data(threats: "0", fallen: "0"));

        Assert.That(Store.Mails[0].Text, Does.Contain("Reported by the colony's machines: nothing."));
    }

    [Test]
    public void AnUnusedGrant_GivesTheUnusedText()
    {
        Ended(Data(taken: "0", minutes: "0", reason: "expired"));

        Assert.That(Store.Mails[0].Text, Is.EqualTo("Sam did not take Ann and Ben's colony. The sit ended (time ran out)."));
    }

    [TestCase("member")]
    [TestCase("admin")]
    [TestCase("sitter")]
    [TestCase("disabled")]
    [TestCase("no_members")]
    public void AnUnusedGrantThatSomeoneEnded_WritesNoMail_SoALoopOfGrantAndEndFillsNoMailbox(string reason)
    {
        for (var i = 0; i < 40; i++)
            Ended(Data(taken: "0", minutes: "0", reason: reason, by: "Ben"));

        Assert.That(Store.Mails, Is.Empty);
    }

    [Test]
    public void SummariesAlone_StopAtTheirOwnSmallCap_AndTheOthersStillGetTheirs()
    {
        for (var i = 0; i < MailboxStore.MaxUnreadPerRecipient + 10; i++)
            Ended(Data(minutes: i.ToString()));
        memory.AddMember("cid", "Cid", 17, "test");

        Ended(Data());

        Assert.That(Store.UnreadFor("ann"), Is.EqualTo(MailboxStore.MaxUnreadPerRecipient + 3));
        Assert.That(Store.UnreadFor("ben"), Is.EqualTo(MailboxStore.MaxUnreadPerRecipient + 3));
        Assert.That(Store.UnreadFor("cid"), Is.EqualTo(1), "a member with room is written to");
    }

    [Test]
    public void AMailboxFilledByAnotherSenderBeforeTheEnd_StillGetsTheSummary()
    {
        for (var i = 0; i < MailboxStore.MaxUnreadPerRecipient; i++)
            Store.AddMail("tom", "Tom", "ann", $"hello {i}");
        Assert.That(Store.UnreadFor("ann"), Is.EqualTo(MailboxStore.MaxUnreadPerRecipient));

        Ended(Data());

        var summary = Store.Mails.Single(m => m.ToKey == "ann" && m.FromKey == MailboxStore.ConsoleKey);
        Assert.That(summary.Text, Does.StartWith("Sam ran "));
        Assert.That(rig.Errors.Concat(rig.Info), Has.None.Contains("summary"), "delivered, so nothing is logged");
    }

    [Test]
    public void ASummaryThatCannotBeDelivered_LogsOneLine_WithTheFactionIdAndTheReason()
    {
        for (var i = 0; i < MailboxStore.MaxUnreadPerRecipient + 3; i++)
            Ended(Data(minutes: i.ToString()));
        rig.Info.Clear();
        rig.Errors.Clear();

        Ended(Data(faction: "17"));

        var lines = rig.Errors.Concat(rig.Info).Where(l => l.Contains("summary")).ToList();
        Assert.That(lines, Has.Count.EqualTo(1), "one line for the end, not one per member");
        Assert.That(lines[0], Is.EqualTo(SitterTexts.SummaryNotMailedLog(17, 2, SitterTexts.WhyMailboxFull)));
        Assert.That(lines[0], Does.Contain("17").And.Contain("mailbox"));
    }

    [Test]
    public void TheSummary_IsNotTheMailThatIsEvictedWhenOtherMailFillsTheStore()
    {
        Ended(Data());
        var summaries = Store.Mails.Where(m => m.FromKey == MailboxStore.ConsoleKey).Select(m => m.Id).ToList();
        Assert.That(summaries, Has.Count.EqualTo(2));

        // Other senders fill every mailbox that has room: more unread mail than the store holds. The oldest unread is the summary.
        for (var i = 0; i < MailboxStore.MaxMail + 20; i++)
            Store.AddMail("tom", "Tom", $"user{i % 10}", $"hello {i}");

        Assert.That(Store.Mails.Count, Is.EqualTo(MailboxStore.MaxMail));
        Assert.That(Store.Mails.Select(m => m.Id), Is.SupersetOf(summaries), "an unread summary stays");
    }

    [Test]
    public void TheMail_IsAtMost200Characters_ForNamesOf40()
    {
        var name = new string('n', 40);
        var colony = string.Join(", ", Enumerable.Repeat(name, 4)) + "'s colony";

        foreach (var reason in new[] { "member", "sitter", "owner_back" })
            Ended(Data(colony: colony, sitter: name, by: name, reason: reason, minutes: "20159", threats: "99999",
                fallen: "99999"));

        Assert.That(Store.Mails, Has.Count.EqualTo(6), "three sits, two members each");
        Assert.That(Store.Mails.All(m => m.Text.Length <= MailboxStore.MaxNoteLength && m.Text.Length > 80), Is.True);
        Assert.That(Store.Mails.All(m => m.Text.Contains("Your History tab has the rest.")), Is.True);
    }

    [Test]
    public void WithNotesAndMailOff_NothingIsAdded()
    {
        Store.SetEnabled(false);

        Ended(Data());

        Assert.That(Store.Mails, Is.Empty);
    }

    [Test]
    public void ADamagedEvent_AddsNothing_AndThrowsNothing()
    {
        rig.Server.events.Raise("colony.sitter_ended", "text", "Sam", new Dictionary<string, string>());
        rig.Server.events.Raise("colony.sitter_ended", "text", "Sam", Data(faction: "x"));
        rig.Server.events.Raise("colony.sitter_ended", "text", "Sam", Data(faction: "-4"));
        rig.Server.events.Raise("colony.sitter_ended", "text", "Sam", Data(faction: "99"));

        Assert.That(Store.Mails, Is.Empty, "a faction with no members has nobody to write to");
    }

    [Test]
    public void TheMail_NeverCarriesTextTypedByTheSitter()
    {
        // The event carries names the server cleaned; control characters of a name never reach the mail.
        Ended(Data(sitter: "Sam\n[admin]‮", colony: "Ann\r's colony"));

        Assert.That(Store.Mails[0].Text.Any(c => char.IsControl(c) || c == '‮'), Is.False);
    }

    [Test]
    public void AMailOfASitIsDeliveredToAnOnlineMemberAtOnce()
    {
        var ann = rig.Join("ann");
        rig.Second(2);

        Ended(Data());
        rig.Second(2);

        Assert.That(NotesRig.Lines(ann).Select(l => l.Msg), Has.Some.StartWith("[Mail] from Server: Sam ran Ann and Ben's colony"));
        Assert.That(Store.Mails.Single(m => m.ToKey == "ann").Unread, Is.False, "read live");
        Assert.That(Store.Mails.Single(m => m.ToKey == "ben").Unread, Is.True, "kept for his next join");
    }

    [Test]
    public void ASitThatEnds_InTheRealService_MailsTheOwnersTheSummary()
    {
        var server = rig.Server;
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
        LagFixtures.Attach(server);
        var owners = MapOwnership.Load(saved, () => rig.Now, () => 8);
        owners.Claim(6, 17, "ann", 0);
        owners.Claim(9, 20, "sam", 0);
        memory.SetHome("ann", 17);
        memory.SetHome("sam", 20);
        var service = new SitterService(server, new SitterTable(), () => rig.Now, saved);
        server.sitters = service;
        server.EverySecond += service.OnSecond;
        LagFixtures.AttachOffline(server, owners, true);
        var ann = rig.Join("ann");
        ann.FactionId = 17;
        var sam = rig.Join("sam");
        sam.FactionId = 20;
        rig.Second(2);

        rig.Say(ann, "sitter sam 3");
        rig.Leave(ann);
        rig.Second();
        rig.Say(sam, "sitter take");
        Assert.That(sam.FactionId, Is.EqualTo(17));
        rig.Second(61);
        rig.Say(sam, "sitter back");

        Assert.That(Store.Mails.Select(m => m.ToKey), Is.EquivalentTo(new[] { "ann", "ben" }), "one mail per member");
        Assert.That(Store.Mails.Select(m => m.Text).Distinct().Single(), Is.EqualTo("sam ran ann and ben's colony for 1 m (sam ended it). Reported by the colony's machines: " +
                                          "nothing. Your History tab has the rest."));
    }

    // ---- The counts ----

    private (SocialService Social, SitterService Sitters) ReportRig()
    {
        var journal = NotesModule.For(rig.Server)!.Journal;
        SocialService social = null!;
        var gate = new ReportGate(() => social.Seconds);
        social = new SocialService(rig.Server, journal, gate);
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        var sitters = new SitterService(rig.Server, new SitterTable(), () => rig.Now, saved);
        rig.Server.sitters = sitters;
        return (social, sitters);
    }

    private SitterGrant Grant(SitterService sitters, bool taken)
    {
        var grant = new SitterGrant
        {
            Faction = 17, Sitter = "sam", SitterName = "Sam", By = "ann", ByName = "Ann", GrantedUtc = rig.Now,
            UntilUtc = rig.Now.AddHours(6)
        };
        sitters.Table.Add(grant);
        if (taken) sitters.Table.Take("sam", rig.Now);
        return grant;
    }

    [Test]
    public void AKeyedReport_OfASatColony_IsCounted_WhileTheSitIsOn()
    {
        var (social, sitters) = ReportRig();
        var grant = Grant(sitters, taken: true);
        var sam = rig.Join("sam");
        sam.FactionId = 17;

        social.Report(sam, ColonyReportKind.Raid, 5000);
        social.Report(sam, ColonyReportKind.Siege, 6000);
        social.Report(sam, ColonyReportKind.Death, 7000);

        Assert.That((grant.Threats, grant.Fallen), Is.EqualTo((2, 1)));
    }

    [Test]
    public void ADuplicateReport_DoesNotCount()
    {
        var (social, sitters) = ReportRig();
        var grant = Grant(sitters, taken: true);
        var sam = rig.Join("sam");
        sam.FactionId = 17;

        social.Report(sam, ColonyReportKind.Raid, 5000);
        social.Report(sam, ColonyReportKind.Raid, 5000);
        social.Report(sam, ColonyReportKind.Raid, 5000);

        Assert.That(grant.Threats, Is.EqualTo(1));
    }

    [Test]
    public void AReport_InAColonyWithNoSit_DoesNotCount()
    {
        var (social, sitters) = ReportRig();
        var grant = Grant(sitters, taken: true);
        var ann = rig.Join("ann");
        ann.FactionId = 14;   // another colony

        social.Report(ann, ColonyReportKind.Raid, 5000);

        Assert.That(grant.Threats, Is.Zero);
    }

    [Test]
    public void AReport_BeforeTheTake_OrOfAnExpiredGrant_DoesNotCount()
    {
        var (social, sitters) = ReportRig();
        var grant = Grant(sitters, taken: false);
        var ann = rig.Join("ann");
        ann.FactionId = 17;

        social.Report(ann, ColonyReportKind.Raid, 5000);
        sitters.Table.Take("sam", rig.Now);
        rig.Now = rig.Now.AddHours(7);
        social.Report(ann, ColonyReportKind.Raid, 6000);

        Assert.That(grant.Threats, Is.Zero);
    }

    [Test]
    public void ATypedCall_HasNoKey_AndIsNeverCounted()
    {
        var (social, sitters) = ReportRig();
        var grant = Grant(sitters, taken: true);
        var sam = rig.Join("sam");
        sam.FactionId = 17;

        social.Report(sam, ColonyReportKind.Other, null);

        Assert.That(grant.Threats, Is.Zero, "a sitter cannot make the counts up by typing");
    }

    [Test]
    public void AServerWithNoSitterService_ReportsAsBefore()
    {
        var journal = NotesModule.For(rig.Server)!.Journal;
        SocialService social = null!;
        social = new SocialService(rig.Server, journal, new ReportGate(() => social.Seconds));
        var sam = rig.Join("sam");
        sam.FactionId = 17;

        var verdict = social.Report(sam, ColonyReportKind.Raid, 5000);

        Assert.That(rig.Server.sitters, Is.Null);
        Assert.That(verdict, Is.EqualTo(ReportVerdict.Announce));
    }
}
