using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// v0.1.2: only the players of the caravan's faction change or accept a caravan split. The split window now matches:
/// for another faction's player it is read-only except for Cancel, which the pausing dialogs list leaves to everyone
/// since a split pauses every map.
/// </summary>
[TestFixture]
public class CaravanSplittingIssuerTest
{
    private const string File = "Persistent/CaravanSplittingSession.cs";
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() =>
        asm = IssuerArea.Compile(File, "Multiplayer.Client.Persistent", "CaravanSplittingSession",
            """
            private Caravan caravan;
            private List<TransferableOneWay> transferables = new List<TransferableOneWay>();
            public bool uiDirty;
            """,
            "namespace RimWorld { public class TransferableOneWay : Transferable { } }",
            "Caravan", "IssuerOwner", "ResetSplittingSession");

    [SetUp]
    public void Fresh() => IssuerArea.Reset(asm);

    private object Session(object owner)
    {
        var session = Activator.CreateInstance(asm.GetType("Multiplayer.Client.Persistent.CaravanSplittingSession")!)!;
        var caravan = Activator.CreateInstance(asm.GetType("RimWorld.Planet.Caravan")!)!;
        IssuerArea.Set(caravan, "Faction", owner);
        IssuerArea.Set(session, "caravan", caravan);
        var tr = Activator.CreateInstance(asm.GetType("RimWorld.TransferableOneWay")!)!;
        tr.GetType().GetProperty("CountToTransfer")!.SetValue(tr, 4);
        ((System.Collections.IList)IssuerArea.Get(session, "transferables")!).Add(tr);
        return session;
    }

    private static int Count(object session)
    {
        var tr = ((System.Collections.IList)IssuerArea.Get(session, "transferables")!)[0]!;
        return (int)tr.GetType().GetProperty("CountToTransfer")!.GetValue(tr)!;
    }

    private object SessionWithoutCaravan()
    {
        var session = Activator.CreateInstance(asm.GetType("Multiplayer.Client.Persistent.CaravanSplittingSession")!)!;
        var tr = Activator.CreateInstance(asm.GetType("RimWorld.TransferableOneWay")!)!;
        tr.GetType().GetProperty("CountToTransfer")!.SetValue(tr, 4);
        ((System.Collections.IList)IssuerArea.Get(session, "transferables")!).Add(tr);
        return session;
    }

    [Test]
    public void TheCaravansFaction_ResetsTheSplit()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "ResetSplittingSession");

        Assert.That(Count(session), Is.EqualTo(0));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(true));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void AnotherPlayerFaction_ChangesNothingAndLogsOnce()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "ResetSplittingSession");

        Assert.That(Count(session), Is.EqualTo(4));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(false));
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void WithoutMultifaction_AnyIssuerActs()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "ResetSplittingSession");

        Assert.That(Count(session), Is.EqualTo(0));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void ACaravanThatIsGone_RefusesInMultifaction()
    {
        var session = SessionWithoutCaravan();
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "ResetSplittingSession");

        Assert.That(Count(session), Is.EqualTo(4), "a session without an owner refuses every sender");
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(false));
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void EverySyncedEntryPoint_GoesThroughTheOwnerCheck()
    {
        IssuerArea.AssertSessionWiring(File, "CaravanSplittingSession", "Caravan?.Faction",
            ["AcceptSplitSession", "ResetSplittingSession"],
            new Dictionary<string, string>
            {
                ["CancelSplittingSession"] =
                    "a split pauses every map, and the window's own Cancel button is enabled for every player (the list only opens the window)",
            });

        var create = ClientSource.Method("Persistent/CaravanSplittingPatches.cs", "CancelDialogSplitCaravanCtor",
            "CreateSplittingSession");
        Assert.That(IssuerArea.FirstStatement(create),
            Is.EqualTo("if(!SessionIssuer.Allows(caravan?.Faction,\"Caravansplitting\"))return;"));
        // A caravan the command names but the game no longer has is not split, in a single faction game too
        Assert.That(IssuerArea.Squash(create.Body!.Statements[1].ToString()), Is.EqualTo("if(caravan==null)return;"));

        Assert.That(IssuerArea.EntryPointsTouching("CaravanSplittingSession"), Is.EquivalentTo(new[]
        {
            "Persistent/CaravanSplittingSession.cs: CaravanSplittingSession.CancelSplittingSession",
            "Persistent/CaravanSplittingSession.cs: CaravanSplittingSession.ResetSplittingSession",
            "Persistent/CaravanSplittingSession.cs: CaravanSplittingSession.AcceptSplitSession",
        }));
    }

    // The window allows what the check allows: Accept, Reset and the counts only for the caravan's faction
    [Test]
    public void TheSplitWindow_IsReadOnlyForOtherFactionsExceptCancel()
    {
        const string proxy = "Persistent/CaravanSplittingProxy.cs";
        var contents = IssuerArea.Squash(ClientSource.Method(proxy, "CaravanSplittingProxy", "DoWindowContents").ToString());
        Assert.That(contents, Does.Contain("varmayAct=session?.Caravan?.Faction==Multiplayer.RealPlayerFaction;"));
        Assert.That(contents, Does.Contain("DoBottomButtons(rect2,mayAct);"));
        foreach (var widget in new[] { "pawnsTransfer", "itemsTransfer", "foodAndMedicineTransfer" })
            Assert.That(contents, Does.Contain($"{widget}.readOnly=!mayAct;"), widget);

        var buttons = ClientSource.Method(proxy, "CaravanSplittingProxy", "DoBottomButtons");
        var calls = buttons.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Widgets.ButtonText").ToList();
        string Args(string label) => IssuerArea.Squash(calls.Single(c => c.ToString().Contains(label)).ArgumentList.ToString());
        Assert.That(Args("AcceptButton"), Does.EndWith(",true,false,mayAct)"));
        Assert.That(Args("ResetButton"), Does.EndWith(",true,false,mayAct)"));
        Assert.That(Args("CancelButton"), Does.EndWith(",true,false)"));
    }
}
