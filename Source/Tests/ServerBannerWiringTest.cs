namespace Tests;

[TestFixture]
public class ServerBannerWiringTest
{
    private const string Banner = "UI/ServerBanner.cs";
    private const string Playing = "Networking/State/ClientPlayingState.cs";
    private const string Session = "Session/MultiplayerSession.cs";
    private const string Chat = "Windows/ChatWindow.cs";
    private const string Ingame = "UI/IngameUI.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void HandleChat_NotesTheBanner_AndStillAddsTheMessage()
    {
        var calls = ClientSource.Calls(ClientSource.Method(Playing, "ClientPlayingState", "HandleChat"));
        Assert.That(calls, Does.Contain("ServerBanner.Note"));
        Assert.That(calls, Does.Contain("VisitLinkPanel.NoteServerChat"));
        Assert.That(calls, Does.Contain("Multiplayer.session.AddMsg"));
    }

    [Test]
    public void TheBannerDrawer_IsInTheTopRightList_AndTheChatButtonShowsUnreadServerLines()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Ingame)));
        Assert.That(text, Does.Contain("DoChatAndTicksBehind,ServerBanner.Draw,"));
        Assert.That(text, Does.Contain("session.unreadServer>0?\"!\":\"\""));
    }

    [Test]
    public void TheSession_ClassifiesEachTextLine_AndCountsUnreadServerLines()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Session)));
        Assert.That(text, Does.Contain("publicintunreadServer;"));
        Assert.That(text, Does.Contain("HashSet<string>knownNames"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Session, "MultiplayerSession", "KindOf")),
            Does.Contain("ChatLineClassifier.Of"));
        Assert.That(text, Does.Contain("hasUnread=true;"));
    }

    [Test]
    public void TheSession_ClearsTheBanner_OnStopAndOnDisconnect()
    {
        Assert.That(ClientSource.Calls(ClientSource.Method(Session, "MultiplayerSession", "Stop")),
            Does.Contain("ServerBanner.Clear"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Session, "MultiplayerSession", "Disconnected")),
            Does.Contain("ServerBanner.Clear"));
    }

    [Test]
    public void TheChat_HasTwoTabs_AndFiltersItsList()
    {
        var draw = ClientSource.Method(Chat, "ChatWindow", "DrawChat");
        var calls = ClientSource.Calls(draw);
        Assert.That(calls, Does.Contain("TabDrawer.DrawTabs"));
        Assert.That(calls, Does.Contain("ShowsOnTab"));
        var body = Squash(draw.ToString());
        Assert.That(body, Does.Contain("NoticeTexts.TabChat"));
        Assert.That(body, Does.Contain("NoticeTexts.ServerTab("));
        Assert.That(Squash(ClientSource.Method(Chat, "ChatWindow", "ShowsOnTab").ToString()),
            Does.Contain("msg.Kind==ChatLineKind.Player)!=serverTab"));
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Chat))), Does.Contain("publicstaticvoidOpenOnServerTab()"));
    }

    [Test]
    public void TheBanner_ReadsTheClock_AndOpensTheServerTab()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Banner)));
        Assert.That(text, Does.Contain("Time.realtimeSinceStartup"));
        Assert.That(text, Does.Contain("ChatWindow.OpenOnServerTab()"));
        Assert.That(text, Does.Contain("NoticeBanner"));
        Assert.That(text, Does.Not.Contain("Translate("));
    }

    [Test]
    public void TheBanner_IsInterfaceOnly() => InterfaceOnly.AssertClean(Banner);

    [Test]
    public void TheServerLines_HaveTheirOwnCap_SoTheyNeverEvictPlayerChat()
    {
        var add = Squash(ClientSource.Methods(Session, "MultiplayerSession")
            .Single(m => m.Identifier.Text == "AddMsg" && m.ParameterList.Parameters[0].Type!.ToString() == "ChatMsg").ToString());
        Assert.That(add, Does.Contain("serverLines++"));
        Assert.That(add, Does.Contain("RemoveOldest("));
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Session))), Does.Contain("privatevoidRemoveOldest("));
    }

    [Test]
    public void TheServerTab_HasNoChatInput()
    {
        var draw = Squash(ClientSource.Method(Chat, "ChatWindow", "DrawChat").ToString());
        Assert.That(draw, Does.Contain("if(!serverTab){GUI.SetNextControlName(\"chat_input\");"));
        var send = Squash(ClientSource.Method(Chat, "ChatWindow", "SendMsg").ToString());
        Assert.That(send, Does.Contain("if(serverTab)return;"));
        Assert.That(Squash(ClientSource.Method(Chat, "ChatWindow", "DoWindowContents").ToString()),
            Does.Contain("if(!serverTab&&Event.current.type==EventType.KeyDown)"));
    }

    [Test]
    public void TheChatInputIsNotFocused_OnTheServerTab()
    {
        var draw = Squash(ClientSource.Method(Chat, "ChatWindow", "DrawChat").ToString());
        Assert.That(draw, Does.Contain("if(!serverTab){GUI.FocusControl(\"chat_input\");"));
        Assert.That(draw, Does.Contain("hasBeenFocused=true;"));
    }
}
