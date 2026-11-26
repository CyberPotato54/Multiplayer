using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Design-sync 2a: from one CreateFaction command every client must compute the same faction, ideoligion, pawns, map and
// world scenario. On next the Settle click set Current.Game.Scenario to the picked scenario on the creating client for
// good, so its world ticked that scenario's parts and its join point uploaded it; and GenerateIdeo read Find.Scenario
// and Find.FactionManager.OfPlayer inside a long event that runs after the command's faction push, so each client
// built the new ideoligion for its own faction. These tests read the client's source: the picked scenario lives only
// inside CreationScenario's scope around the page calls (step 1), the creation runs under the issuer's faction (step
// 2), the ideoligion takes the new faction's def (step 3), and a creator whose game reloaded between the click and the
// command builds the GameInitData the other clients build (step 4). The rig rows R2-1 to R2-3 run the client code.
[TestFixture]
public class CreationSyncWiringTest
{
    private const string Sidebar = "Factions/FactionSidebar.cs";
    private const string Creator = "Factions/FactionCreator.cs";
    private const string PawnPage = "Factions/Page_ConfigureStartingPawns_Multifaction.cs";
    private const string IdeoPage = "Factions/Page_ChooseIdeo_Multifaction.cs";
    private const string ScopeFile = "Factions/CreationScenario.cs";
    private const string Enter = "CreationScenario.Enter()";

    /// <summary>The page calls the scope wraps: every call of the window stack and of the page's buttons.</summary>
    private static readonly string[] PageCalls =
        ["PreOpen", "PostOpen", "DoWindowContents", "CanDoNext", "DoNext", "DoBack", "PostClose"];

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<AssignmentExpressionSyntax> ScenarioAssignments(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => a.Left is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == "Scenario").ToList();

    // The statement opens the scope for the rest of the body: a using declaration of the scope, or a using statement
    // of the scope that is the body's only statement.
    private static bool OpensScope(BlockSyntax body)
    {
        var first = body.Statements.FirstOrDefault();
        return first switch
        {
            LocalDeclarationStatementSyntax d => d.UsingKeyword.Text == "using" && Squash(d.ToString()).Contains(Enter),
            UsingStatementSyntax u => body.Statements.Count == 1 && Squash(u.Expression?.ToString() ?? "") == Enter,
            _ => false
        };
    }

    private static string ClientRoot() => Path.GetDirectoryName(ClientSource.File("MultiplayerGame.cs"))!;

    [Test]
    public void TheSidebarNeverSetsTheGamesScenario()
    {
        Assert.That(ScenarioAssignments(ClientSource.Root(Sidebar)).Select(a => a.ToString()), Is.Empty);
    }

