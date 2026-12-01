using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// v0.1.2: only the players of the faction a transporter loading session was opened for act in it, as the window's gates
/// allow (TransporterLoadingPatches, Disable*ForOtherFactions). The fixture runs the session's real owner and Reset
/// through SessionIssuer; the wiring test covers every synced entry point and the last test pins the controls the
/// window gates.
/// </summary>
[TestFixture]
public class TransporterLoadingIssuerTest
{
    private const string File = "Persistent/TransporterLoadingSession.cs";
    private const string Patches = "Persistent/TransporterLoadingPatches.cs";
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() =>
        asm = IssuerArea.Compile(File, "Multiplayer.Client", "TransporterLoading",
            """
            public Faction faction;
            public List<TransferableOneWay> transferables = new List<TransferableOneWay>();
            public bool uiDirty;
            """,
            "namespace RimWorld { public class TransferableOneWay : Transferable { } }",
            "IssuerOwner", "Reset");

    [SetUp]
    public void Fresh() => IssuerArea.Reset(asm);

    private object Session(object? owner)
    {
        var session = Activator.CreateInstance(asm.GetType("Multiplayer.Client.TransporterLoading")!)!;
        IssuerArea.Set(session, "faction", owner);
        var tr = Activator.CreateInstance(asm.GetType("RimWorld.TransferableOneWay")!)!;
        tr.GetType().GetProperty("CountToTransfer")!.SetValue(tr, 5);
        ((System.Collections.IList)IssuerArea.Get(session, "transferables")!).Add(tr);
        return session;
    }

    private static int Count(object session)
    {
        var tr = ((System.Collections.IList)IssuerArea.Get(session, "transferables")!)[0]!;
        return (int)tr.GetType().GetProperty("CountToTransfer")!.GetValue(tr)!;
    }

