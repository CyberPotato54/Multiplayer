using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// v0.1.3: banish, the four abandon lambdas, abandon of a settlement, settle (two) and the settlement attack had no owner
/// check, so in a multifaction game a modified client of another colony could do them to what is not its own. Each now
/// carries <c>OwnedBy</c>, which the handler judges with <c>SessionIssuer.Allows</c>, the check the session commands of
/// v0.1.2 use, and only in a multifaction game (<c>SessionIssuer.Applies</c>), so a co-op game is unchanged. The files are
/// read as syntax.
/// </summary>
[TestFixture]
public class SyncOwnerCheckTest
{
    private const string Methods = "Syncing/Game/SyncMethods.cs";
    private const string Delegates = "Syncing/Game/SyncDelegates.cs";
    private const string Handler = "Syncing/Handler/SyncMethod.cs";
    private const string Owners = "Factions/CommandOwners.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> OwnedStatements(string file) =>
        ClientSource.Root(file).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == "OwnedBy")
            .Select(i => i.Ancestors().OfType<StatementSyntax>().First()).Select(s => Squash(s.ToString())).Distinct().ToList();

    [TestCase(Methods, "PawnBanishUtility", "Banish", "CommandOwners.OfPawn", 1)]
    [TestCase(Methods, "SettlementAbandonUtility", "Abandon", "CommandOwners.OfSettlement", 1)]
    [TestCase(Methods, "SettleInEmptyTileUtility", "Settle", "CommandOwners.OfCaravan", 1)]
    [TestCase(Methods, "SettleInExistingMapUtility", "Settle", "CommandOwners.OfMap", 1)]
    [TestCase(Methods, "SettlementUtility", "Attack", "CommandOwners.OfCaravan", 1)]
    [TestCase(Methods, "Building_ShipComputerCore", "TryLaunch", "CommandOwners.OfThingMap", 1)]
    [TestCase(Methods, "ShipUtility", "StartupHibernatingParts", "CommandOwners.OfFirstArgThingMap", 1)]
    [TestCase(Delegates, "CaravanAbandonOrBanishUtility", "TryAbandonOrBanishViaInterface", "CommandOwners.CaravanOfClosure", 2)]
    [TestCase(Delegates, "CaravanAbandonOrBanishUtility", "TryAbandonSpecificCountViaInterface", "CommandOwners.CaravanOfClosure", 2)]
    [TestCase(Delegates, "SettleInEmptyTileUtility", "SetupCamp", "CommandOwners.CaravanOfClosure", 1)]
    public void TheRegistration_HasAnOwnerCheck_ByTheOwnerOfWhatItActsOn(string file, string type, string method, string resolver, int count)
    {
        var hits = OwnedStatements(file).Where(s => s.Contains($"typeof({type})") && s.Contains($"nameof({type}.{method})")).ToList();

        hits.Count.Should().Be(count, $"{type}.{method}");
        hits.Should().OnlyContain(s => s.Contains(".OwnedBy(" + resolver + ")"), $"{type}.{method} judges {resolver}");
    }

    [Test]
    public void NoOtherRegistrationHasAnOwnerCheck_SoOtherCommandsAreUnchanged()
    {
        OwnedStatements(Methods).Count.Should().Be(7);
        OwnedStatements(Delegates).Count.Should().Be(5);
    }

    [Test]
    public void TheHandler_JudgesTheOwnerOnlyInAMultifactionGame_AfterTheReadsAndBeforeAnythingElseRefusesOrChanges()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Handler)));
        text.Should().Contain("publicSyncMethodOwnedBy(Func<object,object[],Faction>owner)");

        var handle = ClientSource.Method(Handler, "SyncMethod", "Handle");
        var statements = handle.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        var nullTest = statements.FindIndex(s => s.StartsWith("if(cancelIfAnyArgNull&&"));
        var owner = statements.FindIndex(s => s.Contains("ownerOf"));
        var sitter = statements.FindIndex(s => s.Contains("SitterGuard.Refuses(ToString())"));
        var cancelIf = statements.FindIndex(s => s.StartsWith("if(cancelIf!=null"));
        var invoke = statements.FindIndex(s => s.Contains("methodDelegate.Invoke"));

        owner.Should().BeGreaterThan(nullTest);
        owner.Should().BeLessThan(sitter);
        owner.Should().BeLessThan(cancelIf);
        owner.Should().BeLessThan(invoke);
        statements[owner].Should().Be("if(ownerOf!=null&&SessionIssuer.Applies&&!SessionIssuer.Allows(ownerOf(target,args),ToString()))return;");
    }

    [Test]
    public void TheOwnerOfADelegate_ComesFromTheClosureTarget_AndTheExtensionKeepsTheChain()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Handler)));
        text.Should().Contain("publicstaticISyncDelegateOwnedBy(thisISyncDelegatehandler,Func<object,object[],Faction>owner)");
    }

    [Test]
    public void TheOwners_AreTheFactionOfWhatTheCommandActsOn()
    {
        // the owner of a pawn and of a map parent is judged by running the compiled functions (CommandOwnersBehaviourTest);
        // the pins left here are the two that need no game type to run
        var text = Squash(File.ReadAllText(ClientSource.File(Owners)));

        text.Should().Contain("caravan.Faction");
        text.Should().Contain("MapRouting.OwnerOf(map)");
        text.Should().Contain("f.FieldType==typeof(Caravan)");
        text.Should().Contain("(Map)args[0]");
    }
}