    [Test]
    public void OnlyTheScopeAndTheMapGenerationSetTheGamesScenario()
    {
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ClientRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(ClientRoot(), file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) ||
                relative.StartsWith("obj/", StringComparison.Ordinal))
                continue;
            foreach (var a in ScenarioAssignments(ClientSource.Root(relative)))
            {
                var method = a.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                found.Add(relative + ":" + method);
            }
        }

        // GenerateNewMap sets the command's scenario for the new map and puts back the one it found, on every client.
        Assert.That(found.Where(f => !f.StartsWith(ScopeFile + ":", StringComparison.Ordinal)),
            Is.EquivalentTo(new[] { Creator + ":GenerateNewMap", Creator + ":GenerateNewMap" }));
        Assert.That(found.Count(f => f.StartsWith(ScopeFile + ":", StringComparison.Ordinal)), Is.GreaterThan(0));
    }

    [Test]
    public void TheSidebarOpensThePagesInsideTheScope()
    {
        var open = ClientSource.Method(Sidebar, "FactionSidebar", "OpenConfigurationPages");
        Assert.That(OpensScope(open.Body!), Is.True);
    }

    [TestCase(PawnPage, "Page_ConfigureStartingPawns_Multifaction")]
    [TestCase(IdeoPage, "Page_ChooseIdeo_Multifaction")]
    public void EveryPageCallRunsInsideTheScope(string file, string type)
    {
        foreach (var name in PageCalls)
        {
            var method = ClientSource.Method(file, type, name);
            Assert.That(method.Modifiers.Any(m => m.Text == "override"), Is.True, $"{type}.{name} overrides");
            Assert.That(method.Body, Is.Not.Null, $"{type}.{name} has a block body");
            Assert.That(OpensScope(method.Body!), Is.True, $"{type}.{name} runs inside the scope");
        }
    }

    [Test]
    public void TheIdeoligionTakesTheNewFactionsDefAndReadsNoLocalState()
    {
        var generate = ClientSource.Method(Creator, "FactionCreator", "GenerateIdeo");
        var def = generate.ParameterList.Parameters.Single(p => p.Type!.ToString() == "FactionDef").Identifier.Text;
        var text = Squash(generate.Body!.ToString());

        // The preset's memes and the structure rule (RI-1) sit in PresetMemes, which takes the new faction's def.
        var memes = ClientSource.Method(Creator, "FactionCreator", "PresetMemes");
        var memesDef = memes.ParameterList.Parameters.Single(p => p.Type!.ToString() == "FactionDef").Identifier.Text;
        var memesText = Squash(memes.Body!.ToString());

        foreach (var (method, body) in new[] { (generate, text), (memes, memesText) })
        {
            Assert.That(body, Does.Not.Contain("Find.Scenario"), method.Identifier.Text);
            Assert.That(method.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text),
                Has.None.EqualTo("OfPlayer"), method.Identifier.Text);
        }

        Assert.That(memesText, Does.Contain($"IdeoUtility.IsMemeAllowedFor(m,{memesDef})"), "the structure filter");
        Assert.That(text,
            Does.Contain($"PresetMemes(chooseIdeoInfo.SelectedIdeo.memes,chooseIdeoInfo.SelectedStructure,{def})"),
            "the preset's memes with the new faction's def");
        Assert.That(text, Does.Contain($"newIdeoGenerationParms({def},"), "the culture and the generation");
    }

    [Test]
    public void TheNewFactionPassesItsOwnDefToTheIdeoligion()
    {
        var newFaction = ClientSource.Method(Creator, "FactionCreator", "NewFactionWithIdeo");
        var def = newFaction.ParameterList.Parameters.Single(p => p.Type!.ToString() == "FactionDef").Identifier.Text;
        var calls = newFaction.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "GenerateIdeo").ToList();

        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(calls[0].ArgumentList.Arguments[0].ToString(), Is.EqualTo(def));
    }

    [Test]
    public void TheCreationRunsUnderTheIssuersFaction()
    {
        var create = ClientSource.Method(Creator, "FactionCreator", "CreateFaction");
        var statements = create.Body!.Statements;
        var queue = statements.Single(s => Squash(s.ToString()).StartsWith("LongEventHandler.QueueLongEvent(",
            StringComparison.Ordinal));
        // The command's faction is pushed while the command runs, the same faction on every client; the long event
        // runs after that push ends.
        var issuer = statements.TakeWhile(s => s != queue).OfType<LocalDeclarationStatementSyntax>()
            .SelectMany(d => d.Declaration.Variables)
            .Single(v => Squash(v.Initializer?.Value.ToString() ?? "") == "Faction.OfPlayer").Identifier.Text;

        foreach (var name in new[] { "PrepareGameInitData", "NewFactionWithIdeo" })
        {
            var call = queue.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == name);
            var scopes = call.Ancestors().OfType<UsingStatementSyntax>()
                .Select(u => Squash(u.Expression?.ToString() ?? "")).ToList();
            Assert.That(scopes, Does.Contain($"MpScope.PushFaction({issuer})"), name);
        }
    }

    [Test]
    public void ACreatorWithoutInitDataBuildsTheOneTheOtherClientsBuild()
    {
        // A join point between the Settle click's command and its execution reloads the creator's game, which drops
        // the InitData the pages made (audit R6).
        var prepare = ClientSource.Method(Creator, "FactionCreator", "PrepareGameInitData");
        var builds = prepare.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => Squash(i.Statement.ToString()).Contains("Current.Game.InitData=newGameInitData()")).ToList();

        Assert.That(builds, Has.Count.EqualTo(1));
        Assert.That(Squash(builds[0].Condition.ToString()), Is.EqualTo("!self||Current.Game.InitData==null"));
    }
}
