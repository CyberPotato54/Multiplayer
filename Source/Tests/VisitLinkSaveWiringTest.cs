using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

// Tests cannot see the client, so these read its source with Roslyn (Task 18): where the visit link record is saved,
// in which Scribe modes it is written and read, which list goes under which label and into which slot of the record,
// and the admin switch with its save node.
[TestFixture]
public class VisitLinkSaveWiringTest
{
    private const string WorldComp = "Comp/World/MultiplayerWorldComp.cs";
    private const string GameComp = "Comp/Game/MultiplayerGameComp.cs";
    private const string LinkComp = "Comp/World/VisitLinkComp.cs";
    private const string SyncMethodsFile = "Syncing/Game/SyncMethods.cs";

    private static readonly string[] Labels =
        ["visitEdges", "visitDismissed", "visitDeclined", "visitHeld", "visitRequests"];

    // The comp's field and the codec record's slot behind each label, in the same order.
    private static readonly string[] Lists = ["edges", "dismissed", "declined", "held", "requests"];
    private static readonly string[] Slots = ["Edges", "Dismissed", "Declined", "Held", "Requests"];

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static VariableDeclaratorSyntax Field(string file, string type, string name)
    {
        var fields = ClientSource.Root(file).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == type)
            .SelectMany(f => f.Declaration.Variables).Where(v => v.Identifier.Text == name).ToList();
        Assert.That(fields, Has.Count.EqualTo(1), $"{type}.{name} in {file}");
        return fields[0];
    }

    private static string TypeOf(VariableDeclaratorSyntax field) =>
        ((VariableDeclarationSyntax)field.Parent!).Type.ToString();

    private static List<InvocationExpressionSyntax> Invocations(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == expression).ToList();

    private static bool UnderModeIf(SyntaxNode node, string mode) =>
        node.Ancestors().OfType<IfStatementSyntax>().Any(i =>
            Squash(i.Condition.ToString()).Contains($"Scribe.mode==LoadSaveMode.{mode}") &&
            i.Statement.DescendantNodesAndSelf().Contains(node));

    [Test]
    public void WorldComp_ExposesVisitLinks_AfterTheFactionData()
    {
        var field = Field(WorldComp, "MultiplayerWorldComp", "visitLinks");
        Assert.That(TypeOf(field), Is.EqualTo("VisitLinkComp"));
        Assert.That(field.Initializer, Is.Not.Null, "the comp exists on a new world");

        var calls = ClientSource.Calls(ClientSource.Method(WorldComp, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "visitLinks.Expose"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("ExposeFactionData"), Is.GreaterThanOrEqualTo(0));
        Assert.That(calls.IndexOf("visitLinks.Expose"), Is.GreaterThan(calls.IndexOf("ExposeFactionData")));
    }

    [Test]
    public void GameComp_SavesTheFlagWithForceSave_AndDefaultsTrue()
    {
        var field = Field(GameComp, "MultiplayerGameComp", "visitLink");
        Assert.That(TypeOf(field), Is.EqualTo("bool"));
        Assert.That(field.Initializer?.Value.ToString(), Is.EqualTo("true"));

        var expose = ClientSource.Method(GameComp, "MultiplayerGameComp", "ExposeData");
        var looks = Invocations(expose, "Scribe_Values.Look")
            .Where(i => i.ArgumentList.Arguments.Count > 0 &&
                        Squash(i.ArgumentList.Arguments[0].ToString()) == "refvisitLink")
            .ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refvisitLink", "\"visitLink\"", "true", "true" }));
        Assert.That(looks[0].Ancestors().OfType<IfStatementSyntax>(), Is.Empty, "the flag is looked at in every mode");
    }

    // SyncMethodAttribute (RimWorld.MultiplayerAPI 0.6.0) has no hostOnly field, so the switch is registered in
    // SyncMethods.Init with SetHostOnly, as Difficulty.CopyFrom is, and carries no attribute (a second registration).
    [Test]
    public void SetVisitLink_IsHostOnly()
    {
        var method = ClientSource.Method(GameComp, "MultiplayerGameComp", "SetVisitLink");
        Assert.That(method.ParameterList.Parameters.Select(p => p.Type!.ToString()), Is.EqualTo(new[] { "bool" }));
        Assert.That(method.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)), Is.True);
        Assert.That(method.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString()),
            Has.None.StartsWith("SyncMethod"));
        var assignments = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => Squash(a.ToString())).ToList();
        Assert.That(assignments, Is.EqualTo(new[] { "visitLink=on" }));

        var init = ClientSource.Method(SyncMethodsFile, "SyncMethods", "Init");
        var registrations = init.DescendantNodes().OfType<ExpressionStatementSyntax>()
            .Select(s => Squash(s.ToString()))
            .Where(s => s.Contains("nameof(MultiplayerGameComp.SetVisitLink)")).ToList();
        Assert.That(registrations, Is.EqualTo(new[]
        {
            "SyncMethod.Register(typeof(MultiplayerGameComp),nameof(MultiplayerGameComp.SetVisitLink)).SetHostOnly();",
        }));
    }

    [Test]
    public void VisitLinkComp_ExposesFiveNamedLists()
    {
        var expose = ClientSource.Method(LinkComp, "VisitLinkComp", "Expose");
        var literals = expose.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
            .Select(t => t.ValueText).ToList();
        foreach (var label in Labels)
            Assert.That(literals.Count(l => l == label), Is.EqualTo(1), label);

        var looks = Invocations(expose, "Scribe_Collections.Look");
        Assert.That(looks, Has.Count.EqualTo(5));
        var labelsInOrder = looks.Select(l => l.ArgumentList.Arguments[1].ToString().Trim('"')).ToList();
        Assert.That(labelsInOrder, Is.EqualTo(Labels));
        Assert.That(looks.Select(l => Squash(l.ArgumentList.Arguments[2].ToString())),
            Has.All.EqualTo("LookMode.Value"));

        // Each label looks at its own list, and the five lists are List<int> fields of the comp.
        var refs = looks.Select(l => Squash(l.ArgumentList.Arguments[0].ToString())).ToList();
        Assert.That(refs, Is.EqualTo(Lists.Select(l => "ref" + l)));
        foreach (var list in Lists)
            Assert.That(TypeOf(Field(LinkComp, "VisitLinkComp", list)), Is.EqualTo("List<int>"));
    }

    // Saving copies each list of the codec record into the field of the same name, so the label the list is saved
    // under is the record's slot of the same name.
    [Test]
    public void Expose_Saving_CopiesEachRecordListIntoItsField()
    {
        var expose = ClientSource.Method(LinkComp, "VisitLinkComp", "Expose");
        var saving = expose.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => Squash(i.Condition.ToString()) == "Scribe.mode==LoadSaveMode.Saving").ToList();
        Assert.That(saving, Has.Count.EqualTo(1));

        var locals = saving[0].Statement.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Select(v => Squash(v.ToString())).ToList();
        Assert.That(locals, Is.EqualTo(new[] { "saved=VisitLinkStateCodec.Write(State)" }));

        var assignments = saving[0].Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => Squash(a.ToString())).ToList();
        Assert.That(assignments, Is.EqualTo(Lists.Zip(Slots, (list, slot) => $"{list}=newList<int>(saved.{slot})")));
    }

    // LoadingVars hands each field to the record's slot of the same name, in the record's parameter order.
    [Test]
    public void Expose_LoadingVars_ReadsEachFieldIntoItsRecordSlot()
    {
        Assert.That(typeof(VisitLinkSaved).GetConstructors().Single().GetParameters().Select(p => p.Name),
            Is.EqualTo(Slots), "the record's parameter order");

        var expose = ClientSource.Method(LinkComp, "VisitLinkComp", "Expose");
        var creations = expose.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(o => o.Type.ToString() == "VisitLinkSaved").ToList();
        Assert.That(creations, Has.Count.EqualTo(1));
        Assert.That(UnderModeIf(creations[0], "LoadingVars"), Is.True);
        Assert.That(creations[0].ArgumentList!.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(Lists.Select(l => $"{l}?.ToArray()")));

        var args = Invocations(expose, "VisitLinkStateCodec.Read").Single().ArgumentList.Arguments;
        Assert.That(args, Has.Count.EqualTo(2));
        Assert.That(Squash(args[0].ToString()), Is.EqualTo("State"));
        Assert.That(args[1].Expression.Span, Is.EqualTo(creations[0].Span), "Read takes the record of the five fields");
    }

    [Test]
    public void Expose_ReadsOnlyInLoadingVarsAndWritesOnlyWhenSaving()
    {
        var expose = ClientSource.Method(LinkComp, "VisitLinkComp", "Expose");

        var reads = Invocations(expose, "VisitLinkStateCodec.Read");
        Assert.That(reads, Has.Count.EqualTo(1));
        Assert.That(reads.All(r => UnderModeIf(r, "LoadingVars")), Is.True, "Read sits under LoadingVars");
        Assert.That(reads.Any(r => UnderModeIf(r, "Saving")), Is.False);

        var writes = Invocations(expose, "VisitLinkStateCodec.Write");
        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes.All(w => UnderModeIf(w, "Saving")), Is.True, "Write sits under Saving");
        Assert.That(writes.Any(w => UnderModeIf(w, "LoadingVars")), Is.False);

        // The Read comes after the five lists were looked at.
        var lastLook = Invocations(expose, "Scribe_Collections.Look").Max(l => l.SpanStart);
        Assert.That(reads[0].SpanStart, Is.GreaterThan(lastLook));

        // No Read of the record anywhere else in the file.
        var all = Invocations(ClientSource.Root(LinkComp), "VisitLinkStateCodec.Read");
        Assert.That(all, Has.Count.EqualTo(1));
    }

    // In ResolvingCrossRefs and PostLoadInit Expose returns before it looks at a list: a list that reads empty there
    // must never reach the record.
    [Test]
    public void Expose_DoesNothingOutsideSavingAndLoadingVars()
    {
        var expose = ClientSource.Method(LinkComp, "VisitLinkComp", "Expose");
        var first = expose.Body!.Statements.First();
        Assert.That(first, Is.InstanceOf<IfStatementSyntax>());
        var guard = (IfStatementSyntax)first;
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        Assert.That(guard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), Is.Not.Empty);
        Assert.That(guard.Else, Is.Null);
    }

    [Test]
    public void VisitLinkComp_BuildsItsIndexOverItsState()
    {
        Assert.That(Squash(Field(LinkComp, "VisitLinkComp", "State").Initializer!.Value.ToString()),
            Is.EqualTo("new()"));
        var creations = ClientSource.Root(LinkComp).DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(o => o.Type.ToString() == "VisitLinkIndex").Select(o => Squash(o.ToString())).ToList();
        Assert.That(creations, Is.EqualTo(new[] { "newVisitLinkIndex(State)" }));
        var groupOf = ClientSource.Method(LinkComp, "VisitLinkComp", "GroupOf");
        Assert.That(ClientSource.Calls(groupOf).Select(Squash), Is.EqualTo(new[] { "Index.GroupOf" }));
    }
}
