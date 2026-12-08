using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// G2: the owner gates of the void monolith's sequence. The decision (<c>MonolithGates.Allowed</c>, <c>Prepared</c>) and the
/// dialog test (<c>MonolithDialogs</c>) are compiled from the client source with stand-ins and driven; the Harmony patches
/// are read as syntax, since they name game types.
/// </summary>
[TestFixture]
public class MonolithGatesTest
{
    private const string File = "Patches/MonolithGates.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string ClassText(string name) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name).ToFullString();

    private static string Wrap(params string[] classes) =>
        "using System; using System.Collections.Generic; using System.Linq; using System.Reflection; using Multiplayer.Client.Persistent;" +
        " using Multiplayer.Common.Multifaction; using RimWorld; using Verse; using Verse.AI;" +
        " namespace Multiplayer.Client.Patches { " + string.Join("\n", classes) + " }";

    // ---- the decision ----

    private const string GateStandIns =
        """
        namespace Multiplayer.Common.Multifaction
        {
            public static class MonolithTexts { public const string Subject = "Void monolith"; }
        }

        namespace Multiplayer.Client.Patches
        {
            public static class MonolithOwner
            {
                public static RimWorld.Faction owner;
                public static RimWorld.Faction Faction() => owner;
            }
        }

        namespace Verse.AI { public class Job { } }

        namespace Probe
        {
            public static class Gate
            {
                public static void Executing(bool on) => Multiplayer.Client.Multiplayer.executing = on;
                public static bool Allowed() => Multiplayer.Client.Patches.MonolithGates.Allowed();
                public static void SetOwner(RimWorld.Faction f) => Multiplayer.Client.Patches.MonolithOwner.owner = f;

                // 0 found and fits, 1 not found, 2 find throws, 3 shape is false, 4 shape throws
                public static bool Prep(int mode)
                {
                    System.Reflection.MethodBase target = typeof(Gate).GetMethod("Prep");
                    return Multiplayer.Client.Patches.MonolithGates.Prepared("TestPatch",
                        () => mode == 1 ? null : mode == 2 ? throw new System.Exception("boom") : target,
                        m => mode == 3 ? false : mode == 4 ? throw new System.Exception("shape boom") : true,
                        "Thing.Method");
                }

                public static System.Collections.Generic.List<string> Errors() => Verse.Log.errors;
            }
        }
        """;

    private Assembly gateAsm = null!;

    private static string Stand(string extra) =>
        IssuerArea.StandIns(extra)
            .Replace("public static object Client = new object();", "public static object Client = new object(); public static bool executing; public static bool ExecutingCmds => executing;")
            .Replace("public static void Warning(string text) => warnings.Add(text);",
                "public static void Warning(string text) => warnings.Add(text); public static List<string> errors = new List<string>(); public static void Error(string text) => errors.Add(text);");

    [OneTimeSetUp]
    public void Compile()
    {
        var text = ClientCompile.CompileText("MonolithGatesUnderTest",
            [System.IO.File.ReadAllText(ClientSource.File("Persistent/SessionIssuer.cs")), Wrap(ClassText("MonolithGates"))],
            Stand(GateStandIns));
        gateAsm = text;
    }

    private bool Allowed() => (bool)IssuerArea.Static(gateAsm, "Probe.Gate", "Allowed")!;

    private void Executing(bool on) => IssuerArea.Static(gateAsm, "Probe.Gate", "Executing", on);

    private void Owner(object? faction) => IssuerArea.Static(gateAsm, "Probe.Gate", "SetOwner", faction);

    private void Start(bool multifaction)
    {
        IssuerArea.Reset(gateAsm);
        Executing(false);
        IssuerArea.Static(gateAsm, "Probe.Issuer", "SetMultifaction", multifaction);
        IssuerArea.Static(gateAsm, "Probe.Gate", "Errors");
        ((System.Collections.IList)IssuerArea.Static(gateAsm, "Probe.Gate", "Errors")!).Clear();
        Owner(IssuerArea.A(gateAsm));
    }

    [Test]
    public void WithoutMultifactionEveryCommandPasses()
    {
        Start(false);
        Executing(true);
        IssuerArea.SetIssuer(gateAsm, IssuerArea.B(gateAsm));

        Allowed().Should().BeTrue();
        IssuerArea.Warnings(gateAsm).Should().BeEmpty();
    }

