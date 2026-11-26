using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Vanilla's Accept (Dialog_Trade.DoWindowContents) calls Caravan.RecacheInventory on the negotiator's caravan when
// TradeDeal.TryExecute returned true and something was traded. That call resets the caravan's cached ImmobilizedByMass
// (kept for 60 ticks and read by the simulation), its cached days of food and its cached shuttle. In the fork the
// Accept prefix sends the synced MpTradeSession.TryExecute and vanilla's Accept body never runs, so the recache has to
// happen inside the synced call, where every PC runs it at the same point. The client cannot be referenced from this
// project, so these tests read its source.
[TestFixture]
public class TradeCaravanRecacheWiringTest
{
    private const string Session = "Persistent/Trading.cs";
    private const string Recache = "RecacheInventory";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static string ClientRoot() => Path.GetDirectoryName(ClientSource.File("MultiplayerGame.cs"))!;

    // The deal executes inside the try that sets the vanilla trade statics. The recache follows it there, before the
    // session is removed and before the trader's quest, as in vanilla (recache, then Close).
    [Test]
    public void TheSyncedAcceptRecachesTheNegotiatorsCaravanAfterADealThatTraded()
    {
        var execute = ClientSource.Method(Session, "MpTradeSession", "TryExecute");

        Assert.That(execute.AttributeLists.SelectMany(l => l.Attributes).Select(a => a.Name.ToString()),
            Does.Contain("SyncMethod"), "TryExecute is a SyncMethod");

        var tries = execute.Body!.Statements.OfType<TryStatementSyntax>().ToList();
        Assert.That(tries, Has.Count.EqualTo(1), "TryExecute runs the deal inside one try");
        Assert.That(tries[0].Block.Statements.Select(s => Squash(s.ToString())).TakeLast(2), Is.EqualTo(new[]
        {
            "executed=deal.TryExecute(outbooltraded);",
            $"if(executed&&traded)playerNegotiator.GetCaravan()?.{Recache}();"
        }));
    }

    // A recache outside a synced call would reset the cache on one PC only, and the simulation reads that cache.
    [Test]
    public void OnlyTheSyncedAcceptRecachesACaravanInventory()
    {
        var callers = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ClientRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (!call.Expression.ToString().EndsWith("." + Recache, StringComparison.Ordinal)) continue;

                var method = call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                var type = call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                callers.Add($"{Path.GetRelativePath(ClientRoot(), file).Replace('\\', '/')}: {type}.{method}");
            }
        }

        Assert.That(callers, Is.EqualTo(new[] { "Persistent/Trading.cs: MpTradeSession.TryExecute" }));
    }
}
