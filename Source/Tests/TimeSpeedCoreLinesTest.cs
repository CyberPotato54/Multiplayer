using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Pins the three lines the mixed speed fix stands on, each by its exact shape, because this project cannot run the
// client: the body of StoredTimeSpeed, the Ideology guard around the role abilities, and the position of the async-off
// read in MapSetup. A wrong field, a wrong speed, an inverted or removed guard and a moved statement each fail one of
// these. TimeSpeedBracketWiringTest and TimestampFixerWiringTest pin the lines around them.
[TestFixture]
public class TimeSpeedCoreLinesTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void StoredTimeSpeed_IsTheWorldCompsOwnSyncedField_AndNothingElse()
    {
        var property = ClientSource.Root("AsyncTime/AsyncWorldTimeComp.cs").DescendantNodes()
            .OfType<PropertyDeclarationSyntax>().Where(p => p.Identifier.Text == "StoredTimeSpeed").ToList();

        Assert.That(property, Has.Count.EqualTo(1));
        Assert.That(property[0].Type.ToString(), Is.EqualTo("TimeSpeed"));
        Assert.That(property[0].AccessorList, Is.Null, "a read-only expression-bodied property, with no setter");
        Assert.That(Squash(property[0].ExpressionBody!.Expression.ToString()), Is.EqualTo("timeSpeedInt"),
            "the field the world command writes. The global speed is the viewer's, and DesiredTimeSpeed walks " +
            "Find.Maps, which holds a new map that has no comp yet");
    }

    [Test]
    public void StoredTimeSpeed_ReadsTheSameFieldTheWorldCommandWrites()
    {
        var comp = ClientSource.Root("AsyncTime/AsyncWorldTimeComp.cs");
        var desired = comp.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == "DesiredTimeSpeed");

        Assert.That(Squash(desired.ToString()), Does.Contain("set=>timeSpeedInt=value;"),
            "the setter that the world command and SetTimeEverywhere call writes the field StoredTimeSpeed reads");
        Assert.That(comp.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables).Count(v => v.Identifier.Text == "timeSpeedInt"),
            Is.EqualTo(1));
    }

    [Test]
    public void FixPawn_ShiftsRoleAbilities_OnlyUnderTheIdeologyGuard_AndOnlyWhenThereAreAny()
    {
        var method = ClientSource.Method("Patches/TimestampFixer.cs", "TimestampFixer", "FixPawn");
        var ifs = method.DescendantNodes().OfType<IfStatementSyntax>().ToList();

        var guard = ifs.Where(i => Squash(i.Condition.ToString()) == "ModsConfig.IdeologyActive").ToList();
        Assert.That(guard, Has.Count.EqualTo(1),
            "the guard reads ModsConfig.IdeologyActive as written: not inverted, not combined, not removed");
        Assert.That(guard[0].Else, Is.Null, "nothing runs when Ideology is off");
        Assert.That(guard[0].Ancestors().OfType<TryStatementSyntax>().Any(), Is.True, "the guard is inside the try");

        var body = Squash(guard[0].Statement.ToString());
        Assert.That(body, Does.Contain("varroleAbilities=p.Ideo?.GetRole(p)?.AbilitiesFor(p);"),
            "the pawn's own role, through null-safe reads, with the pawn's own abilities");
        Assert.That(body, Does.Contain("if(roleAbilities!=null)foreach(varabilityinroleAbilities)" +
                                       "ProcessExposable(ability);"),
            "a pawn with no ideo or role has no abilities to shift");

        var all = Squash(method.ToString());
        Assert.That(Regex.Matches(all, @"AbilitiesFor\(").Count, Is.EqualTo(1),
            "the role abilities are reached from the guard only");
        Assert.That(Regex.Matches(all, @"ProcessExposable\(").Count, Is.EqualTo(1),
            "and ProcessExposable is called from the guard only");
    }

    [Test]
    public void MapSetup_TheAsyncOffRead_FollowsTheSpeedChainAndPrecedesTheComp()
    {
        var method = ClientSource.Method("Patches/MapSetup.cs", "MapSetup", "CreateAsyncTimeCompForMap");
        var top = method.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        var chain = top.FindIndex(s => s.StartsWith("if(usingMapTimeFromSingleplayer)") && s.Contains("else"));
        var read = top.FindIndex(
            s => s.StartsWith("if(!Multiplayer.GameComp.asyncTime&&!usingMapTimeFromSingleplayer)"));
        var create = top.FindIndex(s => s.StartsWith("varasyncTimeCompForMap=newAsyncTimeComp("));

        Assert.That(chain, Is.GreaterThanOrEqualTo(0), "the singleplayer, from-tick-zero and default chain");
        Assert.That(read, Is.GreaterThanOrEqualTo(0), "the async-off read is a statement of the method body itself");
        Assert.That(read, Is.GreaterThan(chain),
            "the default branch of the chain assigns Paused, so a read above the chain is overwritten");
        Assert.That(create, Is.GreaterThan(read), "and the comp takes the speed after the read");
        Assert.That(top[read], Is.EqualTo(
            "if(!Multiplayer.GameComp.asyncTime&&!usingMapTimeFromSingleplayer)" +
            "startingTimeSpeed=Multiplayer.AsyncWorldTime.StoredTimeSpeed;"));
    }
}
