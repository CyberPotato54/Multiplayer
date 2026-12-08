using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// The saved state and the three synced methods of colony difficulty, read as syntax: the world comp saves the cooldown table
/// after the pawn claims, the game comp saves the mode byte with default 0, and SyncMethods.Init registers the colony's own
/// change and the two host-only methods at its end. The test does not pin the handler list or its hash (no test can: the real
/// list exists only in the game process); HandlerListHash is covered by its own tests.
/// </summary>
[TestFixture]
public class ColonyDifficultyRegistrationTest
{
    private const string WorldComp = "Comp/World/MultiplayerWorldComp.cs";
    private const string GameComp = "Comp/Game/MultiplayerGameComp.cs";
    private const string SyncMethodsFile = "Syncing/Game/SyncMethods.cs";
    private const string CompFile = "Factions/ColonyDifficultyComp.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static List<string> InitStatements() =>
        ClientSource.Method(SyncMethodsFile, "SyncMethods", "Init").Body!.Statements.Select(Squash).ToList();

    [Test]
    public void TheThreeMethodsAreRegisteredAtTheEndOfInit()
    {
        var statements = InitStatements();
        var tail = statements.Skip(statements.Count - 3).ToList();

        tail[0].Should().Be("SyncMethod.Register(typeof(ColonyDifficulty),nameof(ColonyDifficulty.Apply))" +
                            ".RefusedForSitters().CancelIf(ColonyDifficulty.RefusesIncompleteCommand).ExposeParameter(3);");
        tail[1].Should().Be("SyncMethod.Register(typeof(ColonyDifficulty),nameof(ColonyDifficulty.AdminApply))" +
                            ".CancelIf(ColonyDifficulty.RefusesIncompleteCommand).SetHostOnly().ExposeParameter(3);");
        tail[2].Should().Be("SyncMethod.Register(typeof(MultiplayerGameComp),nameof(MultiplayerGameComp.SetColonyDifficultyMode))" +
                            ".SetHostOnly();");
    }

    [Test]
    public void OnlyTheAdminPairAndTheModeSwitchAreHostOnly()
    {
        var mine = InitStatements().Where(s => s.Contains("ColonyDifficulty")).ToList();
        mine.Should().HaveCount(3);
        mine.Count(s => s.Contains(".SetHostOnly()")).Should().Be(2);
        mine.Single(s => s.Contains("nameof(ColonyDifficulty.Apply)")).Should().NotContain("SetHostOnly");
    }

    [Test]
    public void TheCancelRefusesAnIncompleteCommandAndTheCommandsCarryNoPlayerName()
    {
        InitStatements().Where(s => s.Contains("ColonyDifficulty")).Should().NotContain(s => s.Contains("CancelIfAnyArgNull"));

        var cancel = ClientSource.Method("Factions/ColonyDifficulty.cs", "ColonyDifficulty", "RefusesIncompleteCommand");
        var text = Squash(cancel);
        text.Should().Contain("args[0]==null").And.Contain("args[1]==null").And.Contain("args[2]==null").And.Contain("args[3]==null");
        text.Should().NotContain("args[4]");

        var compiled = ImplCompile.Compile("", cancel);
        object?[] Args(params object?[] a) => [null, a];

        compiled.Call("RefusesIncompleteCommand", Args("c", "s", "d", "v")).Should().Be(false);
        for (var i = 0; i < 4; i++)
        {
            var args = new object?[] { "c", "s", "d", "v" };
            args[i] = null;
            compiled.Call("RefusesIncompleteCommand", Args(args)).Should().Be(true, "argument " + i);
        }

        compiled.Call("RefusesIncompleteCommand", Args("c", "s")).Should().Be(true);
        compiled.Call("RefusesIncompleteCommand", [null, null]).Should().Be(true);
    }

    [Test]
    public void TheWorldCompSavesTheTableAfterThePawnClaims()
    {
        var statements = ClientSource.Method(WorldComp, "MultiplayerWorldComp", "ExposeData").Body!.Statements.Select(Squash).ToList();
        var claims = statements.IndexOf("pawnClaims.Expose();");
        claims.Should().BeGreaterThanOrEqualTo(0);
        statements[claims + 1].Should().Be("colonyDifficulty.Expose();");

        var field = ClientSource.Root(WorldComp).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Select(Squash).Single(f => f.Contains("colonyDifficulty="));
        field.Should().Be("publicColonyDifficultyCompcolonyDifficulty=new();");
    }

    [Test]
    public void TheWorldCompDropsTheRecordOfAFactionThatIsGoneAtLoad()
    {
        var text = Squash(ClientSource.Method(WorldComp, "MultiplayerWorldComp", "ExposeData"));
        text.Should().Contain("if(Scribe.mode==LoadSaveMode.PostLoadInit)colonyDifficulty.DropMissingFactions();");
    }

    [Test]
    public void TheCompSavesTwoParallelListsOnlyWhileSavingAndLoadingVars()
    {
        var expose = Squash(ClientSource.Method(CompFile, "ColonyDifficultyComp", "Expose"));
        expose.Should().Contain("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars");
        expose.Should().Contain("Scribe_Collections.Look(reffactions,\"colonyDifficultyFactions\",LookMode.Value);");
        expose.Should().Contain("Scribe_Collections.Look(refticks,\"colonyDifficultyTicks\",LookMode.Value);");
        expose.Should().Contain("ColonyDifficultyTable.FromSaved(factions,ticks)");
        expose.Should().Contain("Table.ToSaved()");
    }

    [Test]
    public void TheGameCompSavesTheModeWithDefaultZeroAndForcedSave()
    {
        var text = Squash(ClientSource.Method(GameComp, "MultiplayerGameComp", "ExposeData"));
        text.Should().Contain("Scribe_Values.Look(refcolonyDifficultyMode,\"colonyDifficultyMode\",(byte)0,true);");
    }

    [Test]
    public void TheModeFieldStartsOnTheWorkingDefault()
    {
        var field = ClientSource.Root(GameComp).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Select(Squash).Single(f => f.Contains("colonyDifficultyMode="));
        field.Should().Contain("bytecolonyDifficultyMode=(byte)ColonyDifficultyPolicy.DefaultMode;");
    }

    [Test]
    public void TheModeSwitchTakesAByteAndIgnoresUnknownValues()
    {
        var method = ClientSource.Method(GameComp, "MultiplayerGameComp", "SetColonyDifficultyMode");
        method.ParameterList.Parameters.Select(p => p.Type!.ToString() + " " + p.Identifier.Text).Should().Equal("byte mode");
        method.AttributeLists.Should().BeEmpty("it is registered in SyncMethods.Init, because the attribute has no host-only field");
        Squash(method.Body!).Should().Contain("ColonyDifficultyModes.FromByte(mode)is{}known");
        Squash(method.Body!).Should().Contain("colonyDifficultyMode=(byte)known;");
    }
}
