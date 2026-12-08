using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project; these tests read its source. A global debug command of an action
// that reads Find.CurrentMap (DebugCommandScopePolicy.ReadsCurrentMap) ran on each PC's own view: a receiver that views a
// map added "Add Game Condition" to that map while the sender, with no map, meant the world. DebugSync.HandleCmd now
// pins the map index to -1 around the node's Enter on every PC and puts the view back in the finally.
[TestFixture]
public class DebugGlobalNoMapWiringTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax HandleCmd() => ClientSource.Method("Debug/DebugSync.cs", "DebugSync", "HandleCmd");

    [Test]
    public void TheTreeBranch_PinsNoMapForAGlobalCommandOfAViewReadingAction_BeforeEnter()
    {
        var pins = HandleCmd().DescendantNodes().OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) ==
                        "Multiplayer.MapContext==null&&DebugCommandScopePolicy.ReadsCurrentMap(path)").ToList();
        Assert.That(pins, Has.Count.EqualTo(1));
        var body = Squash(pins[0].Statement.ToString());
        Assert.That(body, Does.Contain("Current.Game.currentMapIndex=-1;"), "the field, so MapSwitchPatch stays quiet");
        Assert.That(body, Does.Contain("prevMapIndex=Current.Game.currentMapIndex"));
        Assert.That(body, Does.Contain("WorldRenderModePatch.LastRenderMode"));
        Assert.That(body, Does.Contain("Find.World.renderer.wantedMode"));

        var enter = HandleCmd().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "node.Enter");
        Assert.That(pins[0].SpanStart, Is.LessThan(enter.SpanStart), "the pin comes before the node runs");
        Assert.That(pins[0].Ancestors().OfType<TryStatementSyntax>().Any(), Is.True, "inside the try that has the finally");
    }

    [Test]
    public void TheFinally_PutsTheMapIndexAndTheRenderStateBack()
    {
        var tryStatement = HandleCmd().DescendantNodes().OfType<TryStatementSyntax>().Single(t => t.Finally != null);
        var restore = tryStatement.Finally!.Block.Statements.OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) == "pinnedNoMap").ToList();
        Assert.That(restore, Has.Count.EqualTo(1));
        var body = Squash(restore[0].Statement.ToString());
        Assert.That(body, Does.Contain("Current.Game.currentMapIndex=prevMapIndex;"));
        Assert.That(body, Does.Contain("Find.World.renderer.wantedMode=prevWantedMode;"));
        Assert.That(body, Does.Contain("WorldRenderModePatch.LastRenderMode=prevLastRenderMode;"));
    }

    [Test]
    public void WorldRenderModePatch_ExposesItsLastModeToThePin()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Patches/VTRSyncPatch.cs")));
        Assert.That(text, Does.Contain("publicstaticWorldRenderModeLastRenderMode{get=>lastRenderMode;set=>lastRenderMode=value;}"));
    }
}
