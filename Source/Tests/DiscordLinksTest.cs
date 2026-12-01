using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class DiscordLinksTest
{
    private const string Id = "123456789012345678";
    private const string OtherId = "987654321098765432";
    private const string ThirdId = "555555555555555555";
    private const string Discord = "[webhook]\nurl = \"https://discord.example/api/webhooks/42/tok\"\nformat = \"discord\"\n";

    private NotesRig rig = null!;
    private DetailCapture detail = null!;

    [SetUp]
    public void SetUp() => Start();

    private void Start(string? settings = null)
    {
        detail?.Dispose();
        rig?.Dispose();
        rig = new NotesRig(settings);
        rig.Start();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        detail = new DetailCapture();
    }

    [TearDown]
    public void TearDown()
    {
        detail.Dispose();
        rig.Dispose();
    }

    private ServerPlayer Online(string name, bool admin = false)
    {
        var player = rig.Join(name, admin);
        rig.Second();
        return player;
    }

    private DiscordLinks Links => SocialModule.For(rig.Server)!.Links!;
    private string FilePath => rig.Dir.File(DiscordLinks.FileName);

    private static List<string> AllText(ServerPlayer player) => NotesRig.Lines(player).Select(l => l.Msg).ToList();

    private static string IdNumber(int i) => "1" + i.ToString("D17");

    // ---- asking ----

    [Test]
    public void AValidId_IsRecordedAsPending_ForTheSendersOwnAccount_AndAnswered()
    {
        var ben = Online("ben");

        rig.Say(ben, "discord " + Id);

        Assert.That(NotesRig.LastText(ben), Is.EqualTo(SocialTexts.DiscordPending));
        Assert.That(Links.StateOf(JoinPointRequestLimiter.IssuerKey(ben)), Is.EqualTo(LinkState.Pending));
        Assert.That(Links.IdOf("ben"), Is.Null, "a pending link is never an id for a mention");
        Assert.That(Links.IsLinked("ben"), Is.False);
    }

    [TestCase("12345678901234567")]
    [TestCase("12345678901234567890")]
    public void TheEdgesOfTheLength_AreAccepted(string id)
    {
        var ben = Online("ben");
        rig.Say(ben, "discord " + id);
        Assert.That(NotesRig.LastText(ben), Is.EqualTo(SocialTexts.DiscordPending));
    }

    [TestCase("1234567890123456")]
    [TestCase("123456789012345678901")]
    [TestCase("12345678901234567x")]
    [TestCase("abcdefghijklmnopqr")]
    [TestCase("-12345678901234567")]
    [TestCase("1234567890123456٣")]
    [TestCase("12345 67890123456789")]
    public void ABadId_IsRefused_WithTheHelpText_AndNothingStored(string id)
    {
        var ben = Online("ben");

        rig.Say(ben, "discord " + id);

        Assert.That(NotesRig.LastText(ben), Is.EqualTo(SocialTexts.DiscordBadId));
        Assert.That(Links.Count, Is.EqualTo(0));
    }

    [Test]
    public void TheSameIdOnTwoAccounts_IsRefused_WithTheReplyOfAnyRefusal()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "discord " + Id);
        rig.Console.Messages.Clear();
        rig.Say(rig.Console, "discord approve ben");

        rig.Say(cid, "discord " + Id);

        Assert.That(NotesRig.LastText(cid), Is.EqualTo(SocialTexts.DiscordBadId), "the same words as for a bad id");
        Assert.That(Links.StateOf("cid"), Is.EqualTo(LinkState.None));
        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Approved));
    }

    [Test]
    public void AnIdPendingOnAnotherAccount_IsRefusedToo()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "discord " + Id);

        rig.Say(cid, "discord " + Id);

        Assert.That(NotesRig.LastText(cid), Is.EqualTo(SocialTexts.DiscordBadId));
        Assert.That(Links.Count, Is.EqualTo(1));
    }

    [Test]
    public void AForgedId_NeverPings_APendingLinkMakesNoMention()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        var evil = Online("evil");
        rig.Say(cid, "discord " + Id);
        rig.Leave(cid);
        rig.Second();

        rig.Say(evil, "knock cid");
        rig.Say(ben, "knock cid");

        var knocks = rig.Events.Events.Where(e => e.Kind == "knock.sent").ToList();
        Assert.That(knocks, Has.Count.EqualTo(2));
        Assert.That(knocks.All(e => e.Attachment == null), Is.True, "no mention was asked for");
        Assert.That(SocialModule.For(rig.Server)!.Mentions(knocks[0]), Is.Null);
    }

    [Test]
    public void AnApprovedLink_PingsOnlyAfterTheApproval()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(cid, "discord " + Id);
        rig.Leave(cid);
        rig.Second();

        rig.Say(ben, "knock cid");
        Assert.That(rig.Events.Events.Last(e => e.Kind == "knock.sent").Attachment, Is.Null);

        rig.Say(rig.Console, "discord approve cid");
        rig.Second(KnockCommand.PerTargetSeconds);
        rig.Say(ben, "knock cid");

        var e = rig.Events.Events.Last(x => x.Kind == "knock.sent");
        Assert.That(e.Attachment, Is.TypeOf<MentionList>());
        Assert.That(SocialModule.For(rig.Server)!.Mentions(e), Is.EqualTo(new[] { Id }));
    }

    // ---- the owner ----

    [Test]
    public void OnlyTheHost_CanApprove_RefuseOrList()
    {
        var ben = Online("ben");
        var root = Online("root", admin: true);
        rig.Say(ben, "discord " + Id);

        rig.Say(ben, "discord approve ben");
        rig.Say(root, "discord approve ben");
        rig.Say(root, "discord list");
        rig.Say(root, "discord refuse ben");

        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Pending), "neither a player nor an admin can approve or refuse");
        Assert.That(NotesRig.LastText(root), Is.EqualTo(SocialTexts.DiscordBadId));
        Assert.That(string.Join("\n", AllText(root).Concat(AllText(ben))), Does.Not.Contain(Id));
    }

    [Test]
    public void TheHost_ApprovesAndRefuses_AndSeesTheList()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "discord " + Id);
        rig.Say(cid, "discord " + OtherId);

        rig.Say(rig.Console, "discord list");
        Assert.That(rig.Console.Messages, Is.EqualTo(new[]
        {
            "ben: " + Id + " (waiting for approval)", "cid: " + OtherId + " (waiting for approval)"
        }));

        rig.Console.Messages.Clear();
        rig.Say(rig.Console, "discord approve BEN");
        rig.Say(rig.Console, "discord refuse cid");
        rig.Say(rig.Console, "discord approve cid");
        Assert.That(rig.Console.Messages, Is.EqualTo(new[]
        {
            "Approved the Discord link of BEN.", "Removed the Discord link of cid.", "There is no Discord link of cid to change."
        }));
        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Approved));
        Assert.That(Links.StateOf("cid"), Is.EqualTo(LinkState.None));

        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Linked."));
    }

    [Test]
    public void TheListOfAnEmptyServer_SaysSo()
    {
        rig.Say(rig.Console, "discord list");
        Assert.That(rig.Console.Messages, Is.EqualTo(new[] { "No Discord links." }));
    }

    [Test]
    public void TheBareCommand_SaysLinkedWaitingOrNot_WithoutTheId()
    {
        var ben = Online("ben");

        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Not linked."));
        rig.Say(ben, "discord " + Id);
        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Waiting for the owner."));
        rig.Say(rig.Console, "discord approve ben");
        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Linked."));
        rig.Say(ben, "discord off");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Unlinked."));
        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Not linked."));
        Assert.That(Links.Count, Is.EqualTo(0));
    }

    [Test]
    public void ANewId_TakesTheApprovalBack_AndTheOldIdIsFree()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "discord " + Id);
        rig.Say(rig.Console, "discord approve ben");

        rig.Say(ben, "discord " + ThirdId);
        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Pending));
        Assert.That(Links.IdOf("ben"), Is.Null);

        rig.Say(cid, "discord " + Id);
        Assert.That(NotesRig.LastText(cid), Is.EqualTo(SocialTexts.DiscordPending));
    }

    [Test]
    public void AskingForTheIdOneHasAlready_ChangesNothing_NotEvenTheApproval()
    {
        var ben = Online("ben");
        rig.Say(ben, "discord " + Id);
        rig.Say(rig.Console, "discord approve ben");

        rig.Say(ben, "discord " + Id);

        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Approved));
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Linked."), "not Waiting for the owner");
        Assert.That(Links.IdOf("ben"), Is.EqualTo(Id));
        rig.Say(ben, "discord");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Linked."));
    }

    [Test]
    public void AskingAgainForAPendingId_StillSaysWaiting()
    {
        var ben = Online("ben");
        rig.Say(ben, "discord " + Id);
        rig.Say(ben, "discord " + Id);
        Assert.That(NotesRig.LastText(ben), Is.EqualTo(SocialTexts.DiscordPending));
        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Pending));
    }

    [Test]
    public void TheConsole_IsToldItIsForPlayers_ForTheOtherForms()
    {
        rig.Say(rig.Console, "discord " + Id);
        Assert.That(rig.Console.Messages, Is.EqualTo(new[] { SocialTexts.DiscordPlayersOnly }));
        Assert.That(Links.Count, Is.EqualTo(0));
    }

    [Test]
    public void TheCaps_AreTwoHundredFiftySixAccounts_AndSixtyFourPending()
    {
        for (var i = 0; i < DiscordLinks.MaxPending; i++) Assert.That(Links.Request("p" + i, IdNumber(i)), Is.EqualTo(LinkRequest.Pending));
        Assert.That(Links.Request("p-late", IdNumber(900)), Is.EqualTo(LinkRequest.Full));
        Assert.That(Links.Request("p0", IdNumber(901)), Is.EqualTo(LinkRequest.Pending), "an account that has one may change it");

        var late = Online("late");
        rig.Say(late, "discord " + IdNumber(902));
        Assert.That(NotesRig.LastText(late), Is.EqualTo(SocialTexts.DiscordFull));

        for (var i = 0; i < DiscordLinks.MaxPending; i++) Links.Approve("p" + i);
        for (var i = DiscordLinks.MaxPending; i < DiscordLinks.MaxEntries; i++)
        {
            Assert.That(Links.Request("a" + i, IdNumber(1000 + i)), Is.EqualTo(LinkRequest.Pending));
            Links.Approve("a" + i);
        }

        Assert.That(Links.Count, Is.EqualTo(DiscordLinks.MaxEntries));
        Assert.That(Links.Request("one-more", IdNumber(5000)), Is.EqualTo(LinkRequest.Full));
    }

    // ---- the file ----

    [Test]
    public void TheFile_IsWrittenAfterTheCountdown_AndKeepsTheApproval_AcrossARestart()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "discord " + Id);
        rig.Say(cid, "discord " + OtherId);
        rig.Say(rig.Console, "discord approve ben");
        Assert.That(File.Exists(FilePath), Is.False);

        rig.Second(SmallTomlStore_WriteSeconds);
        Assert.That(File.Exists(FilePath), Is.True);

        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Approved));
        Assert.That(Links.StateOf("cid"), Is.EqualTo(LinkState.Pending));
        Assert.That(Links.IdOf("ben"), Is.EqualTo(Id));
    }

    private const int SmallTomlStore_WriteSeconds = 10;

    [Test]
    public void AFileFromBeforeTheApproval_LoadsItsLinksAsPending()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        File.WriteAllText(FilePath, "version = 1\n[link]\nben = \"" + Id + "\"\ncid = \"" + OtherId + "\"\n");

        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(Links.StateOf("ben"), Is.EqualTo(LinkState.Pending));
        Assert.That(Links.StateOf("cid"), Is.EqualTo(LinkState.Pending));
        Assert.That(Links.IdOf("ben"), Is.Null);
        Assert.That(File.Exists(FilePath + ".bad"), Is.False, "it is read, not set aside");
    }

    [Test]
    public void AHandEditedFileWithOneIdTwice_IsSetAside()
    {
        File.WriteAllText(FilePath, "version = 1\n[link.ben]\nid = \"" + Id + "\"\napproved = true\n[link.cid]\nid = \"" + Id + "\"\napproved = true\n");
        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        Assert.That(Links.Count, Is.EqualTo(0));
        Assert.That(File.Exists(FilePath + ".bad"), Is.True);
    }

    [Test]
    public void TheFile_IsFlushedAtStop()
    {
        var ben = Online("ben");
        rig.Say(ben, "discord " + Id);

        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(File.ReadAllText(FilePath), Does.Contain(Id));
    }

    [Test]
    public void TheFile_IsWrittenSecret()
    {
        var seen = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = seen.Add;
        try
        {
            Links.Request("ben", Id);
            Links.Store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(seen.Single(), Does.EndWith("discord.toml.tmp"));
    }

    [Test]
    public void TheFile_HasMode600_OnLinux()
    {
        Assume.That(OperatingSystem.IsLinux());
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = ServerFileMode.RestrictToOwner;
        try
        {
            Links.Request("ben", Id);
            Links.Store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(File.GetUnixFileMode(FilePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void ADamagedFile_IsSetAside_AndTheServerStartsWithNoLinks()
    {
        File.WriteAllText(FilePath, "version = 1\n[link]\nben = \"" + Id + "\"\ncid = \"nope\"\n");

        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(Links.Count, Is.EqualTo(0), "nothing half applied");
        Assert.That(File.Exists(FilePath + ".bad"), Is.True);
        Assert.That(rig.Errors.Any(e => e.Contains("discord.toml")), Is.True);
        Assert.That(string.Join("\n", rig.Errors.Concat(rig.Info)), Does.Not.Contain(Id));
    }

    [Test]
    public void AGarbageFile_IsSetAside_WithNoContentInTheLog()
    {
        File.WriteAllText(FilePath, "ben = \"" + Id + "\" ][");

        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(File.Exists(FilePath + ".bad"), Is.True);
        Assert.That(string.Join("\n", rig.Errors.Concat(rig.Info)), Does.Not.Contain(Id));
    }

    // ---- never logged, never shown ----

    [Test]
    public void TheId_IsInNoLog_NoEvent_NoStatusFile_AndNoChatLineOfAnyPlayer()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var admin = Online("root", admin: true);

        rig.Say(ben, "discord " + Id);
        rig.Say(ben, "discord");
        rig.Say(ben, "discord 123");
        rig.Say(admin, "discord " + OtherId);
        rig.Say(rig.Console, "discord approve ben");
        rig.Say(ben, "discord off");
        rig.Say(ben, "discord " + Id);

        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => throw new IOException("disk full");
        try
        {
            Links.Store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        rig.Server.events.Raise("settings.reloaded", "Settings reloaded.");
        rig.Server.RaiseEverySecond();

        var everything = string.Join("\n", rig.Info.Concat(rig.Errors).Concat(detail.Lines)) +
                         string.Join("\n", rig.Events.Events.Select(e => e.Kind + e.Text + e.Player +
                                                                       string.Join(",", e.Data.Select(d => d.Key + d.Value))));
        Assert.That(everything, Does.Not.Contain(Id));
        Assert.That(everything, Does.Not.Contain(OtherId));
        foreach (var player in new[] { ben, cid, admin })
            Assert.That(string.Join("\n", AllText(player)), Does.Not.Contain("12345678901").And.Not.Contain("98765432109"));
    }

    [Test]
    public void TheStatusFile_HoldsNoId()
    {
        var ben = Online("ben");
        rig.Say(ben, "discord " + Id);
        var tracker = new ServerStatusTracker();
        rig.Server.events.Raised += tracker.OnEvent;
        var path = rig.Dir.File("status.json");
        var writer = new Multiplayer.Server.Ops.StatusFileWriter(path, new Multiplayer.Server.Ops.OpsLog(() => rig.Now));

        writer.Post(ServerStatus.Capture(rig.Server, tracker,
            new StatusInputs("running", rig.Now, null, null, 5, null)));
        writer.TryWritePending();

        Assert.That(File.Exists(path), Is.True);
        Assert.That(File.ReadAllText(path), Does.Not.Contain(Id));
    }

    [Test]
    public void AnAdminsDiscordCommand_RaisesNoCommandRunEvent()
    {
        var admin = Online("root", admin: true);
        rig.Say(admin, "discord " + Id);
        rig.Say(admin, "discord");
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void ToString_ListsNoId()
    {
        Links.Request("ben", Id);
        Assert.That(Links.ToString(), Does.Not.Contain(Id));
    }

    [Test]
    public void AHostedGame_HasNoDiscordCommand()
    {
        var hosted = TestServers.Hosted("host");
        SocialModule.AfterLoad(new ServerHost(hosted, rig.Dir.Path, []));
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("discord", out _), Is.False);
    }
}