    [Test]
    public void TheOwnersCommandPasses()
    {
        Start(true);
        Executing(true);
        IssuerArea.SetIssuer(gateAsm, IssuerArea.A(gateAsm));

        Allowed().Should().BeTrue();
        IssuerArea.Warnings(gateAsm).Should().BeEmpty();
    }

    [Test]
    public void AnotherPlayersCommandIsRefusedWithOneLine()
    {
        Start(true);
        Executing(true);
        IssuerArea.SetIssuer(gateAsm, IssuerArea.B(gateAsm));

        Allowed().Should().BeFalse();
        IssuerArea.Warnings(gateAsm).Should().Equal("Void monolith: refused a command from faction 12, the owner's faction is 11.");
    }

    [Test]
    public void TheVerdictReadsTheCommandsFactionAndNotTheAmbientOne()
    {
        // Faction.OfPlayer is the owner's while B's command runs, as a faction push or the local player can leave it
        Start(true);
        Executing(true);
        IssuerArea.SetExecuting(gateAsm, 12, IssuerArea.A(gateAsm));
        Allowed().Should().BeFalse();

        // and the owner's command passes while the ambient faction is B's
        IssuerArea.SetExecuting(gateAsm, 11, IssuerArea.B(gateAsm));
        Allowed().Should().BeTrue();
    }

    [Test]
    public void AnUnsetOrUnknownCommandFactionIsRefused()
    {
        Start(true);
        Executing(true);
        IssuerArea.SetExecuting(gateAsm, -1, IssuerArea.A(gateAsm));
        Allowed().Should().BeFalse();
        IssuerArea.SetExecuting(gateAsm, 13, IssuerArea.A(gateAsm));
        Allowed().Should().BeFalse("a faction that is not a player faction");
    }

    [Test]
    public void WithNoMonolithEveryCommandIsRefused()
    {
        Start(true);
        Executing(true);
        Owner(null);
        IssuerArea.SetIssuer(gateAsm, IssuerArea.A(gateAsm));

        Allowed().Should().BeFalse();
        IssuerArea.Warnings(gateAsm).Should().Equal("Void monolith: refused a command from faction 11, the owner's faction is none.");
    }

    [Test]
    public void OutsideACommandEveryCallPasses()
    {
        // the simulation: no command executes, Faction.OfPlayer is whatever the tick pushed
        Start(true);
        Executing(false);
        IssuerArea.SetIssuer(gateAsm, IssuerArea.B(gateAsm));
        Allowed().Should().BeTrue("the command flag is off");

        Executing(true);
        IssuerArea.SetTicking(gateAsm, IssuerArea.B(gateAsm));
        Allowed().Should().BeTrue("no command faction is recorded");
        IssuerArea.Warnings(gateAsm).Should().BeEmpty();
    }

    [Test]
    public void ThePrepareOfAGateFailsLoudlyOnceAndNeverThrows()
    {
        bool Prep(int mode) => (bool)IssuerArea.Static(gateAsm, "Probe.Gate", "Prep", mode)!;
        List<string> Errors() => ((System.Collections.IEnumerable)IssuerArea.Static(gateAsm, "Probe.Gate", "Errors")!).Cast<string>().ToList();

        Start(true);
        Prep(0).Should().BeTrue();
        Errors().Should().BeEmpty();

        foreach (var mode in new[] { 1, 2, 3, 4 })
        {
            Start(true);
            Prep(mode).Should().BeFalse($"mode {mode}");
            Errors().Should().HaveCount(1, $"mode {mode}");
            Errors()[0].Should().StartWith("TestPatch:").And.Contain("not patched");
        }
    }

    // ---- the dialog test ----

