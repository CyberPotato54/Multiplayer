using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// A friend's colony is made in a long event that runs after the CreateFaction command has ended, outside any tick or
/// command. There Current.Game's faction components (research, story watcher, history, storyteller, policies) belong
/// to each PC's own faction. On next 0f973745 the checkpoint elements game/storyWatcher, game/uniqueIDsManager and
/// world/mpWorldComp differed between the creating PC and the other PC after second-colony on the mf seed (A157):
/// <list type="bullet">
/// <item>The pawns page makes its pawns on the creating PC in ProgramState.Entry, where the interface guard of
/// StoryWatcher_PopAdaptation.Notify_PawnEvent does not hold. FactionManager.Add of the page's temporary faction had
/// recached Faction.OfPlayer to the first player faction, so the first faction pop of the pawn generation made that
/// faction's world data current. Each pawn then set the first colony's population adaptation to 0 on the creating PC
/// only.</item>
/// <item>The creating PC's game start dialog took an archived dialog id and archived the dialog in its new faction's
/// history.</item>
/// <item>MpScope.PushFaction set Faction.OfPlayer only, so until the first faction pop in the map generation the
/// creation used whichever faction's world data the PC had.</item>
/// </list>
/// The client cannot be referenced from this project, so the tests read the client's source.
/// </summary>
public class CreationFactionDataTest
{
    private const string Creator = "Factions/FactionCreator.cs";
    private const string Page = "Factions/Page_ConfigureStartingPawns_Multifaction.cs";
    private const string Extensions = "Factions/FactionExtensions.cs";

    private static string Squash(SyntaxNode node) =>
        node.ToString().Replace(" ", "").Replace("\r", "").Replace("\n", "");

    private static InvocationExpressionSyntax Invocation(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == expression);

    [Test]
    public void MpScopePushFaction_PushesTheFactionWithItsWorldData()
    {
        var push = ClientSource.Method("Util/MpScope.cs", "MpScope", "PushFaction");
        var calls = ClientSource.Calls(push);

        Assert.That(calls, Does.Contain("FactionExtensions.PushFaction"));
        Assert.That(calls, Does.Contain("FactionExtensions.PopFaction"));
        Assert.That(calls, Has.None.StartsWith("FactionContext."));
    }

    // Forced: a PC whose Faction.OfPlayer is already the faction still gets that faction's world data.
    [Test]
    public void MpScopePushFaction_ForcesThePush()
    {
        var push = ClientSource.Method("Util/MpScope.cs", "MpScope", "PushFaction");

        Assert.That(Squash(Invocation(push, "FactionExtensions.PushFaction").ArgumentList),
            Is.EqualTo("(null,f,force:true)"));
    }

    // The command runs under its issuer's faction on every PC; the long event runs after that push has ended.
    [Test]
    public void CreateFaction_TakesTheIssuersFactionWhileTheCommandRuns()
    {
        var statements = ClientSource.Method(Creator, "FactionCreator", "CreateFaction").Body!.Statements.ToList();
        var declaration = statements.FindIndex(s =>
            s is LocalDeclarationStatementSyntax d && d.Declaration.Variables.Any(v =>
                v.Identifier.Text == "issuerFaction" && v.Initializer?.Value.ToString() == "Faction.OfPlayer"));
        var queue = statements.FindIndex(s =>
            s.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == "LongEventHandler.QueueLongEvent"));

