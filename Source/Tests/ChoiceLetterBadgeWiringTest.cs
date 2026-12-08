namespace Tests;

[TestFixture]
public class ChoiceLetterBadgeWiringTest
{
    private const string Badge = "Factions/ChoiceLetterBadge.cs";
    private const string Answers = "Factions/LetterAnswers.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheBadge_PatchesColonistBarOnGUI_AsAPostfix()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Badge)));
        Assert.That(text, Does.Contain("[HarmonyPatch(typeof(ColonistBar),nameof(ColonistBar.ColonistBarOnGUI))]"));
        Assert.That(ClientSource.Methods(Badge, "ChoiceLetterBadge").Count(m => m.Identifier.Text == "Postfix"), Is.EqualTo(1));
    }

    [Test]
    public void TheBadge_ListsTheStacksChoiceLetters_ByTheHeldTypes()
    {
        var open = ClientSource.Method(Badge, "ChoiceLetterBadge", "OpenChoices");
        Assert.That(ClientSource.Calls(open), Has.None.Contain("Archive"));

        var body = Squash(open.ToString());
        Assert.That(body, Does.Contain("Find.LetterStack.LettersListForReading"));
        Assert.That(body, Does.Contain("LetterAnswers.IsChoiceLetter(letter)"));
        Assert.That(body, Does.Contain("timed.CanShowInLetterStack"));
        Assert.That(body, Does.Contain("timed.disappearAtTick-LetterClock.Ticks(timed)"));
    }

    [Test]
    public void LetterAnswers_IsChoiceLetter_IsTheHeldTypeTest()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Answers)));
        Assert.That(text, Does.Contain("publicstaticboolIsChoiceLetter(Letterletter)=>IsHeldType(letter);"));
        Assert.That(text, Does.Contain("typeof(ChoiceLetter_RansomDemand)"));
        Assert.That(text, Does.Contain("typeof(ChoiceLetter_AcceptJoiner)"));
        Assert.That(text, Does.Contain("typeof(ChoiceLetter_GrowthMoment)"));
    }

    // The time left is read under the clock the letter labels use. A source test can pin where it is computed; it cannot run
    // the game's two clocks, so the agreement with the label in each view is a hand check (see the report).
    [Test]
    public void TheTimeLeft_IsComputedInThePostfixOfTheLetterStacksOwnDraw()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Badge)));
        Assert.That(text, Does.Contain("[HarmonyPatch(typeof(LetterStack),nameof(LetterStack.LettersOnGUI))]"));

        var capture = ClientSource.Method(Badge, "ChoiceLettersCapture", "Postfix");
        Assert.That(string.Join(",", ClientSource.Calls(capture)), Does.Contain("ChoiceLetterBadge.Capture"));

        var capturing = ClientSource.Method(Badge, "ChoiceLetterBadge", "Capture");
        Assert.That(string.Join(",", ClientSource.Calls(capturing)), Does.Contain("OpenChoices"));
    }

    [Test]
    public void TheColonistBarPostfix_DrawsTheCopy_AndDoesNotReadTheClockItself()
    {
        var postfix = ClientSource.Method(Badge, "ChoiceLetterBadge", "Postfix");
        var calls = string.Join(",", ClientSource.Calls(postfix));
        Assert.That(calls, Does.Contain("Captured"));
        Assert.That(calls, Does.Not.Contain("OpenChoices"));
        Assert.That(Squash(postfix.ToString()), Does.Not.Contain("TicksGame"));
    }

    // The badge reads the letter's own clock (LetterClock), never the clock in force; only the label postfix compares the two.
    [Test]
    public void TheBadgeClass_ReadsNoViewClock_OnlyTheLabelPostfixDoes()
    {
        var root = ClientSource.Root(Badge);
        var readers = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Where(m => m.ToString().Contains("TicksGame")).Select(m => m.Identifier.Text).ToList();
        Assert.That(readers, Is.EqualTo(new[] { "Postfix" }));
        Assert.That(Squash(ClientSource.Method(Badge, "LetterLabelOnOwnClock", "Postfix").ToString()),
            Does.Contain("Find.TickManager.TicksGame"));
    }

    [Test]
    public void TheLabelPostfix_PatchesTheTimedLettersLabel_ForHeldChoiceLettersOnly()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Badge)));
        Assert.That(text, Does.Contain("[HarmonyPatch(typeof(LetterWithTimeout),\"PostProcessedLabel\")]"));

        var postfix = ClientSource.Method(Badge, "LetterLabelOnOwnClock", "Postfix");
        var calls = string.Join(",", ClientSource.Calls(postfix));
        Assert.That(calls, Does.Contain("LetterAnswers.IsChoiceLetter"));
        Assert.That(calls, Does.Contain("LetterClock.Ticks"));
        Assert.That(calls, Does.Contain("LetterTimeoutLabel.Rewrite"));
        Assert.That(Squash(postfix.ToString()), Does.Contain("refstring__result"));
    }

    [Test]
    public void TheLabelPostfix_ChangesTheTextOnly_AndNeverWhenTheLetterLeavesTheStack()
    {
        InterfaceOnly.AssertClean(Badge);
        var postfix = Squash(ClientSource.Method(Badge, "LetterLabelOnOwnClock", "Postfix").ToString());
        Assert.That(postfix, Does.Not.Contain("disappearAtTick="));
        Assert.That(postfix, Does.Not.Contain("TimeoutPassed"));
        var text = Squash(File.ReadAllText(ClientSource.File(Badge)));
        Assert.That(text, Does.Not.Contain("nameof(LetterWithTimeout.TimeoutPassed)"));
        Assert.That(text, Does.Not.Contain("LastTickBeforeTimeout"));
    }

    private const string Clock = "Factions/LetterClock.cs";

    [Test]
    public void LetterClock_ReadsOnlySyncedClocks()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Clock)));
        Assert.That(text, Does.Contain("AsyncTime()"));
        Assert.That(text, Does.Contain("TryGetCachedQuestMap"));
        Assert.That(text, Does.Contain("worldTicks"));
        foreach (var banned in new[] { "Find.CurrentMap", "Find.Maps", "Rand.", "Faction.OfPlayer" })
            Assert.That(text, Does.Not.Contain(banned), banned);
        InterfaceOnly.AssertClean(Clock);
    }

    [Test]
    public void LetterClock_FallsBackToTheClockInForce_WithoutAsyncTime()
    {
        var ticks = Squash(ClientSource.Method(Clock, "LetterClock", "Ticks").ToString());
        Assert.That(ticks, Does.Contain("if(Multiplayer.Client==null||!Multiplayer.GameComp.asyncTime)returnFind.TickManager.TicksGame;"));
    }

    [Test]
    public void BothPostfixes_WorkOnRepaintOnly_SoTheRowsAreNotBuiltOnEveryGuiEvent()
    {
        foreach (var (type, method) in new[] { ("ChoiceLetterBadge", "Postfix"), ("ChoiceLettersCapture", "Postfix") })
            Assert.That(Squash(ClientSource.Method(Badge, type, method).ToString()),
                Does.Contain("Event.current.type!=EventType.Repaint"), type);
    }

    [Test]
    public void TheCopy_IsOnlyUsedInTheViewAndFrameItWasTakenIn()
    {
        var captured = Squash(ClientSource.Method(Badge, "ChoiceLetterBadge", "Captured").ToString());
        Assert.That(captured, Does.Contain("capturedInWorld==WorldRendererUtility.WorldSelected"));
        Assert.That(captured, Does.Contain("Time.frameCount-capturedFrame<=1"));
    }

    [Test]
    public void TheBadge_IsInterfaceOnly() => InterfaceOnly.AssertClean(Badge);

    [Test]
    public void TheBadge_SkipsTheSpectator_AndAHiddenBar()
    {
        var postfix = Squash(ClientSource.Method(Badge, "ChoiceLetterBadge", "Postfix").ToString());
        Assert.That(postfix, Does.Contain("Multiplayer.RealPlayerFaction==Multiplayer.game.worldComp.spectatorFaction"));
        Assert.That(postfix, Does.Contain("!bar.Visible"));
    }
}
