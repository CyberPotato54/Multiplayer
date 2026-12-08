using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The colony difficulty window and the Options page redirect (interface). The window draws a working copy and sends one command
/// on Apply; nothing it draws writes a live object. Read as syntax: the game types are not available to the tests.
/// </summary>
[TestFixture]
public class ColonyDifficultyUiTest
{
    private const string Window = "Factions/ColonyDifficultyWindow.cs";
    private const string Patches = "Factions/ColonyDifficultyPatches.cs";
    private const string Facts = "Factions/ColonyDifficultyFacts.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Text(string file) => File.ReadAllText(ClientSource.File(file));

    [Test]
    public void TheWindowIsInterfaceOnly() => InterfaceOnly.AssertClean(Window);

    [Test]
    public void TheWindowNeverWritesTheLiveStorytellerOrItsMembers()
    {
        var text = Text(Window);
        text.Should().NotContain("Find.Storyteller").And.NotContain("Current.Game.storyteller").And.NotContain("Faction.OfPlayer");
        var root = ClientSource.Root(Window);
        // No assignment whose target names a storyteller, a difficulty or a def member of another object.
        foreach (var a in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            var left = Squash(a.Left.ToString());
            left.Should().NotMatchRegex(@"(^|\.)(storyteller|difficulty|difficultyDef|def)$", a.ToString());
        }
    }

    [Test]
    public void TheWindowDrawsThePickerOnTheDraftWithDontSyncRestoredInAFinally()
    {
        var method = ClientSource.Method(Window, "ColonyDifficultyWindow", "DoWindowContents");
        var tries = method.DescendantNodes().OfType<TryStatementSyntax>().ToList();
        tries.Should().HaveCount(1);
        var t = tries[0];
        Squash(t.Block.ToString()).Should().Contain("StorytellerUI.DrawStorytellerSelectionInterface(")
            .And.Contain("refdraftDef,refdraftDifficultyDef,refdraftValues");
        t.Finally.Should().NotBeNull();
        Squash(t.Finally!.ToString()).Should().Contain("Multiplayer.dontSync=");

        // The flag is raised before the try, and the previous value is what the finally restores.
        var body = Squash(method.Body!.ToString());
        body.IndexOf("Multiplayer.dontSync=true;", StringComparison.Ordinal).Should().BeGreaterThan(-1)
            .And.BeLessThan(body.IndexOf("try{", StringComparison.Ordinal));
        Squash(t.Finally.ToString()).Should().Contain("Multiplayer.dontSync=dontSyncBefore");
    }

    [Test]
    public void ThePickerIsResetInPreOpenAsTheVanillaPageDoes()
    {
        var method = ClientSource.Method(Window, "ColonyDifficultyWindow", "PreOpen");
        ClientSource.Calls(method).Should().Contain("StorytellerUI.ResetStorytellerSelectionInterface");
    }

    [Test]
    public void ApplySendsTheSyncedMethodWithFourArgumentsAndNoName()
    {
        var text = Squash(Text(Window));
        text.Should().Contain("ColonyDifficulty.Apply(target,draftDef,draftDifficultyDef,draftValues)");
        text.Should().Contain("ColonyDifficulty.AdminApply(target,draftDef,draftDifficultyDef,draftValues)");
        text.Should().NotContain("Multiplayer.username");
    }

    [Test]
    public void TheEnabledStateUsesTheSameRuleFromSyncedFacts()
    {
        ClientSource.Calls(ClientSource.Method(Window, "ColonyDifficultyWindow", "DoWindowContents")).Should()
            .Contain("ColonyDifficulty.ViewerVerdict");
        var verdict = Squash(ClientSource.Method(Facts, "ColonyDifficulty", "ViewerVerdict").ToString());
        verdict.Should().Contain("ColonyDifficultyRule.Check(").And.Contain("colonyDifficulty.Table.Get(")
            .And.Contain("Mode()").And.Contain("Multiplayer.AsyncWorldTime.worldTicks");
        Text(Facts).Should().NotContain("Rand.").And.NotContain("DateTime").And.NotContain("Faction.OfPlayer");
    }

    [Test]
    public void ASitterOfTheColonyGetsTheButtonGreyedWithTheSitterReason()
    {
        var verdict = Squash(ClientSource.Method(Facts, "ColonyDifficulty", "ViewerVerdict").ToString());
        verdict.Should().Contain("SitterGuard.LocalIsSitterOf(target)").And.Contain("ColonyDifficultyTexts.SitterRefused");
        // before the rule, so a sitter reads this reason and not the cooldown
        verdict.IndexOf("SitterGuard.LocalIsSitterOf", StringComparison.Ordinal)
            .Should().BeLessThan(verdict.IndexOf("ColonyDifficultyRule.Check(", StringComparison.Ordinal));
        ColonyDifficultyTexts.SitterRefused.Should().Be("A colony sitter cannot change the colony's storyteller or difficulty. The owner can when they are back.");
    }

