using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// G3: another colony reads the void monolith's windows and cannot press them. The draw helpers are compiled from the client
/// source with stand-ins and driven (including a draw that throws); the Harmony patches are read as syntax. The file only
/// draws, so it also passes the interface-only guard.
/// </summary>
[TestFixture]
public class MonolithGateUiTest
{
    private const string File = "Patches/MonolithGateUi.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static ClassDeclarationSyntax Class(string name) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);

    private static MethodDeclarationSyntax Member(string cls, string method) =>
        Class(cls).Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == method);

    [Test]
    public void TheFileIsInterfaceOnly() => InterfaceOnly.AssertClean(File);

    private const string StandIns =
        """

        namespace UnityEngine { public static class Time { public static int frameCount; } }

        namespace Verse
        {
            public class Window { }
            public class Gizmo { }
            public class Command : Gizmo
            {
                public string defaultLabel;
                public string disabledReason;
                private bool disabled;
                public virtual bool Disabled => disabled;
                public void Disable(string reason) { disabled = true; disabledReason = reason; }
            }
            public class Command_Action : Command { }
            public class SoundDef { }

            public class FloatMenuOption
            {
                public bool Disabled { get; set; }
                public string Label { get; set; }
            }

            public class DiaOption
            {
                public Window dialog;
                protected string text = "Close";
                public bool resolveTree;
                public bool disabled;
                public string disabledReason;
                public SoundDef clickSound;
                public Action action;
            }

            public static class GenText
            {
                public static string UncapitalizeFirst(this string s) => s.Length == 0 ? s : char.ToLower(s[0]) + s.Substring(1);
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class PlayerFactions
            {
                public static List<RimWorld.Faction> real = new List<RimWorld.Faction>();
                public static IEnumerable<RimWorld.Faction> AllReal() => real;
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public class PersistentDialog
            {
                public static PersistentDialog found;
                public static int findCalls;
                public int id;
                public object map = new object();
                public static PersistentDialog FindDialog(Verse.Window w) { findCalls++; return found; }
            }
        }

        namespace Multiplayer.Client.Patches
        {
            public static class MonolithOwner
            {
                public static RimWorld.Faction owner;
                public static bool exists = true;
                public static int reads;
                public static RimWorld.Faction Faction() { reads++; return owner; }
                public static bool Exists() { reads++; return exists; }
            }

            internal static class MonolithGateState { public static bool Dialogs = true; }

            internal static class MonolithDialogs
            {
                public static bool monolith = true;
                public static RimWorld.Faction dialogOwner;
                public static bool ownerThrows;
                public static int calls;
                internal static bool IsMonolithDialog(global::Multiplayer.Client.Persistent.PersistentDialog d) { calls++; return monolith; }
                internal static RimWorld.Faction OwnerOf(global::Multiplayer.Client.Persistent.PersistentDialog d)
                {
                    calls++;
                    if (ownerThrows) throw new InvalidOperationException("owner failed");
                    return dialogOwner;
                }
            }
        }

        namespace Multiplayer.Common
        {
            public static class ScheduledCommand { public const int NoFaction = -1; }
        }

        namespace Probe
        {
            using Mp = global::Multiplayer.Client.Multiplayer;

            public static class Ui
            {
                public static int WhichCalls;

                public static int Reads() =>
                    global::Multiplayer.Client.Patches.MonolithOwner.reads + global::Multiplayer.Client.Patches.MonolithDialogs.calls +
                    global::Multiplayer.Client.Persistent.PersistentDialog.findCalls + WhichCalls;

                public static void Setup(bool multifaction, RimWorld.Faction local, RimWorld.Faction owner)
                {
                    Issuer.Reset();
                    Issuer.SetMultifaction(multifaction);
                    Mp.RealPlayerFaction = local;
                    global::Multiplayer.Client.Factions.PlayerFactions.real = new List<RimWorld.Faction> { Issuer.A, Issuer.B };
                    global::Multiplayer.Client.Patches.MonolithOwner.owner = owner;
                    global::Multiplayer.Client.Patches.MonolithOwner.exists = true;
                    global::Multiplayer.Client.Patches.MonolithOwner.reads = 0;
                    global::Multiplayer.Client.Patches.MonolithDialogs.dialogOwner = owner;
                    global::Multiplayer.Client.Patches.MonolithDialogs.ownerThrows = false;
                    global::Multiplayer.Client.Patches.MonolithDialogs.calls = 0;
                    global::Multiplayer.Client.Persistent.PersistentDialog.findCalls = 0;
                    WhichCalls = 0;
                    Verse.Log.errors.Clear();
                    global::Multiplayer.Client.Patches.MonolithGateState.Dialogs = true;
                    global::Multiplayer.Client.Patches.MonolithDialogs.monolith = true;
                    global::Multiplayer.Client.Persistent.PersistentDialog.found = new global::Multiplayer.Client.Persistent.PersistentDialog();
                    UnityEngine.Time.frameCount++;
                }

                public static void NextFrame() => UnityEngine.Time.frameCount++;

                // ---- the pins ----
                private static readonly System.Collections.Generic.Dictionary<int, object> games = new System.Collections.Generic.Dictionary<int, object>();
                private static object GameToken(int n) { if (!games.ContainsKey(n)) games[n] = new object(); return games[n]; }
                public static object Dlg(int id) => new global::Multiplayer.Client.Persistent.PersistentDialog { id = id };
                public static void Close(int game, object dialog) =>
                    global::Multiplayer.Client.Patches.MonolithPins.Closed(GameToken(game), (global::Multiplayer.Client.Persistent.PersistentDialog)dialog);

                // The id of the first dialog the screen would show, or -1
                public static int First(int game, object[] onMap, object[] all)
                {
                    var shown = global::Multiplayer.Client.Patches.MonolithPins.First(GameToken(game),
                        onMap.Cast<global::Multiplayer.Client.Persistent.PersistentDialog>().ToList(),
                        () => all.Cast<global::Multiplayer.Client.Persistent.PersistentDialog>());
                    return shown == null ? -1 : shown.id;
                }
                public static void DialogOwner(RimWorld.Faction f) => global::Multiplayer.Client.Patches.MonolithDialogs.dialogOwner = f;
                public static void OwnerThrows(bool on) => global::Multiplayer.Client.Patches.MonolithDialogs.ownerThrows = on;
                public static void MonolithExists(bool on) => global::Multiplayer.Client.Patches.MonolithOwner.exists = on;
                public static System.Collections.Generic.List<string> Errors() => Verse.Log.errors;
                public static void DialogsGate(bool on) => global::Multiplayer.Client.Patches.MonolithGateState.Dialogs = on;
                public static void IsMonolith(bool on) => global::Multiplayer.Client.Patches.MonolithDialogs.monolith = on;
                public static void NoDialog() => global::Multiplayer.Client.Persistent.PersistentDialog.found = null;
                public static void NoClient() => Mp.Client = null;

                public static Verse.DiaOption Option(bool disabled, string reason) =>
                    new Verse.DiaOption { dialog = new Verse.Window(), disabled = disabled, disabledReason = reason, action = () => { } };

                // Every instance field of the option, as text
                public static string Fields(Verse.DiaOption o) =>
                    string.Join(";", typeof(Verse.DiaOption).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                        .OrderBy(f => f.Name).Select(f => f.Name + "=" + (f.GetValue(o) is Delegate ? "delegate" : f.GetValue(o))));

                // One draw: Begin, the draw (which may throw), then End as the finalizer does. Returns what the draw saw.
                public static string Draw(Verse.DiaOption o, bool throws)
                {
                    var state = global::Multiplayer.Client.Patches.MonolithOptionGrey.Begin(o);
                    string seen = "";
                    try
                    {
                        seen = o.disabled + "|" + o.disabledReason;
                        if (throws) throw new InvalidOperationException("draw failed");
                    }
                    catch (InvalidOperationException) { seen += "|threw"; }
                    finally { global::Multiplayer.Client.Patches.MonolithOptionGrey.End(o, state); }
                    return seen;
                }

                public static List<Verse.Command> Gizmos(bool gate)
                {
                    var list = new List<Verse.Command>
                    {
                        new Verse.Command_Action { defaultLabel = "Order activation..." },
                        new Verse.Command_Action { defaultLabel = "DEV: Activate" },
                        new Verse.Command_Action { defaultLabel = "Other" },
                    };
                    list[2].Disable("vanilla reason");
                    var result = global::Multiplayer.Client.Patches.MonolithUi.GreyGizmos(list, gate, g => { WhichCalls++; return global::Multiplayer.Client.Patches.MonolithUi.IsPlayerCommand(g); }).ToList();
                    return list;
                }

                public static List<Verse.FloatMenuOption> Options(bool gate)
                {
                    var list = new List<Verse.FloatMenuOption>
                    {
                        new Verse.FloatMenuOption { Label = "Activate" },
                        new Verse.FloatMenuOption { Label = "Cannot: no path", Disabled = true },
                    };
                    global::Multiplayer.Client.Patches.MonolithUi.GreyOptions(list, gate, _ => { WhichCalls++; return true; }).ToList();
                    return list;
                }
            }
        }
        """;

    private const string Reason = "This choice belongs to the colony that owns the void monolith.";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        var stand = IssuerArea.StandIns(StandIns)
            .Replace("public static object Client = new object();",
                "public static object Client = new object(); public static RimWorld.Faction RealPlayerFaction;")
            .Replace("public static void Warning(string text) => warnings.Add(text);",
                "public static void Warning(string text) => warnings.Add(text); public static List<string> errors = new List<string>(); public static void Error(string text) => errors.Add(text);");

        string Cut(string name) =>
            ClientSource.Root(File).DescendantNodes().OfType<TypeDeclarationSyntax>().Single(c => c.Identifier.Text == name).ToFullString();

        var wrapped = "using System; using System.Collections.Generic; using System.Linq; using Multiplayer.Client.Factions;" +
                      " using Multiplayer.Client.Persistent; using Multiplayer.Common; using Multiplayer.Common.Multifaction; using RimWorld; using UnityEngine; using Verse;" +
                      " namespace Multiplayer.Client.Patches { " + Cut("MonolithUi") + Cut("OptionGrey") + Cut("MonolithOptionGrey") + Cut("MonolithPins") + " }";

        asm = ClientCompile.CompileText("MonolithGateUiUnderTest",
            [System.IO.File.ReadAllText(ClientSource.File("Persistent/SessionIssuer.cs")),
             System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/MonolithGate.cs")),
             System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/MonolithTexts.cs")),
             wrapped],
            stand);
    }

    private object A => IssuerArea.A(asm);
    private object B => IssuerArea.B(asm);

    private void Setup(bool multifaction, object local, object? owner) =>
        asm.GetType("Probe.Ui")!.GetMethod("Setup")!.Invoke(null, [multifaction, local, owner]);

    private object? Ui(string method, params object?[] args) => asm.GetType("Probe.Ui")!.GetMethod(method)!.Invoke(null, args);

    private object NewOption(bool disabled = false, string? reason = null) => Ui("Option", disabled, reason)!;

    private string Fields(object option) => (string)Ui("Fields", option)!;

    private string Draw(object option, bool throws = false) => (string)Ui("Draw", option, throws)!;

    [Test]
    public void AnotherColonyDrawsEveryOptionDisabledWithTheReason()
    {
        Setup(true, B, A);
        var option = NewOption();

        Draw(option).Should().Be("True|" + Reason);
    }

    [Test]
    public void TheFinalizerPutsBackTheSavedFieldsExactly()
    {
        foreach (var (disabled, reason) in new (bool, string?)[] { (false, null), (false, "kept text") })
        {
            Setup(true, B, A);
            var option = NewOption(disabled, reason);
            var before = Fields(option);

            Draw(option);

            Fields(option).Should().Be(before, "the saved fields of the option are equal before and after a draw");
        }
    }

    [Test]
    public void TheFinalizerPutsBackEvenWhenTheDrawThrows()
    {
        Setup(true, B, A);
        var option = NewOption();
        var before = Fields(option);

        Draw(option, throws: true).Should().EndWith("|threw");

        Fields(option).Should().Be(before);
    }

    [Test]
    public void TheOwnerSeesTheOptionsAsTheyAre()
    {
        Setup(true, A, A);
        var option = NewOption();

        Draw(option).Should().Be("False|");
        Fields(option).Should().Contain("disabled=False");
    }

    [Test]
    public void ASinglePlayerGameChangesNothing()
    {
        Setup(false, B, A);
        Draw(NewOption()).Should().Be("False|");

        Setup(true, B, A);
        Ui("NoClient");
        Draw(NewOption()).Should().Be("False|", "no client");
    }

    [Test]
    public void ADialogThatIsNotTheMonolithsChangesNothing()
    {
        Setup(true, B, A);
        Ui("IsMonolith", false);
        Draw(NewOption()).Should().Be("False|");

        Setup(true, B, A);
        Ui("NoDialog");
        Draw(NewOption()).Should().Be("False|", "a window that is not a persistent dialog");
    }

    [Test]
    public void AnOptionVanillaAlreadyDisabledKeepsItsReason()
    {
        Setup(true, B, A);
        var option = NewOption(true, "vanilla reason");

        Draw(option).Should().Be("True|vanilla reason");
        Fields(option).Should().Contain("disabledReason=vanilla reason");
    }

    [Test]
    public void WithoutTheDialogGateNothingIsGreyed()
    {
        Setup(true, B, A);
        Ui("DialogsGate", false);

        Draw(NewOption()).Should().Be("False|", "the command is not gated, so the interface does not say closed");
    }

    [Test]
    public void ADialogWhoseMapHasNoOwnerIsGreyedForNoOne()
    {
        // The click gate lets a click through when no colony owns the dialog's map, so the interface must not say closed:
        // a window nobody may answer would come back on every screen
        Setup(true, A, null);
        Draw(NewOption()).Should().Be("False|");

        Setup(true, B, null);
        Draw(NewOption()).Should().Be("False|");
    }

    [Test]
    public void ADialogIsJudgedByTheOwnerOfItsOwnMapAndNotByTheMonoliths()
    {
        // the monolith's map belongs to A, the dialog's map (a pocket map's source chain, or a monolith that moved) to B
        Setup(true, B, A);
        Ui("DialogOwner", B);
        Draw(NewOption()).Should().Be("False|", "B owns the dialog's map");

        Setup(true, A, A);
        Ui("DialogOwner", B);
        Draw(NewOption()).Should().Be("True|" + Reason, "A is not the owner of the dialog's map");
    }

    [Test]
    public void AFactionThatIsStillLoadingDrawsWithoutThrowingAndGreysNothingOpen()
    {
        // RealPlayerFaction is null while the client's faction loads
        Setup(true, null, A);
        var option = NewOption();
        var before = Fields(option);

        Draw(option).Should().Be("True|" + Reason, "no colony yet: nothing is open to it");
        Fields(option).Should().Be(before);

        var gizmos = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();
        gizmos[0].GetType().GetProperty("Disabled")!.GetValue(gizmos[0]).Should().Be(true);
        var options = ((System.Collections.IEnumerable)Ui("Options", true)!).Cast<object>().ToList();
        options[0].GetType().GetProperty("Disabled")!.GetValue(options[0]).Should().Be(true);
    }

    [Test]
    public void ADrawNeverThrowsFromTheDialogPrefixAndTheFailureIsLoggedOnce()
    {
        Setup(true, B, A);
        Ui("OwnerThrows", true);
        var option = NewOption();
        var before = Fields(option);

        Draw(option).Should().Be("False|");
        Draw(option).Should().Be("False|");
        Fields(option).Should().Be(before);

        var errors = ((System.Collections.IEnumerable)Ui("Errors")!).Cast<string>().ToList();
        errors.Should().HaveCount(1).And.Contain(e => e.Contains("owner failed"));
    }

    [Test]
    public void WithNoMonolithTheGizmosAndOptionsSayThereIsNone()
    {
        Setup(true, A, null);
        Ui("MonolithExists", false);
        var gizmos = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();
        ((string)gizmos[0].GetType().GetField("disabledReason")!.GetValue(gizmos[0])!).Should().Be("There is no void monolith to act on.");
        var options = ((System.Collections.IEnumerable)Ui("Options", true)!).Cast<object>().ToList();
        ((string)options[0].GetType().GetProperty("Label")!.GetValue(options[0])!).Should()
            .Be("Activate (there is no void monolith to act on)");

        // a monolith that no real colony owns: the monolith is there, so the text is the colony's
        Setup(true, A, null);
        gizmos = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();
        ((string)gizmos[0].GetType().GetField("disabledReason")!.GetValue(gizmos[0])!).Should().Be(Reason);
    }

    // ---- I1: a viewer of another colony closes the dialog for itself ----

    private int First(int game, object[] onMap, object[] all) => (int)Ui("First", game, onMap, all)!;

    private void Close(int game, object dialog) => Ui("Close", game, dialog);

    private object Dlg(int id) => Ui("Dlg", id)!;

    [Test]
    public void ANonOwnerWhoClosesAMonolithDialogIsNotShownItAgainAndGetsTheNextOne()
    {
        Setup(true, B, A);
        var (d1, d2) = (Dlg(1), Dlg(2));
        var all = new[] { d1, d2 };

        First(1, all, all).Should().Be(1);
        Close(1, d1);
        First(1, all, all).Should().Be(2, "the next dialog that is not in the set");
        Close(1, d2);
        First(1, all, all).Should().Be(-1, "every dialog of the map is closed for this client");
    }

    [Test]
    public void TheOwnersPlayersAreNeverPinnedOrSkipped()
    {
        Setup(true, A, A);
        var d1 = Dlg(1);

        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(1, "the owner closing the window pins nothing: the dialog is theirs to answer");
    }

    [Test]
    public void ADialogThatIsNotTheMonoliths_OrHasNoOwner_IsNeverPinned()
    {
        Setup(true, B, A);
        var d1 = Dlg(1);
        Ui("IsMonolith", false);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(1, "not a monolith dialog: other persistent dialogs are left alone");

        Setup(true, B, null);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(1, "no owner: the click is allowed, so the dialog is not pinned and needs no pin");
    }

    [Test]
    public void ANonOwnerWithoutTheGateOrAMultifactionGameIsNeverPinned()
    {
        Setup(false, B, A);
        var d1 = Dlg(1);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(1);

        Setup(true, B, A);
        Ui("DialogsGate", false);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(1, "the click gate did not apply, so the interface does not say closed");
    }

    [Test]
    public void ThePinStaysWhileTheDialogExistsEvenOnAnotherMapAndGoesWhenTheDialogGoes()
    {
        Setup(true, B, A);
        var d1 = Dlg(1);
        Close(1, d1);

        // another map is shown: nothing of it, but the dialog still exists on its own map
        First(1, [], [d1]).Should().Be(-1);
        First(1, [d1], [d1]).Should().Be(-1, "back on the map, the dialog is not forced again");

        // the owner answered: the dialog is gone from every map, and the pin goes with it
        First(1, [], []).Should().Be(-1);
        First(1, [d1], [d1]).Should().Be(1, "a dialog that reuses the id is a new dialog");
    }

    [Test]
    public void TheDialogComesBackWhenThePlayerBecomesTheOwner()
    {
        Setup(true, B, A);
        var d1 = Dlg(1);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(-1);

        // the monolith's colony is B's now
        Ui("DialogOwner", B);
        Ui("NextFrame");
        First(1, [d1], [d1]).Should().Be(1);

        // and the pin is gone for good, not parked
        Ui("DialogOwner", A);
        Ui("NextFrame");
        First(1, [d1], [d1]).Should().Be(1);
    }

    [Test]
    public void AnotherGameStartsWithNoPins()
    {
        Setup(true, B, A);
        var d1 = Dlg(1);
        Close(1, d1);
        First(1, [d1], [d1]).Should().Be(-1);

        First(2, [d1], [d1]).Should().Be(1, "left the game, joined another: the same id is a different dialog");
    }

    [Test]
    public void TheMapDialogsAreTheFirstOfTheListWithoutPinsExactlyAsBefore()
    {
        // a game without pins: the screen shows mapDialogs.First() as it did
        Setup(false, B, A);
        object[] list = [Dlg(5), Dlg(6)];
        First(1, list, list).Should().Be(5);
    }

    // ---- m4: the owner gate's cheap test comes first ----

    [Test]
    public void WithoutMultifactionOrAClientTheHelpersReadNothingBeyondTheCheapTest()
    {
        foreach (var noClient in new[] { false, true })
        {
            Setup(false, B, A);
            if (noClient) { Setup(true, B, A); Ui("NoClient"); }

            Draw(NewOption()).Should().Be("False|");
            var gizmos = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();
            var options = ((System.Collections.IEnumerable)Ui("Options", true)!).Cast<object>().ToList();

            gizmos[0].GetType().GetProperty("Disabled")!.GetValue(gizmos[0]).Should().Be(false);
            options[0].GetType().GetProperty("Disabled")!.GetValue(options[0]).Should().Be(false);
            Ui("Reads").Should().Be(0,
                "the anomaly state, the dialog walk, the dialog's owner and the which tests are not asked (noClient " + noClient + ")");
        }
    }

    [Test]
    public void WhereTheGateAppliesTheOwnerIsAskedBeforeTheWhichTest()
    {
        // the owner of the monolith is the local colony: nothing greys, and which is never called for a gizmo or option
        Setup(true, A, A);
        Ui("Gizmos", true);
        Ui("Options", true);

        ((int)Ui("Reads")!).Should().BeGreaterThan(0);
        asm.GetType("Probe.Ui")!.GetField("WhichCalls")!.GetValue(null).Should().Be(0, "the owner test came first and was true");
    }

    [Test]
    public void TheVerdictIsReadOncePerFrame()
    {
        Setup(true, B, A);
        Draw(NewOption()).Should().Be("True|" + Reason);

        // the owner changes inside the frame: the cached verdict stands; the next frame reads again
        Ui("DialogOwner", B);
        Draw(NewOption()).Should().Be("True|" + Reason);
        Ui("NextFrame");
        Draw(NewOption()).Should().Be("False|");
    }

    [Test]
    public void GizmosOfAnotherColonyAreDisabledButDevGizmosAndVanillaReasonsStay()
    {
        Setup(true, B, A);
        var list = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();

        string ReasonOf(int i) => (string)(list[i].GetType().GetField("disabledReason")!.GetValue(list[i]) ?? "")!;
        bool Disabled(int i) => (bool)list[i].GetType().GetProperty("Disabled")!.GetValue(list[i])!;

        Disabled(0).Should().BeTrue();
        ReasonOf(0).Should().Be(MonolithReason);
        Disabled(1).Should().BeFalse("a dev gizmo stays");
        ReasonOf(2).Should().Be("vanilla reason");
    }

    private const string MonolithReason = Reason;

    [Test]
    public void GizmosAndOptionsOfTheOwnerOrWithoutTheGateAreUntouched()
    {
        Setup(true, A, A);
        var owner = ((System.Collections.IEnumerable)Ui("Gizmos", true)!).Cast<object>().ToList();
        owner[0].GetType().GetProperty("Disabled")!.GetValue(owner[0]).Should().Be(false);

        Setup(true, B, A);
        var open = ((System.Collections.IEnumerable)Ui("Gizmos", false)!).Cast<object>().ToList();
        open[0].GetType().GetProperty("Disabled")!.GetValue(open[0]).Should().Be(false, "the gate did not apply");

        var options = ((System.Collections.IEnumerable)Ui("Options", false)!).Cast<object>().ToList();
        options[0].GetType().GetProperty("Disabled")!.GetValue(options[0]).Should().Be(false);
    }

    [Test]
    public void FloatOptionsOfAnotherColonyAreDisabledWithTheReasonAndVanillasOptionStays()
    {
        Setup(true, B, A);
        var options = ((System.Collections.IEnumerable)Ui("Options", true)!).Cast<object>().ToList();

        object Get(int i, string p) => options[i].GetType().GetProperty(p)!.GetValue(options[i])!;

        Get(0, "Disabled").Should().Be(true);
        ((string)Get(0, "Label")).Should().Be("Activate (this choice belongs to the colony that owns the void monolith)");
        Get(1, "Label").Should().Be("Cannot: no path", "an option vanilla disabled keeps its label");
    }

    // ---- wiring ----

    private static readonly string[] Patches =
    [
        "MonolithDialogOptionsGrey", "MonolithGizmosGrey", "MonolithOptionsGrey", "MonolithCompGizmosGrey", "MonolithCompOptionsGrey",
    ];

    [Test]
    public void EachPatchChecksItsTargetInPrepare([ValueSource(nameof(Patches))] string cls)
    {
        Class(cls).AttributeLists.ToString().Should().Contain("HarmonyPatch");
        Squash(Member(cls, "Prepare").ToString()).Should().Contain($"MonolithGates.Prepared(nameof({cls}),");
    }

    [Test]
    public void TheDialogDrawPatchHasAPrefixAndAFinalizerThatRestores()
    {
        Squash(Member("MonolithDialogOptionsGrey", "Prefix").ToString()).Should().Contain("__state=MonolithOptionGrey.Begin(__instance)");
        Squash(Member("MonolithDialogOptionsGrey", "Finalizer").ToString()).Should().Contain("MonolithOptionGrey.End(__instance,__state)");
        Squash(Member("MonolithDialogOptionsGrey", "TargetMethod").ToString()).Should()
            .Contain("typeof(DiaOption),nameof(DiaOption.OptOnGUI)");
    }

    [Test]
    public void TheGizmoAndOptionPostfixesGreyWithTheSharedTextAndTheGateFlag()
    {
        Squash(Member("MonolithGizmosGrey", "Postfix").ToString()).Should()
            .Contain("MonolithUi.GreyGizmos(__result,MonolithGateState.Monolith,g=>MonolithActivation.IsActivateGizmo(g,__instance))");
        Squash(Member("MonolithOptionsGrey", "Postfix").ToString()).Should()
            .Contain("MonolithUi.GreyOptions(__result,MonolithGateState.Monolith,o=>MonolithActivation.IsActivateOption(o,__instance))");
        Squash(Member("MonolithCompGizmosGrey", "Postfix").ToString()).Should()
            .Contain("MonolithUi.GreyGizmos(__result,MonolithGateState.Comps,MonolithUi.IsPlayerCommand)");
        Squash(Member("MonolithCompOptionsGrey", "Postfix").ToString()).Should()
            .Contain("MonolithUi.GreyOptions(__result,MonolithGateState.Comps,_=>true)");

        var text = Squash(System.IO.File.ReadAllText(ClientSource.File(File)));
        text.Should().Contain("command.Disable(Reason)");
        text.Should().Contain("option.disabledReason=MonolithTexts.NotYourMonolith");
        text.Should().Contain("Reason.UncapitalizeFirst()");
        text.Should().Contain("MonolithTexts.NoMonolith");
    }

    [Test]
    public void TheClosePinIsAPostfixOnTheWindowCloseInTheInterfaceOnly()
    {
        Squash(Member("MonolithDialogClosePin", "TargetMethod").ToString()).Should()
            .Contain("typeof(WindowStack),nameof(WindowStack.TryRemove),new[]{typeof(Window),typeof(bool)}");
        Squash(Member("MonolithDialogClosePin", "Prepare").ToString()).Should().Contain("MonolithGates.Prepared(nameof(MonolithDialogClosePin),");
        var postfix = Squash(Member("MonolithDialogClosePin", "Postfix").ToString());
        postfix.Should().Contain("if(!__result||!Multiplayer.InInterface)return;");
        postfix.Should().Contain("MonolithPins.Closed(Multiplayer.game,dialog)");
    }

    [Test]
    public void TheMapDrawAsksThePinsAndTheyHoldNothingSavedOrSent()
    {
        var draw = Squash(System.IO.File.ReadAllText(ClientSource.File("Comp/Map/MultiplayerMapComp.cs")));
        draw.Should().Contain("MonolithPins.First(Multiplayer.game,comp.mapDialogs,()=>Find.Maps.SelectMany(m=>m.MpComp().mapDialogs))");
        draw.Should().Contain("if(next==null)return;");

        var pins = Squash(Class("MonolithPins").ToString());
        pins.Should().Contain("privatestaticreadonlyHashSet<int>closed=newHashSet<int>();");
        pins.Should().NotContain("Scribe").And.NotContain("mapDialogs").And.NotContain("Send");
    }

    [Test]
    public void TheCompPatchesTargetTheTwoClassesThatOverrideTheComps()
    {
        var gizmos = Squash(Class("MonolithCompGizmosGrey").ToString());
        gizmos.Should().Contain("typeof(CompVoidStructure),nameof(CompVoidStructure.CompGetGizmosExtra)")
            .And.Contain("typeof(CompVoidNode),nameof(CompVoidNode.CompGetGizmosExtra)");
        var options = Squash(Class("MonolithCompOptionsGrey").ToString());
        options.Should().Contain("typeof(CompVoidStructure),nameof(CompVoidStructure.CompFloatMenuOptions)")
            .And.Contain("typeof(CompVoidNode),nameof(CompVoidNode.CompFloatMenuOptions)");
    }

    [Test]
    public void TheVerdictUsesTheSharedRuleAndTheLocalColonyOnlyHere()
    {
        var text = Squash(System.IO.File.ReadAllText(ClientSource.File(File)));
        text.Should().Contain("MonolithGate.Allows(owner?.loadID,LocalFactionId(),real)");
        text.Should().Contain("MonolithGate.Allows(owner.loadID,LocalFactionId(),");
        text.Should().Contain("Multiplayer.RealPlayerFaction?.loadID??ScheduledCommand.NoFaction");
        text.Should().NotContain("local.loadID");
        text.Should().NotContain("Faction.OfPlayer");

        // the synced gates never read the local colony
        System.IO.File.ReadAllText(ClientSource.File("Patches/MonolithGates.cs")).Should().NotContain("RealPlayerFaction");
    }

    [Test]
    public void ThePatchesNeverDisableWhatTheGateDoesNotCover()
    {
        // each grey is behind the flag of its gate
        var text = Squash(System.IO.File.ReadAllText(ClientSource.File(File)));
        text.Should().Contain("if(gateApplied&&NotOwner()&&gizmoisCommand{Disabled:false}command&&which(gizmo))");
        text.Should().Contain("if(gateApplied&&NotOwner()&&!option.Disabled&&which(option))");
        text.Should().Contain("if(!MonolithGateState.Dialogs||option.disabled)returnstate;");
        text.Should().Contain("if(!MonolithUi.Applies())returnstate;");
    }
}
