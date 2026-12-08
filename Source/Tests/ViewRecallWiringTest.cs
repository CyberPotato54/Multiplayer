namespace Tests;

[TestFixture]
public class ViewRecallWiringTest
{
    private const string Client = "UI/ViewRecallClient.cs";
    private const string Rejoin = "Session/Rejoiner.cs";
    private const string Session = "Session/MultiplayerSession.cs";
    private const string Loading = "Networking/State/ClientLoadingState.cs";
    private const string Ingame = "UI/IngameUI.cs";
    private const string Store = "Util/MemoryStore.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static int Index(string text, string part) => text.IndexOf(part, StringComparison.Ordinal);

    [Test]
    public void DoRejoin_CapturesTheViewBeforeItReturnsToTheEntry()
    {
        var body = Squash(ClientSource.Method(Rejoin, "Rejoiner", "DoRejoin").ToString());
        Assert.That(Index(body, "ViewRecallClient.Capture()"), Is.GreaterThan(-1));
        Assert.That(Index(body, "ViewRecallClient.Capture()"), Is.LessThan(Index(body, "ReturnToEntry(")));
    }

    [Test]
    public void Disconnected_CapturesBeforeItClearsTheWindows_AndNotesTheDrop()
    {
        var body = Squash(ClientSource.Method(Session, "MultiplayerSession", "Disconnected").ToString());
        Assert.That(Index(body, "ViewRecallClient.Capture()"), Is.GreaterThan(-1));
        Assert.That(Index(body, "ViewRecallClient.Capture()"), Is.LessThan(Index(body, "MpUI.ClearWindowStack()")));
        Assert.That(body, Does.Contain("ViewRecallClient.NoteDropped()"));
    }

    [Test]
    public void Stop_CapturesTheView() =>
        Assert.That(ClientSource.Calls(ClientSource.Method(Session, "MultiplayerSession", "Stop")),
            Does.Contain("ViewRecallClient.Capture"));

    [Test]
    public void TheJoin_SetsPendingWhenItFinishes()
    {
        var body = Squash(ClientSource.Method(Loading, "ClientLoadingState", "HandleWorldData").ToString());
        Assert.That(body, Does.Contain("ViewRecallClient.Pending=true;"));
        Assert.That(Index(body, "ViewRecallClient.Pending=true;"), Is.GreaterThan(Index(body, "onFinish:")));
        Assert.That(Index(body, "ViewRecallClient.Pending=true;"), Is.LessThan(Index(body, "Loader.ReloadGame(")));
    }

