using Multiplayer.Common;
using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class AwayWindowWiringTest
{
    private const string Collector = "UI/AwayCollector.cs";
    private const string Reader = "UI/ColonySnapshotReader.cs";
    private const string Window = "Windows/AwayWindow.cs";
    private const string Playing = "Networking/State/ClientPlayingState.cs";
    private const string Loading = "Networking/State/ClientLoadingState.cs";
    private const string Settings = "Settings/MpSettings.cs";
    private const string Store = "Util/MemoryStore.cs";
    private const string Ingame = "UI/IngameUI.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static ChatLineKind Of(string line) => ChatLineClassifier.Of(line, new[] { "ann" });

    [TestCase("[Back] Last visit 3 days ago", true)]
    [TestCase("[Note, ann, 2 days ago] hello", true)]
    [TestCase("[Mail, ben, 1 hour ago] hi", true)]
    [TestCase("[Plan] ben planned a raid", true)]
    [TestCase("[Board] a request", true)]
    [TestCase("[Note] ben: x", false)]
    [TestCase("[Mail] ben: x", false)]
    [TestCase("[Distress] ben needs help", false)]
    [TestCase("ann: hello", false)]
    public void TheCollectorKeeps_OnlyTheAwayLines(string line, bool kept) =>
        Assert.That(ChatLineClassifier.IsAwayLine(line, Of(line)), Is.EqualTo(kept));

    [Test]
    public void HandleChat_NotesTheCollector_NextToTheBanner()
    {
        var calls = ClientSource.Calls(ClientSource.Method(Playing, "ClientPlayingState", "HandleChat"));
        Assert.That(calls, Does.Contain("AwayCollector.Note"));
        Assert.That(calls, Does.Contain("Multiplayer.session.AddMsg"));
    }

    [Test]
    public void TheJoin_BeginsTheCollector_WhenItFinishes()
    {
        var body = Squash(ClientSource.Method(Loading, "ClientLoadingState", "HandleWorldData").ToString());
        Assert.That(body, Does.Contain("ViewRecallClient.Pending=true;AwayCollector.Begin();"));
    }

    [Test]
    public void TheCollector_UsesTheClassifier_AndOnlyWithinItsWindow()
    {
        var note = Squash(ClientSource.Method(Collector, "AwayCollector", "Note").ToString());
        Assert.That(note, Does.Contain("ChatLineClassifier.IsAwayLine("));
        Assert.That(note, Does.Contain("KindOf("));
        Assert.That(note, Does.Contain("AwayRules.CollectorSeconds"));
        Assert.That(note, Does.Contain("MaxLines"));
        var text = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(text, Does.Contain("constintMaxLines=40;"));
    }

    [Test]
    public void TheCollectorDrawer_OpensTheWindowOnlyWhenRulesAgree_AndIsInTheTopRow()
    {
        var tick = Squash(ClientSource.Method(Collector, "AwayCollector", "Tick").ToString());
        Assert.That(tick, Does.Contain("AwayRules.ReadyToOpen("));
        Assert.That(tick, Does.Contain("AwayRules.ShouldOpen("));
        Assert.That(tick, Does.Contain("Multiplayer.settings.showAwayWindow"));
        Assert.That(tick, Does.Contain("ViewRecallClient.Pending"));
        Assert.That(tick, Does.Contain("JoinDataWindow"));
        Assert.That(tick, Does.Contain("DisconnectedWindow"));
        Assert.That(tick, Does.Contain("Dialog_MessageBox"));
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Ingame))), Does.Contain("ViewRecallClient.Tick,AwayCollector.Tick,"));
    }

    [Test]
    public void TheSnapshots_AreWrittenAtLeavesAndEveryFiveMinutes_NeverPerFrame()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(text, Does.Contain("SnapshotSeconds=300f"));
        Assert.That(Squash(ClientSource.Method(Collector, "AwayCollector", "Tick").ToString()), Does.Contain("SnapshotSeconds"));
        Assert.That(text, Does.Contain("publicstaticvoidSaveSnapshots("));
        var capture = Squash(ClientSource.Method("UI/ViewRecallClient.cs", "ViewRecallClient", "Capture").ToString());
        Assert.That(capture, Does.Contain("AwayRecorder.SaveSnapshots()"));
    }

    [Test]
    public void TheMemoryStore_WritesThroughTheBound()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Store)));
        Assert.That(text, Does.Contain("AwayRules.WriteBounded("));
        Assert.That(text, Does.Not.Contain("ServerMemoryFile.Write("));
    }

    [Test]
    public void TheSnapshotReader_ReadsCachedListsInTheInterface()
    {
        var read = Squash(ClientSource.Method(Reader, "ColonySnapshotReader", "Read").ToString());
        Assert.That(read, Does.Contain("Multiplayer.InInterface"));
        Assert.That(read, Does.Contain("FreeHumanlikesOfFaction(faction)"));
        Assert.That(read, Does.Contain("HasCorpse"));
        Assert.That(read, Does.Contain("HeldMaps.IsHeld("));
        var text = File.ReadAllText(ClientSource.File(Reader));
        // FreeColonists reads the viewer's faction (Faction.OfPlayer), so another colony's map would count the wrong pawns.
        foreach (var banned in new[] { "WealthTotal", "RecountIfNeeded", "GameStartAbsTick", "FreeColonists", "OfPlayer" })
            Assert.That(text.Replace("GameStartAbsTickPeek", ""), Does.Not.Contain(banned), banned);
    }

    [Test]
    public void TheSetting_IsScribedWithDefaultTrue()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Settings)));
        Assert.That(text, Does.Contain("publicboolshowAwayWindow=true;"));
        Assert.That(text, Does.Contain("Scribe_Values.Look(refshowAwayWindow,\"showAwayWindow\",true);"));
    }

    [Test]
    public void TheData_IsBuiltWithTheRules_AndASecondSourceCanAddCards()
    {
        var build = ClientSource.Calls(ClientSource.Method(Collector, "AwayCollector", "BuildData"));
        Assert.That(build, Does.Contain("AwayRules.Compare"));
        Assert.That(build, Does.Contain("AwayRules.Own"));
        Assert.That(build, Does.Contain("ChoiceLetterBadge.OpenChoices"));
        var text = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(text, Does.Contain("publicstaticreadonlyList<Action<AwayData>>Sources"));
        Assert.That(text, Does.Contain("source(data);"));
    }

    [Test]
    public void TheWindow_ShowsTheBlocks_TheTickBox_AndTheHistoryButton()
    {
        var body = Squash(ClientSource.Method(Window, "AwayWindow", "DoWindowContents").ToString());
        Assert.That(body, Does.Contain("AwayTexts.NeverTick"));
        Assert.That(body, Does.Contain("Multiplayer.settings.showAwayWindow=!never;"));
        Assert.That(body, Does.Contain("AwayTexts.CloseButton"));
        Assert.That(body, Does.Contain("DefDatabase<MainButtonDef>.GetNamedSilentFail(\"History\")"));
        Assert.That(body, Does.Contain("history.Worker.InterfaceTryActivate()"));
        Assert.That(body, Does.Contain("AwayTexts.BlockServer"));
        Assert.That(body, Does.Contain("AwayTexts.BlockOwn"));
        Assert.That(body, Does.Contain("AwayTexts.BlockOthers"));
    }

    [TestCase("Windows/PresenceWindow.cs", "PresenceWindow")]
    [TestCase("Factions/FactionsWindow.cs", "FactionsWindow")]
    public void TheShowAgainButton_IsOnTheWhoIsOnAndFactionsWindows(string file, string type)
    {
        var body = Squash(ClientSource.Method(file, type, "DoWindowContents").ToString());
        Assert.That(body, Does.Contain("AwayTexts.ShowAgainButton"));
        Assert.That(body, Does.Contain("AwayCollector.OpenAgain()"));
    }

    [TestCase(Collector)]
    [TestCase(Reader)]
    [TestCase(Window)]
    public void TheNewFiles_AreInterfaceOnly(string file) => InterfaceOnly.AssertClean(file);

    [Test]
    public void OwnHasNews_ForChoicesHoldColonistsAndHistory()
    {
        ColonySnapshot S(int colonists = 5, bool held = false, int history = 3) => new(1, "A", colonists, 0, 10, held, history);
        Assert.That(AwayRules.OwnHasNews(S(), S(), 0), Is.False);
        Assert.That(AwayRules.OwnHasNews(S(), S(), 2), Is.True);
        Assert.That(AwayRules.OwnHasNews(S(held: true), S(), 0), Is.True);
        Assert.That(AwayRules.OwnHasNews(S(colonists: 4), S(), 0), Is.True);
        Assert.That(AwayRules.OwnHasNews(S(history: 5), S(), 0), Is.True);
        Assert.That(AwayRules.OwnHasNews(S(), null, 0), Is.False);
    }

    [Test]
    public void TheSnapshotsAreSaved_EvenWithoutAView_AndInTheirOwnTry()
    {
        var capture = Squash(ClientSource.Method("UI/ViewRecallClient.cs", "ViewRecallClient", "Capture").ToString());
        var save = capture.IndexOf("AwayRecorder.SaveSnapshots()", StringComparison.Ordinal);
        Assert.That(save, Is.GreaterThan(-1));
        Assert.That(save, Is.LessThan(capture.IndexOf("varview=", StringComparison.Ordinal)));
        var recorder = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(recorder, Does.Contain("publicstaticvoidSaveSnapshots(){try{"));
    }

    [Test]
    public void TheTick_GuardsItsWork_AndTreatsAnyDialogAsBusy()
    {
        var tick = Squash(ClientSource.Method(Collector, "AwayCollector", "Tick").ToString());
        Assert.That(tick, Does.Contain("try{"));
        Assert.That(tick, Does.Contain("catch(Exceptione)"));
        Assert.That(tick, Does.Contain("Multiplayer.session.desynced"));
        Assert.That(tick, Does.Contain("WindowLayer.Dialog"));
    }

    [Test]
    public void TheWindow_MeasuresEachLineOnce()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Window)));
        Assert.That(text, Does.Contain("lineHeights"));
        Assert.That(text, Does.Contain("measuredWidth"));
        Assert.That(Squash(ClientSource.Method(Window, "AwayWindow", "LineHeight").ToString()), Does.Contain("lineHeights.TryGetValue("));
    }
}
