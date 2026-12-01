using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the invite line is used:
// a pasted line is decoded as hostile input, shown to the player, and joined only after the player presses Join.
[TestFixture]
public class InviteWiringTest
{
    private const string Browser = "Windows/ServerBrowser.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string CommonSourceText(params string[] parts)
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(new[] { dir.FullName, "Source", "Common" }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path);
        }

        Assert.Fail("Source/Common/" + string.Join("/", parts) + " not found");
        return "";
    }

    [Test]
    public void TheDirectTab_HasAPasteInviteButton_ThatDecodesTheClipboard()
    {
        var draw = Squash(ClientSource.Method(Browser, "ServerBrowser", "DrawDirect").ToString());
        Assert.That(draw, Does.Contain("Widgets.ButtonText(").And.Contain("InviteTexts.PasteButton))PasteInvite();"));

        var paste = Squash(ClientSource.Method(Browser, "ServerBrowser", "PasteInvite").ToString());
        Assert.That(paste, Does.Contain("InviteLine.TryDecode(GUIUtility.systemCopyBuffer,outvarinvite,outvarerror)"));
        // A refusal shows the problem text and returns before anything else happens.
        Assert.That(paste, Does.Contain("Messages.Message(InviteTexts.Problem(error)"));
        Assert.That(paste.IndexOf("return;", StringComparison.Ordinal),
            Is.LessThan(paste.IndexOf("Dialog_MessageBox", StringComparison.Ordinal)));
    }

    [Test]
    public void PasteInvite_NeverConnects_BeforeTheDialog()
    {
        var paste = ClientSource.Method(Browser, "ServerBrowser", "PasteInvite");
        var text = paste.ToString();
        Assert.That(text, Does.Not.Contain("TryConnectWithWindow").And.Not.Contain("UpdateNow")
            .And.Not.Contain("ConnectorRegistry").And.Not.Contain("DirectConnect").And.Not.Contain("settings.Write"));

        // The only use of JoinInvite is the Join button of the dialog that PasteInvite opens.
        var all = Squash(File.ReadAllText(ClientSource.File(Browser)));
        Assert.That(all.Split(new[] { "JoinInvite(" }, StringSplitOptions.None).Length - 1, Is.EqualTo(2));
        Assert.That(Squash(text), Does.Contain("newDialog_MessageBox(InviteTexts.Confirm(invite),InviteTexts.JoinButton,()=>JoinInvite(invite),"));
    }

    [Test]
    public void TheJoinStep_UpdatesOnlyThePlayersOwnItem_AndNeverSubscribes()
    {
        var join = ClientSource.Method(Browser, "ServerBrowser", "JoinInvite");
        var text = join.ToString();
        Assert.That(text, Does.Not.Contain("SteamUGC").And.Not.Contain("SubscribeItem").And.Not.Contain("DownloadItem")
            .And.Not.Contain("WorkshopId"));
        // The invite's item reaches only InviteJoinRules, which compares it with the player's own item.
        Assert.That(Squash(text), Does.Contain("InviteJoinRules.Decide(invite,MpVersion.Version,WorkshopInstall.IsWorkshop," +
                                               "(ulong)WorkshopInstall.ItemId.m_PublishedFileId,UpdateNow.SteamLacks.Contains(invite.Build))"));
        Assert.That(Squash(text), Does.Contain("UpdateNow.ActionFor(connector.GetConnectionString(),invite.Build)"));

        var rules = CommonSourceText("InviteJoinRules.cs");
        Assert.That(rules, Does.Not.Contain("SteamUGC").And.Not.Contain("Subscribe").And.Not.Contain("Download"));
        Assert.That(rules, Does.Contain("invite.WorkshopId == ownItemId"));
    }

    [Test]
    public void ChatWindow_HasACopyInviteButton_OnlyForAStandaloneServer()
    {
        var body = Squash(ClientSource.Method("Windows/ChatWindow.cs", "ChatWindow", "DoWindowContents").ToString());

        Assert.That(body, Does.Contain("varcopyRoom=Multiplayer.session.isStandaloneServer?30f:0f;"));
        Assert.That(body, Does.Contain("if(copyRoom>0f&&Widgets.ButtonText("));
        Assert.That(body, Does.Contain("InviteTexts.CopyButton))InviteCapture.Request();"));
    }

    [Test]
    public void TheChatHandler_PassesServerChatToTheCapture()
    {
        var body = Squash(ClientSource.Method("Networking/State/ClientPlayingState.cs", "ClientPlayingState", "HandleChat")
            .ToString());

        Assert.That(body, Does.Contain("VisitLinkPanel.NoteServerChat(packet.msg);InviteCapture.NoteServerChat(packet.msg);"));
    }

    [Test]
    public void TheCapture_CopiesOnlyAReplyThatStartsWithThePrefix_AndOnlyWhileWaiting()
    {
        var body = Squash(ClientSource.Method("Util/InviteCapture.cs", "InviteCapture", "NoteServerChat").ToString());

        var waiting = body.IndexOf("if(waitUntil==0f||Time.realtimeSinceStartup>waitUntil)return;", StringComparison.Ordinal);
        var prefix = body.IndexOf("if(msg==null||!msg.StartsWith(InviteTexts.ChatPrefix,System.StringComparison.Ordinal))return;",
            StringComparison.Ordinal);
        var decodes = body.IndexOf("if(!InviteLine.TryDecode(msg.Substring(InviteTexts.ChatPrefix.Length),outvardecoded,out_))return;",
            StringComparison.Ordinal);
        var copy = body.IndexOf("GUIUtility.systemCopyBuffer=", StringComparison.Ordinal);
        Assert.That(new[] { waiting, prefix, decodes, copy }, Is.Ordered.And.All.GreaterThanOrEqualTo(0));
        // One copy per request.
        Assert.That(body, Does.Contain("waitUntil=0f;"));
        Assert.That(body.Split(new[] { "systemCopyBuffer=" }, StringSplitOptions.None), Has.Length.EqualTo(2));
    }

    [Test]
    public void TheCapture_RequestsTheInviteCommand_AndNothingElse()
    {
        var request = Squash(ClientSource.Method("Util/InviteCapture.cs", "InviteCapture", "Request").ToString());
        Assert.That(request, Does.Contain("Multiplayer.Client.Send(ClientChatPacket.Create(\"/invite\"));"));

        var text = File.ReadAllText(ClientSource.File("Util/InviteCapture.cs"));
        Assert.That(text, Does.Not.Contain("SteamUGC").And.Not.Contain("UpdateNow").And.Not.Contain("TryConnect"));
        Assert.That(text, Does.Not.Contain("systemCopyBuffer").Or.Contain("GUIUtility.systemCopyBuffer = InviteLine.Encode(decoded)"));
    }

    [Test]
    public void TheCapture_CopiesTheCanonicalLine()
    {
        var body = Squash(ClientSource.Method("Util/InviteCapture.cs", "InviteCapture", "NoteServerChat").ToString());
        Assert.That(body, Does.Contain("GUIUtility.systemCopyBuffer=InviteLine.Encode(decoded);"));
        Assert.That(body, Does.Not.Contain(".Trim()"));
    }

    [Test]
    public void Cancel_PutsBackTheAddressFieldOfTheDirectTab()
    {
        var paste = Squash(ClientSource.Method(Browser, "ServerBrowser", "PasteInvite").ToString());
        Assert.That(paste, Does.Contain("varbefore=Multiplayer.settings.serverAddress;"));
        Assert.That(paste, Does.Contain("()=>Multiplayer.settings.serverAddress=before,cancelAction:()=>Multiplayer.settings.serverAddress=before"));
    }

    [Test]
    public void TheInviteCommand_SaysWhenTheBuildCannotBeEncoded_WithItsOwnText()
    {
        Assert.That(InviteTexts.BuildNotAllowed, Is.Not.EqualTo(InviteTexts.NoPublicAddress));
        var dir = TestContext.CurrentContext.TestDirectory;
        var text = CommonSourceText("ChatCommands", "BuiltIn", "InviteCommand.cs");
        Assert.That(text, Does.Contain("CommandReply.Fail(context, InviteTexts.BuildNotAllowed);"));
    }
}