    private const string DialogStandIns =
        """
        namespace Verse.AI { }

        namespace Multiplayer.Common.Multifaction
        {
            public static class MonolithTexts { public const string Subject = "Void monolith"; }
        }

        namespace RimWorld
        {
            public class GameComponent_Anomaly { public Building_VoidMonolith monolith; }

            public class Building_VoidMonolith
            {
                public Verse.Map MapHeld;
                public Action Lambda() => () => Touch();
                public Action Closure(int x) => () => Touch2(x);
                void Touch() { }
                void Touch2(int x) { }
            }

            public class CompVoidNode
            {
                public Action Disrupt() => DisruptNode;
                public Action Embrace() => () => Touch();
                private void DisruptNode() { }
                void Touch() { }
            }
        }

        namespace Verse
        {
            public partial class Map
            {
                public PocketMapParent PocketMapParent;
                public int? parentFactionId;
                public HashSet<int> colonistFactions = new HashSet<int>();
            }

            public class PocketMapParent { public Map sourceMap; }

            public class DiaOption
            {
                public Action action;
                public Func<DiaNode> linkLateBind;
                public DiaNode link;
            }

            public class DiaNode { public List<DiaOption> options = new List<DiaOption>(); }

            public class Dialog_NodeTree { public DiaNode curNode; }
        }

        namespace Multiplayer.Client
        {
            public static class Extensions
            {
                public static IEnumerable<Verse.DiaNode> TraverseNodes(this Verse.DiaNode root, HashSet<Verse.DiaNode> processed = null)
                {
                    processed ??= new HashSet<Verse.DiaNode>();
                    if (!processed.Add(root)) yield break;
                    yield return root;
                    foreach (var opt in root.options)
                        if (opt.link != null)
                            foreach (var n in TraverseNodes(opt.link, processed))
                                yield return n;
                }
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public abstract class PersistentDialog { public Verse.Map map; public abstract Verse.Dialog_NodeTree Dialog { get; } }
        }

        // MapRouting.OwnerOf with the real routing rule and the facts of the stand-in map: parent faction and free colonists.
        // The game's own facts (FactsOf) read the parent faction and the pawns the same way.
        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting
            {
                public static List<RimWorld.Faction> real = new List<RimWorld.Faction>();

                public static RimWorld.Faction OwnerOf(Verse.Map map)
                {
                    if (map == null) return null;
                    var chain = global::Multiplayer.Common.Multifaction.RoutingOwnerRule.SourceChain(map, m => m.PocketMapParent?.sourceMap);
                    var facts = chain.Select(m => new global::Multiplayer.Common.Multifaction.MapOwnerFacts(m.parentFactionId, m.colonistFactions)).ToList();
                    var id = global::Multiplayer.Common.Multifaction.RoutingOwnerRule.OwnerOf(facts, real.Select(f => f.loadID).ToList());
                    return id == null ? null : real.First(f => f.loadID == id);
                }
            }
        }

        namespace Probe
        {
            public class Trading : Multiplayer.Client.Persistent.PersistentDialog
            {
                public Verse.Dialog_NodeTree tree = new Verse.Dialog_NodeTree();
                public override Verse.Dialog_NodeTree Dialog => tree;
                public Action Lambda() => () => Other();
                void Other() { }
            }

            public static class Dialogs
            {
                public static Verse.Map monolithMap;

                // A multifaction game with factions A (11) and B (12); the monolith is on a map that A owns
                public static void Reset(bool multifaction, bool executing, int issuer, bool monolithExists)
                {
                    Probe.Issuer.Reset();
                    Probe.Issuer.SetMultifaction(multifaction);
                    Multiplayer.Client.Multiplayer.executing = executing;
                    Probe.Issuer.SetExecuting(issuer, issuer == 11 ? Probe.Issuer.B : Probe.Issuer.A);
                    Multiplayer.Client.Factions.MapRouting.real = new List<RimWorld.Faction> { Probe.Issuer.A, Probe.Issuer.B };
                    monolithMap = new Verse.Map { parentFactionId = 11 };
                    Verse.Find.Anomaly = new RimWorld.GameComponent_Anomaly
                    {
                        monolith = monolithExists ? new RimWorld.Building_VoidMonolith { MapHeld = monolithMap } : null
                    };
                }

                public static Verse.Map MapOf(int? parentFaction, params int[] colonists) =>
                    new Verse.Map { parentFactionId = parentFaction, colonistFactions = new HashSet<int>(colonists) };

                public static Verse.Map Pocket(Verse.Map source) => new Verse.Map { PocketMapParent = new Verse.PocketMapParent { sourceMap = source } };

                public static object OnMap(object dialog, Verse.Map map)
                {
                    ((Multiplayer.Client.Persistent.PersistentDialog)dialog).map = map;
                    return dialog;
                }

                public static bool Click(object d) => Multiplayer.Client.Patches.MonolithDialogs.ClickAllowed((Multiplayer.Client.Persistent.PersistentDialog)d);

                public static object Make(params Action[] actions)
                {
                    var d = new Trading { tree = { curNode = new Verse.DiaNode() } };
                    foreach (var a in actions) d.tree.curNode.options.Add(new Verse.DiaOption { action = a });
                    return d;
                }

                public static object Linked(Action second)
                {
                    var d = new Trading { tree = { curNode = new Verse.DiaNode() } };
                    var next = new Verse.DiaNode();
                    next.options.Add(new Verse.DiaOption { action = second });
                    d.tree.curNode.options.Add(new Verse.DiaOption { link = next });
                    return d;
                }

                public static object LateBound(Func<Verse.DiaNode> f)
                {
                    var d = new Trading { tree = { curNode = new Verse.DiaNode() } };
                    d.tree.curNode.options.Add(new Verse.DiaOption { linkLateBind = f });
                    return d;
                }

                public static Action Monolith(int kind) =>
                    kind == 0 ? new RimWorld.Building_VoidMonolith().Lambda() : new RimWorld.Building_VoidMonolith().Closure(1);

                public static Action Node(int kind) =>
                    kind == 0 ? new RimWorld.CompVoidNode().Disrupt() : new RimWorld.CompVoidNode().Embrace();

                public static Action Other() => new Trading().Lambda();
                public static Func<Verse.DiaNode> LateNode() => new RimWorld.CompVoidNode().LateNode();

                public static bool Is(object d) => Multiplayer.Client.Patches.MonolithDialogs.IsMonolithDialog((Multiplayer.Client.Persistent.PersistentDialog)d);
            }
        }
        """;

