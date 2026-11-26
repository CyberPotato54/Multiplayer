using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// What the census must never reach (addendum 3.5, determinism rules 3 and 4). The file is parsed with Roslyn, so a
// comment or a string literal that names a member never matches; only identifiers do.
[TestFixture]
public class CensusReadsTest
{
    private const string CensusFile = "AsyncTime/VisitLinkCensus.cs";

    private static readonly string[] Forbidden =
    [
        "OfPlayer", "IsPlayerHome", "IsColonist", "IsFreeColonist", "FreeColonists", "DangerRating", "CurrentMap",
        "RealPlayerFaction", "TicksGame", "session", "Prefs", "Rand", "Messages", "LetterStack", "ThingMaker", "GenSpawn",
    ];

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax Run() => ClientSource.Method(CensusFile, "VisitLinkCensus", "Run");

    [Test]
    public void CensusFile_ReadsNoForbiddenMember()
    {
        var identifiers = ClientSource.Root(CensusFile).DescendantTokens()
            .Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText).ToHashSet();

        // The scan sees the file's reads: the pawn list is one of them.
        Assert.That(identifiers, Does.Contain("AllPawnsSpawned"));
        Assert.That(identifiers.Intersect(Forbidden), Is.Empty);
    }

    // Rule 4: between ConstantTicker.Tick and Timer += 1 a synced call would send a command from every client, so the
    // census sets dontSync and gives the previous value back in a finally.
    [Test]
    public void Run_SetsDontSyncAndRestoresItInFinally()
    {
        var run = Run();
        var sets = run.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => Squash(a) == "Multiplayer.dontSync=true").ToList();
        Assert.That(sets, Has.Count.EqualTo(1));

        var guarded = run.DescendantNodes().OfType<TryStatementSyntax>()
            .Where(t => t.SpanStart > sets[0].SpanStart && t.Finally != null).ToList();
        Assert.That(guarded, Has.Count.EqualTo(1), "one try with a finally after the assignment");

        var restores = guarded[0].Finally!.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => Squash(a.Left) == "Multiplayer.dontSync").ToList();
        Assert.That(restores, Has.Count.EqualTo(1), "the finally assigns Multiplayer.dontSync");

        // The finally gives back the value read before the census set it, not a constant.
        var saved = Squash(restores[0].Right);
        var declarations = run.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Identifier.Text == saved).ToList();
        Assert.That(declarations, Has.Count.EqualTo(1), $"the local {saved}");
        Assert.That(Squash(declarations[0].Initializer!.Value), Is.EqualTo("Multiplayer.dontSync"));
        Assert.That(declarations[0].SpanStart, Is.LessThan(sets[0].SpanStart));

        // The rules run inside the guarded block.
        var census = run.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => Squash(i.Expression) == "VisitLinkRules.Census");
        Assert.That(guarded[0].Block.Span.Contains(census.Span), Is.True);
    }

    // Deviation 20: the census runs outside the try of TickTickable, so a fault is caught, logged and counted, and the
    // tick loop goes on.
    [Test]
    public void Run_CatchesLogsAndCountsAFault()
    {
        var run = Run();
        var census = run.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => Squash(i.Expression) == "VisitLinkRules.Census");
        var guarded = census.Ancestors().OfType<TryStatementSyntax>().First();
        Assert.That(guarded.Catches, Has.Count.EqualTo(1));
        var handler = guarded.Catches[0];
        Assert.That(handler.Declaration?.Type.ToString(), Is.EqualTo("Exception"));
        Assert.That(ClientSource.Calls(handler).Select(c => c.Replace(" ", "")), Does.Contain("MpLog.Error"));
        Assert.That(handler.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>().Select(Squash),
            Does.Contain("Stats.Faults++"));
        Assert.That(handler.DescendantNodes().OfType<ThrowStatementSyntax>(), Is.Empty, "the fault is not thrown on");
    }
}
