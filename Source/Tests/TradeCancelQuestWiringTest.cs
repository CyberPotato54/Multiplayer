using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// TRADE-1 (DLC audit 1118, round 2): vanilla Dialog_Trade.Close gives a quest-carrying trader's quest
// (TradeUtility.ReceiveQuestFromTrader when the trader pawn's mindState.hasQuest is set). The fork's inner Dialog_Trade
// is never on the window stack, so its Close runs only from the Cancel button while TradingWindow draws, on the
// clicking PC alone, and before this fix the HandleCancelTrade prefix let the original run there: that PC got the quest
// and its site, the others did not. The fix skips the original Close while a trade window draws and gives the quest
// inside the synced paths that end a trade session the way vanilla's Close does: CancelTradeSession (the Cancel button
// and the pausing-dialogs Cancel) and a successful MpTradeSession.TryExecute (Accept). The client cannot be referenced
// from this project, so these tests read its source. The statement lists are exact on purpose: this is sync-critical
// code, and a change to these shapes should come back through review.
[TestFixture]
public class TradeCancelQuestWiringTest
{
    private const string Ui = "Persistent/TradingUI.cs";
    private const string Session = "Persistent/Trading.cs";
    private const string Give = "GiveTraderQuest";
    private const string Receive = "TradeUtility.ReceiveQuestFromTrader";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Statements(BlockSyntax? body) =>
        body?.Statements.Select(s => Squash(s.ToString())).ToList() ?? [];

    private static bool HasSyncMethod(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() == "SyncMethod");

    private static string ClientRoot() => Path.GetDirectoryName(ClientSource.File("MultiplayerGame.cs"))!;