    private Assembly dialogAsm = null!;

    [OneTimeSetUp]
    public void CompileDialogs()
    {
        var stand = DialogStandIns.Replace("private void DisruptNode() { }",
            "private void DisruptNode() { } public Func<Verse.DiaNode> LateNode() => () => { Touch(); return null; };");
        var withAnomaly = Stand(stand)
            .Replace("public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager();",
                "public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager(); public static RimWorld.GameComponent_Anomaly Anomaly = new RimWorld.GameComponent_Anomaly();");
        dialogAsm = ClientCompile.CompileText("MonolithDialogsUnderTest",
            [System.IO.File.ReadAllText(ClientSource.File("Persistent/SessionIssuer.cs")),
             System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/RoutingOwnerRule.cs")),
             "using Multiplayer.Client.Factions; " + Wrap(ClassText("MonolithDialogs"))],
            withAnomaly);
    }

    private object? D(string method, params object?[] args) => dialogAsm.GetType("Probe.Dialogs")!.GetMethod(method)!.Invoke(null, args);

    private bool IsMonolith(object dialog) => (bool)D("Is", dialog)!;

    [Test]
    public void ADialogWithAMonolithLambdaOrClosureIsTheMonoliths()
    {
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Monolith", 0)! } })!).Should().BeTrue();
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Monolith", 1)! } })!).Should().BeTrue("a closure nested in the monolith");
    }

    [Test]
    public void ADialogWithANodeMethodOrLambdaIsTheMonoliths()
    {
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Node", 0)! } })!).Should().BeTrue("the Disrupt method group");
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Node", 1)! } })!).Should().BeTrue("the Embrace lambda");
    }

    [Test]
    public void AnyOneOptionDecides()
    {
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Other")!, (Action)D("Node", 1)! } })!).Should().BeTrue();
    }

    [Test]
    public void ALinkedNodeAndALateBoundLinkCount()
    {
        IsMonolith(D("Linked", (Action)D("Node", 0)!)!).Should().BeTrue();
        IsMonolith(D("LateBound", D("LateNode"))!).Should().BeTrue();
    }

    [Test]
    public void ATradingOrNegotiationDialogIsNot()
    {
        IsMonolith(D("Make", new object[] { new[] { (Action)D("Other")! } })!).Should().BeFalse();
        IsMonolith(D("Make", new object[] { Array.Empty<Action>() })!).Should().BeFalse("no option at all");
    }