    [Test]
    public void TheWorldWideDialsAreTakenBackOntoTheDraftAfterEveryDrawUnlessTheWorldDefaultIsEdited()
    {
        var text = Squash(ClientSource.Method(Window, "ColonyDifficultyWindow", "DoWindowContents").ToString());
        text.Should().Contain("ColonyDifficulty.PinWorldWideDials(draftValues,");
        text.Should().Contain("ColonyDifficultyTexts.WorldWideLine(");
    }

    [Test]
    public void AViewerWithoutAColonyGetsTheReasonAndNoPicker()
    {
        var text = Squash(Text(Window));
        text.Should().Contain("ColonyDifficultyTexts.NotAColony");
    }

    [Test]
    public void ThePrefixRedirectsTheOptionsPageOnlyInAMultifactionGame()
    {
        var type = ClientSource.Root(Patches).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "OptionsStorytellerPageRedirect");
        Squash(string.Concat(type.AttributeLists.Select(a => a.ToString()))).Should()
            .Contain("HarmonyPatch(typeof(Page_SelectStorytellerInGame),nameof(Page_SelectStorytellerInGame.DoWindowContents))");
        var prefix = ClientSource.Method(Patches, "OptionsStorytellerPageRedirect", "Prefix").Body!;
        var first = Squash(prefix.Statements[0].ToString());
        first.Should().Be("if(Multiplayer.Client==null||!(Multiplayer.GameCompis{multifaction:true}))returntrue;");
        var text = Squash(prefix.ToString());
        text.Should().Contain("ColonyDifficultyWindow.Open(Multiplayer.RealPlayerFaction").And.Contain("returnfalse;");
    }

    [Test]
    public void TheVanillaPagesCloseDoesNotRepeatTheRecipeResetInAMultifactionGame()
    {
        var type = ClientSource.Root(Patches).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "OptionsStorytellerPageClose");
        Squash(string.Concat(type.AttributeLists.Select(a => a.ToString()))).Should()
            .Contain("HarmonyPatch(typeof(Page_SelectStorytellerInGame),nameof(Page_SelectStorytellerInGame.PreClose))");
        var first = Squash(ClientSource.Method(Patches, "OptionsStorytellerPageClose", "Prefix").Body!.Statements[0].ToString());
        first.Should().Be("if(Multiplayer.Client==null||!(Multiplayer.GameCompis{multifaction:true}))returntrue;");
    }

    [Test]
    public void TheHostOnlyDialPathsAreOffInAMultifactionGame()
    {
        // The watch of the picker (sender side) stays in every game: a picker that is not the new window (a mod's) edits the live
        // storyteller, and only the watch reverts that edit and turns it into a command that every client then drops. The new
        // window draws with dontSync set, where Watch returns at once.
        var change = ClientSource.Method("Syncing/Game/SyncFields.cs", "SyncFields", "ChangeStoryteller").Body!;
        change.DescendantNodes().OfType<ReturnStatementSyntax>().Should().BeEmpty();
        change.DescendantNodes().OfType<IfStatementSyntax>().Should().BeEmpty();
        Squash(change.ToString()).Should().NotContain("multifaction");
        ClientSource.Calls(change).Should().Equal("SyncStorytellerDef.Watch", "SyncStorytellerDifficultyDef.Watch", "SyncStorytellerDifficulty.Watch");

        // The receiving side: a command that still arrives (a modified host) edits nothing in place.
        var fields = Squash(Text("Syncing/Game/SyncFields.cs"));
        foreach (var f in new[] { "Storyteller.def", "Storyteller.difficultyDef", "Storyteller.difficulty" })
        {
            var at = fields.IndexOf($"Sync.Field(typeof(Storyteller),nameof({f}))", StringComparison.Ordinal);
            at.Should().BeGreaterThan(-1, f);
            fields.Substring(at, 160).Should().Contain(".CancelIf(HostOnlyDialGuard.Refuses)", f);
        }

        var methods = Squash(Text("Syncing/Game/SyncMethods.cs"));
        var copy = methods.IndexOf("nameof(Difficulty.CopyFrom)", StringComparison.Ordinal);
        methods.Substring(copy, 140).Should().Contain(".CancelIf(HostOnlyDialGuard.Refuses)");
    }

    [Test]
    public void TheHostOnlyRefusalReadsOnlyTheSavedMultifactionFlag()
    {
        var m = Squash(ClientSource.Method(Facts, "HostOnlyDialGuard", "Refuses").ToString());
        m.Should().Contain("ColonyDifficulty.MultifactionOn()");
    }

    [Test]
    public void TheNewTextsAreFilledAndPlain()
    {
        ColonyDifficultyTexts.RedirectNote.Should().NotBeNullOrWhiteSpace().And.NotContain("—");
        ColonyDifficultyTexts.WorldWideLine(true).Should().Contain("classic mortars on");
        ColonyDifficultyTexts.WorldWideLine(false).Should().Contain("classic mortars off");
        ColonyDifficultyTexts.WorldWideLine(true).Should().NotContain("{");
    }

    [Test]
    public void TheResetMenuOfTheCustomSectionActsOnTheDraftAndSendsNothing()
    {
        // The vanilla "Reset..." menu runs its option in a later frame, where sync is on again: the synced CopyFrom
        // would be sent (and dropped) and the draft would not change. While the window draws, the options act on the
        // draft.
        var type = ClientSource.Root(Patches).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ResetDifficultyMenuPatch");
        Squash(string.Concat(type.AttributeLists.Select(a => a.ToString()))).Should()
            .Contain("HarmonyPatch(typeof(StorytellerUI),\"MakeResetDifficultyFloatMenu\")");

        var prefix = ClientSource.Method(Patches, "ResetDifficultyMenuPatch", "Prefix").Body!;
        Squash(prefix.Statements[0].ToString()).Should()
            .Be("if(!ColonyDifficultyWindow.IsDrawingDraft(difficultyValues))returntrue;");
        var text = Squash(prefix.ToString());
        text.Should().Contain("DefDatabase<DifficultyDef>.AllDefs").And.Contain("!d.isCustom")
            .And.Contain("window.ResetDraftTo(d)").And.Contain("Find.WindowStack.Add(newFloatMenu(list));")
            .And.EndWith("returnfalse;}");
        text.Should().NotContain("CopyFrom(");

        // The window: the draft is built with sync off, and "drawing" is set for the draw only, cleared in the finally.
        var window = Text(Window);
        Squash(ClientSource.Method(Window, "ColonyDifficultyWindow", "ResetDraftTo").ToString()).Should()
            .Contain("DraftSync.Run(()=>{draftValues.CopyFrom(def);return0;})");
        var draw = ClientSource.Method(Window, "ColonyDifficultyWindow", "DoWindowContents");
        var t = draw.DescendantNodes().OfType<TryStatementSyntax>().Single();
        Squash(t.Block.ToString()).Should().Contain("drawing=this;");
        Squash(t.Finally!.ToString()).Should().Contain("drawing=null;");
        window.Should().NotContain("MakeResetDifficultyFloatMenu");
    }

    [Test]
    public void TheListedFlagIsRaisedForTheDrawOnlyAndItsOnlySimulationReaderIsTheCommandCheck()
    {
        // The window writes StorytellerDef.listVisible for the length of one draw (so the picker lists the colony's own
        // hidden def) and puts it back in a finally. That is safe only while no simulation code runs in between: draws
        // and commands both run on the main thread, one after the other, never nested. A new reader of the flag in the
        // fork must be read with that in mind (see the comment at the write), so this test fails for it.
        var raised = Squash(File.ReadAllText(ClientSource.CommonFile("Multifaction/RaisedFlag.cs")));
        raised.Should().Contain("write(true);try{returnbody();}finally{write(before);}");

        var draw = Squash(ClientSource.Method(Window, "ColonyDifficultyWindow", "DoWindowContents").ToString());
        draw.Should().Contain("RaisedFlag.Run(()=>shown.listVisible,v=>shown.listVisible=v,()=>");
        draw.Split("shown.listVisible=v").Length.Should().Be(2, "one write of the flag, through RaisedFlag");

        var clientRoot = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File(Window)))!;
        var source = Directory.GetFiles(clientRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Select(f => (File: Path.GetFileName(f), Lines: File.ReadAllLines(f)))
            .SelectMany(f => f.Lines.Where(l => l.Contains("listVisible") && !l.TrimStart().StartsWith("//") &&
                                                !l.TrimStart().StartsWith("///")).Select(l => f.File))
            .ToList();
        source.Should().BeEquivalentTo(
            "ColonyDifficultyWindow.cs", "ColonyDifficultyWindow.cs", "ColonyDifficultyChecks.cs");
    }
}