    // Every call in the client whose expression ends with the given name, as "file: Type.Method".
    private static List<string> CallersOf(string name)
    {
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ClientRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var expr = call.Expression.ToString();
                if (expr != name && !expr.EndsWith("." + name, StringComparison.Ordinal)) continue;

                var method = call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                var type = call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                found.Add($"{Path.GetRelativePath(ClientRoot(), file).Replace('\\', '/')}: {type}.{method}");
            }
        }

        return found;
    }

    [Test]
    public void ThePrefixPatchesTheInnerDialogsClose()
    {
        var patch = ClientSource.Root(Ui).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "HandleCancelTrade");
        var attribute = patch.AttributeLists.SelectMany(l => l.Attributes).Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(Squash(attribute.ArgumentList!.ToString()), Is.EqualTo("(typeof(Dialog_Trade),nameof(Dialog_Trade.Close))"));
    }

    // While a trade window draws, the Close the Cancel button calls flags the cancel, stops the slider drag the original
    // stops, and skips the original, so it never gives the quest on the clicking PC alone.
    [Test]
    public void ThePrefixSkipsTheLocalCloseWhileATradeWindowDraws()
    {
        var prefix = ClientSource.Method(Ui, "HandleCancelTrade", "Prefix");

        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"), "a bool prefix can skip the original");
        Assert.That(Statements(prefix.Body), Is.EqualTo(new[]
        {
            "if(TradingWindow.drawingTrade==null)returntrue;",
            "TradingWindow.cancelPressed=true;",
            "DragSliderManager.ForceStop();",
            "returnfalse;"
        }));
    }

    // The flag the prefix sets reaches every PC only through this send at the end of the draw.
    [Test]
    public void TheDrawSendsTheSyncedCancelWhenTheFlagIsSet()
    {
        var draw = ClientSource.Method(Ui, "TradingWindow", "DoWindowContents");
        var tries = draw.Body!.Statements.OfType<TryStatementSyntax>().ToList();

        Assert.That(tries, Has.Count.EqualTo(1), "DoWindowContents draws the trade inside one try");
        Assert.That(Statements(tries[0].Finally?.Block), Does.Contain("if(pressed&&Multiplayer.ShouldSync)CancelTradeSession(session);"));
    }

    // While a trade window draws, Accept's TryExecute goes to the synced TryExecute and returns false, so vanilla's
    // Accept never calls Close. If it returned true, that Close would reach the prefix and be sent as a Cancel.
    [Test]
    public void TheAcceptPrefixNeverLetsVanillaAcceptClose()
    {
        var prefix = ClientSource.Method(Ui, "TradeDealExecutePatch", "Prefix");

        Assert.That(prefix.ParameterList.Parameters.Select(p => Squash(p.ToString())),
            Has.None.Contains("__result"), "__result stays false");
        Assert.That(Statements(prefix.Body), Is.EqualTo(new[]
        {
            "if(TradingWindow.drawingTrade!=null){MpTradeSession.current.TryExecute();returnfalse;}",
            "returntrue;"
        }));
    }

    [Test]
    public void TheSyncedCancelGivesTheQuestAfterRemovingTheSession()
    {
        var cancel = ClientSource.Method(Ui, "TradingWindow", "CancelTradeSession");

        Assert.That(HasSyncMethod(cancel), Is.True, "CancelTradeSession is a SyncMethod");
        Assert.That(Statements(cancel.Body), Is.EqualTo(new[]
        {
            "if(session==null)return;",
            "Multiplayer.WorldComp.RemoveTradeSession(session);",
            $"session.{Give}();"
        }));
    }

    // Vanilla's Accept closes the dialog when TryExecute returns true, and that Close gives the quest.
    [Test]
    public void TheSyncedAcceptGivesTheQuestWhenTheDealExecutes()
    {
        var execute = ClientSource.Method(Session, "MpTradeSession", "TryExecute");

        Assert.That(HasSyncMethod(execute), Is.True, "TryExecute is a SyncMethod");
        var ifs = execute.Body!.Statements.OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) == "executed")
            .ToList();
        Assert.That(ifs, Has.Count.EqualTo(1), "TryExecute ends the session under if (executed)");
        Assert.That(ifs[0].Statement, Is.InstanceOf<BlockSyntax>());
        Assert.That(Statements((BlockSyntax)ifs[0].Statement), Is.EqualTo(new[]
        {
            "Multiplayer.WorldComp.RemoveTradeSession(this);",
            $"{Give}();"
        }));
    }

    // The quest goes to the negotiator's colony (its letter stack and archive), as in vanilla, even when another
    // player's command ends the session from the pausing-dialogs list.
    [Test]
    public void TheQuestIsGivenUnderTheNegotiatorsFaction()
    {
        var give = ClientSource.Method(Session, "MpTradeSession", Give);
        var statements = Statements(give.Body);

        Assert.That(statements.Take(3), Is.EqualTo(new[]
        {
            "if(traderisnotPawnpawn||pawn.mindStateisnot{hasQuest:true})return;",
            "varmap=playerNegotiator.Map;",
            "if(map==null)return;"
        }), "only a quest-carrying pawn trader, and only with the negotiator on a map");
        Assert.That(ClientSource.Calls(give).Select(Squash), Is.EqualTo(new[]
        {
            "map.PushFaction",
            Receive,
            "map.PopFaction"
        }));

        var receive = give.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == Receive);
        Assert.That(Squash(receive.ArgumentList.ToString()), Is.EqualTo("(pawn,playerNegotiator)"));

        var push = give.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "map.PushFaction");
        Assert.That(Squash(push.ArgumentList.ToString()), Is.EqualTo("(NegotiatorFaction)"));

        var tries = give.DescendantNodes().OfType<TryStatementSyntax>().ToList();
        Assert.That(tries, Has.Count.EqualTo(1), "the pop runs in a finally");
        Assert.That(Statements(tries[0].Finally?.Block), Is.EqualTo(new[] { "map.PopFaction();" }));
    }

    // No client code gives a trader's quest outside the synced session end.
    [Test]
    public void OnlyTheSyncedSessionEndGivesTheTradersQuest()
    {
        Assert.That(CallersOf("ReceiveQuestFromTrader"),
            Is.EqualTo(new[] { $"Persistent/Trading.cs: MpTradeSession.{Give}" }));
        Assert.That(CallersOf(Give).OrderBy(s => s, StringComparer.Ordinal), Is.EqualTo(new[]
        {
            "Persistent/Trading.cs: MpTradeSession.TryExecute",
            "Persistent/TradingUI.cs: TradingWindow.CancelTradeSession"
        }));
    }
}
