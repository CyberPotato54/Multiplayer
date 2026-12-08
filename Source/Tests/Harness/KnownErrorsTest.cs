using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class KnownErrorsTest
{
    [Test]
    public void Parse_ReadsScopeWhyAndPattern()
    {
        var list = KnownErrors.Parse("batch | why | ^abc");

        list.Entries.Should().HaveCount(1);
        var entry = list.Entries[0];
        entry.Scope.Should().Be(ErrorScope.Batch);
        entry.Why.Should().Be("why");
        entry.Pattern.ToString().Should().Be("^abc");
        entry.Line.Should().Be(1);
    }

    [TestCase("any | x | ^Exception during", "Exception during ticking")]
    [TestCase("batch | x | cmd exception", "Map cmd exception")]
    [TestCase("server | x | .*", "Exception during ticking")]
    [TestCase("windowed | x | Tickable", "!!! Tickable of")]
    public void Parse_RejectsAPatternThatMatchesASimulationText(string line, string text)
    {
        var act = () => KnownErrors.Parse(line);

        var ex = act.Should().Throw<KnownErrorsException>().Which;
        ex.Line.Should().Be(1);
        ex.Reason.Should().Be($"the pattern matches the simulation text '{text}'");
    }

    [TestCase("batch | why", "expected '<scope> | <why> | <regex>'")]
    [TestCase("gpu | why | x", "unknown scope 'gpu'")]
    [TestCase("batch |  | x", "empty why")]
    [TestCase("batch | why | (", "bad regex: ")]
    public void Parse_RejectsBadLines(string line, string reasonStart)
    {
        var act = () => KnownErrors.Parse("# one\n\n# two\n" + line);

        var ex = act.Should().Throw<KnownErrorsException>().Which;
        ex.Line.Should().Be(4);
        ex.Reason.Should().StartWith(reasonStart);
    }

    [Test]
    public void Match_UsesTheScope()
    {
        var list = KnownErrors.Parse("batch | b | ^onlybatch\nany | a | ^anyscope\nserver | s | ^onlyserver\nwindowed | w | ^onlywin");

        list.Match("onlybatch x", ErrorScope.Batch).Should().NotBeNull();
        list.Match("onlybatch x", ErrorScope.Windowed).Should().BeNull();
        list.Match("onlybatch x", ErrorScope.Server).Should().BeNull();
        list.Match("anyscope x", ErrorScope.Batch).Should().NotBeNull();
        list.Match("anyscope x", ErrorScope.Windowed).Should().NotBeNull();
        list.Match("anyscope x", ErrorScope.Server).Should().BeNull();
        list.Match("onlyserver x", ErrorScope.Server).Should().NotBeNull();
        list.Match("onlyserver x", ErrorScope.Batch).Should().BeNull();
        list.Match("onlywin x", ErrorScope.Windowed).Should().NotBeNull();
        list.Match("onlywin x", ErrorScope.Batch).Should().BeNull();
    }

    [Test]
    public void Match_NeverMatchesASimulationText()
    {
        var list = KnownErrors.Parse("any | x | ^HarnessA 420");
        const string text = "HarnessA 420 Map cmd exception (Sync): boom";

        list.Match(text, ErrorScope.Batch).Should().BeNull();
        KnownErrors.IsSimulationText(text).Should().BeTrue();
    }

    [Test]
    public void TheRepositoryList_CoversTheProbesLines()
    {
        var list = KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));
        // Eight lines on each side before the A190 merge: visit added the Owned first-start line, dev the Camera+ line,
        // and Q5708 the monolith quest node line and the child shirt texture line; the quest sweep added vanilla's
        // TradeRequest grammar line; the pocket map exit line (rig round 8) is the thirteenth.
        list.Entries.Should().HaveCount(13);

        const string atlas = "Could not execute post-long-event action. Exception: System.NullReferenceException: Object reference not set to an instance of an object";
        list.Match(atlas, ErrorScope.Batch).Should().NotBeNull();
        list.Match(atlas, ErrorScope.Windowed).Should().BeNull();

        list.Match("SendRaw() called with invalid connection state (127.0.0.1:50768): Disconnected", ErrorScope.Server)
            .Should().NotBeNull();

        const string prepatcher =
            "FileNotFoundException: Cannot resolve dependency to assembly 'UnityEngine.InputLegacyModule'";
        list.Match(prepatcher, ErrorScope.Batch).Should().NotBeNull();
        list.Match(prepatcher, ErrorScope.Windowed).Should().NotBeNull();
        list.Match(prepatcher, ErrorScope.Server).Should().BeNull();

        const string control = "Control channel not started: the control channel does not run on Windows.";
        list.Match(control, ErrorScope.Server).Should().NotBeNull();
        list.Match(control, ErrorScope.Batch).Should().BeNull();

        const string resolution = "Resolution too small (0x0), resetting UI scale to 1.5.";
        list.Match(resolution, ErrorScope.Batch).Should().NotBeNull();
        list.Match(resolution, ErrorScope.Windowed).Should().BeNull();
        list.Match(resolution, ErrorScope.Server).Should().BeNull();
        list.Match("Resolution too small (800x600), resetting UI scale to 1.5.", ErrorScope.Batch).Should().BeNull();

        const string cameraPlus =
            "Invalid pass number (0) for Graphics.Blit (Material \"Hidden/Camera+/OutlineMask\" with 0 passes)";
        list.Match(cameraPlus, ErrorScope.Batch).Should().NotBeNull();
        list.Match(cameraPlus, ErrorScope.Windowed).Should().BeNull();
        list.Match(cameraPlus, ErrorScope.Server).Should().BeNull();
    }

    [Test]
    public void RepositoryFile_AcceptsTheWholeNumberUiScaleForm()
    {
        var list = KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));

        list.Match("Resolution too small (0x0), resetting UI scale to 1.", ErrorScope.Batch).Should().NotBeNull();
        list.Match("Resolution too small (0x0), resetting UI scale to 1.5.", ErrorScope.Batch).Should().NotBeNull();
        list.Match("Resolution too small (0x0), resetting UI scale to 2.", ErrorScope.Batch).Should().BeNull();
    }

    [Test]
    public void RepositoryFile_AcceptsTheUiScaleWithADecimalComma()
    {
        var list = KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));

        list.Match("Resolution too small (0x0), resetting UI scale to 1,5.", ErrorScope.Batch).Should().NotBeNull();
        list.Match("Resolution too small (0x0), resetting UI scale to 1,6.", ErrorScope.Batch).Should().BeNull();
        list.Match("Resolution too small (800x600), resetting UI scale to 1,5.", ErrorScope.Batch).Should().BeNull();
        list.Match("Resolution too small (0x0), resetting UI scale to 1,5. extra", ErrorScope.Batch).Should().BeNull();
        list.Match("Resolution too small (0x0), resetting UI scale to 1.5.", ErrorScope.Batch)!.OneSidedAllowed
            .Should().BeTrue();
    }

    [Test]
    public void RepositoryFile_AcceptsTheOwnedFirstStartLineOnTheServerOnly()
    {
        var list = KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));
        const string text = "Faction memory: Owned, and no colony has a member. The first player to join a colony " +
                            "owns it, except the host colony, which needs a verified admin or the console's faction " +
                            "add. See \"Turning ownership on\" in docs/hosting-unraid.md.";

        list.Match(text, ErrorScope.Server).Should().NotBeNull();
        list.Match(text, ErrorScope.Batch).Should().BeNull();
        list.Match("Faction memory: Owned, 2 colonies, 2 players.", ErrorScope.Server).Should().BeNull();
    }

    [Test]
    public void Parse_ReadsTheOneSidedModifier()
    {
        var list = KnownErrors.Parse("batch, one-sided | w | ^x$\nbatch | w | ^x$\nany , one-sided | w | ^y$\nserver,one-sided | w | ^z$");

        list.Entries[0].Scope.Should().Be(ErrorScope.Batch);
        list.Entries[0].OneSidedAllowed.Should().BeTrue();
        list.Entries[1].Scope.Should().Be(ErrorScope.Batch);
        list.Entries[1].OneSidedAllowed.Should().BeFalse();
        list.Entries[2].Scope.Should().Be(ErrorScope.Any);
        list.Entries[2].OneSidedAllowed.Should().BeTrue();
        list.Entries[3].Scope.Should().Be(ErrorScope.Server);
        list.Entries[3].OneSidedAllowed.Should().BeTrue();
    }

    [TestCase("batch, sometimes | w | ^x$", "sometimes")]
    [TestCase("batch, | w | ^x$", "")]
    [TestCase("batch, one-sided, one-sided | w | ^x$", "one-sided, one-sided")]
    public void Parse_RefusesAnUnknownScopeModifier(string line, string text)
    {
        var act = () => KnownErrors.Parse("# one\n" + line);

        var ex = act.Should().Throw<KnownErrorsException>().Which;
        ex.Line.Should().Be(2);
        ex.Reason.Should().Be($"unknown scope modifier '{text}'");
        ex.Message.Should().Contain("line 2");
    }

    [Test]
    public void Parse_RefusesAModifierWithAnEmptyScope()
    {
        var act = () => KnownErrors.Parse(", one-sided | w | ^x$");

        act.Should().Throw<KnownErrorsException>().Which.Reason.Should().Be("unknown scope ''");
    }

    private const string VerseTextError =
        "Root level exception in Update(): System.TypeInitializationException: The type initializer for 'Verse.Text' threw an exception. ---> System.ArgumentException: You can only call GUI functions from inside OnGUI.";

    private static KnownErrors Repository() =>
        KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));

    [Test]
    public void TheRepositoryList_KnowsTheBatchVerseTextError_OnOneInstanceOnly()
    {
        var list = Repository();

        var entry = list.Match(VerseTextError, ErrorScope.Batch);
        entry.Should().NotBeNull();
        entry!.OneSidedAllowed.Should().BeTrue();
        list.Match(VerseTextError, ErrorScope.Windowed).Should().BeNull();
        list.Match(VerseTextError, ErrorScope.Server).Should().BeNull();
        list.Match(VerseTextError.Replace("'Verse.Text'", "'Verse.GenUI'"), ErrorScope.Batch).Should().BeNull();
        list.Match(VerseTextError.Replace("You can only call GUI functions from inside OnGUI.", "Other."),
            ErrorScope.Batch).Should().BeNull();
        list.Match("x " + VerseTextError, ErrorScope.Batch).Should().BeNull();
        list.Match(VerseTextError + " more", ErrorScope.Batch).Should().BeNull();
        list.Match(VerseTextError + "\n  at Verse.Text..cctor ()\n  at Verse.GenText.WordWrapAt", ErrorScope.Batch)
            .Should().NotBeNull();
    }

    private const string MonolithQuestError =
        "Exception running QuestNode_Root_VoidMonolith: System.NullReferenceException: Object reference not set to an instance of an object";

    private const string ShirtTextureError =
        "Failed to find any textures at Things/Pawn/Humanlike/Apparel/ShirtBasic/ShirtBasic_Child while constructing " +
        "Multi(initPath=Things/Pawn/Humanlike/Apparel/ShirtBasic/ShirtBasic_Child, color=RGBA(0.682, 0.859, 0.894, 1.000), " +
        "colorTwo=RGBA(1.000, 1.000, 1.000, 1.000))";

    [Test]
    public void TheRepositoryList_OnlyTheVerseTextUiScaleAndShirtTextureEntriesAreOneSided()
    {
        var oneSided = Repository().Entries.Where(e => e.OneSidedAllowed).ToList();

        oneSided.Should().HaveCount(3);
        oneSided.Should().ContainSingle(e => e.Pattern.IsMatch(VerseTextError));
        oneSided.Should().ContainSingle(e =>
            e.Pattern.IsMatch("Resolution too small (0x0), resetting UI scale to 1,5."));
        oneSided.Should().ContainSingle(e => e.Pattern.IsMatch(ShirtTextureError));
    }

    // Q5708 (Q-report 3.2 and 7): the vanilla quest node error after a debug level set (6da804d6, both PCs) and the
    // windowed one-sided texture error for the child shirt (7c702987).
    [Test]
    public void TheRepositoryList_KnowsTheMonolithQuestNodeError_OnBothInstances()
    {
        var list = Repository();

        list.Match(MonolithQuestError, ErrorScope.Batch).Should().NotBeNull();
        list.Match(MonolithQuestError, ErrorScope.Windowed).Should().NotBeNull();
        list.Match(MonolithQuestError.Replace("VoidMonolith", "Other"), ErrorScope.Batch).Should().BeNull();
        list.Match(MonolithQuestError.Replace("NullReferenceException", "InvalidOperationException"),
            ErrorScope.Batch).Should().BeNull();
        list.Match("Exception running QuestNode_Root_VoidMonolith: System.NullReferenceException: other",
            ErrorScope.Batch).Should().BeNull();
    }

    [Test]
    public void TheRepositoryList_KnowsTheChildShirtTextureError_OnTheWindowedInstanceOnly()
    {
        var list = Repository();

        var entry = list.Match(ShirtTextureError, ErrorScope.Windowed);
        entry.Should().NotBeNull();
        entry!.OneSidedAllowed.Should().BeTrue();
        list.Match(ShirtTextureError, ErrorScope.Batch).Should().BeNull();
        list.Match(ShirtTextureError.Replace("ShirtBasic_Child", "ShirtBasic_Adult"), ErrorScope.Windowed)
            .Should().BeNull();
        list.Match("Failed to find any textures at Things/Item/Other while constructing Multi()",
            ErrorScope.Windowed).Should().BeNull();
    }

    [Test]
    public void TheRepositoryList_VerseTextEntry_RejectsEveryOneCharacterChange()
    {
        var list = Repository();

        // Each character, the escaped dots, parentheses and quotes included, is literal in the shipped regex.
        for (var i = 0; i < VerseTextError.Length; i++)
        {
            if (VerseTextError[i] == 'X')
                continue;
            var changed = VerseTextError[..i] + "X" + VerseTextError[(i + 1)..];
            list.Match(changed, ErrorScope.Batch).Should().BeNull($"character {i} is literal");
        }
    }

    [Test]
    public void TheRepositoryList_VerseTextEntry_RejectsAChangedTailOfTheInnerMessage()
    {
        var list = Repository();

        list.Match(VerseTextError.Replace("inside OnGUI.", "elsewhere."), ErrorScope.Batch).Should().BeNull();
        list.Match(VerseTextError.Replace("You can only call GUI functions", "You can only call other things"),
            ErrorScope.Batch).Should().BeNull();
    }

    // Quest sweep (violent, run 20261130-040917): vanilla's debug action that generates a TradeRequest quest logs
    // "Grammar unresolvable. Root 'root'" about 5 s later on both PCs; nothing of the harness or the mod touches grammar.
    private const string GrammarError = "Grammar unresolvable. Root 'root'";

    [Test]
    public void TheRepositoryList_KnowsVanillasTradeRequestGrammarLine_OnBothInstances_AndNothingLikeIt()
    {
        var list = Repository();

        list.Match(GrammarError, ErrorScope.Batch).Should().NotBeNull();
        list.Match(GrammarError, ErrorScope.Windowed).Should().NotBeNull();
        list.Match(GrammarError, ErrorScope.Server).Should().BeNull();
        list.Match(GrammarError.Replace("'root'", "'other'"), ErrorScope.Batch).Should().BeNull();
        list.Match(GrammarError + " extra", ErrorScope.Batch).Should().BeNull();
        list.Entries.Single(e => e.Pattern.IsMatch(GrammarError)).OneSidedAllowed.Should().BeFalse();
    }

    // Rig round 8 (R-ANO12, run 20261204-140930-dlc-pocket): vanilla's debug action "Generate Pocket Map" passes no portal, so an Undercave's
    // CaveExit logs this once per map on every PC, as in single player.
    private const string PocketExitError = "Pocket map exit could not find map portal to connect to";

    [Test]
    public void TheRepositoryList_KnowsVanillasPocketMapExitLine_OnBothInstances_AndNothingLikeIt()
    {
        var list = Repository();

        list.Match(PocketExitError, ErrorScope.Batch).Should().NotBeNull();
        list.Match(PocketExitError, ErrorScope.Windowed).Should().NotBeNull();
        list.Match(PocketExitError, ErrorScope.Server).Should().BeNull();
        list.Match(PocketExitError + " extra", ErrorScope.Batch).Should().BeNull();
        list.Match("x " + PocketExitError, ErrorScope.Batch).Should().BeNull();
        // The leg-0 NullReferenceException of TempTerrainManager.Tick is not covered: the row must still catch it.
        list.Match("Exception ticking TempTerrainManager: System.NullReferenceException: Object reference not set to an instance of an object",
            ErrorScope.Batch).Should().BeNull();
        list.Entries.Single(e => e.Pattern.IsMatch(PocketExitError)).OneSidedAllowed.Should().BeFalse();
    }
}