    [Test]
    public void TheLoadingsFaction_ResetsTheCounts()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Count(session), Is.EqualTo(0));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(true));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void AnotherPlayerFaction_ChangesNothingAndLogsOnce()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Count(session), Is.EqualTo(5));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(false));
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void WithoutMultifaction_AnyIssuerActs()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Count(session), Is.EqualTo(0));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void EverySyncedEntryPoint_GoesThroughTheOwnerCheck()
    {
        IssuerArea.AssertSessionWiring(File, "TransporterLoading", "faction", ["TryAccept", "Reset"],
            new Dictionary<string, string>
            {
                ["DebugTryLoadInstantly"] = "debug only: the server takes it only from dev mode players",
                ["Remove"] = "the pausing dialogs list lets every player cancel a session that pauses the map",
            });

        Assert.That(IssuerArea.EntryPointsTouching("TransporterLoading"), Is.EquivalentTo(new[]
        {
            "Persistent/TransporterLoadingSession.cs: TransporterLoading.TryAccept",
            "Persistent/TransporterLoadingSession.cs: TransporterLoading.DebugTryLoadInstantly",
            "Persistent/TransporterLoadingSession.cs: TransporterLoading.Reset",
            "Persistent/TransporterLoadingSession.cs: TransporterLoading.Remove",
        }));
    }

    // ---- The pods a session is opened on (TransporterLoadingOpenRule) ----
    // 188a5827 said opening needs no check. That held for who owns the session (the sender) and not for the pods the
    // command names: the Load gizmo is offered for the player's own pods only, so a command on other pods is refused.

    private const string OpenRuleStandIns = """
        namespace Verse
        {
            public class ThingWithComps { public RimWorld.Faction Faction; public Map Map; }

            public partial class Map
            {
                public MapPawns mapPawns = new MapPawns();
                public RimWorld.Faction owner;
            }

            public class MapPawns
            {
                public List<Pawn> spawned = new List<Pawn>();
                public List<Pawn> SpawnedPawnsInFaction(RimWorld.Faction faction) => spawned.Where(p => p.Faction == faction).ToList();
            }

            public class Pawn
            {
                public RimWorld.Faction Faction;
                public bool IsFreeColonist;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting
            {
                public static RimWorld.Faction OwnerOf(Verse.Map map) => map?.owner;
            }
        }

        namespace RimWorld
        {
            public class CompTransporter { public Verse.ThingWithComps parent; }
        }

        namespace Probe
        {
            public static class Pods
            {
                public static RimWorld.CompTransporter Of(RimWorld.Faction faction) =>
                    new RimWorld.CompTransporter { parent = new Verse.ThingWithComps { Faction = faction } };

                public static RimWorld.CompTransporter WithoutBuilding() => new RimWorld.CompTransporter();

                public static List<RimWorld.CompTransporter> List(params RimWorld.CompTransporter[] pods) => pods.ToList();

                public static bool Allows(List<RimWorld.CompTransporter> pods) =>
                    global::Multiplayer.Client.Persistent.TransporterLoadingOpenRule.Allows(pods);

                public static string Reason(RimWorld.CompTransporter pod, RimWorld.Faction local) =>
                    global::Multiplayer.Client.Persistent.TransporterLoadingOpenRule.DisabledReason(pod, local);

                public static Verse.Map MapOwnedBy(RimWorld.Faction owner) => new Verse.Map { owner = owner };

                public static void AddPawn(Verse.Map map, RimWorld.Faction faction, bool colonist) =>
                    map.mapPawns.spawned.Add(new Verse.Pawn { Faction = faction, IsFreeColonist = colonist });

                public static RimWorld.CompTransporter On(RimWorld.Faction faction, Verse.Map map) =>
                    new RimWorld.CompTransporter { parent = new Verse.ThingWithComps { Faction = faction, Map = map } };
            }
        }
        """;

    private Assembly openAsm = null!;

    [OneTimeSetUp]
    public void CompileTheOpenRule() =>
        openAsm = ClientCompile.Compile("TransporterLoadingOpenRuleUnderTest",
            ["Persistent/TransporterLoadingOpenRule.cs", "Persistent/FactionOnMap.cs", "Persistent/SessionIssuer.cs"], IssuerArea.StandIns(OpenRuleStandIns));

    private object Pod(object? faction) => IssuerArea.Static(openAsm, "Probe.Pods", "Of", faction)!;

    private object Pods(params object[] pods)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(openAsm.GetType("RimWorld.CompTransporter")!))!;
        foreach (var pod in pods) list.Add(pod);
        return list;
    }

    private bool OpenAllows(object? pods) => (bool)IssuerArea.Static(openAsm, "Probe.Pods", "Allows", pods)!;

    [Test]
    public void Opening_AllowsTheSendersOwnPods()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));

        Assert.That(OpenAllows(Pods(Pod(IssuerArea.A(openAsm)), Pod(IssuerArea.A(openAsm)))), Is.True);
        Assert.That(IssuerArea.Warnings(openAsm), Is.Empty);
    }

    [Test]
    public void Opening_RefusesAnotherFactionsPodsAndLogsOnce()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.B(openAsm));

        Assert.That(OpenAllows(Pods(Pod(IssuerArea.A(openAsm)))), Is.False);
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void Opening_RefusesAMixedListAndLogsOnce()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));

        Assert.That(OpenAllows(Pods(Pod(IssuerArea.A(openAsm)), Pod(IssuerArea.B(openAsm)), Pod(IssuerArea.B(openAsm)))), Is.False);
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void Opening_RefusesNullEmptyAndBuildinglessListsWithoutThrowing()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));

        Assert.That(OpenAllows(null), Is.False);
        Assert.That(OpenAllows(Pods()), Is.False);
        Assert.That(OpenAllows(Pods(IssuerArea.Static(openAsm, "Probe.Pods", "WithoutBuilding")!)), Is.False);
        Assert.That(OpenAllows(Pods((object)null!)), Is.False);
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(4));
    }

    [Test]
    public void Opening_PassesWithoutMultifactionAndWithoutACommand()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.SetIssuer(openAsm, IssuerArea.B(openAsm));
        Assert.That(OpenAllows(Pods(Pod(IssuerArea.A(openAsm)))), Is.True, "no multifaction");

        IssuerArea.Reset(openAsm);
        IssuerArea.Static(openAsm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetTicking(openAsm, IssuerArea.A(openAsm));
        Assert.That(OpenAllows(Pods(Pod(IssuerArea.B(openAsm)))), Is.True, "no command executing");
        Assert.That(IssuerArea.Warnings(openAsm), Is.Empty);
    }

    private object MapOwnedBy(object? owner) => IssuerArea.Static(openAsm, "Probe.Pods", "MapOwnedBy", owner)!;

    private void AddPawn(object map, object faction, bool colonist) =>
        IssuerArea.Static(openAsm, "Probe.Pods", "AddPawn", map, faction, colonist);

    private object PodOn(object? faction, object? map) => IssuerArea.Static(openAsm, "Probe.Pods", "On", faction, map)!;

    private string? Reason(object pod, object? local) => (string?)IssuerArea.Static(openAsm, "Probe.Pods", "Reason", pod, local);

    private const string OtherColony = "This transport pod belongs to another colony.";
    private const string NobodyOnMap = "Your colony has nobody on this map.";

    // A pod or shuttle with no faction (a quest or permit shuttle) shows its Load gizmo to everyone in vanilla
    // (CompShuttle.ShowLoadingGizmos), so a colony that is on its map may load it and nobody else.
    [Test]
    public void ANoFactionPod_OnTheSendersOwnMap_Passes()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));

        Assert.That(OpenAllows(Pods(PodOn(null, MapOwnedBy(IssuerArea.A(openAsm))))), Is.True);
        Assert.That(IssuerArea.Warnings(openAsm), Is.Empty);
    }

    [Test]
    public void ANoFactionPod_OnAMapWhereTheSenderHasASpawnedFreeColonist_Passes()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));
        var map = MapOwnedBy(IssuerArea.B(openAsm));
        AddPawn(map, IssuerArea.A(openAsm), true);

        Assert.That(OpenAllows(Pods(PodOn(null, map))), Is.True);
        Assert.That(IssuerArea.Warnings(openAsm), Is.Empty);
    }

    [Test]
    public void ANoFactionPod_OnAnotherColonysMapWithoutTheSender_IsRefusedWithOneWarning()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));
        var map = MapOwnedBy(IssuerArea.B(openAsm));
        // Another faction's colonist and a pawn of the sender that is no free colonist do not count
        AddPawn(map, IssuerArea.B(openAsm), true);
        AddPawn(map, IssuerArea.A(openAsm), false);

        Assert.That(OpenAllows(Pods(PodOn(null, map))), Is.False);
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void ANoFactionPod_WithoutAMap_IsRefusedWithoutThrowing()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));

        Assert.That(OpenAllows(Pods(PodOn(null, null))), Is.False);
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void ANoFactionPod_OfACommandWithAnUnknownOrNonPlayerFaction_IsRefused()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Static(openAsm, "Probe.Issuer", "SetMultifaction", true);
        var map = MapOwnedBy(IssuerArea.Raiders(openAsm));
        AddPawn(map, IssuerArea.Raiders(openAsm), true);
        IssuerArea.SetExecuting(openAsm, 13, IssuerArea.A(openAsm));
        Assert.That(OpenAllows(Pods(PodOn(null, map))), Is.False, "a non-player faction");
        IssuerArea.SetExecuting(openAsm, 999, IssuerArea.A(openAsm));
        Assert.That(OpenAllows(Pods(PodOn(null, map))), Is.False, "an id no faction has");
    }

    [Test]
    public void AMixedList_OfTheSendersPodAndANoFactionPodOnItsMap_Passes()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.Multifaction(openAsm, IssuerArea.A(openAsm));
        var map = MapOwnedBy(IssuerArea.A(openAsm));

        Assert.That(OpenAllows(Pods(PodOn(IssuerArea.A(openAsm), map), PodOn(null, map))), Is.True);
        Assert.That(OpenAllows(Pods(PodOn(IssuerArea.A(openAsm), map), PodOn(IssuerArea.B(openAsm), map))), Is.False,
            "another colony's pod is still refused");
        Assert.That(IssuerArea.Warnings(openAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void ANoFactionPod_PassesWithoutMultifactionAndWithoutACommand()
    {
        IssuerArea.Reset(openAsm);
        IssuerArea.SetIssuer(openAsm, IssuerArea.B(openAsm));
        Assert.That(OpenAllows(Pods(PodOn(null, null))), Is.True, "no multifaction");

        IssuerArea.Reset(openAsm);
        IssuerArea.Static(openAsm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetTicking(openAsm, IssuerArea.A(openAsm));
        Assert.That(OpenAllows(Pods(PodOn(null, null))), Is.True, "no command executing");
        Assert.That(IssuerArea.Warnings(openAsm), Is.Empty);
    }

    [Test]
    public void TheLoadGizmo_HasTheRightReasonForEachCase()
    {
        IssuerArea.Reset(openAsm);
        var a = IssuerArea.A(openAsm);
        var b = IssuerArea.B(openAsm);

        Assert.That(Reason(Pod(b), a), Is.Null, "single faction game: nothing changes");
        Assert.That(Reason(PodOn(null, MapOwnedBy(b)), a), Is.Null, "single faction game: nothing changes");
        IssuerArea.Static(openAsm, "Probe.Issuer", "SetMultifaction", true);
        Assert.That(Reason(Pod(a), a), Is.Null);
        Assert.That(Reason(Pod(b), a), Is.EqualTo(OtherColony));
        var mine = MapOwnedBy(a);
        Assert.That(Reason(PodOn(null, mine), a), Is.Null, "no faction, on the player's own map");
        var visited = MapOwnedBy(b);
        Assert.That(Reason(PodOn(null, visited), a), Is.EqualTo(NobodyOnMap));
        AddPawn(visited, a, true);
        Assert.That(Reason(PodOn(null, visited), a), Is.Null, "no faction, a colonist of the player is there");
        Assert.That(Reason(PodOn(null, null), a), Is.EqualTo(NobodyOnMap), "no faction and no map");
        IssuerArea.SetClient(openAsm, null);
        Assert.That(Reason(Pod(b), a), Is.Null, "without the multiplayer client nothing changes");
    }

    // The way a command opens a loading session is the constructor patch, which EntryPointsTouching cannot see: the
    // rule is its first statement in the command branch, and the gizmo is gated by the two patches that use the rule.
    [Test]
    public void TheConstructorPatch_StartsWithTheOpenRule_AndTheGizmoGateUsesIt()
    {
        var prefix = ClientSource.Method(Patches, "DialogLoadTransportersCtorPatch", "Prefix");
        var branch = prefix.Body!.Statements.OfType<IfStatementSyntax>().Single(i =>
            IssuerArea.Squash(i.Condition.ToString()) == "Multiplayer.ExecutingCmds||Multiplayer.Ticking");
        Assert.That(IssuerArea.Squash(((BlockSyntax)branch.Statement).Statements[0].ToString()),
            Is.EqualTo("if(!TransporterLoadingOpenRule.Allows(transporters))return;"));

        var gate = IssuerArea.Squash(ClientSource.Root("Persistent/TransporterLoadingGate.cs").ToString());
        Assert.That(gate, Does.Contain("TransporterLoadingOpenRule.DisabledReason(__instance,Multiplayer.RealPlayerFaction)"));
        Assert.That(gate, Does.Contain("TransporterLoadingOpenRule.DisabledReason(otherLoad.transComp,Multiplayer.RealPlayerFaction)"));
    }

    // The window disables the counts, the checkboxes and Reset, Cancel and Accept for other factions. The counts go
    // through the synced transferable count (the session is an owned session), Reset and Accept through the two checked
    // methods, and Cancel is the one control the pausing dialogs list offers to everyone (Remove stays open). If a gated
    // control is added or changed, this test says the check must be extended or the exemption justified.
    [Test]
    public void TheWindowGates_NameTheControlsTheCheckCovers()
    {
        var gates = ClientSource.Root(Patches).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text.EndsWith("ForOtherFactions")).Select(c => c.Identifier.Text);
        Assert.That(gates, Is.EquivalentTo(new[]
        {
            "DisableTransferCheckboxForOtherFactions", "DisableLoadingControlButtonsForOtherFactions",
            "DisableTransferCountButtonsForOtherFactions", "DisableTransferCountTextBoxForOtherFactions",
        }), "a new gate for other factions needs a matching check");

        var prefix = IssuerArea.Squash(ClientSource.Method(Patches, "DisableLoadingControlButtonsForOtherFactions", "Prefix").ToString());
        var labels = System.Text.RegularExpressions.Regex.Matches(prefix, @"""(\w+Button)""\.Translate\(\)")
            .Select(m => m.Groups[1].Value);
        Assert.That(labels, Is.EquivalentTo(new[] { "ResetButton", "CancelButton", "AcceptButton" }));

        var accept = IssuerArea.Squash(ClientSource.Method(Patches, "TryAcceptPodsPatch", "Prefix").ToString());
        Assert.That(accept, Does.Contain("dialog.Session?.TryAccept();"));
        var reset = IssuerArea.Squash(ClientSource.Method(Patches, "LoadPodsHandleReset", "Postfix").ToString());
        Assert.That(reset, Does.Contain("TransporterLoadingProxy.drawing.Session?.Reset();"));
        var cancel = IssuerArea.Squash(ClientSource.Method(Patches, "MakeCancelLoadingButtonRed", "Postfix").ToString());
        Assert.That(cancel, Does.Contain("TransporterLoadingProxy.drawing.Session?.Remove();"));
    }
}