    [Test]
    public void Restore_GoesThroughTheGamesOwnPaths_OnlyInTheInterface()
    {
        // The recall-direct control of the rig is the only place that names the map field, inside its own #if.
        var raw = File.ReadAllText(ClientSource.File(Client));
        var plain = System.Text.RegularExpressions.Regex.Replace(raw, @"#if HARNESS_CONTROL_RECALL_DIRECT.*?#endif", "",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        var text = Squash(plain);
        Assert.That(text, Does.Not.Contain("currentMapIndex"));
        Assert.That(Squash(raw), Does.Contain("#ifHARNESS_CONTROL_RECALL_DIRECT"));

        var restore = ClientSource.Method(Client, "ViewRecallClient", "Restore");
        var calls = ClientSource.Calls(restore);
        Assert.That(calls, Does.Contain("ViewRecall.Decide"));
        Assert.That(calls, Does.Contain("Find.CameraDriver.SetRootPosAndSize"));
        Assert.That(calls, Does.Contain("Find.Selector.Select"));
        Assert.That(calls, Does.Contain("Messages.Message"));
        Assert.That(Squash(restore.ToString()), Does.Contain("Current.Game.CurrentMap=map;"));

        var tick = Squash(ClientSource.Method(Client, "ViewRecallClient", "Tick").ToString());
        Assert.That(tick, Does.Contain("Multiplayer.InInterface"));
        Assert.That(tick, Does.Contain("TickPatch.Simulating"));
        Assert.That(tick, Does.Contain("DisconnectedWindow"));
    }

    [Test]
    public void Restore_ClearsPendingFirst_SoAThrowCannotLoop()
    {
        var restore = Squash(ClientSource.Method(Client, "ViewRecallClient", "Restore").ToString());
        Assert.That(Index(restore, "Pending=false;"), Is.GreaterThan(-1));
        Assert.That(Index(restore, "Pending=false;"), Is.LessThan(Index(restore, "ViewRecall.Decide(")));
    }

    [Test]
    public void Restore_NeverTouchesTheSpeed()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Not.Contain("SendTimeVote"));
        Assert.That(text, Does.Not.Contain("DesiredTimeSpeed="));
        Assert.That(text, Does.Not.Contain("TimeVote"));
    }

    [Test]
    public void TheSampler_IsInTheTopRowList() =>
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Ingame))), Does.Contain("ServerBanner.Draw,ViewRecallClient.Tick,"));

    [Test]
    public void TheView_IsNotSampledWhileARestoreIsPending()
    {
        var sample = Squash(ClientSource.Method(Client, "ViewRecallClient", "ReadView").ToString());
        Assert.That(sample, Does.Contain("WorldRendererUtility.WorldSelected"));
        Assert.That(sample, Does.Contain("Find.Selector.SingleSelectedThing"));
        var capture = Squash(ClientSource.Method(Client, "ViewRecallClient", "Capture").ToString());
        Assert.That(capture, Does.Contain("if(Pending)"));
    }

    [Test]
    public void TheMemoryStore_CanUpdateOneField() =>
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Store))), Does.Contain("publicstaticvoidUpdate("));

    [Test]
    public void TheClient_IsInterfaceOnly() => InterfaceOnly.AssertClean(Client);

    [Test]
    public void TheWorldView_IsNeverRestored_AndNeverSampled()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Not.Contain("TryShowWorld"));
        Assert.That(text, Does.Not.Contain("BackOnWorld"));
        Assert.That(Squash(ClientSource.Method(Client, "ViewRecallClient", "ReadView").ToString()),
            Does.Contain("if(WorldRendererUtility.WorldSelected)returnnull;"));
        Assert.That(Squash(ClientSource.Method(Client, "ViewRecallClient", "Restore").ToString()),
            Does.Contain("ViewAction.Map"));
    }

    [Test]
    public void TheSampledView_BelongsToOneKey_AndNeverCrossesServers()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Contain("staticstring?sampledKey;"));
        Assert.That(Squash(ClientSource.Method(Client, "ViewRecallClient", "Capture").ToString()),
            Does.Contain("sampledKey==key"));
        Assert.That(Squash(ClientSource.Method(Client, "ViewRecallClient", "Sample").ToString()),
            Does.Contain("sampledKey!=key"));
    }

    [Test]
    public void ASecondCapture_OfTheSameSession_IsSkipped()
    {
        var capture = Squash(ClientSource.Method(Client, "ViewRecallClient", "Capture").ToString());
        Assert.That(capture, Does.Contain("ReferenceEquals(capturedSession,Multiplayer.session)"));
        Assert.That(capture, Does.Contain("capturedSession=Multiplayer.session;"));
    }

    [Test]
    public void SettingOrClearingPending_ResetsTheEscapeState()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Contain("set{pending=value;pendingSince=0f;escapePressed=false;if(value){capturedSession=null;retryGate.Cancel();retryDue=false;retryMemory=null;}}"));
    }

    [Test]
    public void TheReconnectSeconds_AreOnlyForAReconnect()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Contain("publicstaticvoidNoteReconnect()"));
        Assert.That(text, Does.Contain("varseconds=dropped>=0f&&reconnecting&&"));
        Assert.That(Squash(ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState",
            "ReconnectFromGame").ToString()), Does.Contain("ViewRecallClient.NoteReconnect();"));
    }

    [Test]
    public void APendingRestore_TimesOutWhenNoMapComes()
    {
        var tick = Squash(ClientSource.Method(Client, "ViewRecallClient", "Tick").ToString());
        Assert.That(tick, Does.Contain("PendingTimeoutSeconds"));
    }

    [Test]
    public void ADropOrAFailedAttempt_ClearsTheReconnectState_AndAStaleOneIsIgnored()
    {
        var note = Squash(ClientSource.Method(Client, "ViewRecallClient", "NoteDropped").ToString());
        Assert.That(note, Does.Contain("droppedAt=Time.realtimeSinceStartup;"));
        Assert.That(note, Does.Contain("reconnectingNow=false;"));
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Contain("constfloatReconnectWindowSeconds=1800f;"));
        Assert.That(text, Does.Contain("reconnecting&&Time.realtimeSinceStartup-dropped<=ReconnectWindowSeconds"));
    }

    [Test]
    public void TheChatTab_FocusesTheInputAgain_WhenYouSwitchBackToIt()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Windows/ChatWindow.cs")));
        Assert.That(text, Does.Contain("new(NoticeTexts.TabChat,()=>{serverTab=false;hasBeenFocused=false;},!serverTab)"));
    }
}
