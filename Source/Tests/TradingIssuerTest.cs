using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// v0.1.2: only the players of the negotiator's faction act in a trade, as the window's gates allow (TradingUI,
/// Disable*ForOtherFactions). The fixture runs the session's real owner and two of its synced bodies through
/// SessionIssuer; the wiring test covers every synced entry point and the way a trade is opened.
/// </summary>
[TestFixture]
public class TradingIssuerTest
{
    private const string File = "Persistent/Trading.cs";
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() =>
        asm = IssuerArea.Compile(File, "Multiplayer.Client", "MpTradeSession",
            """
            public Pawn playerNegotiator;
            public bool giftMode;
            public MpTradeDeal deal;
            """,
            """
            namespace Multiplayer.Client
            {
                public enum UIShouldReset { None, Silent, Full }
                public class MpTradeDeal
                {
                    public System.Collections.Generic.List<RimWorld.Tradeable> tradeables = new System.Collections.Generic.List<RimWorld.Tradeable>();
                    public UIShouldReset uiShouldReset;
                }
            }
            namespace RimWorld { public class Tradeable : Transferable { public int countToTransfer; } }
            namespace Verse { public class Pawn { public RimWorld.Faction Faction; } }
            """,
            "NegotiatorFaction", "IssuerOwner", "Reset", "ToggleGiftMode", "MayOpenFor");

    [SetUp]
    public void Fresh() => IssuerArea.Reset(asm);

    private object Session(object? negotiatorFaction, bool withNegotiator = true)
    {
        var session = Activator.CreateInstance(asm.GetType("Multiplayer.Client.MpTradeSession")!)!;
        if (withNegotiator)
        {
            var pawn = Activator.CreateInstance(asm.GetType("Verse.Pawn")!)!;
            IssuerArea.Set(pawn, "Faction", negotiatorFaction);
            IssuerArea.Set(session, "playerNegotiator", pawn);
        }

        var deal = Activator.CreateInstance(asm.GetType("Multiplayer.Client.MpTradeDeal")!)!;
        IssuerArea.Set(session, "deal", deal);
        var list = (System.Collections.IList)IssuerArea.Get(deal, "tradeables")!;
        for (var i = 0; i < 2; i++)
        {
            var tradeable = Activator.CreateInstance(asm.GetType("RimWorld.Tradeable")!)!;
            IssuerArea.Set(tradeable, "countToTransfer", 3);
            list.Add(tradeable);
        }

        return session;
    }

    private static List<int> Counts(object session) =>
        ((System.Collections.IList)IssuerArea.Get(IssuerArea.Get(session, "deal")!, "tradeables")!)
        .Cast<object>().Select(t => (int)IssuerArea.Get(t, "countToTransfer")!).ToList();

    private static string ResetState(object session) =>
        IssuerArea.Get(IssuerArea.Get(session, "deal")!, "uiShouldReset")!.ToString()!;

