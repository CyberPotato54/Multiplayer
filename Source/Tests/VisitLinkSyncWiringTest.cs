using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Tests cannot see the client, so these read its source with Roslyn (Task 24): the three synced intent methods of the
// visit link, the serializer entry that resolves their target, the faction they read and the rules they call. The
// fourth method, SetVisitLink, is host only and registered in SyncMethods.Init (Task 18, deviation 33).
[TestFixture]
public class VisitLinkSyncWiringTest
{
    private const string LinkComp = "Comp/World/VisitLinkComp.cs";
    private const string GameComp = "Comp/Game/MultiplayerGameComp.cs";
    private const string SyncMethodsFile = "Syncing/Game/SyncMethods.cs";
    private const string SyncDictFile = "Syncing/Dict/SyncDictMultiplayer.cs";
    private const string CensusFile = "AsyncTime/VisitLinkCensus.cs";

    private static readonly string[] Three = ["EndLink", "KeepLink", "LinkAgain"];

    // The sender check and the writer of each method, in the order they run.
    private static readonly Dictionary<string, (string Check, string Writer)> Rules = new()
    {
        ["EndLink"] = ("VisitLinkRules.CanEnd", "VisitLinkRules.RequestEnd"),
        ["KeepLink"] = ("VisitLinkRules.CanKeep", "VisitLinkRules.Keep"),
        ["LinkAgain"] = ("VisitLinkRules.CanKeep", "VisitLinkRules.LinkAgain"),
    };

    // The squashed text of each method's sender check, of its refusal's condition and of its writer call. The host
    // comes from the host map, the acting faction is the command's, and the key is (host map, visitor faction).
    private static readonly Dictionary<string, (string Check, string Refusal, string Writer)> Texts = new()
    {
        ["EndLink"] = ("VisitLinkRules.CanEnd(hostFactionId,visitorFactionId,Faction.OfPlayer.loadID)", "by==0",
            "VisitLinkRules.RequestEnd(State,newVisitKey(hostMapId,visitorFactionId),by)"),
        ["KeepLink"] = ("VisitLinkRules.CanKeep(hostFactionId,Faction.OfPlayer.loadID)",
            "!VisitLinkRules.CanKeep(hostFactionId,Faction.OfPlayer.loadID)",
            "VisitLinkRules.Keep(State,newVisitKey(hostMapId,visitorFactionId))"),
        ["LinkAgain"] = ("VisitLinkRules.CanKeep(hostFactionId,Faction.OfPlayer.loadID)",
            "!VisitLinkRules.CanKeep(hostFactionId,Faction.OfPlayer.loadID)",
            "VisitLinkRules.LinkAgain(State,newVisitKey(hostMapId,visitorFactionId))"),
    };

    // The first statement of each method: a host map that is gone ends the call before any check or log line.
    private const string HostGate = "if(!HostFactionOf(hostMapId,outvarhostFactionId))return;";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static List<InvocationExpressionSyntax> Invocations(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => Squash(i.Expression) == expression)
            .ToList();

