using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// RIT-2 (#506, ported from #996 0d73a38e). Ritual gizmos of several ideoligions can be grouped, and a click on one
// clicks the others of its group first (Gizmo.alsoClickIfOtherInGroupClicked). In MP the first click's command creates
// the ritual session and the clicked ritual's command is rejected. The patch turns the group click off in MP. It is UI
// only; this test pins its target and body because the suite cannot run Harmony patches against the game.
[TestFixture]
public class RitualGizmoClickTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void OnlyTheClickedRitualGizmo_ClicksInMultiplayer()
    {
        var classes = ClientSource.Root("Persistent/RitualPatches.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == "RitualGizmoOnlyClickedOne").ToList();
        Assert.That(classes, Has.Count.EqualTo(1), "one class RitualGizmoOnlyClickedOne");

        var attributes = string.Join("\n", classes[0].AttributeLists.Select(a => a.ToString()));
        Assert.That(attributes, Does.Contain("typeof(Command_Ritual), MethodType.Constructor"));
        Assert.That(attributes, Does.Contain("typeof(Dictionary<string, Pawn>)"));

        var postfix = classes[0].Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Postfix");
        Assert.That(Squash(postfix.Body!.Statements.ToFullString()),
            Is.EqualTo("if(Multiplayer.Client!=null)__instance.alsoClickIfOtherInGroupClicked=false;"));
    }
}
