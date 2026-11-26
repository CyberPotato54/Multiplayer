using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// FactionRepeater.Template runs during load, before the world comp has its spectator faction, so the lookup of the
/// spectator faction id has to tolerate a missing world comp and a missing faction. The client cannot be referenced
/// from this project, so the test reads the method's syntax.
/// </summary>
public class FactionRepeaterGuardTest
{
    private const string File = "Factions/FactionRepeater.cs";

    [Test]
    public void Template_ReadsTheSpectatorIdThroughNullConditionals()
    {
        var template = ClientSource.Method(File, "FactionRepeater", "Template");
        var declarator = template.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Single(v => v.Identifier.Text == "spectatorId");

        Assert.That(declarator.Initializer!.Value.ToString().Replace(" ", ""),
            Is.EqualTo("Multiplayer.WorldComp?.spectatorFaction?.loadID"));
    }

    [Test]
    public void Template_SkipsNoFactionWhenThereIsNoSpectatorFaction()
    {
        var template = ClientSource.Method(File, "FactionRepeater", "Template");
        var skip = template.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString().Replace(" ", "") == "id==spectatorId");

        Assert.That(skip.Statement.ToString(), Does.Contain("continue"));
    }
}
