using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests.Harness;

/// The synced path of the harness verb queue-incident (R1 lane I2). Tests cannot reference the client or the driver,
/// so these read their source. The game has no synced way to queue an incident (no debug action calls
/// IncidentQueue.Add), so the client carries one debug-only synced method; a local Add on one PC would desync.
[TestFixture]
public class QueueIncidentWiringTest
{
    private const string ClientFile = "AsyncTime/QueuedIncidentDebug.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static string DriverFile(string name)
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Source", "HarnessDriver", name);
            if (File.Exists(path)) return File.ReadAllText(path);
        }

        Assert.Fail($"Source/HarnessDriver/{name} not found");
        return null!;
    }

    // One synced method, debug only (the server drops it unless the sender may use dev mode), static, taking ids and
    // the def. No Map or Thing argument, so it travels as a world command and runs in AsyncWorldTimeComp.ExecuteCmd
    // on every client.
    [Test]
    public void QueueIncident_IsTheOneDebugOnlySyncMethod_WithIdArguments()
    {
        var methods = ClientSource.Root(ClientFile).DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        var synced = methods.Where(m => m.AttributeLists.SelectMany(a => a.Attributes)
            .Any(a => a.Name.ToString() == "SyncMethod")).ToList();
        Assert.That(synced.Select(m => m.Identifier.Text), Is.EqualTo(new[] { "QueueIncident" }));

        var method = synced[0];
        var attribute = method.AttributeLists.SelectMany(a => a.Attributes).Single(a => a.Name.ToString() == "SyncMethod");
        Assert.That(Squash(attribute), Is.EqualTo("SyncMethod(debugOnly=true)"));
        Assert.That(method.Modifiers.Select(m => m.Text), Is.EquivalentTo(new[] { "public", "static" }));
        Assert.That(method.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(method.ParameterList.Parameters.Select(p => $"{p.Type} {p.Identifier.Text}"),
            Is.EqualTo(new[] { "int factionId", "int mapId", "int delayTicks", "IncidentDef def" }));
    }

    // The entry goes into the named faction's own queue (FactionWorldData). The installed Find.Storyteller has a
    // different owner in each command's context, so the method never reads it. Its parms are forced, so the fire does
    // not hang on the storyteller's settings, and its fire tick counts from the command's TicksGame;
    // IncidentQueueAddOnMapClock moves it onto the map's clock.
    [Test]
    public void QueueIncident_AddsAForcedEntryToTheFactionsOwnQueue()
    {
        var method = ClientSource.Method(ClientFile, "QueuedIncidentDebug", "QueueIncident");
        var body = Squash(method.Body!);
        Assert.That(body, Does.Contain("Multiplayer.WorldComp"));
        Assert.That(body, Does.Contain("factionData.TryGetValue(factionId,"));
        Assert.That(body, Does.Contain(".storyteller?.incidentQueue"));
        Assert.That(body, Does.Not.Contain("Find.Storyteller"));
        Assert.That(body, Does.Not.Contain("RealPlayerFaction"));
        Assert.That(body, Does.Contain("StorytellerUtility.DefaultParmsNow(def.category,map)"));
        Assert.That(body, Does.Contain("parms.forced=true;"));

        var adds = ClientSource.Calls(method).Where(c => c.EndsWith(".Add")).ToList();
        Assert.That(adds, Is.EqualTo(new[] { "queue.Add" }));
        var add = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "queue.Add");
        Assert.That(Squash(add.ArgumentList), Is.EqualTo("(def,Find.TickManager.TicksGame+delayTicks,parms)"));
        Assert.That(Squash(add.ArgumentList.Arguments[1]), Does.Not.Contain("mapTicks"),
            "the Add prefix moves the fire tick; doing it here too would move it twice");
    }

    // The delay is added to TicksGame, so the method refuses a negative delay and one past the cap. The driver's
    // refusal (DlcChecks.MaxQueueDelay) holds the same number, so a delay the driver takes is one the method takes.
    [Test]
    public void QueueIncident_RefusesADelayPastTheCap_AndTheDriverHoldsTheSameCap()
    {
        var method = ClientSource.Method(ClientFile, "QueuedIncidentDebug", "QueueIncident");
        var guard = method.Body!.Statements.OfType<IfStatementSyntax>().First();
        Assert.That(Squash(guard.Condition), Is.EqualTo("def==null||delayTicks<0||delayTicks>MaxDelayTicks"));
        Assert.That(Squash(guard.Statement), Is.EqualTo("return;"));

        var cap = ClientSource.Root(ClientFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Modifiers.Any(m => m.Text == "const"))
            .SelectMany(f => f.Declaration.Variables).Single(v => v.Identifier.Text == "MaxDelayTicks");
        var value = (int)((LiteralExpressionSyntax)cap.Initializer!.Value).Token.Value!;
        Assert.That(value, Is.EqualTo(Multiplayer.Harness.Shared.DlcChecks.MaxQueueDelay));
        Assert.That(value, Is.GreaterThan(0).And.LessThan(int.MaxValue / 2), "TicksGame + delay stays in range");
    }

    // harbinger-check (R-INCIDENT-ROUTE): one debug-only synced method without arguments, so it travels as a world
    // command. It only moves the world's next harbinger check; the check runs in the world's own tick under the
    // spectator, so the row sees the same picker and queue as a natural check. The driver reads the picker's cursor by
    // name, so a control build without the field reads none and still builds.
    [Test]
    public void HarbingerCheck_IsADebugOnlySyncMethod_ThatOnlyMovesTheCheckTick()
    {
        const string file = "AsyncTime/HarbingerCheckDebug.cs";
        var method = ClientSource.Method(file, "HarbingerCheckDebug", "CheckNow");
        var attribute = method.AttributeLists.SelectMany(a => a.Attributes).Single(a => a.Name.ToString() == "SyncMethod");
        Assert.That(Squash(attribute), Is.EqualTo("SyncMethod(debugOnly=true)"));
        Assert.That(method.Modifiers.Select(m => m.Text), Is.EquivalentTo(new[] { "public", "static" }));
        Assert.That(method.ParameterList.Parameters, Is.Empty);

        var body = Squash(method.Body!);
        Assert.That(body, Does.Contain("anomaly.nextHarbingerTreeCheckTick=Find.TickManager.TicksGame-1;"));
        Assert.That(body, Does.Not.Contain("TrySpawnHarbingerTrees"));
        Assert.That(body, Does.Not.Contain("incidentQueue"));

        var mp = DriverFile("Mp.cs");
        Assert.That(mp, Does.Contain("Multiplayer.Client.AsyncTime.HarbingerCheckDebug.CheckNow()"));
        Assert.That(mp, Does.Contain("GetField(\"incidentRouteCursor\")"));
        Assert.That(mp, Does.Not.Contain(".incidentRouteCursor"), "read by name only");
        var verbs = DriverFile("DevActionVerbs.cs");
        Assert.That(verbs, Does.Contain("Mp.ForceHarbingerCheck();"));
        Assert.That(verbs, Does.Contain("case \"route-cursor\":"));
        Assert.That(DriverFile("Verbs.cs"), Does.Contain("[\"harbinger-check\"] = runner => new HarbingerCheckVerb(runner)"));
    }

    // The driver reaches the method only through Mp, and its verb sends it once per step.
    [Test]
    public void Driver_SendsThroughTheSyncedMethod_AndReadsTheQueue()
    {
        var mp = DriverFile("Mp.cs");
        Assert.That(mp, Does.Contain("Multiplayer.Client.AsyncTime.QueuedIncidentDebug.QueueIncident(factionId, mapId, delayTicks, def)"));
        Assert.That(mp, Does.Not.Contain("incidentQueue.Add("), "a local Add on one PC desyncs");

        var verbs = DriverFile("DevActionVerbs.cs");
        Assert.That(verbs, Does.Contain("Mp.QueueIncident("));
        Assert.That(verbs, Does.Contain("case \"queue\":"));
        Assert.That(verbs, Does.Contain("case \"map-ticks\":"));

        var table = DriverFile("Verbs.cs");
        Assert.That(table, Does.Contain("[\"queue-incident\"] = runner => new QueueIncidentVerb(runner)"));
    }
}