    [Test]
    public void TheNegotiatorsFaction_ResetsTheTrade()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Counts(session), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(ResetState(session), Is.EqualTo("Silent"));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void TheNegotiatorsFaction_TogglesGiftMode()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "ToggleGiftMode");

        Assert.That(IssuerArea.Get(session, "giftMode"), Is.EqualTo(true));
        Assert.That(Counts(session), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void AnotherPlayerFaction_ChangesNothingAndLogsOnce()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "Reset");
        IssuerArea.Call(session, "ToggleGiftMode");

        Assert.That(Counts(session), Is.EqualTo(new[] { 3, 3 }));
        Assert.That(IssuerArea.Get(session, "giftMode"), Is.EqualTo(false));
        Assert.That(ResetState(session), Is.EqualTo("None"));
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(2), "one warning per refused command");
    }

    [Test]
    public void WithoutMultifaction_AnyIssuerActs()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "ToggleGiftMode");

        Assert.That(IssuerArea.Get(session, "giftMode"), Is.EqualTo(true));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void ATradeWithoutANegotiator_RefusesInMultifaction()
    {
        var session = Session(null, withNegotiator: false);
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Counts(session), Is.EqualTo(new[] { 3, 3 }), "a session without an owner refuses every sender");
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void EverySyncedEntryPoint_GoesThroughTheOwnerCheck()
    {
        IssuerArea.AssertSessionWiring(File, "MpTradeSession", "NegotiatorFaction", ["TryExecute", "Reset", "ToggleGiftMode"],
            new Dictionary<string, string>());

        // The one synced method of another class that takes the session: the pausing dialogs list lets every player cancel
        var cancel = ClientSource.Method("Persistent/TradingUI.cs", "TradingWindow", "CancelTradeSession");
        Assert.That(IssuerArea.FirstStatement(cancel), Is.EqualTo("if(session==null)return;"));
        Assert.That(cancel.ToString(), Does.Not.Contain("SessionIssuer"));

        Assert.That(IssuerArea.EntryPointsTouching("MpTradeSession"), Is.EquivalentTo(new[]
        {
            "Persistent/Trading.cs: MpTradeSession.TryExecute",
            "Persistent/Trading.cs: MpTradeSession.Reset",
            "Persistent/Trading.cs: MpTradeSession.ToggleGiftMode",
            "Persistent/TradingUI.cs: TradingWindow.CancelTradeSession",
        }));
    }

    private object Pawn(object? faction)
    {
        var pawn = Activator.CreateInstance(asm.GetType("Verse.Pawn")!)!;
        IssuerArea.Set(pawn, "Faction", faction);
        return pawn;
    }

    private bool MayOpenFor(object? negotiator) => (bool)IssuerArea.Static(asm, "Multiplayer.Client.MpTradeSession", "MayOpenFor", negotiator)!;

    [Test]
    public void MayOpenFor_AllowsANegotiatorOfTheSendersFaction()
    {
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        Assert.That(MayOpenFor(Pawn(IssuerArea.A(asm))), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void MayOpenFor_RefusesAnotherFactionsNegotiatorAndLogsOnce()
    {
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        Assert.That(MayOpenFor(Pawn(IssuerArea.A(asm))), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void MayOpenFor_RefusesANullNegotiatorWithOneWarningInEveryGame()
    {
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));
        Assert.That(MayOpenFor(null), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));

        IssuerArea.Reset(asm);
        Assert.That(MayOpenFor(null), Is.False, "no multifaction");
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void MayOpenFor_PassesWithoutMultifactionAndWithoutACommand()
    {
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));
        Assert.That(MayOpenFor(Pawn(IssuerArea.A(asm))), Is.True, "no multifaction");

        IssuerArea.Reset(asm);
        IssuerArea.Static(asm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetTicking(asm, IssuerArea.A(asm));
        Assert.That(MayOpenFor(Pawn(IssuerArea.B(asm))), Is.True, "no command executing");
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    // A command opens a trade through the Dialog_Trade constructor: the order of a pawn (TradeWithPawn, UseCommsConsole)
    // and the caravan's Trade and Offer gifts commands. The interface offers those for the player's own pawns and
    // caravans only, so the negotiator must be a pawn of the sender's faction. The simulation (ticking) is no command.
    [Test]
    public void OpeningATrade_NeedsANegotiatorOfTheSendersFaction()
    {
        var prefix = ClientSource.Method(File, "DialogTradeCtorPatch", "Prefix");
        var outer = (IfStatementSyntax)prefix.Body!.Statements[0];
        var branch = (BlockSyntax)outer.Statement;
        Assert.That(IssuerArea.Squash(outer.Condition.ToString()), Is.EqualTo("Multiplayer.ExecutingCmds||Multiplayer.Ticking"));
        Assert.That(IssuerArea.Squash(branch.Statements[0].ToString()),
            Is.EqualTo("if(!MpTradeSession.MayOpenFor(playerNegotiator))returnfalse;"));
        Assert.That(IssuerArea.Squash(branch.Statements[1].ToString()), Does.StartWith("MpTradeSessiontrade=MpTradeSession.TryCreate("));
    }
}
