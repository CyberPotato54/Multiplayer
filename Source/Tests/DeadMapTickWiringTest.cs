using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// A map that removes itself inside its own tick (a labyrinth's map component deleting the pocket map on every exit, the
// metal hell closing from a thing tick) was ticked again for the rest of the timer: TickPatch.TickTickable loops
// "while (TimeToTickThrough >= 0) Tick()" (6 to 7 ticks per timer at Superfast), and AsyncTimeComp.Tick ran MapPostTick
// and the manager updates on the disposed map (NREs in TempTerrainManager with Odyssey). Vanilla never ticks a removed
// map again. The client cannot be referenced from this project, so these tests read its source; the rig row dlc-pocket
// and the hand checks run the code.
[TestFixture]
public class DeadMapTickWiringTest
{
    private const string TickSource = "Patches/TickPatch.cs";
    private const string TimeSource = "AsyncTime/AsyncTimeComp.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static readonly string[] PostSteps = ["map.postTickVisuals.ProcessPostTickVisuals", "UpdateManagers", "CacheNothingHappening"];

    private static readonly string[] SessionSteps =
        ["TickMapSessions", "Find.Storyteller.StorytellerTick", "Find.StoryWatcher.StoryWatcherTick", "QuestManagerTickAsyncTime"];

    [Test]
    public void MapGone_IsDisposedOrNoLongerInTheGamesMaps()
    {
        // Disposed stays false when a step after maps.Remove throws (Scenario.MapRemoved, Notify_MyMapRemoved).
        var property = ClientSource.Root(TimeSource).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == "MapGone");
        Assert.That(Squash(property.ExpressionBody!.Expression), Is.EqualTo("map.Disposed||!Find.Maps.Contains(map)"));
    }

    [Test]
    public void TickTickable_StopsTheBatchWhenTheMapDisposedItselfInATick()
    {
        var method = ClientSource.Method(TickSource, "TickPatch", "TickTickable");
        var loop = method.DescendantNodes().OfType<WhileStatementSyntax>().Single();
        var statements = ((BlockSyntax)loop.Statement).Statements.ToList();

        var tryIndex = statements.FindIndex(s => s is TryStatementSyntax t && Squash(t).Contains("tickable.Tick()"));
        Assert.That(tryIndex, Is.GreaterThanOrEqualTo(0), "the try around tickable.Tick()");

        var guards = statements.Select((s, i) => (s, i)).Where(x => x.s is IfStatementSyntax i &&
                                                                    Squash(i.Condition).Contains("MapGone")).ToList();
        Assert.That(guards, Has.Count.EqualTo(1), "one dead-map guard in the loop body");
        Assert.That(guards[0].i, Is.GreaterThan(tryIndex), "the guard comes after the tick, so the dead map takes no more");
        var guard = (IfStatementSyntax)guards[0].s;
        Assert.That(Squash(guard.Condition), Is.EqualTo("tickableisAsyncTimeComptime&&time.MapGone"));
        Assert.That(Squash(guard.Statement), Is.EqualTo("break;"));
    }

    [Test]
    public void AsyncTimeCompTick_GivesADeadMapNoSessionsStorytellerOrPostTickSteps_AndKeepsTheFinally()
    {
        var method = ClientSource.Method(TimeSource, "AsyncTimeComp", "Tick");
        var tryStatement = method.Body!.Statements.OfType<TryStatementSyntax>().Single();

        var guards = tryStatement.Block.Statements.OfType<IfStatementSyntax>().ToList();
        Assert.That(guards.Select(g => Squash(g.Condition)), Is.All.EqualTo("!MapGone"));
        Assert.That(guards, Has.Count.EqualTo(3), "sessions and storyteller; the map's post tick; the steps after it, checked again");

        var order = tryStatement.Block.Statements.ToList();
        var lists = order.FindIndex(s => Squash(s).Contains("tickListLong.Tick()"));
        Assert.That(order.IndexOf(guards[0]), Is.GreaterThan(lists), "the lists run first, the guards follow them");
        Assert.That(order.IndexOf(guards[1]), Is.GreaterThan(order.IndexOf(guards[0])));
        Assert.That(order.IndexOf(guards[2]), Is.GreaterThan(order.IndexOf(guards[1])));

        var first = ClientSource.Calls(guards[0].Statement);
        foreach (var step in SessionSteps)
            Assert.That(first, Does.Contain(step), $"{step} under the first guard");
        // The map's own post tick can remove it (a labyrinth's map component), so the steps after it have a guard of their own.
        Assert.That(ClientSource.Calls(guards[1].Statement), Is.EqualTo(new[] { "map.MapPostTick" }));
        var third = ClientSource.Calls(guards[2].Statement);
        foreach (var step in PostSteps)
            Assert.That(third, Does.Contain(step), $"{step} under the third guard");

        // Nothing of them runs outside a guard, and the steps before (the pre tick, the tick lists) stay unguarded.
        var outside = order.Where(s => !guards.Contains(s)).SelectMany(ClientSource.Calls).ToList();
        foreach (var step in SessionSteps.Concat(PostSteps).Append("map.MapPostTick"))
            Assert.That(outside, Does.Not.Contain(step), $"{step} outside the guards");
        Assert.That(outside, Does.Contain("tickListNormal.Tick"));
        Assert.That(outside, Does.Contain("map.MapPreTick"));

        var finallyCalls = ClientSource.Calls(tryStatement.Finally!);
        Assert.That(finallyCalls, Does.Contain("RestoreRandStack"));
        Assert.That(finallyCalls, Does.Contain("PostContext"));
    }
}
