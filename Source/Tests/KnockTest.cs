using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Ops;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class KnockTest
{
    private const string Id = "123456789012345678";
    private const string Discord = "[webhook]\nurl = \"https://discord.example/api/webhooks/42/tok\"\nformat = \"discord\"\n";

    private NotesRig rig = null!;
    private DetailCapture detail = null!;

    private void Start(string? settings = null)
    {
        rig = new NotesRig(settings);
        rig.Start();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        detail = new DetailCapture();
    }

    [TearDown]
    public void TearDown()
    {
        detail?.Dispose();
        rig?.Dispose();
    }

    private ServerPlayer Online(string name)
    {
        var player = rig.Join(name);
        rig.Second();
        return player;
    }

    /// <summary>The player links the id and the owner approves it, as it works on a server.</summary>
    private void Link(ServerPlayer player)
    {
        rig.Say(player, "discord " + Id);
        rig.Say(rig.Console, "discord approve " + player.Username);
    }

    private SocialService Service => SocialModule.For(rig.Server)!;

    private static string Last(ServerPlayer player) => NotesRig.LastText(player);

    private void Leave(ServerPlayer player)
    {
        rig.Leave(player);
        rig.Second();
    }

    // ---- the three outcomes ----

    [Test]
    public void AFriendOnline_IsToldInChat_WithTheKnockLine()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid");

        rig.Say(ben, "knock cid let's raid");

        Assert.That(NotesRig.Lines(cid).Last(), Is.EqualTo(("[Knock] ben would like to play: let's raid.", true)));
        Assert.That(Last(ben), Is.EqualTo("cid was told in chat."));
        Assert.That(rig.Events.Events.Single(e => e.Kind == "knock.sent").Data["how"], Is.EqualTo("chat"));
    }

    [Test]
    public void WithNoText_TheLineSaysWouldLikeToPlay()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "knock cid");
        Assert.That(NotesRig.LastText(cid), Is.EqualTo("[Knock] ben would like to play."));
    }

    [Test]
    public void AFriendOfflineWithALink_IsPingedOnDiscord_WithTheIdOnlyInTheMessage()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        Link(cid);
        Leave(cid);

        rig.Say(ben, "knock cid");

        Assert.That(Last(ben), Is.EqualTo("cid was pinged on Discord."));
        var e = rig.Events.Events.Single(x => x.Kind == "knock.sent");
        Assert.That(e.Text, Is.EqualTo("ben knocked for cid: would like to play."));
        Assert.That(e.Data["how"], Is.EqualTo("discord"));
        Assert.That(e.Attachment, Is.TypeOf<MentionList>());
        Assert.That(((MentionList)e.Attachment!).AccountKeys, Is.EqualTo(new[] { "cid" }));
        Assert.That(Service.Mentions(e), Is.EqualTo(new[] { Id }));
    }

    [Test]
    public void AFriendOfflineWithALink_ButNoDiscordWebhook_GetsMail()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid");
        Link(cid);
        Leave(cid);

        rig.Say(ben, "knock cid");

        Assert.That(Last(ben), Is.EqualTo("cid has no Discord link, so your knock waits as mail."));
        Assert.That(NotesModule.For(rig.Server)!.Store.UnreadFor("cid"), Is.EqualTo(1));
    }

    [Test]
    public void AFriendOfflineWithNoLink_GetsMail_ThatShowsAtTheNextJoin()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        Leave(cid);

        rig.Say(ben, "knock cid come on");

        Assert.That(Last(ben), Is.EqualTo("cid has no Discord link, so your knock waits as mail."));
        var mail = NotesModule.For(rig.Server)!.Store.Mails.Single();
        Assert.That((mail.FromKey, mail.ToKey, mail.Text), Is.EqualTo(("ben", "cid", "Knock knock: come on")));
        Assert.That(rig.Events.Events.Single(e => e.Kind == "knock.sent").Attachment, Is.Null);

        var again = Online("cid");
        Assert.That(NotesRig.Lines(again).Any(l => l.Msg.Contains("Knock knock: come on")), Is.True);
    }

    [Test]
    public void AKnockToAFullMailbox_IsRefused_LikeMail()
    {
        Start();
        var ben = Online("ben");
        var cid = Online("cid");
        Leave(cid);
        var store = NotesModule.For(rig.Server)!.Store;
        for (var i = 0; i < MailboxStore.MaxUnreadPerRecipient; i++) store.AddMail("dee", "dee", "cid", "x" + i);

        rig.Say(ben, "knock cid");

        Assert.That(Last(ben), Is.EqualTo(MailTexts.MailboxFull("cid")));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("knock.sent"));
    }

    // ---- who and how often ----

    [Test]
    public void AnUnknownName_Yourself_AndNoName_AreRefused()
    {
        Start();
        var ben = Online("ben");

        rig.Say(ben, "knock nobody");
        Assert.That(Last(ben), Is.EqualTo(MailTexts.NoPlayer("nobody")));
        rig.Say(ben, "knock ben");
        Assert.That(Last(ben), Is.EqualTo(SocialTexts.KnockSelf));
        rig.Say(ben, "knock");
        Assert.That(Last(ben), Is.EqualTo(SocialTexts.KnockUsage));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("knock.sent"));
    }

    [Test]
    public void OneKnockPerFriendPerThirtyMinutes()
    {
        Start();
        var ben = Online("ben");
        Online("cid");
        rig.Say(ben, "knock cid");

        rig.Say(ben, "knock cid");
        Assert.That(Last(ben), Is.EqualTo("You knocked cid a moment ago."));

        rig.Second(KnockCommand.PerTargetSeconds - 2);
        rig.Say(ben, "knock cid");
        Assert.That(Last(ben), Is.EqualTo("You knocked cid a moment ago."));

        rig.Second(2);
        rig.Say(ben, "knock cid");
        Assert.That(Last(ben), Is.EqualTo("cid was told in chat."));
    }

    [Test]
    public void SixKnocksPerPlayerPerHour()
    {
        Start();
        var ben = Online("ben");
        for (var i = 0; i < 7; i++) Online("f" + i);

        for (var i = 0; i < 6; i++) rig.Say(ben, "knock f" + i);
        Assert.That(Last(ben), Is.EqualTo("f5 was told in chat."));
        rig.Say(ben, "knock f6");
        Assert.That(Last(ben), Is.EqualTo(SocialTexts.KnockMany));

        rig.Second(KnockCommand.PerSenderSeconds);
        rig.Say(ben, "knock f6");
        Assert.That(Last(ben), Is.EqualTo("f6 was told in chat."));
    }

    // ---- the Discord body ----

    private static WebhookMessage Message(string text, IReadOnlyList<string>? ids) =>
        new("knock.sent", new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc), 5, "ben", text, [], "Test", ids);

    [Test]
    public void TheDiscordBody_HoldsTheMentionAndTheUsersList_ForALinkedId()
    {
        var body = WebhookFormat.Discord(Message("ben knocked for cid: would like to play.", [Id]));
        using var doc = JsonDocument.Parse(body);

        Assert.That(doc.RootElement.GetProperty("content").GetString(), Does.EndWith(" <@" + Id + ">"));
        var allowed = doc.RootElement.GetProperty("allowed_mentions");
        Assert.That(allowed.GetProperty("parse").GetArrayLength(), Is.EqualTo(0));
        Assert.That(allowed.GetProperty("users").EnumerateArray().Select(u => u.GetString()), Is.EqualTo(new[] { Id }));
    }

    [Test]
    public void TheJsonBody_OfTheSameMessage_HoldsNoIdAndNoMentionKey()
    {
        var body = WebhookFormat.Json(Message("ben knocked for cid: would like to play.", [Id]));
        Assert.That(body, Does.Not.Contain(Id).And.Not.Contain("MentionIds").And.Not.Contain("mention"));
        Assert.That(body, Is.EqualTo(WebhookFormat.Json(Message("ben knocked for cid: would like to play.", null))));
    }

    [Test]
    public void AMessageWithNoIds_IsTheOldBody_ExactlyAsBefore()
    {
        var plain = WebhookFormat.Discord(Message("hello", null));
        Assert.That(plain, Is.EqualTo(WebhookFormat.Discord(Message("hello", []))));
        Assert.That(plain, Does.Not.Contain("users"));
        Assert.That(plain, Is.EqualTo("{\"content\":\"**Test** hello\",\"allowed_mentions\":{\"parse\":[]},\"flags\":4}"));
    }

    [Test]
    public void AtMostTenIds_AreMentioned_AndOnlyValidOnes()
    {
        var ids = Enumerable.Range(0, 14).Select(i => "1234567890123456" + (i + 10)).ToList();
        ids.Insert(0, "12ab");
        ids.Insert(0, "<@everyone>");
        using var doc = JsonDocument.Parse(WebhookFormat.Discord(Message("x", ids)));
        var users = doc.RootElement.GetProperty("allowed_mentions").GetProperty("users").EnumerateArray().ToList();
        Assert.That(users, Has.Count.EqualTo(WebhookFormat.MaxMentions));
        Assert.That(doc.RootElement.GetProperty("content").GetString(), Does.Not.Contain("everyone").And.Not.Contain("12ab"));
    }

    [Test]
    public void ALongText_IsCutBeforeTheMentions_NeverThroughOne()
    {
        var body = WebhookFormat.Discord(Message(new string('a', 3000), [Id]));
        using var doc = JsonDocument.Parse(body);
        var content = doc.RootElement.GetProperty("content").GetString()!;
        Assert.That(content.Length, Is.LessThanOrEqualTo(WebhookFormat.DiscordMaxContent));
        Assert.That(content, Does.EndWith("<@" + Id + ">"));
    }

    [Test]
    public void TheSenderResolves_TheIds_AtEnqueueTime_AndTheMessageHoldsThem()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        Link(cid);
        Leave(cid);
        var sender = new WebhookSender(new WebhookQueue(), rig.Server.standaloneSettings.Ops, new OpsLog(() => rig.Now));
        rig.Server.events.Raised += e => sender.OnEvent(e, "Test", false, Service.Mentions);

        rig.Say(ben, "knock cid");

        Assert.That(sender.Queue.TryTake(out var message), Is.True);
        Assert.That(message!.MentionIds, Is.EqualTo(new[] { Id }));
        Assert.That(message.Text, Does.Not.Contain(Id));
        Assert.That(message.Data.Any(d => d.Value.Contains(Id)), Is.False);
    }

    // ---- never in an event, a log or the status file ----

    [Test]
    public void TheId_IsInNoEvent_NoLog_NoStatusFile_AndNoChatLine()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        Link(cid);
        Leave(cid);
        rig.Say(ben, "knock cid please");
        rig.Say(ben, "knock cid again");

        var tracker = new ServerStatusTracker();
        foreach (var e in rig.Events.Events) tracker.OnEvent(e);
        var path = rig.Dir.File("status.json");
        var writer = new StatusFileWriter(path, new OpsLog(() => rig.Now));
        writer.Post(ServerStatus.Capture(rig.Server, tracker, new StatusInputs("running", rig.Now, null, null, 5, null)));
        writer.TryWritePending();

        var everything = string.Join("\n", rig.Info.Concat(rig.Errors).Concat(detail.Lines)) +
                         string.Join("\n", rig.Events.Events.Select(e => e.Kind + e.Text + e.Player +
                                                                       string.Join(",", e.Data.Select(d => d.Key + d.Value)))) +
                         File.ReadAllText(path) + string.Join("\n", NotesRig.Lines(ben).Select(l => l.Msg));
        Assert.That(everything, Does.Not.Contain(Id));
        Assert.That(everything, Does.Contain("knocked for cid"), "the events themselves were there");
    }

    [Test]
    public void TheKnockCommand_RaisesNoCommandRunEvent_ForAnAdmin()
    {
        Start();
        var root = rig.Join("root", admin: true);
        Online("cid");
        rig.Second();
        rig.Say(root, "knock cid");
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void TheConsole_CannotKnock()
    {
        Start();
        Online("cid");
        rig.Say(rig.Console, "knock cid");
        Assert.That(rig.Console.Messages, Is.EqualTo(new[] { SocialTexts.DiscordPlayersOnly }));
    }

    // ---- the limits ----

    [Test]
    public void FourKnocksAnHour_ToOneFriend_FromAllPlayersTogether()
    {
        Start(Discord);
        var senders = Enumerable.Range(0, 6).Select(i => Online("s" + i)).ToList();
        var cid = Online("cid");
        Link(cid);
        rig.Leave(cid);
        rig.Second();

        foreach (var sender in senders.Take(4)) rig.Say(sender, "knock cid");
        rig.Say(senders[4], "knock cid");

        Assert.That(Last(senders[4]), Is.EqualTo("cid has been knocked a lot already. Try again later."));
        Assert.That(rig.Events.Kinds.Count(k => k == "knock.sent"), Is.EqualTo(4));

        rig.Second(KnockLimiter.PerTargetSeconds);
        rig.Say(senders[5], "knock cid");
        Assert.That(Last(senders[5]), Is.Not.EqualTo("cid has been knocked a lot already. Try again later."));
    }

    [Test]
    public void TheLimiter_EvictsTheOldestPair_WhenFull_SoANewPairIsStillLimited()
    {
        var limiter = new KnockLimiter();
        for (var i = 0; i < KnockLimiter.MaxTracked; i++) limiter.Record("from" + i, "to" + i, 100 + i);
        Assert.That(limiter.TrackedPairs, Is.EqualTo(KnockLimiter.MaxTracked));

        limiter.Record("newcomer", "target", 100 + KnockLimiter.MaxTracked);

        Assert.That(limiter.TrackedPairs, Is.EqualTo(KnockLimiter.MaxTracked), "bounded");
        Assert.That(limiter.Check("newcomer", "target", 100 + KnockLimiter.MaxTracked + 1), Is.EqualTo(KnockVerdict.PairRecent),
            "the new pair is recorded, not skipped");
        Assert.That(limiter.Check("from0", "to0", 100 + KnockLimiter.MaxTracked + 1), Is.EqualTo(KnockVerdict.Ok),
            "the oldest pair was the one dropped");
        Assert.That(limiter.Check("from5", "to5", 100 + KnockLimiter.MaxTracked + 1), Is.EqualTo(KnockVerdict.PairRecent));
    }

    [Test]
    public void TheLimiter_AgesOutEveryWindow()
    {
        var limiter = new KnockLimiter();
        limiter.Record("a", "b", 0);
        Assert.That(limiter.Check("a", "b", KnockLimiter.PerPairSeconds - 1), Is.EqualTo(KnockVerdict.PairRecent));
        Assert.That(limiter.Check("a", "b", KnockLimiter.PerPairSeconds), Is.EqualTo(KnockVerdict.Ok));
        for (var i = 0; i < KnockLimiter.PerSenderCount; i++) limiter.Record("a", "t" + i, 10 + i);
        Assert.That(limiter.Check("a", "new", 100), Is.EqualTo(KnockVerdict.SenderMany));
        Assert.That(limiter.Check("a", "new", 10 + KnockLimiter.PerSenderSeconds + 10), Is.EqualTo(KnockVerdict.Ok));
    }

    // ---- hostile text ----

    [Test]
    public void AHostileKnockText_ReachesTheDiscordBody_WithOnlyTheLinkedMention()
    {
        Start(Discord);
        var ben = Online("ben");
        var cid = Online("cid");
        Link(cid);
        rig.Leave(cid);
        rig.Second();

        rig.Say(ben, "knock cid @everyone <@999999999999999999> <#123> \u0007 [x](http://y) @here");

        var e = rig.Events.Events.Single(x => x.Kind == "knock.sent");
        var message = WebhookMessage.From(e, "Test", Service.Mentions(e));
        using var doc = JsonDocument.Parse(WebhookFormat.Discord(message));
        var content = doc.RootElement.GetProperty("content").GetString()!;
        var allowed = doc.RootElement.GetProperty("allowed_mentions");

        Assert.That(allowed.GetProperty("parse").GetArrayLength(), Is.EqualTo(0), "no everyone, here, role or user by name");
        Assert.That(allowed.GetProperty("users").EnumerateArray().Select(u => u.GetString()), Is.EqualTo(new[] { Id }));
        Assert.That(content, Does.Not.Contain("<@999999999999999999>"), "forged user mention");
        Assert.That(content, Does.Not.Contain("<#123>"), "channel mention");
        Assert.That(content.Any(char.IsControl), Is.False, "a control character");
        Assert.That(content, Does.EndWith(" <@" + Id + ">"));
        Assert.That(content, Does.Not.Contain("[x](http"));
        Assert.That(e.Text, Does.Not.Contain("<"), "angle bracket");
        Assert.That(e.Text.Any(char.IsControl), Is.False, "control");
    }

    [Test]
    public void ABannedTarget_IsRefused_WithTheReplyForAnUnknownName()
    {
        Start();
        var saved = rig.Dir.Path;
        File.WriteAllText(Path.Combine(saved, "players.toml"), AccountFile.Serialize(
        [
            new Account("ben", "ben", Created: "2026-11-01"),
            new Account("cid", "cid", Created: "2026-11-01"),
            new Account("mallory", "mallory", Banned: true, BanReason: "spam", Created: "2026-11-01"),
        ]));
        rig.Server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        var registry = new AccountRegistry(rig.Server, saved, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        rig.Server.accounts = registry;
        var ben = Online("ben");

        rig.Say(ben, "knock mallory");
        var banned = Last(ben);
        rig.Say(ben, "knock nobody_here");
        var unknown = Last(ben);

        Assert.That(banned, Is.EqualTo(MailTexts.NoPlayer("mallory")));
        Assert.That(unknown, Is.EqualTo(MailTexts.NoPlayer("nobody_here")));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("knock.sent"));
    }
}
