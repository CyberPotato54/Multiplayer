using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// IncidentWorker.CanFireNow and QuestScriptDef.CanRun keep their last result on Def objects, and Fire,
// LargeBuildingCellFinder, CompAncientVent, GenConstruct and WorkGiver_ConstructDeliverResources keep theirs in static
// fields. The key is Find.TickManager.TicksGame with data a load keeps (a map's uniqueID, a thingIDNumber, a def), and
// all of them outlive Current.Game. A client that loads in the same process and reaches a TicksGame it has already
// simulated (a rejoin or a reconnect that replays from an older join point) answered from the old game and skipped the
// Rand draws of the check, so its storyteller picked another incident than the other clients. This test reads the
// client's source and checks that every multiplayer load resets those fields to the values a fresh process starts with.
// It does not run the client code; the rig's rejoin rows do.
[TestFixture]
public class TickCachesWiringTest
{
    private const string HelperSource = "Saving/TickCaches.cs";
    private const string GameSource = "MultiplayerGame.cs";
    private const string LoadPatchesSource = "Saving/SavingPatches.cs";

    private static MethodDeclarationSyntax Reset() => ClientSource.Method(HelperSource, "TickCaches", "Reset");

    // The two CanRun loops live in ResetCanRun, which Reset calls (CanRunResetWiringTest pins that call).
    private static MethodDeclarationSyntax ResetCanRun() => ClientSource.Method(HelperSource, "TickCaches", "ResetCanRun");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static ConstructorDeclarationSyntax GameConstructor()
    {
        var constructors = ClientSource.Root(GameSource).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Where(c => c.Identifier.Text == "MultiplayerGame" && !c.Modifiers.Any(m => m.Text == "static"))
            .ToList();
        Assert.That(constructors, Has.Count.EqualTo(1), "MultiplayerGame's instance constructor");
        return constructors[0];
    }

    private static ForEachStatementSyntax LoopOver(MethodDeclarationSyntax reset, string defType)
    {
        var loops = reset.DescendantNodes().OfType<ForEachStatementSyntax>()
            .Where(f => Squash(f.Expression.ToString()) == $"DefDatabase<{defType}>.AllDefs").ToList();
        Assert.That(loops, Has.Count.EqualTo(1), $"one loop over DefDatabase<{defType}>.AllDefs");
        return loops[0];
    }

    // Each assignment in the node as "receiver.member=value", whitespace removed.
    private static List<string> Assignments(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => Squash(a.ToString())).ToList();

    // Each assignment in the node as "member=value": the member written and the value it gets.
    private static List<string> WrittenMembers(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => (a.Left as MemberAccessExpressionSyntax)?.Name.Identifier.Text + "=" +
                         Squash(a.Right.ToString()))
            .ToList();

