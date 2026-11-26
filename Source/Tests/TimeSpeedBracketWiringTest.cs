using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Reads the client's source: this project cannot run the client. The rig's row for the mixed speed pair runs it.
[TestFixture]
public class TimeSpeedBracketWiringTest
{
    private const string WorldComp = "AsyncTime/AsyncWorldTimeComp.cs";
    private const string TickPatchFile = "Patches/TickPatch.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Statements(MethodDeclarationSyntax method) =>
        method.DescendantNodes().OfType<StatementSyntax>().Where(s => s is not BlockSyntax)
            .Select(s => Squash(s.ToString())).ToList();

    private static int Index(List<string> statements, string startsWith) =>
        statements.FindIndex(s => s.StartsWith(startsWith));

    [Test]
    public void PreContext_SavesTheInstalledSpeedBeforeInstallingTheWorldsSpeed()
    {
        var statements = Statements(ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "PreContext"));
        var save = Index(statements, "savedSpeeds.Save(Find.TickManager.curTimeSpeed)");
        var install = Index(statements, "Find.TickManager.CurTimeSpeed=DesiredTimeSpeed");

        Assert.That(save, Is.GreaterThanOrEqualTo(0), "the speed in force is saved");
        Assert.That(install, Is.GreaterThan(save), "and the save comes before the install");
    }

    [Test]
    public void PostContext_PutsTheSavedSpeedBack()
    {
        var text = Squash(ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "PostContext").ToString());

        Assert.That(text, Does.Contain("savedSpeeds.TryRestore(outvarsaved)"));
        Assert.That(text, Does.Contain("Find.TickManager.curTimeSpeed=saved"),
            "the field is written, because the property refuses writes while the player cannot control time");
    }

    [Test]
    public void ExposeData_WritesOneTimeSpeedNode_AndReadsNoViewerDependentSpeed()
    {
        var method = ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "ExposeData");
        var labels = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Scribe_Values.Look")
            .Select(i => i.ArgumentList.Arguments[1].ToString()).ToList();

        Assert.That(labels.Count(l => l == "\"timeSpeed\""), Is.EqualTo(1),
            "two Look calls under one label write two nodes and both read the first one back");
        Assert.That(Squash(method.ToString()), Does.Not.Contain("=Find.TickManager.CurTimeSpeed"),
            "a save must not read the global speed, which holds the viewer's speed between ticks");
    }

    [Test]
    public void TickPatchPostfix_InstallsTheViewedContextsSpeedBeforeItsMapGuard()
    {
        var postfix = Statements(ClientSource.Method(TickPatchFile, "TickPatch", "Postfix"));
        var install = Index(postfix, "InstallViewedSpeed()");
        var guard = Index(postfix, "if(Find.CurrentMap==null)");

        Assert.That(install, Is.GreaterThanOrEqualTo(0), "the postfix installs the viewed speed");
        Assert.That(guard, Is.GreaterThan(install),
            "and does it before the guard that skips a frame with no map in view");
        Assert.That(Index(postfix, "if(Multiplayer.Client==null||Find.CurrentMap==null)"), Is.EqualTo(-1));

        var method = ClientSource.Method(TickPatchFile, "TickPatch", "InstallViewedSpeed");
        Assert.That(Squash(method.ToString()), Does.Contain("Multiplayer.game==null"),
            "no game yet while the planet is shown: the postfix must return rather than throw");

        var worldIf = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "WorldRendererUtility.WorldSelected");
        Assert.That(Squash(worldIf.Statement.ToString()),
            Is.EqualTo("Find.TickManager.curTimeSpeed=Multiplayer.AsyncWorldTime.DesiredTimeSpeed;"),
            "the planet view reads the world's speed");
        Assert.That(Squash(worldIf.Else!.Statement.ToString()), Does.Contain("mapTime.DesiredTimeSpeed"),
            "a map view reads that map's speed");
        Assert.That(Squash(worldIf.Else.ToString()), Does.Contain("Find.CurrentMap?.AsyncTime()is{}mapTime"),
            "a map with no time comp yet is skipped");
    }

    [Test]
    public void ExposeData_InstallsTheLoadedSpeedWhenLoading()
    {
        var method = ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "ExposeData");
        var load = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => Squash(i.Condition.ToString()) == "Scribe.mode==LoadSaveMode.LoadingVars")
            .Select(i => Squash(i.Statement.ToString()));

        Assert.That(load, Has.Some.EqualTo("Find.TickManager.curTimeSpeed=timeSpeedInt;"));
    }

    [Test]
    public void MapSetup_ReadsNoViewerDependentSpeed_OutsideTheSingleplayerConversion()
    {
        // Map generation can run in a long event outside every time bracket, where the global speed is the viewer's.
        var method = ClientSource.Method("Patches/MapSetup.cs", "MapSetup", "CreateAsyncTimeCompForMap");
        var conversion = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "usingMapTimeFromSingleplayer");
        var outside = Squash(method.ToString()).Replace(Squash(conversion.ToString()), "");

        Assert.That(outside, Does.Not.Contain("CurTimeSpeed"));
        Assert.That(outside, Does.Contain("if(!Multiplayer.GameComp.asyncTime&&!usingMapTimeFromSingleplayer)" +
                                          "startingTimeSpeed=Multiplayer.AsyncWorldTime.StoredTimeSpeed;"));
    }
}