    private static IEnumerable<string> AttributeNames(MemberDeclarationSyntax member) =>
        member.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString());

    private static bool IsSyncMethod(AttributeSyntax attribute) =>
        attribute.Name.ToString() is "SyncMethod" or "SyncMethodAttribute" or "API.SyncMethod" or
            "Multiplayer.API.SyncMethod";

    private static IEnumerable<string> Identifiers(SyntaxNode node) =>
        node.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text);

    [Test]
    public void FourMethods_AreSyncMethods()
    {
        // VisitLinkComp: exactly the three intent methods carry the attribute, a plain one, on public instance methods
        // that take the pair's host map id and visitor faction id.
        var methods = ClientSource.Root(LinkComp).DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        var synced = methods.Where(m => m.AttributeLists.SelectMany(a => a.Attributes).Any(IsSyncMethod)).ToList();
        Assert.That(synced.Select(m => m.Identifier.Text), Is.EquivalentTo(Three));
        foreach (var method in synced)
        {
            var name = method.Identifier.Text;
            Assert.That(method.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text,
                Is.EqualTo("VisitLinkComp"), name);
            var attribute = method.AttributeLists.SelectMany(a => a.Attributes).Single(IsSyncMethod);
            Assert.That(attribute.ArgumentList?.Arguments ?? default, Is.Empty, $"{name}: no debugOnly, no context");
            Assert.That(method.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)), Is.True, name);
            Assert.That(method.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)), Is.False, name);
            Assert.That(method.ReturnType.ToString(), Is.EqualTo("void"), name);
            Assert.That(method.ParameterList.Parameters.Select(p => $"{p.Type} {p.Identifier.Text}"),
                Is.EqualTo(new[] { "int hostMapId", "int visitorFactionId" }), name);
        }

        // SetVisitLink: no attribute, one registration in SyncMethods.Init with SetHostOnly, as
        // VisitLinkSaveWiringTest.SetVisitLink_IsHostOnly reads it.
        var setVisitLink = ClientSource.Method(GameComp, "MultiplayerGameComp", "SetVisitLink");
        Assert.That(AttributeNames(setVisitLink), Has.None.StartsWith("SyncMethod"));
        var init = ClientSource.Method(SyncMethodsFile, "SyncMethods", "Init");
        var statements = init.DescendantNodes().OfType<ExpressionStatementSyntax>().ToList();
        Assert.That(statements.Select(Squash).Where(s => s.Contains("nameof(MultiplayerGameComp.SetVisitLink)")),
            Is.EqualTo(new[]
            {
                "SyncMethod.Register(typeof(MultiplayerGameComp),nameof(MultiplayerGameComp.SetVisitLink))" +
                ".SetHostOnly();",
            }));

        // The three are not host only: no statement of Init names them or their type, so no SetHostOnly reaches them.
        var named = statements.Where(s => Identifiers(s).Any(i => Three.Contains(i) || i == "VisitLinkComp"))
            .Select(Squash).ToList();
        Assert.That(named, Is.Empty);
    }

    [Test]
    public void SerializerEntry_ExistsForVisitLinkComp()
    {
        var root = ClientSource.Root(SyncDictFile);
        var writers = root.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>()
            .Where(l => l.ParameterList.Parameters.Count == 2 &&
                        l.ParameterList.Parameters[1].Type?.ToString() == "VisitLinkComp")
            .ToList();
        Assert.That(writers, Has.Count.EqualTo(1));
        var writer = writers[0];
        Assert.That(writer.ParameterList.Parameters[0].Type?.ToString(), Is.EqualTo("ByteWriter"));
        Assert.That(writer.Block, Is.Not.Null);
        Assert.That(writer.Block!.Statements, Is.Empty, "the target is the world's one comp, so nothing is written");

        // The writer and its reader are the two parts of one element of the dictionary's initializer.
        var element = writer.Parent as InitializerExpressionSyntax;
        Assert.That(element, Is.Not.Null);
        Assert.That(element!.IsKind(SyntaxKind.ComplexElementInitializerExpression), Is.True);
        Assert.That(element.Expressions, Has.Count.EqualTo(2), "no implicit flag");
        Assert.That(element.Expressions[0], Is.SameAs(writer));
        var reader = element.Expressions[1] as ParenthesizedLambdaExpressionSyntax;
        Assert.That(reader, Is.Not.Null);
        Assert.That(reader!.ParameterList.Parameters.Select(p => p.Type?.ToString()),
            Is.EqualTo(new[] { "ByteReader" }));
        Assert.That(reader.ExpressionBody, Is.Not.Null);
        Assert.That(Squash(reader.ExpressionBody!), Is.EqualTo("Multiplayer.WorldComp.visitLinks"));

        // It sits in the same initializer as the MultiplayerGameComp entry.
        var gameEntry = root.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>()
            .Single(l => l.ParameterList.Parameters.Count == 2 &&
                         l.ParameterList.Parameters[1].Type?.ToString() == "MultiplayerGameComp");
        Assert.That(element.Parent, Is.SameAs(gameEntry.Parent!.Parent));
    }

    // Each method runs as a world command with the command's faction pushed, so Faction.OfPlayer is the sender's
    // faction. Multiplayer.RealPlayerFaction is the local client's and differs by client.
    [Test]
    public void Handlers_ReadTheCommandFaction_NotTheLocalOne()
    {
        foreach (var name in Three)
        {
            var method = ClientSource.Method(LinkComp, "VisitLinkComp", name);
            var identifiers = Identifiers(method).ToList();
            Assert.That(identifiers, Does.Contain("OfPlayer"), name);
            Assert.That(identifiers, Does.Not.Contain("RealPlayerFaction"), name);
        }

        Assert.That(Identifiers(ClientSource.Root(LinkComp)), Does.Not.Contain("RealPlayerFaction"));
    }

    // Each method asks the rules whether the sender may act and then calls the rules' writer. A refusal counts
    // Stats.SenderRefused and logs VL6 in a branch that leaves before the writer. The call texts pin the arguments
    // and the refusal's condition, so an inverted condition, swapped factions, a swapped key or a sender read as the
    // host fails here (the Task 24 review's mutants M7 to M11). A host map that is gone ends the call without a log
    // line (M12), and the intent writers leave Revision alone (M13): only the census changes a group.
    [Test]
    public void Handlers_CallTheRulesWritersAndLogTheRefusal()
    {
        foreach (var (name, (check, writerName)) in Rules)
        {
            var method = ClientSource.Method(LinkComp, "VisitLinkComp", name);
            var texts = Texts[name];

            var checks = Invocations(method, check);
            Assert.That(checks, Has.Count.EqualTo(1), $"{name}: {check}");
            var writers = Invocations(method, writerName);
            Assert.That(writers, Has.Count.EqualTo(1), $"{name}: {writerName}");
            Assert.That(writers[0].SpanStart, Is.GreaterThan(checks[0].SpanStart), $"{name}: the check comes first");
            Assert.That(Squash(writers[0].ArgumentList.Arguments[0]), Is.EqualTo("State"), $"{name}: the record");
            Assert.That(Squash(checks[0]), Is.EqualTo(texts.Check), $"{name}: the sender check's arguments");
            Assert.That(Squash(writers[0]), Is.EqualTo(texts.Writer), $"{name}: the writer's arguments");

            // The other writers are not called here.
            foreach (var other in Rules.Values.Select(r => r.Writer).Where(w => w != writerName))
                Assert.That(Invocations(method, other), Is.Empty, $"{name}: {other}");

            var logs = Invocations(method, "MpLog.Log")
                .Where(l => Squash(l.ArgumentList) == "(VisitLinkLog.SenderNotInPair)").ToList();
            Assert.That(logs, Has.Count.EqualTo(1), $"{name}: one VL6 line");
            var branch = logs[0].Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
            Assert.That(branch, Is.Not.Null, $"{name}: the log sits in a branch");
            Assert.That(branch!.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), Is.Not.Empty,
                $"{name}: the refusal leaves");
            Assert.That(branch.Statement.DescendantNodesAndSelf().Contains(writers[0]), Is.False,
                $"{name}: the writer is not in the refusal");
            Assert.That(branch.Statement.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>().Select(Squash),
                Is.EqualTo(new[] { "VisitLinkCensus.Stats.SenderRefused++" }), $"{name}: the refusal is counted");
            Assert.That(branch.Statement.SpanStart, Is.GreaterThan(checks[0].SpanStart),
                $"{name}: the refusal follows the check");
            Assert.That(Squash(branch.Condition), Is.EqualTo(texts.Refusal), $"{name}: the refusal's condition");

            // The body: the gate on the host map, for EndLink the local that holds the check's result, the refusal,
            // and the writer as the last statement, outside every branch.
            var statements = method.Body!.Statements;
            Assert.That(statements, Has.Count.EqualTo(name == "EndLink" ? 4 : 3), $"{name}: the statements");
            Assert.That(Squash(statements[0]), Is.EqualTo(HostGate), $"{name}: a gone host map ends the call first");
            Assert.That(statements[statements.Count - 2], Is.SameAs(branch), $"{name}: the refusal");
            Assert.That((statements[statements.Count - 1] as ExpressionStatementSyntax)?.Expression,
                Is.SameAs(writers[0]), $"{name}: the writer runs after the refusal, unconditionally");
            if (name == "EndLink")
            {
                // by is declared from the check and read only by the refusal's condition and the writer.
                var declarator = (statements[1] as LocalDeclarationStatementSyntax)?.Declaration.Variables.Single();
                Assert.That(declarator?.Identifier.Text, Is.EqualTo("by"), $"{name}: the local of the check");
                Assert.That(declarator!.Initializer?.Value, Is.SameAs(checks[0]), $"{name}: by holds the check");
                Assert.That(Identifiers(method).Count(i => i == "by"), Is.EqualTo(2),
                    $"{name}: by is read by the condition and the writer only");
            }

            Assert.That(Identifiers(method), Does.Not.Contain("Revision"), $"{name}: the intent leaves Revision alone");
        }

        // HostFactionOf: the loadID of the host map's parent faction, read inside the loop over Find.Maps, or -1 for
        // a map without one; false after the loop, so a gone map ends the call before the refusal's log line.
        var hostFactionOf = ClientSource.Method(LinkComp, "VisitLinkComp", "HostFactionOf");
        var body = hostFactionOf.Body!.Statements;
        Assert.That(body, Has.Count.EqualTo(3), "HostFactionOf: the loop and the two statements after it");
        var loop = body[0] as ForEachStatementSyntax;
        Assert.That(loop, Is.Not.Null, "HostFactionOf: the loop comes first");
        Assert.That(Squash(loop!.Expression), Is.EqualTo("Find.Maps"));
        Assert.That(loop.Identifier.Text, Is.EqualTo("map"));
        Assert.That((loop.Statement as BlockSyntax)?.Statements.Select(Squash).ToArray(), Is.EqualTo(new[]
        {
            "if(map.uniqueID!=hostMapId)continue;", "hostFactionId=map.ParentFaction?.loadID??-1;", "returntrue;",
        }), "HostFactionOf: the matching map gives its parent faction");
        Assert.That(body.Skip(1).Select(Squash).ToArray(), Is.EqualTo(new[] { "hostFactionId=-1;", "returnfalse;" }),
            "HostFactionOf: a gone map gives false");

        // The counter belongs to one load, as the others do.
        var reset = ClientSource.Method(CensusFile, "Stats", "Reset");
        Assert.That(Identifiers(reset), Does.Contain("SenderRefused"));
    }
}