    [Test]
    public void TheGameConstructorResetsTheCachesOnEveryCall()
    {
        var statements = GameConstructor().Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements.Count(s => s == "TickCaches.Reset();"), Is.EqualTo(1),
            "a statement of its own in the constructor body, under no condition");
    }

    [Test]
    public void EveryMultiplayerLoadBuildsTheGame()
    {
        // The reset covers every load because Game.LoadGame runs ExposeSmallComponents in LoadingVars, and this prefix
        // builds a new MultiplayerGame there whenever a client is connected.
        var prefix = ClientSource.Method(LoadPatchesSource, "GameExposeComponentsPatch", "Prefix");
        var builds = prefix.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => Squash(i.Statement.ToString()) == "Multiplayer.game=newMultiplayerGame();").ToList();
        Assert.That(builds, Has.Count.EqualTo(1));
        Assert.That(Squash(builds[0].Condition.ToString()), Is.EqualTo("Scribe.mode==LoadSaveMode.LoadingVars"));
    }

    [Test]
    public void EveryIncidentWorkerThatExistsGetsItsDefaults()
    {
        var reset = ResetCanRun();
        var loop = LoopOver(reset, "IncidentDef");
        Assert.That(WrittenMembers(loop), Is.EquivalentTo(new[] { "lastCheckCanRunTick=0", "lastCanRunResult=false" }));

        var guards = loop.DescendantNodes().OfType<IfStatementSyntax>()
            .Select(i => Squash(i.Condition.ToString()))
            .Where(c => c.Contains(".workerInt") && (c.Contains("null") || c.Contains("{}"))).ToList();
        Assert.That(guards, Has.Count.EqualTo(1), "the loop skips a def whose workerInt is null");
    }

    [Test]
    public void TheResetNeverCreatesAWorker()
    {
        // IncidentDef.Worker creates the worker of a def that no one has asked yet. A fresh process has none.
        var names = ResetCanRun().DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text).ToList();
        Assert.That(names, Has.None.EqualTo("Worker"));
        Assert.That(names, Does.Contain("workerInt"));
    }

    [Test]
    public void EveryQuestScriptGetsItsDefaults()
    {
        var reset = ResetCanRun();
        var loop = LoopOver(reset, "QuestScriptDef");
        var variable = loop.Identifier.Text;
        Assert.That(Assignments(loop), Is.EquivalentTo(new[]
        {
            $"{variable}.lastCheckCanRunTick=0",
            $"{variable}.lastCheckCanRunPoints=0",
            $"{variable}.lastCanRunResult=false"
        }));
        Assert.That(loop.DescendantNodes().OfType<IfStatementSyntax>(), Is.Empty,
            "every QuestScriptDef, with no filter");
    }

    [Test]
    public void TheFireCountGetsItsDefaults()
    {
        // fireCount decides whether Fire.TickInterval draws Rand.Value for its sparks.
        Assert.That(Assignments(Reset()),
            Is.SupersetOf(new[] { "Fire.fireCount=0", "Fire.lastFireCountUpdateTick=0" }));
    }

    [Test]
    public void TheLargeBuildingCandidatesGetTheirDefaults()
    {
        // -99999 is the field's initializer in the game. The candidates feed a weighted random pick of the cell.
        var reset = Reset();
        Assert.That(Assignments(reset), Does.Contain("LargeBuildingCellFinder.lastCalculatedCandidatesTick=-99999"));
        Assert.That(ClientSource.Calls(reset).Select(Squash),
            Does.Contain("LargeBuildingCellFinder.locationCandidates.Clear"));
    }

    [Test]
    public void TheAncientVentMapChecksGetTheirDefaults()
    {
        // CompAncientVent keeps each map's last MTB check under Map.uniqueID, which a load keeps. A vent that finds the
        // current tick there takes the stored result and skips its Rand.MTBEventOccurs draw. Both start empty.
        Assert.That(ClientSource.Calls(Reset()).Select(Squash), Is.SupersetOf(new[]
        {
            "CompAncientVent.sharedLastCheckMtbTickPerMap.Clear",
            "CompAncientVent.sharedLastMtbCheckDidOccurPerMap.Clear"
        }));
    }

    [Test]
    public void TheConstructionResourceCacheGetsItsDefaults()
    {
        // GenConstruct.CanGetResources keys its results on the map's uniqueID, the pawn's thingIDNumber and defs. -1 is
        // the tick field's initializer in the game.
        var reset = Reset();
        Assert.That(Assignments(reset), Does.Contain("GenConstruct.canGetResourcesCacheTick=-1"));
        Assert.That(ClientSource.Calls(reset).Select(Squash), Does.Contain("GenConstruct.canGetResourcesCache.Clear"));
    }

    [Test]
    public void TheNoReachableResourceCacheGetsItsDefaults()
    {
        // WorkGiver_ConstructDeliverResources keys its failed searches on the pawn's thingIDNumber and the def. -1 is
        // the tick field's initializer in the game.
        var reset = Reset();
        Assert.That(Assignments(reset),
            Does.Contain("WorkGiver_ConstructDeliverResources.noReachableResourceCacheTick=-1"));
        Assert.That(ClientSource.Calls(reset).Select(Squash),
            Does.Contain("WorkGiver_ConstructDeliverResources.noReachableResourceCache.Clear"));
    }

    [Test]
    public void TheIdeoFoodThoughtCacheIsCleared()
    {
        // FoodUtility.ideoIngestThoughtsCache keeps each ideoligion's food precepts under the Ideo object, and the game
        // never clears it. A load builds new Ideo objects, so the old entries can never be read; the clear is hygiene.
        var statements = Reset().Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements.Count(s => s == "FoodUtility.ideoIngestThoughtsCache.Clear();"), Is.EqualTo(1));
    }

    [Test]
    public void TheResetWritesNothingElse()
    {
        // The five CanRun members are written by ResetCanRun, which Reset calls.
        Assert.That(WrittenMembers(ResetCanRun()), Is.EquivalentTo(new[]
        {
            "lastCheckCanRunTick=0", "lastCanRunResult=false",
            "lastCheckCanRunTick=0", "lastCheckCanRunPoints=0", "lastCanRunResult=false"
        }));
        Assert.That(WrittenMembers(Reset()), Is.EquivalentTo(new[]
        {
            "fireCount=0", "lastFireCountUpdateTick=0",
            "lastCalculatedCandidatesTick=-99999",
            "canGetResourcesCacheTick=-1",
            "noReachableResourceCacheTick=-1"
        }));
        Assert.That(ClientSource.Calls(Reset()).Select(Squash).Where(c => c.EndsWith(".Clear")),
            Is.EquivalentTo(new[]
            {
                "LargeBuildingCellFinder.locationCandidates.Clear",
                "CompAncientVent.sharedLastCheckMtbTickPerMap.Clear",
                "CompAncientVent.sharedLastMtbCheckDidOccurPerMap.Clear",
                "GenConstruct.canGetResourcesCache.Clear",
                "WorkGiver_ConstructDeliverResources.noReachableResourceCache.Clear",
                "FoodUtility.ideoIngestThoughtsCache.Clear"
            }));
    }
}
