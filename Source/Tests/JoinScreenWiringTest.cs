namespace Tests;

[TestFixture]
public class JoinScreenWiringTest
{
    private const string Connecting = "Windows/ConnectingWindow.cs";
    private const string Timer = "Util/JoinTimer.cs";
    private const string Store = "Util/MemoryStore.cs";
    private const string Loading = "Networking/State/ClientLoadingState.cs";
    private const string Ingame = "UI/IngameUI.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheConnectingWindow_UsesTheJoinWords_NotTheUpstreamKeys()
    {
        var text = File.ReadAllText(ClientSource.File(Connecting));
        Assert.That(text, Does.Not.Contain("MpWaitingForGameData"));
        Assert.That(text, Does.Not.Contain("MpDownloading"));

        var calls = ClientSource.Calls(ClientSource.Method(Connecting, "BaseConnectingWindow", "DoWindowContents"));
        Assert.That(calls, Does.Contain("JoinProgress.WaitingText"));
        Assert.That(calls, Does.Contain("JoinProgress.DownloadText"));
    }

    [Test]
    public void TheConnectingWindow_ShowsTheLastJoinLine() =>
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Connecting))), Does.Contain("JoinTimer.LastJoinLine()"));

    [Test]
    public void TheCatchUpModal_UsesTheJoinText_OnlyForTheJoin()
    {
        var prefix = ClientSource.Method(Ingame, "IngameUIPatch", "Prefix");
        Assert.That(ClientSource.Calls(prefix), Does.Contain("JoinProgress.CatchUpText"));
        var body = Squash(prefix.ToString());
        Assert.That(body, Does.Contain("JoinTimer.CatchingUp"));
        Assert.That(body, Does.Contain("TickPatch.simulating.simTextKey.Translate()"));
    }

    [Test]
    public void TheWorldDataHandlers_StartAndFinishTheTimer()
    {
        Assert.That(ClientSource.Calls(ClientSource.Method(Loading, "ClientLoadingState", "HandleWorldDataStart")),
            Does.Contain("JoinTimer.Start"));
        var data = ClientSource.Method(Loading, "ClientLoadingState", "HandleWorldData");
        var calls = ClientSource.Calls(data);
        Assert.That(calls, Does.Contain("JoinTimer.Finished"));
        Assert.That(calls, Does.Contain("JoinTimer.BeginCatchUp"));
    }

    [Test]
    public void TheMemoryStore_ReadsAndWritesTheModelFile()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Store)));
        Assert.That(text, Does.Contain("ServerMemoryFile.Parse("));
        Assert.That(text, Does.Contain("AwayRules.WriteBounded("));
        Assert.That(text, Does.Contain("ServerMemoryKey.Of("));
        Assert.That(text, Does.Contain("Multiplayer.CacheDir"));
        Assert.That(text, Does.Contain("ServerMemoryFile.MaxBytes"));
        Assert.That(text, Does.Contain("Log.ErrorOnce"));
    }

    [TestCase(Connecting)]
    [TestCase(Timer)]
    [TestCase(Store)]
    public void TheNewClientFiles_AreInterfaceOnly(string file) => InterfaceOnly.AssertClean(file);

    [Test]
    public void TheLastJoinLine_IsReadForTheCurrentKey_NotOnlyAtTheDownloadStart()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Timer)));
        Assert.That(text, Does.Not.Contain("previousSeconds"));
        var line = Squash(ClientSource.Method(Timer, "JoinTimer", "LastJoinLine").ToString());
        Assert.That(line, Does.Contain("MemoryStore.CurrentKey()"));
        Assert.That(line, Does.Contain("key!=lastJoinKey"));
        Assert.That(Squash(ClientSource.Method(Timer, "JoinTimer", "Start").ToString()), Does.Not.Contain("MemoryStore.Load"));
    }

    [Test]
    public void TheIngameUi_UsesEachNamespaceOnce()
    {
        var text = File.ReadAllText(ClientSource.File(Ingame));
        Assert.That(System.Text.RegularExpressions.Regex.Matches(text, "using Multiplayer.Common.Presence;").Count, Is.EqualTo(1));
    }

    [Test]
    public void TheLastJoinKey_IsCachedPerSession()
    {
        var line = Squash(ClientSource.Method(Timer, "JoinTimer", "LastJoinLine").ToString());
        Assert.That(line, Does.Contain("ReferenceEquals(keySession,Multiplayer.session)"));
        Assert.That(line, Does.Contain("keySession=Multiplayer.session;"));
    }
}
