using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// OD2-ANIM-1. PawnColumnWorker_AnimalForage.SetValue and PawnColumnWorker_AnimalDig.SetValue write
// pawn.playerSettings.animalForage and animalDig (decompile RimWorld/PawnColumnWorker_AnimalForage.cs:30-33,
// PawnColumnWorker_AnimalDig.cs:30-33). Without a registration the Animals tab click changes the setting on the
// clicking PC only. The registrations sit next to the FollowDrafted and FollowFieldwork ones, in the same shape.
[TestFixture]
public class AnimalColumnsSyncTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static string Registration(string type) =>
        $"SyncMethod.Register(typeof({type}),nameof({type}.SetValue)).CancelIfAnyArgNull();";

    [Test]
    public void ForageAndDigColumns_AreSyncedLikeFollowDrafted()
    {
        var root = ClientSource.Root("Syncing/Game/SyncMethods.cs");
        var statements = root.DescendantNodes().OfType<ExpressionStatementSyntax>().ToList();

        MethodDeclarationSyntax? MethodOf(string type)
        {
            var matches = statements.Where(s => Squash(s.ToString()) == Registration(type)).ToList();
            Assert.That(matches, Has.Count.EqualTo(1), type);
            return matches[0].Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        }

        var followDrafted = MethodOf("PawnColumnWorker_FollowDrafted");
        Assert.That(followDrafted, Is.Not.Null);
        Assert.That(MethodOf("PawnColumnWorker_AnimalForage"), Is.SameAs(followDrafted));
        Assert.That(MethodOf("PawnColumnWorker_AnimalDig"), Is.SameAs(followDrafted));
    }
}
