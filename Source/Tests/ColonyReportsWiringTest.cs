using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin what the report hooks may do.
// ReportGateTest runs the rules and the line builders; DistressCommandsTest runs the server side.
[TestFixture]
public class ColonyReportsWiringTest
{
    private const string Reports = "Factions/ColonyReports.cs";
    private const string DeathHook = "Factions/ColonyDeathReportHook.cs";

    private static string Text(string path) => File.ReadAllText(ClientSource.File(path));

    private static string HarmonyTarget(string path, string type) =>
        ClientSource.Root(path).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type).AttributeLists.ToString();

    [Test]
    public void TheIncidentHook_IsAPostfixOnTryExecute_ThatOnlyCallsTheReporter()
    {
        Assert.That(HarmonyTarget(Reports, "ColonyReportsIncidentHook"),
            Does.Contain("typeof(IncidentWorker)").And.Contain("nameof(IncidentWorker.TryExecute)"));
        var postfix = ClientSource.Method(Reports, "ColonyReportsIncidentHook", "Postfix");
        Assert.That(postfix.ParameterList.Parameters.Select(p => p.Identifier.Text),
            Is.EqualTo(new[] { "__instance", "parms", "__result" }));
        Assert.That(ClientSource.Calls(postfix), Is.EqualTo(new[] { "ColonyReports.OnIncident" }));
    }

    [Test]
    public void TheDeathHook_IsAPostfixOnTheLetterStack_ThatOnlyCallsTheReporter()
    {
        var attribute = HarmonyTarget(DeathHook, "ColonyDeathReportHook");
        Assert.That(attribute, Does.Contain("typeof(LetterStack)").And.Contain("nameof(LetterStack.ReceiveLetter)"));
        Assert.That(attribute, Does.Contain("typeof(Letter), typeof(string), typeof(int), typeof(bool)"));
        var postfix = ClientSource.Method(DeathHook, "ColonyDeathReportHook", "Postfix");
        Assert.That(ClientSource.Calls(postfix), Is.EqualTo(new[] { "ColonyReports.OnDeathLetter" }));
    }

    [Test]
    public void TheHooks_SendNothing_TheSendIsInOneMethodThatAFlushPatchCalls()
    {
        var text = Text(Reports);
        var sends = ClientSource.Root(Reports).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Multiplayer.Client.Send").ToList();
        Assert.That(sends, Has.Count.EqualTo(1));
        Assert.That(sends[0].ArgumentList.Arguments.ToString(), Does.StartWith("ClientChatPacket.Create("));

        var owner = sends[0].Ancestors().OfType<MethodDeclarationSyntax>().First();
        Assert.That(owner.Identifier.Text, Is.EqualTo("OnFrame"));

        Assert.That(ClientSource.Calls(ClientSource.Method(Reports, "ColonyReports", "OnIncident")),
            Has.None.Contains("Send"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Reports, "ColonyReports", "OnDeathLetter")),
            Has.None.Contains("Send"));

        Assert.That(HarmonyTarget(Reports, "ColonyReportsFlushHook"), Does.Contain("nameof(TickManager.TickManagerUpdate)"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Reports, "ColonyReportsFlushHook", "Postfix")),
            Is.EqualTo(new[] { "ColonyReports.OnFrame" }));
        Assert.That(text, Does.Contain("MaxPerFrame = 2"));
        Assert.That(text, Does.Contain("DistressGapSeconds = 30f"));
    }

    [Test]
    public void EveryBody_IsGuardedByTheNamedChecks()
    {
        var reporting = ClientSource.Method(Reports, "ColonyReports", "Reporting").ToString();
        foreach (var guard in new[]
                 {
                     "TickPatch.Simulating", "ConnectionStateEnum.ClientPlaying", "ConnectedToStandaloneServer",
                     "Multiplayer.IsReplay", "session.desynced", "spectatorFaction", "Multiplayer.RealPlayerFaction"
                 })
            Assert.That(reporting, Does.Contain(guard));

        var incident = ClientSource.Method(Reports, "ColonyReports", "OnIncident").ToString();
        Assert.That(incident, Does.Contain("MapRouting.OwnerOf(map)"));
        Assert.That(incident, Does.Contain("Multiplayer.RealPlayerFaction"));
        Assert.That(incident, Does.Contain("IncidentCategoryDefOf.ThreatBig"));
        Assert.That(incident, Does.Contain("Reporting()"));
        Assert.That(incident, Does.Contain("ReportLines.KindOf(worker.def.defName"));
        Assert.That(incident, Does.Contain("ReportLines.Distress("));

        var death = ClientSource.Method(Reports, "ColonyReports", "OnDeathLetter").ToString();
        Assert.That(death, Does.Contain("LetterDefOf.Death"));
        Assert.That(death, Does.Contain("pawn.IsColonist"));
        Assert.That(death, Does.Contain("ReportLines.Death(pawn.thingIDNumber)"));
        Assert.That(death, Does.Contain("Multiplayer.RealPlayerFaction"));
        Assert.That(death, Does.Contain("Reporting()"));
        Assert.That(death, Does.Contain("ReportLines.Death("));
    }

    [Test]
    public void EveryBodyThatRunsInATick_CatchesAndLogsTheTypeOnly()
    {
        foreach (var name in new[] { "OnIncident", "OnDeathLetter", "OnFrame" })
        {
            var method = ClientSource.Method(Reports, "ColonyReports", name);
            var catches = method.DescendantNodes().OfType<CatchClauseSyntax>().ToList();
            Assert.That(catches, Has.Count.EqualTo(1), name);
            Assert.That(catches[0].Block.ToString(), Does.Contain("Log.Warning(e.GetType().Name)"), name);
        }
    }

    [Test]
    public void TheReporterFile_IsInterfaceOnly()
    {
        InterfaceOnly.AssertClean(Reports);
    }

    [Test]
    public void TheDeathHookFile_HoldsNoBannedWordExceptThePatchTargetsName()
    {
        var violations = InterfaceOnly.Violations(Text(DeathHook));
        Assert.That(violations, Has.All.StartWith("a letter receive"));
        Assert.That(violations, Is.Not.Empty, "the guard still reads the file, and the target name is the one hit");
    }

    [Test]
    public void TheReporter_NamesNoTranslationKey_AndTheLinesComeFromTheBuilders()
    {
        var text = Text(Reports);
        Assert.That(text, Does.Not.Contain("Translate("));
        Assert.That(text, Does.Not.Contain("\"/distress"));
        Assert.That(text, Does.Not.Contain("\"/report"));
        Assert.That(Regex.Matches(text, "ReportLines\\.").Count, Is.EqualTo(3), "KindOf, Distress and Death");
    }
}