        Assert.That(declaration, Is.GreaterThanOrEqualTo(0), "var issuerFaction = Faction.OfPlayer;");
        Assert.That(declaration, Is.LessThan(queue), "taken before the long event is queued");
    }

    [TestCase("PrepareGameInitData", "MpScope.PushFaction(issuerFaction)")]
    [TestCase("NewFactionWithIdeo", "MpScope.PushFaction(issuerFaction)")]
    [TestCase("GenerateNewMap", "MpScope.PushFaction(newFaction)")]
    [TestCase("InitNewGame", "MpScope.PushFaction(newFaction)")]
    public void CreateFaction_RunsEachStepInsideItsFactionsScope(string step, string scope)
    {
        var createFaction = ClientSource.Method(Creator, "FactionCreator", "CreateFaction");
        var usings = Invocation(createFaction, step).Ancestors().OfType<UsingStatementSyntax>()
            .Select(u => Squash(u.Expression!)).ToList();

        Assert.That(usings, Has.Count.EqualTo(1));
        Assert.That(usings[0], Is.EqualTo(scope));
    }

    // ScenPart_GameStartDialog.PostGameStart makes an ArchivedDialog, which takes an id from the shared counter and is
    // archived in the current history. Only the creating PC runs it.
    [Test]
    public void InitLocalVisuals_RunsTheVisualPartsWithLocalIds()
    {
        var visuals = ClientSource.Method(Creator, "FactionCreator", "InitLocalVisuals");
        var post = Invocation(visuals, "PostGameStart");
        var tryStatement = post.Ancestors().OfType<TryStatementSyntax>().FirstOrDefault();

        Assert.That(tryStatement, Is.Not.Null, "PostGameStart runs inside a try");
        var before = ((BlockSyntax)tryStatement!.Parent!).Statements.TakeWhile(s => s != tryStatement).Select(Squash);
        Assert.That(before, Does.Contain("UniqueIdsPatch.useLocalIdsOverride=true;"));
        var restored = tryStatement.Finally!.Block.Statements.Select(Squash).ToList();
        Assert.That(restored, Has.Count.EqualTo(1));
        Assert.That(restored[0], Does.StartWith("UniqueIdsPatch.useLocalIdsOverride="));
        Assert.That(restored[0], Is.Not.EqualTo("UniqueIdsPatch.useLocalIdsOverride=false;"),
            "the finally restores the value it found");
    }

    [Test]
    public void ArchiveAdd_DropsAnArchivedDialogWithALocalId()
    {
        var prefix = ClientSource.Method("Patches/UniqueIds.cs", "ArchiveAddPatch", "Prefix");
        var guards = prefix.DescendantNodes().OfType<IfStatementSyntax>()
            .Select(i => Squash(i.Condition) + " -> " + Squash(i.Statement)).ToList();

        Assert.That(guards, Does.Contain("archivableisArchivedDialog{ID:<0} -> returnfalse;"));
    }

    // The pawns page and its randomize button make pawns in ProgramState.Entry; UseLocalIds holds there.
    [Test]
    public void PopAdaptationGuard_HoldsWhereverIdsAreLocal()
    {
        var prefix = ClientSource.Method("Patches/Determinism.cs", "CancelStoryWatcherEventInInterface", "Prefix");

        Assert.That(Squash(prefix.ExpressionBody!.Expression), Is.EqualTo("!UniqueIdsPatch.UseLocalIds"));
    }

    [Test]
    public void LocalIds_HoldInTheEntryStateOfThePawnsPage()
    {
        var property = ClientSource.Root("Patches/UniqueIds.cs").DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == "UseLocalIds");

        Assert.That(property.Modifiers.Select(m => m.Text), Does.Contain("internal"));
        Assert.That(Squash(property.ExpressionBody!.Expression),
            Does.Contain("Current.ProgramState==ProgramState.Entry"));
    }

    [TestCase(Page, "Page_ConfigureStartingPawns_Multifaction", "GenerateTemporaryFaction", "AddKeepingOfPlayer")]
    [TestCase(Page, "Page_ConfigureStartingPawns_Multifaction", "CleanUpTemporaryFaction", "RemoveKeepingOfPlayer")]
    [TestCase(Creator, "FactionCreator", "NewFactionWithIdeo", "AddKeepingOfPlayer")]
    public void FactionChanges_KeepFactionOfPlayer(string file, string type, string method, string keeping)
    {
        var calls = ClientSource.Calls(ClientSource.Method(file, type, method));

        Assert.That(calls, Does.Contain("Find.FactionManager." + keeping));
        Assert.That(calls, Has.None.EqualTo("Find.FactionManager.Add"));
        Assert.That(calls, Has.None.EqualTo("Find.FactionManager.Remove"));
    }

    // FactionManager.Add and Remove call RecacheFactions, which sets ofPlayer to the first player faction.
    [TestCase("AddKeepingOfPlayer", "manager.Add(faction);")]
    [TestCase("RemoveKeepingOfPlayer", "manager.Remove(faction);")]
    public void KeepingOfPlayer_PutsTheCachedPlayerFactionBack(string method, string change)
    {
        var statements = ClientSource.Method(Extensions, "FactionExtensions", method).Body!.Statements
            .Select(Squash).ToList();

        Assert.That(statements, Is.EqualTo(new[]
        {
            "varofPlayer=manager.ofPlayer;",
            change,
            "manager.ofPlayer=ofPlayer;",
        }));
    }
}
