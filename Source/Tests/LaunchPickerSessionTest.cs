using System.Reflection;
using HarmonyLib;

namespace Tests;

/// <summary>
/// Final review F1: the launch picker cancel (ChooseDestinationCancel in Client/Guardrails/UnsafeActionCancels.cs) and the
/// session postfix on the same method (PatchPilotConsoleStartChoosingDestination in
/// Client/Patches/GravshipTravelSessionPatches.cs). Harmony runs a postfix also when a prefix skipped the original, so
/// the postfix must not open a GravshipTravelSession for a skipped call, or a cancelled launch would keep its map paused
/// with nothing on screen to close it. The client files are compiled with stand-ins and patched onto the stand-in
/// CompPilotConsole with Harmony itself, so the test runs the order Harmony runs.
/// </summary>
[TestFixture]
public class LaunchPickerSessionTest
{
    private const string GravPilotLine = "Unsafe action GRAV-PILOT was cancelled: the server does not allow it.";

    private static readonly string[] Sources =
    [
        "Guardrails/UnsafeActions.cs",
        "Guardrails/OrbitTravelRule.cs",
        "Guardrails/UnsafeActionCancels.cs",
        "Persistent/GravshipTravelSession.cs",
        "Patches/GravshipTravelSessionPatches.cs",
    ];

    private Assembly asm = null!;
    private Harmony harmony = null!;

    [OneTimeSetUp]
    public void CompileTheClientFiles() => asm = ClientCompile.Compile("LaunchPickerUnderTest", Sources, StandIns);

