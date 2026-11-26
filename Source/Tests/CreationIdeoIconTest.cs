using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// A178: a colony creation that generates its ideoligion (FactionCreator.GenerateIdeo) left world/ideoManager with a
/// different iconDef and colorDef of the new ideoligion on every client, and nothing else different (rig rows R2-0 and
/// R2-1 on two builds; the owner's saved element with the creator's icon and colour hashes to the creator's checkpoint).
/// IdeoFoundation.RandomizeIcon hands the pick to LongEventHandler.ExecuteWhenFinished. The creation runs in a long event
/// that SeedLongEvents seeds, and the deferred pick ran after the event's Rand.PopState, in each client's own random
/// state. The client cannot be referenced from this project, so the tests read the syntax: the seeded long event is
/// known while it runs, and RandomizeIcon picks at once inside it, in the event's random state.
/// </summary>
public class CreationIdeoIconTest
{
    private const string File = "Patches/Seeds.cs";
    private const string IconPatch = "SeedIdeoIconInLongEvents";
    private const string Seeder = "SeedLongEvents";
    private const string Push = "SeededPush";

    private static string Squash(SyntaxNode node) =>
        string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static ClassDeclarationSyntax Class(string name) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);

    private static MethodDeclarationSyntax IconPrefix() => ClientSource.Method(File, IconPatch, "Prefix");

    [Test]
    public void APatchTargetsRandomizeIcon()
    {
        var attribute = Class(IconPatch).AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(Squash(attribute.ArgumentList!),
            Is.EqualTo("(typeof(IdeoFoundation),nameof(IdeoFoundation.RandomizeIcon))"));
    }

    [Test]
    public void ThePrefixTakesTheFoundationAndCanSkipTheOriginal()
    {
        var prefix = IconPrefix();

        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));
        Assert.That(prefix.ParameterList.Parameters.Select(Squash), Is.EqualTo(new[] { "IdeoFoundation__instance" }));
    }

    [Test]
    public void ThePrefixRunsTheOriginalOutsideASeededLongEventOnTheMainThread()
    {
        var first = IconPrefix().Body!.Statements.First() as IfStatementSyntax;

        Assert.That(first, Is.Not.Null, "the prefix starts with an if");
        Assert.That(Squash(first!.Condition).Split("||"), Is.EquivalentTo(new[]
        {
            "Multiplayer.Client==null",
            "!UnityData.IsInMainThread",
            "!SeedLongEvents.CurrentEventSeeded"
        }));
        Assert.That(Squash(first.Statement), Is.EqualTo("returntrue;"));
        Assert.That(first.Else, Is.Null);
    }

    [Test]
    public void ThePrefixPicksTheIconThenTheColourAtOnceAndSkipsTheDeferredPick()
    {
        var rest = IconPrefix().Body!.Statements.Skip(1).Select(Squash).ToList();

        Assert.That(rest, Is.EqualTo(new[]
        {
            "varideo=__instance.ideo;",
            "ideo.SetIcon(IdeoFoundation.GetRandomIconDef(ideo),IdeoFoundation.GetRandomColorDef(ideo));",
            "returnfalse;"
        }));
    }

    [Test]
    public void ThePrefixNeverDefersTheIcon()
    {
        Assert.That(ClientSource.Calls(IconPrefix()), Has.None.Contains("ExecuteWhenFinished"));
    }

    [Test]
    public void ASeededActionStartsWithAMarkedPushAndEndsWithThePop()
    {
        var text = Squash(ClientSource.Method(File, Seeder, "Prefix").Body!);

        Assert.That(text, Does.Contain("action=newSeededPush(seed).Push+action+Rand.PopState;"));
        Assert.That(text, Does.Contain("callback=newSeededPush(callbackSeed).Push+callback+Rand.PopState;"));
    }

    [Test]
    public void TheQueueingDrawsTheSameTwoSeedsAsBefore()
    {
        var prefix = ClientSource.Method(File, Seeder, "Prefix");
        var text = Squash(prefix.Body!);

        // One draw for the action, then one for the callback: the long events of a tick or a command keep their seeds.
        Assert.That(text.Split("Rand.Int").Length - 1, Is.EqualTo(2));
        Assert.That(text.IndexOf("varseed=Rand.Int;", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("varcallbackSeed=Rand.Int;", StringComparison.Ordinal)));
        Assert.That(prefix.DescendantNodes().OfType<LambdaExpressionSyntax>(), Is.Empty,
            "the push is a SeededPush, whose method marks the event");
    }

    [Test]
    public void TheMarkedPushPushesItsSeed()
    {
        var push = ClientSource.Method(File, Push, "Push");

        Assert.That(Squash(push), Does.Contain("Rand.PushState(seed)"));
        Assert.That(push.Ancestors().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text),
            Does.Contain(Seeder), "SeededPush is SeedLongEvents' own");
    }

    [Test]
    public void TheCurrentEventIsSeededWhenItsActionHoldsAMarkedPush()
    {
        var seeder = Class(Seeder);
        var property = seeder.Members.OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == "CurrentEventSeeded");
        var pushMethod = seeder.Members.OfType<FieldDeclarationSyntax>()
            .SelectMany(f => f.Declaration.Variables).Single(v => v.Identifier.Text == "PushMethod");

        Assert.That(property.Type.ToString(), Is.EqualTo("bool"));
        Assert.That(Squash(property), Does.Contain("LongEventHandler.currentEvent?.eventAction?.GetInvocationList()"));
        Assert.That(Squash(property), Does.Contain("d.Method==PushMethod"));
        Assert.That(Squash(pushMethod.Initializer!.Value),
            Is.EqualTo("AccessTools.Method(typeof(SeededPush),nameof(SeededPush.Push))"));
    }
}
