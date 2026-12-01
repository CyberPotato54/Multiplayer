namespace Tests;

[TestFixture]
public class MismatchCardWiringTest
{
    private const string Join = "Windows/JoinDataWindow.cs";
    private const string Settings = "Settings/MpSettings.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheGeneralTab_BuildsTheCardBeforeItsFirstCheckbox()
    {
        var body = Squash(ClientSource.Method(Join, "JoinDataWindow", "DrawGeneralTab").ToString());
        var steps = body.IndexOf("MismatchCard.Steps(", StringComparison.Ordinal);
        var checkbox = body.IndexOf("Widgets.CheckboxLabeled(", StringComparison.Ordinal);
        Assert.That(steps, Is.GreaterThan(-1));
        Assert.That(checkbox, Is.GreaterThan(steps));
    }

    [Test]
    public void TheFold_ReadsAndWritesTheSetting()
    {
        var body = Squash(ClientSource.Method(Join, "JoinDataWindow", "DrawGeneralTab").ToString());
        Assert.That(body, Does.Contain("MismatchTexts.DetailsTick"));
        Assert.That(body, Does.Contain("varshowDetails=Multiplayer.settings.showMismatchDetails;"));
        Assert.That(body, Does.Contain("Multiplayer.settings.showMismatchDetails=showDetails;"));
    }

    [Test]
    public void TheSetting_IsScribedWithDefaultFalse()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Settings)));
        Assert.That(text, Does.Contain("Scribe_Values.Look(refshowMismatchDetails,\"showMismatchDetails\");"));
        Assert.That(text, Does.Contain("publicboolshowMismatchDetails=false;"));
    }

    [Test]
    public void TheStepButtons_CallWhatTheBottomRowCalls()
    {
        var card = Squash(ClientSource.Method(Join, "JoinDataWindow", "DrawMismatchCard").ToString());
        Assert.That(card, Does.Contain("updateNow()"));
        Assert.That(card, Does.Contain("newGetModsWindow("));
        Assert.That(card, Does.Contain("newModSyncWindow(remote,connector)"));
        Assert.That(card, Does.Contain("newFixAndRestartWindow(remote,connector)"));
        Assert.That(card, Does.Contain("MpUI.ButtonTextWithTip("));
        Assert.That(card, Does.Contain("!step.Enabled"));
    }

    [Test]
    public void TheFacts_AreReadFromTheFieldsTheWindowHolds()
    {
        var facts = Squash(ClientSource.Method(Join, "JoinDataWindow", "MismatchFactsNow").ToString());
        foreach (var part in new[]
                 {
                     "remote.remoteMpVersion!=MpVersion.Version", "updateNow!=null", "get.subscribe",
                     "SteamManager.Initialized", "modListDiff!=ModListDiff.None", "remote.serverHoldsList",
                     "filesRoot.children.Any()", "configsRoot.children.Any()"
                 })
            Assert.That(facts, Does.Contain(part), part);
    }

    [Test]
    public void TheGetDecision_IsTheTabsDecision()
    {
        var body = Squash(ClientSource.Method(Join, "JoinDataWindow", "GetModsNow").ToString());
        Assert.That(body, Does.Contain("GetModsOffer.ForJoinWindow(remote.listVerified,"));
        Assert.That(body, Does.Contain("GetModsOffer.WithWorkshopId("));
    }

    [Test]
    public void TheBottomRow_KeepsItsButtons_AndAsksTheSharedRule()
    {
        var body = Squash(ClientSource.Method(Join, "JoinDataWindow", "DoWindowContents").ToString());
        Assert.That(body, Does.Contain("if(updateNow!=null&&Widgets.ButtonText(btnUpdate,WorkshopTexts.UpdateNowButton))updateNow();"));
        Assert.That(body, Does.Contain("varsyncReason=MismatchCard.SyncDisabledReason(remote.serverHoldsList);"));
        Assert.That(body, Does.Contain("MpUI.ButtonTextWithTip(btnSync,\"Syncwithserver\",syncReason??MismatchTexts.SyncOnTip,syncReason!=null)"));
        Assert.That(body, Does.Contain("newModSyncWindow(remote,connector)"));
        Assert.That(body, Does.Contain("MpUI.ButtonTextWithTip(btnFix,\"MpFixAndRestart\".Translate(),\"MpRestartNeeded\".Translate())"));
    }

    [Test]
    public void TheModListTab_AsksTheSharedRule()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Join)));
        Assert.That(text, Does.Contain("MismatchCard.GetDisabledReason(SteamManager.Initialized,n)"));
        Assert.That(text, Does.Contain("MismatchCard.GetDisabledReason(SteamManager.Initialized,plannedMissingWithId)"));
        Assert.That(text, Does.Not.Contain("GetModsOffer.DisabledReason("));
        Assert.That(text, Does.Contain("MismatchCard.SubscribeEnabled("));
    }

    [Test]
    public void TheWindow_IsTallerForTheCard() =>
        Assert.That(Squash(File.ReadAllText(ClientSource.File(Join))), Does.Contain("InitialSize=>new(660f,690f);"));

    [Test]
    public void TheGetDecision_IsMadeOncePerFrame()
    {
        var general = Squash(ClientSource.Method(Join, "JoinDataWindow", "DrawGeneralTab").ToString());
        Assert.That(System.Text.RegularExpressions.Regex.Matches(general, "GetModsNow[(]").Count, Is.EqualTo(1));
        Assert.That(Squash(ClientSource.Method(Join, "JoinDataWindow", "DrawMismatchCard").ToString()), Does.Not.Contain("GetModsNow("));
        Assert.That(Squash(ClientSource.Method(Join, "JoinDataWindow", "MismatchFactsNow").ToString()), Does.Not.Contain("GetModsNow("));
    }
}