    // A multiplayer game inside a command with the flag off. The engine stands on a map at tile 7; no session is open.
    [SetUp]
    public void InACommand_FlagOff()
    {
        Probe("Reset");
        harmony = new Harmony("tests.launch-picker." + Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void Unpatch() => harmony.UnpatchAll(harmony.Id);

    // Flow (a): the pre-launch confirmation opened a session and its dialog; the flag turned off; a player confirms.
    [Test]
    public void PreLaunchConfirm_FlagOff_LeavesNoSessionOpen()
    {
        Patch(PreLaunch, Cancel, SessionPostfix);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Assert.That(Probe("Sessions"), Is.EqualTo("7"), "the confirmation opened the session");

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(0), "the picker did not open");
        Assert.That(Probe("Sessions"), Is.EqualTo(""), "no session is left open");
        Assert.That(Probe("Paused"), Is.False);
        Assert.That(Probe("Dialogs"), Is.EqualTo(0), "the confirmation closed on every client");
        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
    }

    // Flow (b): a launch ritual under way when the flag turned off finishes in the map tick on a map with a grav anchor,
    // and its outcome opens the picker directly.
    [Test]
    public void RitualOutcome_InTheMapTick_FlagOff_OpensNoSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetExecutingCmds", false);
        Probe("SetTicking", true);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(0));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Paused"), Is.False);
    }

    [Test]
    public void FlagOn_OpensThePicker_AndTheSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(1));
        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Logged"), Is.Null);
    }

    // The view-range gizmo: the picker opens to show the range, and no session opens.
    [Test]
    public void NotLaunching_OpensThePicker_AndNoSession()
    {
        Patch(Cancel, SessionPostfix);

        Probe("StartChoosingDestination", false);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(1));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Logged"), Is.Null);
    }

    // ---- Residual R1: only a command or the map tick opens a session ----

    // The interface's own call, outside a command and the tick, is left to the game: its picker opens on this client.
    // It opens no session, since a session that one client alone holds pauses that map on that client only. The one
    // such call is the cancel of CheckConfirmSettle's landing confirmation (CompPilotConsole.cs:129), which reopens
    // the picker.
    [Test]
    public void AnInterfaceCall_OpensThePicker_AndNoSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetExecutingCmds", false);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(1));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Paused"), Is.False);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void AnInterfaceCall_FlagOn_OpensNoSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("SetExecutingCmds", false);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(1));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
    }

    // The launch ritual's outcome on a map with a grav anchor opens the picker in the map tick on every client.
    [Test]
    public void TheMapTick_FlagOn_OpensTheSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("SetExecutingCmds", false);
        Probe("SetTicking", true);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Paused"), Is.True);
    }

    // The flag turned off and closed the session; each client's picker stays open. One player picks a tile and cancels
    // the landing confirmation, which reopens the picker on that client alone.
    [Test]
    public void TheLandingConfirmationsCancel_AfterTheFlagOffClose_OpensNoSession()
    {
        Patch(Cancel, SessionPostfix, TakeoffBegins, Arrival);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);
        Probe("FlagTurnsOff");
        Assert.That(Probe("Sessions"), Is.EqualTo(""));

        Probe("SetExecutingCmds", false);
        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(2), "the picker reopens on this client");
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Paused"), Is.False);
    }

    // With the flag on the reopen happens while the session the launch opened is still there; it stays as it is.
    [Test]
    public void TheLandingConfirmationsCancel_FlagOn_KeepsTheLaunchSession()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);

        Probe("SetExecutingCmds", false);
        Probe("StartChoosingDestination", true);

        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Paused"), Is.True);
    }

    // The session postfix on its own: any prefix that skips the method leaves no session behind.
    [Test]
    public void TheSessionPostfix_OpensNoSessionForASkippedCall()
    {
        Patch("Probe.Skipper", SessionPostfix);
        Probe("SetAllowed", true);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("PickerOpened"), Is.EqualTo(0));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
    }

    // ---- Final review F2: turning the flag off closes only the sessions that wait before takeoff ----

    [Test]
    public void FlagTurnsOff_ClosesThePreLaunchConfirmationSession()
    {
        Patch(PreLaunch, Cancel, SessionPostfix, TakeoffBegins, Arrival);
        Probe("SetAllowed", true);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");

        Probe("FlagTurnsOff");

        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Paused"), Is.False);
    }

    [Test]
    public void FlagTurnsOff_ClosesTheTilePickerSession()
    {
        Patch(PreLaunch, Cancel, SessionPostfix, TakeoffBegins, Arrival);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);
        Assert.That(Probe("Sessions"), Is.EqualTo("7"));

        Probe("FlagTurnsOff");

        Assert.That(Probe("Sessions"), Is.EqualTo(""));
    }

    // The landing-tile confirm ran InitiateTakeoff while the flag was on; TakeoffEnded closes this session.
    [Test]
    public void FlagTurnsOff_LeavesATakeoffUnderWay()
    {
        Patch(PreLaunch, Cancel, SessionPostfix, TakeoffBegins, Arrival);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);
        Probe("InitiateTakeoff", 9);

        Probe("FlagTurnsOff");

        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Paused"), Is.True);
    }

    // The ship arrived at tile 9 and the players place it there; LandingEnded or AbortLanding closes this session.
    [Test]
    public void FlagTurnsOff_LeavesTheLandingPlacement()
    {
        Patch(PreLaunch, Cancel, SessionPostfix, TakeoffBegins, Arrival);
        Probe("ArriveNewMap", 9);
        Assert.That(Probe("Sessions"), Is.EqualTo("9"));

        Probe("FlagTurnsOff");

        Assert.That(Probe("Sessions"), Is.EqualTo("9"));
    }

    // ---- Residual R2: the pre-launch Cancel closes the confirmation's session, whatever map each viewer looks at ----

    // The cancel lambda captures nothing and its command carries no map of the dialog, so the patch closes the sessions
    // that still wait at a pre-launch confirmation. Find.CurrentMap is each viewer's own and plays no part.
    [Test]
    public void PreLaunchCancel_ClosesTheConfirmationsSession_AndKeepsTheViewedMapsSession()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix, Arrival);
        Probe("SetAllowed", true);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Probe("ArriveNewMap", 9);
        Probe("View", 9);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Sessions"), Is.EqualTo("9"), "the landing placement at the viewed map stays");
        Assert.That(Probe("Paused"), Is.False);
        Assert.That(Probe("Dialogs"), Is.EqualTo(0));
    }

    [Test]
    public void PreLaunchCancel_WhileViewingAnotherMap_ClosesTheConfirmationsSession()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("AddMap", 5);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Probe("View", 5);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Sessions"), Is.EqualTo(""));
        Assert.That(Probe("Paused"), Is.False);
    }

    // A tile picker open on another map waits before takeoff too; the Cancel leaves it.
    [Test]
    public void PreLaunchCancel_LeavesATilePickerSessionElsewhere()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("AddMap", 9);
        Probe("StartChoosingDestinationAt", 9, true);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Sessions"), Is.EqualTo("9"));
    }

    // A Cancel command that comes after the confirm (two players answered at once, or a forged one) leaves the picker's
    // session: the confirm moved the launch on to the picker.
    [Test]
    public void PreLaunchCancel_AfterTheConfirm_LeavesThePickerSession()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Probe("StartChoosingDestination", true);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Paused"), Is.True);
    }

    // Two maps wait at a pre-launch confirmation at once. Nothing shared tells which dialog was answered, so both
    // sessions close, and their dialogs too (review M1). A confirm that still arrives, from a client of an older build
    // that kept its dialog, opens the picker and its session again.
    [Test]
    public void PreLaunchCancel_WithTwoConfirmations_ClosesBoth()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("AddMap", 9);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("PreLaunchConfirmationAt", 9);
        Probe("SetTicking", false);

        Probe("PreLaunchCancel");
        Assert.That(Probe("Sessions"), Is.EqualTo(""));

        Probe("StartChoosingDestinationAt", 9, true);
        Assert.That(Probe("Sessions"), Is.EqualTo("9"));
    }

    [Test]
    public void PreLaunchCancel_OutsideACommand_ClosesNothing()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Probe("SetExecutingCmds", false);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
    }

    // ---- Residual R3: the picker cancel closes only a session that waits before takeoff ----

    // A forged confirm for a console on a map where a gravship has arrived: the landing placement there goes on.
    [Test]
    public void ForgedConfirm_OnALandingMap_LeavesTheLandingPlacement()
    {
        Patch(Cancel, SessionPostfix, Arrival);
        Probe("ArriveNewMap", 9);

        Probe("StartChoosingDestinationAt", 9, true);

        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine), "the forged confirm is cancelled");
        Assert.That(Probe("Sessions"), Is.EqualTo("9"));
    }

    // A forged confirm for the console of a ship whose takeoff is under way: TakeoffEnded closes that session.
    [Test]
    public void ForgedConfirm_DuringTheTakeoff_LeavesItsSession()
    {
        Patch(Cancel, SessionPostfix, TakeoffBegins);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);
        Probe("InitiateTakeoff", 9);
        Probe("FlagTurnsOff");

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
        Assert.That(Probe("Sessions"), Is.EqualTo("7"));
        Assert.That(Probe("Paused"), Is.True);
    }

    // ---- v0.1.1 backlog: a confirm closes the pre-launch dialog of its own map ----

    // Two maps wait at a pre-launch confirmation. A player confirms map 9's dialog; map 7's dialog stays on every
    // client, so a player can still answer it and its map does not stay paused with nothing on screen.
    [Test]
    public void PreLaunchConfirm_OnOneMap_LeavesTheOtherMapsDialog()
    {
        Patch(PreLaunch, Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("AddMap", 9);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("PreLaunchConfirmationAt", 9);
        Probe("SetTicking", false);
        Assert.That(Probe("DialogTiles"), Is.EqualTo("7,9"));

        Probe("ConfirmDialogAt", 9);

        Assert.That(Probe("DialogTiles"), Is.EqualTo("7"), "map 7's dialog stays");
        Assert.That(Probe("PickerOpened"), Is.EqualTo(1));
    }

    [Test]
    public void PreLaunchConfirm_OnTheFirstMap_ClosesItsOwnDialog()
    {
        Patch(PreLaunch, Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("AddMap", 9);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("PreLaunchConfirmationAt", 9);
        Probe("SetTicking", false);

        Probe("ConfirmDialogAt", 7);

        Assert.That(Probe("DialogTiles"), Is.EqualTo("9"));
    }

    // A pre-launch dialog whose launch action names no console closes as before, when no dialog of the map is open.
    [Test]
    public void PreLaunchConfirm_ClosesADialogWithoutAConsole_AsBefore()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("PreLaunchConfirmationWithoutAConsole");

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("Dialogs"), Is.EqualTo(0));
    }

    // A dialog of another map is never taken for a dialog without a console.
    [Test]
    public void PreLaunchConfirm_LeavesAnotherMapsDialog_EvenWithoutItsOwn()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("AddMap", 9);
        Probe("PreLaunchConfirmationAt", 9);

        Probe("StartChoosingDestination", true);

        Assert.That(Probe("DialogTiles"), Is.EqualTo("9"));
    }

    // ---- Review M7 / N10: turning the flag off closes each client's launch picker ----

    // The flag-off close ends the launch's session; the landing-site picker on each client closes too, and the world
    // view goes back to the map, as the picker's own cancel does. Before, it stayed open until cancelled, and a
    // confirm there was cancelled by C5.
    [Test]
    public void FlagTurnsOff_ClosesTheLaunchPicker()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);
        Assert.That(Probe("PickerActive"), Is.True);

        Probe("FlagTurnsOff");

        Assert.That(Probe("PickerActive"), Is.False);
        Assert.That(Probe("WantedMode"), Is.EqualTo("None"));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
    }

    // The view-range picker (launching false) is not a launch, so it stays.
    [Test]
    public void FlagTurnsOff_LeavesTheViewRangePicker()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", false);

        Probe("FlagTurnsOff");

        Assert.That(Probe("PickerActive"), Is.True);
        Assert.That(Probe("WantedMode"), Is.EqualTo("Planet"));
    }

    // Turning the flag on, or a value that does not change, leaves the picker.
    [Test]
    public void FlagStaysOn_LeavesTheLaunchPicker()
    {
        Patch(Cancel, SessionPostfix);
        Probe("SetAllowed", true);
        Probe("StartChoosingDestination", true);

        Probe("FlagSet", true, true);
        Probe("FlagSet", false, true);

        Assert.That(Probe("PickerActive"), Is.True);
    }

    // ---- Review M1: the Cancel closes the dialogs of the launches it cancels ----

    // Maps 7 and 9 wait. A player presses Cancel on one of them. Every waiting session closes, so every client closes
    // both dialogs: none stays on screen for a launch whose session is gone. Before, each client closed the first
    // dialog only, and on the other clients the cancelled map's dialog could stay.
    [Test]
    public void PreLaunchCancel_WithTwoDialogs_ClosesBothOnEveryClient()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("AddMap", 9);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("PreLaunchConfirmationAt", 9);
        Probe("SetTicking", false);

        Probe("PreLaunchCancel");

        Assert.That(Probe("DialogTiles"), Is.EqualTo(""));
        Assert.That(Probe("Sessions"), Is.EqualTo(""));
    }

    // The issuer's own dialog closed itself when the button was pressed; the command closes the other one.
    [Test]
    public void PreLaunchCancel_OnTheIssuer_ClosesTheOtherWaitingDialog()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("AddMap", 9);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("PreLaunchConfirmationAt", 9);
        Probe("SetTicking", false);
        Probe("CloseDialogAt", 9);

        Probe("PreLaunchCancel");

        Assert.That(Probe("DialogTiles"), Is.EqualTo(""));
    }

    // After a flag-off close no session waits, but the dialog still shows and either answer ends the launch. The
    // Cancel closes the first dialog, as before.
    [Test]
    public void PreLaunchCancel_WithNoSessionLeft_ClosesTheFirstDialog_AsBefore()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix, TakeoffBegins, Arrival);
        Probe("SetAllowed", true);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmation");
        Probe("SetTicking", false);
        Probe("FlagTurnsOff");
        Assert.That(Probe("Sessions"), Is.EqualTo(""));

        Probe("PreLaunchCancel");

        Assert.That(Probe("DialogTiles"), Is.EqualTo(""));
    }

    // A modded pre-launch dialog whose launch action names no console closes as before.
    [Test]
    public void PreLaunchCancel_ClosesADialogWithoutAConsole_AsBefore()
    {
        Patch(PreLaunch, PreLaunchCancelPatch, SessionPostfix);
        Probe("SetTicking", true);
        Probe("PreLaunchConfirmationWithoutAConsole");
        Probe("SetTicking", false);

        Probe("PreLaunchCancel");

        Assert.That(Probe("Dialogs"), Is.EqualTo(0));
    }

    private const string PreLaunchCancelPatch = "Multiplayer.Client.Patches.PatchGravshipPreLaunchCancel";
    private const string Cancel = "Multiplayer.Client.Guardrails.ChooseDestinationCancel";
    private const string SessionPostfix = "Multiplayer.Client.Patches.PatchPilotConsoleStartChoosingDestination";
    private const string PreLaunch = "Multiplayer.Client.Patches.PatchGravshipPreLaunchConfirmation";
    private const string TakeoffBegins = "Multiplayer.Client.Patches.PatchGravshipTakeoffBegins";
    private const string Arrival = "Multiplayer.Client.Patches.PatchGravshipMapArriveMethods";

    private void Patch(params string[] classes)
    {
        foreach (var name in classes)
        {
            var type = asm.GetType(name);
            Assert.That(type, Is.Not.Null, name);
            harmony.CreateClassProcessor(type).Patch();
        }
    }

    private object? Probe(string method, params object?[] args) =>
        asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for what the four client files read. The session manager keeps its sessions in a list as the client's
    // SessionManager does, and MpComp finds the comp by map as Util/Extensions.cs does. The stand-in
    // StartChoosingDestination_NewTemp counts the pickers it opens, and PreLaunchConfirmation adds its dialog as vanilla
    // does (GravshipUtility.cs:261-345).
    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Verse
        {
            public struct IntVec3 { }

            public class GlowGrid { public void GlowGridUpdate_First() { } }

            public class Map
            {
                public RimWorld.Planet.PlanetTile Tile;
                public RimWorld.Faction ParentFaction;
                public GlowGrid glowGrid = new GlowGrid();
            }

            public enum TimeSpeed { Paused, Normal }

            public static class Log
            {
                public static string Last;
                public static void Message(string text) => Last = text;
                public static void Error(string text) { }
            }

            public class MessageTypeDef { public string defName; }

            public static class Messages
            {
                public static void Message(string text, MessageTypeDef def, bool historical = true) { }
            }

            public class Texture { }
            public class Texture2D : Texture { }

            public abstract class Gizmo
            {
                public virtual bool Disabled { get; set; }
                public void Disable(string reason = null) => Disabled = true;
            }

            public class Command_Action : Gizmo { public Texture icon; }

            public class FloatMenuOption
            {
                public Action action;
                public string Label;
                public FloatMenuOption(string label, Action action) { Label = label; this.action = action; }
            }

            public struct TaggedString
            {
                public string RawText;
            }

            public struct AcceptanceReport
            {
                public bool Accepted;
                public static implicit operator AcceptanceReport(bool value) => new AcceptanceReport { Accepted = value };
                public static implicit operator AcceptanceReport(TaggedString reason) => new AcceptanceReport();
            }

            public static class TextStandIns
            {
                public static string CapitalizeFirst(this string s) => s;
                public static string Formatted(this string s, object arg) => string.Format(s, arg);
                public static TaggedString Translate(this string key) => new TaggedString { RawText = key };
            }

            public class Window
            {
                public void Close() => Find.WindowStack.Windows.Remove(this);
            }

            public class WindowStack
            {
                public List<Window> Windows = new List<Window>();
                public void Add(Window window) => Windows.Add(window);
            }

            public class JobDef { public string defName; }
            public class Pawn { public JobDef CurJobDef; }
            public class SoundDef { }

            public static class Rand
            {
                public static ulong StateCompressed;
                public static void PushState() { }
                public static void PopState() { }
            }

            public class TickManager
            {
                public AcceptanceReport PlayerCanControl => true;
            }

            public class Game { public bool PlayerHasControl = true; }

            public static class Current { public static Game Game = new Game(); }

            public class WorldComponent_GravshipController
            {
                public RimWorld.GravshipLandingMarker landingMarker;
                public RimWorld.Planet.PlanetTile takeoffTile;
                public RimWorld.Planet.PlanetTile landingTile;
                public Map map;
                public RimWorld.Planet.Gravship gravship;
                public bool LandingAreaConfirmationInProgress => landingMarker != null;

                // As the game's (WorldComponent_GravshipController.cs:107-123).
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                public void InitiateTakeoff(RimWorld.Building_GravEngine engine, RimWorld.Planet.PlanetTile targetTile)
                {
                    map = engine.Map;
                    takeoffTile = map.Tile;
                    landingTile = targetTile;
                }

                public void InitiateLanding() { }
                public void TakeoffEnded() { }
                public void LandingEnded() { }
                public void AbortLanding() { }
                public void PlaceGravship(RimWorld.Planet.Gravship gravship, IntVec3 root, Map map) { }
            }

            public static class Find
            {
                public static RimWorld.GameComponent_Anomaly Anomaly;
                public static WindowStack WindowStack = new WindowStack();
                public static RimWorld.Planet.WorldObjectsHolder WorldObjects = new RimWorld.Planet.WorldObjectsHolder();
                public static Map CurrentMap;
                public static List<Map> Maps = new List<Map>();
                public static RimWorld.Planet.World World = new RimWorld.Planet.World();
                public static RimWorld.Planet.TilePicker TilePicker = new RimWorld.Planet.TilePicker();
                public static WorldComponent_GravshipController GravshipController = new WorldComponent_GravshipController();
            }
        }

        namespace Verse.Sound
        {
            public static class SoundStarter
            {
                public static void PlayOneShotOnCamera(this Verse.SoundDef sound, Verse.Map onlyThisMap = null) { }
            }
        }

        namespace Verse.AI
        {
            public enum JobTag { Misc }

            public class Job { public Verse.JobDef def; }

            public class Pawn_JobTracker
            {
                public bool TryTakeOrderedJob(Job job, JobTag? tag = JobTag.Misc, bool requestQueueing = false) => true;
                public bool TryTakeOrderedJobPrioritizedWork(Job job, object giver, object cell) => true;
            }
        }

        namespace RimWorld.Planet
        {
            public struct PlanetTile
            {
                public int id;
                public PlanetLayerDef LayerDef;
                public bool Valid => id >= 0;
                public PlanetTile(int id) { this.id = id; LayerDef = null; }
                public static bool operator ==(PlanetTile a, PlanetTile b) => a.id == b.id;
                public static bool operator !=(PlanetTile a, PlanetTile b) => a.id != b.id;
                public override bool Equals(object o) => o is PlanetTile t && t.id == id;
                public override int GetHashCode() => id;
            }

            public class MapParent { public Verse.Map Map; public bool HasMap => Map != null; }

            public class PlanetLayerDef { public string defName; public bool isSpace; }
            public class Site { public PlanetTile Tile; }
            public abstract class TransportersArrivalAction { public abstract bool GeneratesMap { get; } }
            public class TransportersArrivalAction_VisitSpace : TransportersArrivalAction { public override bool GeneratesMap => true; }
            public class TransportersArrivalAction_LandInSpecificCell : TransportersArrivalAction { public override bool GeneratesMap => false; }

            public class TransportersArrivalAction_VisitSite : TransportersArrivalAction
            {
                public override bool GeneratesMap => true;
                private Site site;
                public TransportersArrivalAction_VisitSite(Site site) { this.site = site; }
            }

            public class Caravan { }

            // The four launches that carry an arrival action, with the parameter name the cancel's prefix reads.
            public static class CaravanShuttleUtility
            {
                public static void LaunchShuttle(Caravan caravan, PlanetTile destinationTile, TransportersArrivalAction arrivalAction) { }
            }

            public class WorldObjectsHolder
            {
                public List<Verse.Map> maps = new List<Verse.Map>();
                public MapParent MapParentAt(PlanetTile tile) =>
                    new MapParent { Map = maps.FirstOrDefault(m => m.Tile == tile) };
            }

            public enum WorldRenderMode { None, Planet }

            public class WorldRenderer { public WorldRenderMode wantedMode; }

            public class World { public WorldRenderer renderer = new WorldRenderer(); }

            // As the game's (TilePicker.cs:10-96): the delegates of the open picker, Active and ForGravship.
            public class TilePicker
            {
                public Func<PlanetTile, bool> validator;
                public Action<PlanetTile> tileChosen;
                public Action noTileChosen;
                public Action onGuiAction;
                public Action onUpdateAction;
                public bool active;
                public bool forGravship;
                public bool Active => active;
                public bool ForGravship => forGravship;

                public void StartTargeting_NewTemp(Func<PlanetTile, bool> validator, Action<PlanetTile> tileChosen,
                    Action onGuiAction = null, Action onUpdateAction = null, bool allowEscape = true,
                    Action noTileChosen = null, bool hideFormCaravanGizmo = false)
                {
                    this.validator = validator;
                    this.tileChosen = tileChosen;
                    this.onGuiAction = onGuiAction;
                    this.onUpdateAction = onUpdateAction;
                    this.noTileChosen = noTileChosen;
                    forGravship = hideFormCaravanGizmo;
                    active = true;
                }

                public void StopTargetingInt()
                {
                    forGravship = false;
                    active = false;
                }
            }

            public class Gravship { public PlanetTile destinationTile; }
        }

        namespace RimWorld
        {
            using Verse;

            public static class MessageTypeDefOf
            {
                public static MessageTypeDef RejectInput = new MessageTypeDef { defName = "RejectInput" };
            }

            public static class SoundDefOf { public static SoundDef Gravship_Land = new SoundDef(); }

            public class QuestPart { }
            public class QuestPart_NewColony : QuestPart { }

            public class Faction { }

            public static class PlanetLayerDefOf
            {
                public static RimWorld.Planet.PlanetLayerDef Orbit = new RimWorld.Planet.PlanetLayerDef { defName = "Orbit", isSpace = true };
                public static RimWorld.Planet.PlanetLayerDef Surface = new RimWorld.Planet.PlanetLayerDef { defName = "Surface" };
            }

            public class CompLaunchable
            {
                public void TryLaunch(RimWorld.Planet.PlanetTile destinationTile, RimWorld.Planet.TransportersArrivalAction arrivalAction) { }
            }

            public class ShipJob_Wait
            {
                private void Launch(RimWorld.Planet.PlanetTile destinationTile, RimWorld.Planet.TransportersArrivalAction arrivalAction) { }
            }

            public class RoyalTitlePermitWorker_CallShuttle
            {
                public void CallShuttleToCaravan(Pawn caller, object faction, bool free) { }
                public static void LaunchLocal(RimWorld.Planet.PlanetTile tile, RimWorld.Planet.TransportersArrivalAction arrivalAction) { }
            }


            public class Quest
            {
                public System.Collections.Generic.List<QuestPart> PartsListForReading = new System.Collections.Generic.List<QuestPart>();
                public void Accept(Pawn by) { }
            }

            public static class JobDefOf
            {
                public static JobDef PilotConsole = new JobDef { defName = "PilotConsole" };
                public static JobDef ActivateMonolith = new JobDef { defName = "ActivateMonolith" };
            }

            public class MonolithLevelDef { public string activateFloatMenuText; }
            public static class MonolithLevelDefOf { public static MonolithLevelDef VoidAwakened; }

            public class GameComponent_Anomaly
            {
                public MonolithLevelDef LevelDef;
                public MonolithLevelDef NextLevelDef;
            }

            public class Building_VoidMonolith
            {
                public string Label = "void monolith";
                public Texture2D UIIcon { get; } = new Texture2D();
                public void Activate(Pawn pawn) { }
                public void OrderActivation(Pawn pawn, bool sendMessage) { }
            }

            public class ColonistBar { public class Entry { } }

            public class Dialog_MessageBox : Window
            {
                public TaggedString text;
                public Action buttonAAction;
            }

            public class Building_GravEngine { public Map Map; }

            public class CompPilotConsole
            {
                public static int pickersOpened;
                public Building_GravEngine engine;

                // The game's method opens the landing-tile picker (CompPilotConsole.cs:61-204).
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                public void StartChoosingDestination_NewTemp(bool launching = true)
                {
                    if (engine == null) return;
                    pickersOpened++;
                    // As the game's: the picker's lambdas capture this and launching, so the compiler keeps both in a
                    // closure class nested in CompPilotConsole (the synced cancel reads ___launching from it).
                    Find.World.renderer.wantedMode = RimWorld.Planet.WorldRenderMode.Planet;
                    Find.TilePicker.StartTargeting_NewTemp(
                        tile => engine != null,
                        tile => { if (launching) engine.Map = engine.Map; },
                        null, null, true,
                        () => { if (!launching) engine.Map = engine.Map; },
                        hideFormCaravanGizmo: true);
                }
            }

            public static class GravshipUtility
            {
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                public static void PreLaunchConfirmation(Building_GravEngine engine, Action launchAction) =>
                    Find.WindowStack.Add(new Dialog_MessageBox
                    {
                        text = "ConfirmGravEngineLaunch".Translate(),
                        buttonAAction = launchAction
                    });

                // The dialog's Cancel button, lambda 4 of PreLaunchConfirmation: `() => { }` captures nothing, so the
                // compiler puts it in the shared <>c class, whose one instance holds no field.
                public sealed class SharedLambdas
                {
                    public static readonly SharedLambdas Instance = new SharedLambdas();

                    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                    public void PreLaunchCancel() { }
                }

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                public static void ArriveExistingMap(RimWorld.Planet.Gravship gravship) { }

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                public static void ArriveNewMap(RimWorld.Planet.Gravship gravship) { }
            }

            public class Designator_MoveGravship { public void DesignateSingleCell(IntVec3 c) { } }

            public class GravshipLandingMarker
            {
                public RimWorld.Planet.PlanetTile Tile;
                public void BeginLanding(WorldComponent_GravshipController controller) { }
            }
        }

        namespace Multiplayer.API
        {
            [AttributeUsage(AttributeTargets.Method)]
            public class SyncMethodAttribute : Attribute { }

            public abstract class Session
            {
                protected Session(Verse.Map map) { }
                public virtual Verse.Map Map => null;
                public virtual bool IsCurrentlyPausing(Verse.Map map) => false;
                public virtual Verse.FloatMenuOption GetBlockingWindowOptions(RimWorld.ColonistBar.Entry entry) => null;
                public virtual void PostRemoveSession() { }
            }
        }

        namespace Multiplayer.Common
        {
            public static class UnsafeActionTable
            {
                public static string TooltipOf(string id) => "T:" + id;
            }
        }

        namespace Multiplayer.Common.Networking.Packet
        {
            public record struct ClientFreezePacket(bool freeze);
        }

        namespace Multiplayer.Client.Guardrails
        {
            internal static class OrbitPair { public static bool Whole = true; }
            internal static class ArchonexusPair { public static bool Whole = true; }
        }

        namespace Multiplayer.Client.Util
        {
            public static class MpMethodUtil
            {
                public static System.Reflection.MethodInfo GetLambda(Type parentType, string parentMethod = null,
                    HarmonyLib.MethodType parentMethodType = HarmonyLib.MethodType.Normal, Type[] parentArgs = null,
                    int lambdaOrdinal = 0) =>
                    parentType == typeof(RimWorld.GravshipUtility) && parentMethod == "PreLaunchConfirmation" &&
                    lambdaOrdinal == 4
                        ? typeof(RimWorld.GravshipUtility.SharedLambdas).GetMethod("PreLaunchCancel")
                        : null;

                public static System.Reflection.MethodInfo GetLocalFunc(Type parentType, string parentMethod = null,
                    HarmonyLib.MethodType parentMethodType = HarmonyLib.MethodType.Normal, Type[] parentArgs = null,
                    string localFunc = null) =>
                    typeof(RimWorld.RoyalTitlePermitWorker_CallShuttle).GetMethod("LaunchLocal");
            }

            public static class MpLog { public static void Error(string text) { } }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class PlayerFactions { public static bool IsReal(RimWorld.Faction f) => f != null; }
            public static class MapRouting { public static bool IsHomeOf(Verse.Map map, RimWorld.Faction f) => false; }
        }

        namespace Multiplayer.Client.Patches
        {
            public static class LocationGeneratorLayerKeyPatch { public static bool Applied; }

            public static class CancelDesignatorDeselection
            {
                public static void EnableCanceling() { }
                public static void DisableCanceling() { }
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public class SessionManager
            {
                private readonly List<global::Multiplayer.API.Session> sessions = new List<global::Multiplayer.API.Session>();
                public IReadOnlyList<global::Multiplayer.API.Session> AllSessions => sessions.AsReadOnly();
                public bool AddSession(global::Multiplayer.API.Session session) { sessions.Add(session); return true; }

                public bool RemoveSession(global::Multiplayer.API.Session session)
                {
                    if (!sessions.Remove(session)) return false;
                    session.PostRemoveSession();
                    return true;
                }
            }
        }

        namespace Multiplayer.Client
        {
            public class Connection { public void Send(object packet) { } }

            public class MultiplayerGameComp { public bool unsafeActionsAllowed; public bool multifaction; }

            public class MultiplayerMapComp
            {
                public Verse.Map map;
                public Persistent.SessionManager sessionManager = new Persistent.SessionManager();
            }

            public class MultiplayerGame { public List<MultiplayerMapComp> mapComps = new List<MultiplayerMapComp>(); }

            public class AsyncTimeComp
            {
                public ulong randState;
                public Verse.TimeSpeed DesiredTimeSpeed;
            }

            public static class Multiplayer
            {
                public static Connection Client;
                public static bool ExecutingCmds;
                public static bool Ticking;
                public static bool dontSync;
                public static MultiplayerGameComp GameComp;
                public static MultiplayerGame game;
            }

            public static class TickPatch { public static bool currentExecutingCmdIssuedBySelf; }

            public static class Extensions
            {
                public static MultiplayerMapComp MpComp(this Verse.Map map) =>
                    Multiplayer.game?.mapComps?.FirstOrDefault(t => t.map == map);

                public static AsyncTimeComp AsyncTime(this Verse.Map map) => new AsyncTimeComp();
            }
        }

        namespace Probe
        {
            using Verse;
            using RimWorld;
            using RimWorld.Planet;
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.Persistent;
            using MP = global::Multiplayer.Client.Multiplayer;

            // A prefix that skips the method, as any cancel does.
            [HarmonyLib.HarmonyPatch(typeof(CompPilotConsole), nameof(CompPilotConsole.StartChoosingDestination_NewTemp))]
            public static class Skipper
            {
                static bool Prefix() => false;
            }

            public static class Game
            {
                private static Map map;
                private static CompPilotConsole console;

                public static void Reset()
                {
                    MP.Client = new Connection();
                    MP.ExecutingCmds = true;
                    MP.Ticking = false;
                    MP.GameComp = new MultiplayerGameComp();
                    MP.game = new MultiplayerGame();
                    map = new Map { Tile = new PlanetTile(7) };
                    MP.game.mapComps.Add(new MultiplayerMapComp { map = map });
                    Find.WorldObjects = new WorldObjectsHolder();
                    Find.WorldObjects.maps.Add(map);
                    Find.WindowStack = new WindowStack();
                    dialogTiles.Clear();
                    Find.CurrentMap = map;
                    Find.GravshipController = new WorldComponent_GravshipController();
                    Find.TilePicker = new TilePicker();
                    Find.World = new World();
                    console =new CompPilotConsole { engine = new Building_GravEngine { Map = map } };
                    CompPilotConsole.pickersOpened = 0;
                    Log.Last = null;
                }

                public static void SetAllowed(bool value) => MP.GameComp.unsafeActionsAllowed = value;
                public static void SetExecutingCmds(bool value) => MP.ExecutingCmds = value;
                public static void SetTicking(bool value) => MP.Ticking = value;

                // The launch ritual's outcome without a grav anchor (RitualOutcomeEffectWorker_GravshipLaunch.cs:42-45).
                // Its launch action captures the local consoleComp, so the compiler puts the console in a closure field.
                public static void PreLaunchConfirmation()
                {
                    var consoleComp = console;
                    GravshipUtility.PreLaunchConfirmation(consoleComp.engine,
                        () => consoleComp.StartChoosingDestination_NewTemp());
                    dialogTiles[Find.WindowStack.Windows.Last()] = consoleComp.engine.Map.Tile.id;
                }

                // Each pre-launch dialog with the tile of the map it asks about, for the checks only.
                private static readonly Dictionary<Window, int> dialogTiles = new Dictionary<Window, int>();

                // A player confirms the pre-launch dialog of the map at this tile. The confirm is the dialog's own
                // launch action, synced (SyncDelegates.cs, Apply lambda 0), so it runs in a command on every client.
                public static void ConfirmDialogAt(int tile) =>
                    Find.WindowStack.Windows.OfType<Dialog_MessageBox>()
                        .First(d => dialogTiles.TryGetValue(d, out var t) && t == tile)
                        .buttonAAction();

                // The dialog of the map at this tile closes on this client alone, as Dialog_MessageBox closes itself
                // when its button is pressed (Dialog_MessageBox.cs:121-134).
                public static void CloseDialogAt(int tile) =>
                    Find.WindowStack.Windows.OfType<Dialog_MessageBox>()
                        .First(d => dialogTiles.TryGetValue(d, out var t) && t == tile)
                        .Close();

                // A pre-launch dialog whose launch action holds no console, as another mod could add one.
                public static void PreLaunchConfirmationWithoutAConsole()
                {
                    GravshipUtility.PreLaunchConfirmation(console.engine, () => { });
                    dialogTiles[Find.WindowStack.Windows.Last()] = -1;
                }

                // The tiles of the pre-launch dialogs still on screen, in the window order.
                public static string DialogTiles() =>
                    string.Join(",", Find.WindowStack.Windows.OfType<Dialog_MessageBox>()
                        .Select(d => dialogTiles.TryGetValue(d, out var t) ? t : 0));

                // Called through reflection, as the patched method is.
                public static void StartChoosingDestination(bool launching) =>
                    typeof(CompPilotConsole).GetMethod(nameof(CompPilotConsole.StartChoosingDestination_NewTemp))
                        .Invoke(console, new object[] { launching });

                // The landing-tile confirm (CompPilotConsole.cs:120-126) begins the takeoff toward this tile.
                public static void InitiateTakeoff(int target) =>
                    typeof(WorldComponent_GravshipController).GetMethod(nameof(WorldComponent_GravshipController.InitiateTakeoff))
                        .Invoke(Find.GravshipController, new object[] { console.engine, new PlanetTile(target) });

                // The ship arrives at a new map at this tile (GravshipUtility.ArriveNewMap).
                public static void ArriveNewMap(int tile)
                {
                    var arrival = new Map { Tile = new PlanetTile(tile) };
                    MP.game.mapComps.Add(new MultiplayerMapComp { map = arrival });
                    Find.WorldObjects.maps.Add(arrival);
                    typeof(GravshipUtility).GetMethod(nameof(GravshipUtility.ArriveNewMap))
                        .Invoke(null, new object[] { new Gravship { destinationTile = new PlanetTile(tile) } });
                }

                // Another map, at this tile, with its own pilot console.
                public static void AddMap(int tile)
                {
                    var other = new Map { Tile = new PlanetTile(tile) };
                    MP.game.mapComps.Add(new MultiplayerMapComp { map = other });
                    Find.WorldObjects.maps.Add(other);
                }

                private static Map MapAt(int tile) => Find.WorldObjects.maps.First(m => m.Tile.id == tile);

                private static CompPilotConsole ConsoleAt(int tile) =>
                    new CompPilotConsole { engine = new Building_GravEngine { Map = MapAt(tile) } };

                // This client looks at the map at this tile (Find.CurrentMap is each viewer's own).
                public static void View(int tile) => Find.CurrentMap = MapAt(tile);

                public static void PreLaunchConfirmationAt(int tile)
                {
                    var other = ConsoleAt(tile);
                    GravshipUtility.PreLaunchConfirmation(other.engine, () => other.StartChoosingDestination_NewTemp());
                    dialogTiles[Find.WindowStack.Windows.Last()] = tile;
                }

                public static void StartChoosingDestinationAt(int tile, bool launching) =>
                    typeof(CompPilotConsole).GetMethod(nameof(CompPilotConsole.StartChoosingDestination_NewTemp))
                        .Invoke(ConsoleAt(tile), new object[] { launching });

                // A player pressed Cancel on a pre-launch confirmation; the sync runs lambda 4 in a command.
                public static void PreLaunchCancel() =>
                    typeof(GravshipUtility.SharedLambdas).GetMethod(nameof(GravshipUtility.SharedLambdas.PreLaunchCancel))
                        .Invoke(GravshipUtility.SharedLambdas.Instance, new object[0]);

                // The server's UnsafeActions command turns the flag off (AsyncWorldTimeComp.ExecuteCmd).
                public static void FlagTurnsOff()
                {
                    MP.GameComp.unsafeActionsAllowed = false;
                    GravshipTravelUtils.OnUnsafeActionsSet(true, false);
                }

                public static void FlagSet(bool wasAllowed, bool allowed)
                {
                    MP.GameComp.unsafeActionsAllowed = allowed;
                    GravshipTravelUtils.OnUnsafeActionsSet(wasAllowed, allowed);
                }

                public static int PickerOpened() => CompPilotConsole.pickersOpened;

                public static bool PickerActive() => Find.TilePicker.Active;

                public static string WantedMode() => Find.World.renderer.wantedMode.ToString();

                public static string Sessions() =>
                    string.Join(",", MP.game.mapComps.SelectMany(c => c.sessionManager.AllSessions)
                        .OfType<GravshipTravelSession>().Select(s => s.InitialTile.id));

                public static bool Paused() =>
                    MP.game.mapComps.SelectMany(c => c.sessionManager.AllSessions).Any(s => s.IsCurrentlyPausing(map));

                public static int Dialogs() => Find.WindowStack.Windows.OfType<Dialog_MessageBox>().Count();

                public static string Logged() => Log.Last;
            }
        }
        """;
}