    // ---- the click gate: the owner of the dialog's own map ----

    private const int OwnerA = 11;
    private const int OtherB = 12;

    // A multifaction game, a command of this faction executing, the monolith (or none) on a map that A owns
    private void Game(int issuer, bool monolithExists = true, bool multifaction = true, bool executing = true) =>
        D("Reset", multifaction, executing, issuer, monolithExists);

    private object MonolithMap => dialogAsm.GetType("Probe.Dialogs")!.GetField("monolithMap")!.GetValue(null)!;

    private object MonolithDialog(object? map) =>
        D("OnMap", D("Make", new object[] { new[] { (Action)D("Monolith", 0)! } })!, map)!;

    // A dialog whose delegates did not rebuild after a load: its options have no action
    private object DeadDialog(object? map) => D("OnMap", D("Make", new object[] { new Action[] { null! } })!, map)!;

    private bool Click(object dialog) => (bool)D("Click", dialog)!;

    private List<string> Warnings() => ((System.Collections.IEnumerable)asmWarnings()).Cast<string>().ToList();

    private System.Collections.IEnumerable asmWarnings() =>
        (System.Collections.IEnumerable)dialogAsm.GetType("Verse.Log")!.GetField("warnings")!.GetValue(null)!;

    [Test]
    public void TheOwnerOfTheDialogsMapMayClickAndAnotherColonyMayNot()
    {
        Game(OwnerA);
        Click(MonolithDialog(MonolithMap)).Should().BeTrue();
        Warnings().Should().BeEmpty();

        Game(OtherB);
        Click(MonolithDialog(MonolithMap)).Should().BeFalse();
        Warnings().Should().Equal("Void monolith: refused a command from faction 12, the owner's faction is 11.");
    }

    [Test]
    public void ADialogWhoseDelegatesDidNotRebuildIsNotTheMonoliths()
    {
        // A failed rebuild fails on every client alike (every client reloads at the join point and a joiner loads the same
        // snapshot), so the verdict agrees everywhere: no monolith code, no gate, even on the monolith's map
        Game(OtherB);
        Click(DeadDialog(MonolithMap)).Should().BeTrue("it runs no monolith code");
        D("Is", DeadDialog(MonolithMap)).Should().Be(false);

        Game(OwnerA);
        Click(DeadDialog(MonolithMap)).Should().BeTrue();
    }

    [Test]
    public void ADialogOfAnotherSystemOnTheMonolithsMapIsNotGatedGreyedOrPinnable()
    {
        // a negotiation, a quest or a research dialog on A's map: B answers it as on 0.1.2
        Game(OtherB);
        var other = D("OnMap", D("Make", new object[] { new[] { (Action)D("Other")! } })!, MonolithMap)!;
        D("Is", other).Should().Be(false, "the greys and the pins ask this same question");
        Click(other).Should().BeTrue();
        Click(D("OnMap", D("Make", new object[] { new Action[] { (Action)D("Other")!, null! } })!, MonolithMap)!).Should().BeTrue();
        Warnings().Should().BeEmpty();

        var pocket = D("Pocket", MonolithMap);
        Click(D("OnMap", D("Make", new object[] { new[] { (Action)D("Other")! } })!, pocket)!).Should().BeTrue();
    }

    [Test]
    public void TheInterfaceHelpersAskOnlyTheCodeQuestion()
    {
        var gates = Squash(System.IO.File.ReadAllText(ClientSource.File("Patches/MonolithGates.cs")));
        gates.Should().Contain("internalstaticboolIsMonolithDialog(PersistentDialogdialog)=>RunsMonolithCode(dialog);");
        gates.Should().NotContain("OnMonolithMap");
        Squash(System.IO.File.ReadAllText(ClientSource.File("Patches/MonolithGateUi.cs"))).Should().NotContain("OnMonolithMap");
    }

    [Test]
    public void AMonolithDialogOnThePocketMapIsJudgedByTheSourceChainsOwner()
    {
        Game(OtherB);
        var pocket = D("Pocket", MonolithMap);
        D("Is", MonolithDialog(pocket)).Should().Be(true);
        Click(MonolithDialog(pocket)).Should().BeFalse("the pocket map has no owner of its own: the source map's owner, A");
        Click(DeadDialog(pocket)).Should().BeTrue("no monolith code");

        Game(OwnerA);
        Click(MonolithDialog(D("Pocket", MonolithMap))).Should().BeTrue();
    }

