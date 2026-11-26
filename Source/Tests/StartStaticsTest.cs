using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// Design-sync 14b: two game classes draw from Verse.Rand in their class constructor, which runs the first time a
// process uses the class. CompCableConnection draws its two cable angles when the first harvester is made, so a process
// that has not run it yet draws two values from the map's random state inside the tick and one that has draws none
// (audit R21, rig row D5). QuestNode_Root_AncientSignalActivation draws RaidDelayTicks once per process, so two PCs can
// schedule the hack raid at different ticks (audit R20, rig row D6). The fix runs both constructors when the mod
// starts, inside a pushed random state, and sets the raid delay to one constant at every multiplayer load.
[TestFixture]
public class StartStaticsTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheRaidDelayIsTheMiddleOfVanillasRange()
    {
        // Vanilla draws 60 * Rand.Range(5, 10): 300 to 540 ticks in steps of 60.
        Assert.That(StartStatics.RaidDelayTicks, Is.InRange(300, 540));
        Assert.That(StartStatics.RaidDelayTicks % 60, Is.Zero);
        Assert.That(StartStatics.RaidDelayTicks, Is.EqualTo(420));
    }

    [Test]
    public void TheModsStartRunsBothConstructorsInsideAPushedRandomStateBeforeAnyJoin()
    {
        var cctor = ClientSource.Root("MultiplayerStatic.cs").DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "MultiplayerStatic" && c.Modifiers.Any(m => m.Text == "static"));
        var statements = cctor.Body!.Statements.ToList();

        var push = statements.FindIndex(s => Squash(s.ToString()) == "Rand.PushState();");
        var join = statements.FindIndex(s => Squash(s.ToString()) == "AutoJoinHandler.JoinIfApplicable();");
        Assert.That(push, Is.GreaterThanOrEqualTo(0), "Rand.PushState");
        Assert.That(join, Is.GreaterThan(push + 1), "the constructors run before AutoJoinHandler.JoinIfApplicable");

        var block = statements[push + 1] as TryStatementSyntax;
        Assert.That(block, Is.Not.Null, "a try follows the push");
        Assert.That(block!.Block.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[]
        {
            "RuntimeHelpers.RunClassConstructor(typeof(CompCableConnection).TypeHandle);",
            "RuntimeHelpers.RunClassConstructor(typeof(QuestNode_Root_AncientSignalActivation).TypeHandle);"
        }));
        Assert.That(block.Finally!.Block.Statements.Select(s => Squash(s.ToString())),
            Is.EqualTo(new[] { "Rand.PopState();" }));
    }

    [Test]
    public void EveryMultiplayerLoadSetsTheRaidDelayBesideTheTickCaches()
    {
        var ctor = ClientSource.Root("MultiplayerGame.cs").DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "MultiplayerGame" && !c.Modifiers.Any(m => m.Text == "static"));
        var statements = ctor.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        var reset = statements.IndexOf("TickCaches.Reset();");
        Assert.That(reset, Is.GreaterThanOrEqualTo(0));
        Assert.That(statements[reset + 1],
            Is.EqualTo("QuestNode_Root_AncientSignalActivation.RaidDelayTicks=StartStatics.RaidDelayTicks;"));
    }
}
