using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IDEO-4, colonies that already exist (v0.1.3 DLC small items): a postfix on Map.MapPostTick calls Notify_GameStarted for
/// the ideos of the ticking map's colony at the repair tick of its own clock. The tests read the syntax of the client file,
/// which this project cannot reference: what the patch targets, the order of its guards, and that it reads no viewer state.
/// </summary>
public class RitualObligationRepairTest
{
    private const string File = "Patches/RitualObligationRepair.cs";
    private const string Class = "RitualObligationRepair";

    private static string Squash(SyntaxNode node) =>
        string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static ClassDeclarationSyntax Patch() =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == Class);

    private static MethodDeclarationSyntax Postfix() => ClientSource.Method(File, Class, "Postfix");

    private static List<string> Guards() =>
        Postfix().Body!.Statements.OfType<IfStatementSyntax>().Select(s => Squash(s.Condition)).ToList();

    [Test]
    public void ThePatch_IsAPostfixOnMapPostTick()
    {
        Assert.That(string.Concat(Patch().AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c))), Is.EqualTo("[HarmonyPatch(typeof(Map),nameof(Map.MapPostTick))]"));
        var names = Patch().Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
        Assert.That(names, Does.Contain("Postfix").And.Not.Contain("Prefix").And.Not.Contain("Transpiler"));
    }

    [Test]
    public void TheFirstGuards_LeaveEveryGameThatIsNotAMultifactionClientAndEveryOtherTick()
    {
        var guards = Guards();

        Assert.That(guards[0], Is.EqualTo("Multiplayer.Client==null"));
        Assert.That(guards[1], Is.EqualTo("!Multiplayer.GameComp.multifaction"));
        Assert.That(guards[2], Is.EqualTo("AsyncTimeComp.tickingMap!=__instance"));
        Assert.That(guards[3], Does.Contain("ModsConfig.IdeologyActive").And.Contain("classicMode"));
        Assert.That(guards[4], Does.Contain("PlayerFactions.IsReal(faction)").And.Contain("MapRouting.IsHomeOf(__instance,faction)"));
        Assert.That(guards[5], Does.Contain("RitualRepairRule.IsRepairTick(").And.Contain("mapTicks"));
    }

    [Test]
    public void TheColony_IsTheOneInContext_AndTheClockIsTheMapsOwn()
    {
        var text = Squash(Postfix());

        Assert.That(text, Does.Contain("varfaction=Faction.OfPlayer;"));
        Assert.That(text, Does.Contain("__instance.AsyncTime().mapTicks"));
        Assert.That(text, Does.Contain("faction.ideos.AllIdeos"));
        Assert.That(text, Does.Contain("IdeoDialogBlind.NotifyGameStarted(ideo)"));
    }

    [Test]
    public void ThePatch_ReadsNoViewerState()
    {
        var text = Squash(Patch());

        Assert.That(text, Does.Not.Contain("Find.CurrentMap"));
        Assert.That(text, Does.Not.Contain("RealPlayerFaction"));
        Assert.That(text, Does.Not.Contain("Find.Selector"));
        Assert.That(text, Does.Not.Contain("Rand."));
        Assert.That(text, Does.Not.Contain("DateTime"));
    }

    [Test]
    public void AFailure_IsCaughtAndLoggedOnceWithTheMapAndTheTick()
    {
        var tries = Postfix().DescendantNodes().OfType<TryStatementSyntax>().ToList();
        Assert.That(tries, Has.Count.EqualTo(1));
        var catchText = Squash(tries[0].Catches.Single());
        Assert.That(catchText, Does.Contain("Log.Error").And.Contain("uniqueID").And.Contain("mapTicks"));
    }
}