    [Test]
    public void TheVerdictIsTheOwnerOfTheDialogsMapAndNotTheMonoliths()
    {
        // a dialog of the monolith's code on a map that B owns: B answers it, A may not
        Game(OtherB);
        var bMap = D("MapOf", OtherB, Array.Empty<int>());
        Click(MonolithDialog(bMap)).Should().BeTrue();

        Game(OwnerA);
        bMap = D("MapOf", OtherB, Array.Empty<int>());
        Click(MonolithDialog(bMap)).Should().BeFalse();
        Warnings().Should().Equal("Void monolith: refused a command from faction 11, the owner's faction is 12.");
    }

    [Test]
    public void WhereNoColonyOwnsTheMapTheClickIsAllowedAsOn012()
    {
        // an unanswerable dialog pinned on every screen is worse than a click without an owner
        foreach (var issuer in new[] { OwnerA, OtherB })
        {
            Game(issuer);
            var nobody = D("MapOf", null, Array.Empty<int>());
            Click(MonolithDialog(nobody)).Should().BeTrue($"issuer {issuer}, delegates of the monolith");
            Click(MonolithDialog(null)).Should().BeTrue($"issuer {issuer}, no map at all");
            Warnings().Should().BeEmpty();
        }
    }

    [Test]
    public void WithTheMonolithGoneAMonolithDialogIsStillJudgedByItsMapsOwnerAndAnUnownedOneIsAllowed()
    {
        Game(OtherB, monolithExists: false);
        Click(MonolithDialog(D("MapOf", OwnerA, Array.Empty<int>()))).Should().BeFalse("B does not own that map");

        Game(OwnerA, monolithExists: false);
        Click(MonolithDialog(D("MapOf", OwnerA, Array.Empty<int>()))).Should().BeTrue();

        Game(OtherB, monolithExists: false);
        Click(MonolithDialog(D("MapOf", null, Array.Empty<int>()))).Should().BeTrue("no owner, no monolith: allowed, not refused for everyone");
        Click(DeadDialog(D("MapOf", OwnerA, Array.Empty<int>()))).Should().BeTrue("a dialog without delegates is not the monolith's");
    }

    [Test]
    public void ADialogThatIsNotTheMonoliths_OnAnotherMap_IsNeverGated()
    {
        Game(OtherB);
        var other = D("OnMap", D("Make", new object[] { new[] { (Action)D("Other")! } })!, D("MapOf", OwnerA, Array.Empty<int>()))!;
        Click(other).Should().BeTrue();
        Warnings().Should().BeEmpty();
    }

    [Test]
    public void TheClickGateOnlyActsInsideACommandOfAMultifactionGame()
    {
        Game(OtherB, executing: false);
        Click(MonolithDialog(MonolithMap)).Should().BeTrue("no command executes");

        Game(OtherB, multifaction: false);
        Click(MonolithDialog(MonolithMap)).Should().BeTrue("without multifaction every command passes");
        Warnings().Should().BeEmpty();
    }

    // ---- wiring: each gate ----

    private static ClassDeclarationSyntax Gate(string name) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);

    private static MethodDeclarationSyntax Member(string cls, string method) =>
        Gate(cls).Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == method);

    private static readonly (string Cls, string Flag, string Target)[] Gates =
    [
        ("MonolithDialogClickGate", "DialogClick", "typeof(PersistentDialog),nameof(PersistentDialog.Click)"),
        ("MonolithOrderActivationGate", "OrderActivation", "typeof(Building_VoidMonolith),\"OrderActivation\""),
        ("MonolithOrderForceTargetGate", "MonolithOrder", "typeof(Building_VoidMonolith),nameof(Building_VoidMonolith.OrderForceTarget)"),
        ("MonolithInvestigateOptionGate", "InvestigateOption", "typeof(Building_VoidMonolith),nameof(Building_VoidMonolith.GetFloatMenuOptions),lambdaOrdinal:1"),
        ("MonolithOrderedJobGate", "OrderedJob", "typeof(Pawn_JobTracker),nameof(Pawn_JobTracker.TryTakeOrderedJob)"),
        ("MonolithCompOrderGate", "CompOrder", "typeof(CompInteractable),nameof(CompInteractable.OrderForceTarget)"),
    ];

    [Test]
    public void EachGateIsAHarmonyPatchWithAPrefixBeforeEveryOtherPrefix([ValueSource(nameof(Gates))] (string Cls, string Flag, string Target) gate)
    {
        var cls = Gate(gate.Cls);
        cls.AttributeLists.ToString().Should().Contain("HarmonyPatch");
        var prefix = Member(gate.Cls, "Prefix");
        Squash(prefix.AttributeLists.ToString()).Should().Contain("HarmonyPriority(MpPriority.MpFirst)");
    }

    [Test]
    public void EachGatesPrepareSetsItsFlagFromPreparedAndTheTargetNamesTheMethod([ValueSource(nameof(Gates))] (string Cls, string Flag, string Target) gate)
    {
        var prepare = Squash(Member(gate.Cls, "Prepare").ToString());
        prepare.Should().Contain($"MonolithGateState.{gate.Flag}=MonolithGates.Prepared(nameof({gate.Cls}),");

        var target = Squash(Gate(gate.Cls).ToString());
        target.Should().Contain(Squash(gate.Target));
    }

    [Test]
    public void EachPrefixAsksTheGateAndOnlyInsideACommand([ValueSource(nameof(Gates))] (string Cls, string Flag, string Target) gate)
    {
        var body = Squash(Member(gate.Cls, "Prefix").ToString());
        if (gate.Cls == "MonolithDialogClickGate")
        {
            // the click's own checks (inside a command, multifaction, the dialog) are MonolithDialogs.ClickAllowed
            body.Should().Contain("MonolithDialogs.ClickAllowed(__instance)");
            Squash(Gate("MonolithDialogs").ToString()).Should().Contain("if(!Multiplayer.ExecutingCmds)returntrue;");
            return;
        }

        if (gate.Cls == "MonolithOrderActivationGate" || gate.Cls == "MonolithOrderForceTargetGate" || gate.Cls == "MonolithInvestigateOptionGate")
        {
            // These methods are only the monolith's: the gate itself only acts inside a command
            body.Should().Contain("MonolithGates.Allowed()");
            return;
        }

        body.Should().Contain("if(!Multiplayer.ExecutingCmds)returntrue;");
        body.Should().Contain("MonolithGates.Allowed()");
    }

    [Test]
    public void TheDecisionAsksSessionIssuerWithTheMonolithOwnerAndTheSharedSubject()
    {
        var body = Squash(Member("MonolithGates", "Allowed").ToString());
        body.Should().Contain("if(!Multiplayer.ExecutingCmds)returntrue;");
        body.Should().Contain("returnSessionIssuer.Allows(MonolithOwner.Faction(),MonolithTexts.Subject);");
    }

    [Test]
    public void TheOwnerIsTheRoutingOwnerOfTheMonolithsMap()
    {
        var text = Squash(ClassText("MonolithOwner"));
        text.Should().Contain("MapRouting.OwnerOf(Find.Anomaly?.monolith?.MapHeld)");
        text.Should().NotContain("OfPlayer").And.NotContain("CurrentMap").And.NotContain("RealPlayerFaction");
    }

    [Test]
    public void TheDialogGateDecidesBeforeTheVersionIsComparedAndSkipsTheBody()
    {
        var prefix = Squash(Member("MonolithDialogClickGate", "Prefix").ToString());
        prefix.Should().Contain("=>MonolithDialogs.ClickAllowed(__instance)");

        var gate = Squash(ClassText("MonolithDialogs"));
        gate.Should().Contain("if(!IsMonolithDialog(dialog))returntrue;varowner=OwnerOf(dialog);if(owner==null)returntrue;" +
                              "returnSessionIssuer.Allows(owner,MonolithTexts.Subject);");
        gate.Should().Contain("MapRouting.OwnerOf(dialog.map)");

        // Click's own body compares ver; the gate is a prefix, so a refused click never reaches it
        var click = ClientSource.Root("Persistent/PersistentDialogs.cs").DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Click");
        Squash(click.ToString()).Should().Contain("if(ver!=this.ver)return;");
    }

    [Test]
    public void ARefusedJobOrderSetsTheResultFalseAndSkipsTheMethod()
    {
        var body = Squash(Member("MonolithOrderedJobGate", "Prefix").ToString());
        body.Should().Contain("if(MonolithGates.Allowed())returntrue;__result=false;returnfalse;");
    }

    [Test]
    public void TheJobsAreTheMonolithsTwoAndTheInteractionWithTheThreeComps()
    {
        var jobs = Squash(ClassText("MonolithJobs"));
        jobs.Should().Contain("JobDefOf.ActivateMonolith||def==JobDefOf.InvestigateMonolith");
        jobs.Should().Contain("def==JobDefOf.InteractThing&&IsVoidInteractable(job!.targetA.Thing)");
        jobs.Should().Contain("GetComp<CompVoidStructure>()!=null||t.GetComp<CompVoidNode>()!=null");
        jobs.Should().Contain("compisCompVoidStructure||compisCompVoidNode");
    }

    [Test]
    public void ActivateAndTheNodesTickCarryNoGate()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text.Should().NotContain("nameof(Building_VoidMonolith.Activate)").And.NotContain("\"Activate\"")
            .And.NotContain("nameof(CompVoidNode.CompTick)").And.NotContain("\"CompTick\"");
    }

    [Test]
    public void NoGateReadsTheViewersMapCameraSelectionOrFaction()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text.Should().NotContain("Faction.OfPlayer").And.NotContain("RealPlayerFaction").And.NotContain("CurrentMap")
            .And.NotContain("Find.Selector").And.NotContain("CameraDriver").And.NotContain("Rand.");
    }

    [Test]
    public void NoPatchOfTheFileTransformsCode()
    {
        // A transpiler can half apply; the gates are prefixes that change nothing when their target is not what they expect
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text.Should().NotContain("Transpiler").And.NotContain("CodeInstruction");
    }

    // ---- every synced entry point of the sequence is gated or listed ----

    // The monolith's and the three comps' synced registrations, each with the gate that covers it or the reason it is not gated
    private static readonly Dictionary<string, string> SyncedEntries = new()
    {
        ["SyncDelegate.Lambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions), 1)"] =
            "gated: MonolithInvestigateOptionGate (the lambda), MonolithOrderedJobGate (the job)",
        ["SyncDelegate.Lambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions), 0)"] =
            "gated: MonolithOrderActivationGate",
        ["SyncMethod.Lambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetGizmos), 1).SetDebugOnly()"] =
            "not gated: a dev action, sent only with dev rights, which the server checks",
        ["SyncMethod.Lambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetGizmos), 2).SetDebugOnly()"] =
            "not gated: a dev action, sent only with dev rights, which the server checks",
        ["SyncMethod.Lambda(typeof(CompInteractable), nameof(CompInteractable.CompGetGizmosExtra), 1).SetDebugOnly()"] =
            "not gated: a dev action, sent only with dev rights, which the server checks",
        ["SyncMethod.Lambda(typeof(CompVoidStructure), nameof(CompVoidStructure.CompGetGizmosExtra), 0).SetDebugOnly()"] =
            "not gated: a dev action, sent only with dev rights, which the server checks",
    };

    [Test]
    public void EverySyncedEntryOfTheMonolithAndItsCompsIsGatedOrListedWithAReason()
    {
        var found = new List<string>();
        foreach (var file in new[] { "Syncing/Game/SyncAnomaly.cs", "Syncing/Game/SyncDelegates.cs", "Syncing/Game/SyncMethods.cs" })
            foreach (var line in System.IO.File.ReadAllLines(ClientSource.File(file)))
            {
                var code = Squash(line);
                if (code.StartsWith("//")) continue;
                if (Regex.IsMatch(code, @"typeof\((Building_VoidMonolith|CompVoidStructure|CompVoidNode|CompGleamingMonolith|CompInteractable)\)")
                    && Regex.IsMatch(code, @"^Sync(Method|Delegate)\.(Lambda|Register)"))
                    found.Add(Regex.Replace(code, @";(//.*)?$", ""));
            }

        found.Should().BeEquivalentTo(SyncedEntries.Keys.Select(Squash),
            "a new synced entry of the monolith needs a gate or a reason in this list");
    }
}
