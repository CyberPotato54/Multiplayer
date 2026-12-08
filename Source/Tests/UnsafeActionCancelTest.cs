using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// The cancel prefixes of Client/Guardrails/UnsafeActionCancels.cs (design S section 4: C1, C2, C5 and C6), compiled
/// with stand-ins for the game and client types they read and invoked the way Harmony invokes them: a prefix that returns
/// false skips the original, and an ordered-job prefix also sets the original's result by ref. The launch ritual's two
/// cancels (C3 in CancelDialogBeginRitual, C4 in RitualSession.Start) live in Client/Persistent; those two files are
/// compiled into a second assembly with their own stand-ins.
/// </summary>
[TestFixture]
public class UnsafeActionCancelTest
{
    private const string Ns = "Multiplayer.Client.Guardrails.";
    private const string PersistentNs = "Multiplayer.Client.Persistent.";
    private const string GravPilotLine = "Unsafe action GRAV-PILOT was cancelled: the server does not allow it.";
    private const string GravRitualLine = "Unsafe action GRAV-RITUAL was cancelled: the server does not allow it.";
    private const string MonoAwakenLine = "Unsafe action MONO-AWAKEN was cancelled: the server does not allow it.";
    private const string ArchonLine = "Unsafe action ARCHON-MOVE was cancelled: the server does not allow it.";
    private const string OrbitLine = "Unsafe action ORBIT-TRAVEL was cancelled: the server does not allow it.";

    private static readonly string[] Sources =
    [
        "Guardrails/UnsafeActions.cs",
        "Guardrails/OrbitTravelRule.cs",
        "Guardrails/UnsafeActionCancels.cs",
    ];

    private static readonly string[] RitualSources =
    [
        "Guardrails/UnsafeActions.cs",
        "Persistent/RitualPatches.cs",
        "Persistent/RitualSession.cs",
    ];

    // Every client file that declares a class the table lists as a cancel class.
    private static readonly string[] CancelSources =
    [
        "Guardrails/UnsafeActionCancels.cs",
        "Persistent/RitualPatches.cs",
        "Persistent/RitualSession.cs",
    ];

    private Assembly asm = null!;
    private Assembly ritualAsm = null!;

    [OneTimeSetUp]
    public void CompileTheCancels()
    {
        asm = ClientCompile.Compile("UnsafeActionCancelsUnderTest", Sources, GameStandIns);
        ritualAsm = ClientCompile.Compile("RitualCancelsUnderTest", RitualSources, RitualStandIns,
            EmitFacades.Select(f => Path.Combine(FrameworkDir, f)).ToArray());
    }

    // RitualPatches.cs holds a transpiler; Harmony's CodeInstruction names OpCode and Label through these facades.
    private static readonly string[] EmitFacades =
        ["System.Reflection.Primitives.dll", "System.Reflection.Emit.ILGeneration.dll"];

    private static string FrameworkDir => Path.GetDirectoryName(typeof(object).Assembly.Location)!;

    // Every test starts inside a command of a multiplayer game, with the flag off and void awakening not next.
    [SetUp]
    public void InACommand_FlagOff()
    {
        Probe("Reset");
        Ritual("Reset");
    }

    // ---- C1 and C2(b): the ordered-job prefix ----

    [Test]
    public void PilotJob_InACommand_FlagOff_IsCancelled()
    {
        var (runs, result) = OrderedJob("PilotConsole");

        Assert.That(runs, Is.False);
        Assert.That(result, Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
        Assert.That(Probe("Shown"), Is.EqualTo("T:GRAV-PILOT|RejectInput|historical=False"));
    }

    [Test]
    public void PilotJob_InACommand_FlagOn_Runs()
    {
        Probe("SetAllowed", true);

        var (runs, result) = OrderedJob("PilotConsole");

        Assert.That(runs, Is.True);
        Assert.That(result, Is.True, "the prefix leaves the result to the original");
        Assert.That(Probe("Logged"), Is.Null);
    }

    // Review Focus 4: the interface's own call, which the sync intercepts and sends, is not a command.
    [Test]
    public void PilotJob_OutsideACommand_Runs()
    {
        Probe("SetExecutingCmds", false);

        var (runs, _) = OrderedJob("PilotConsole");

        Assert.That(runs, Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OtherJob_InACommand_FlagOff_Runs()
    {
        Probe("SetNext", "VoidAwakened");

        var (runs, _) = OrderedJob("Other");

        Assert.That(runs, Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void ActivateJob_TowardVoidAwakening_IsCancelled()
    {
        Probe("SetNext", "VoidAwakened");

        var (runs, result) = OrderedJob("ActivateMonolith");

        Assert.That(runs, Is.False);
        Assert.That(result, Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(MonoAwakenLine));
    }

    [TestCase("Waking")]
    [TestCase("none")]
    public void ActivateJob_BelowVoidAwakening_Runs(string next)
    {
        Probe("SetNext", next);

        var (runs, _) = OrderedJob("ActivateMonolith");

        Assert.That(runs, Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void ActivateJob_TowardVoidAwakening_FlagOn_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetAllowed", true);

        Assert.That(OrderedJob("ActivateMonolith").runs, Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OrderedJob_PatchesBothJobTrackerMethods()
    {
        var targets = ((IEnumerable<MethodBase>)Hook("OrderedJobCancel", "TargetMethods").Invoke(null, null)!).ToList();

        Assert.That(targets.Select(m => m?.DeclaringType?.Name + "." + m?.Name), Is.EqualTo(new[]
        {
            "Pawn_JobTracker.TryTakeOrderedJob", "Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork",
        }));
    }

    // ---- C2(a): Building_VoidMonolith.OrderActivation ----

    [Test]
    public void OrderActivation_TowardVoidAwakening_InACommand_IsCancelled()
    {
        Probe("SetNext", "VoidAwakened");

        Assert.That(Prefix("MonolithOrderActivationCancel"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(MonoAwakenLine));
    }

    [Test]
    public void OrderActivation_TowardVoidAwakening_InACommand_FlagOn_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetAllowed", true);

        Assert.That(Prefix("MonolithOrderActivationCancel"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OrderActivation_TowardVoidAwakening_OutsideACommand_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetExecutingCmds", false);

        Assert.That(Prefix("MonolithOrderActivationCancel"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OrderActivation_BelowVoidAwakening_Runs()
    {
        Probe("SetNext", "Waking");

        Assert.That(Prefix("MonolithOrderActivationCancel"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // ---- C5: the landing-tile confirm, lambda 5 of CompPilotConsole.StartChoosingDestination_NewTemp ----

    // Review Focus 1: the flag is off at the confirm, whatever it was when the picker opened. The prefix reads the flag
    // when the confirm executes.
    [Test]
    public void LandingConfirm_InACommand_FlagOff_IsCancelled()
    {
        Assert.That(Prefix("LandingConfirmCancel"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
    }

    [Test]
    public void LandingConfirm_FlagOn_Runs()
    {
        Probe("SetAllowed", true);

        Assert.That(Prefix("LandingConfirmCancel"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void LandingConfirm_OutsideACommand_Runs()
    {
        Probe("SetExecutingCmds", false);

        Assert.That(Prefix("LandingConfirmCancel"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // Lambda 5 is the launch action itself (1.6.4871: <>c__DisplayClass14_1.<StartChoosingDestination_NewTemp>b__5,
    // fields tile and CS$<>8__locals1). The game makes it only when launching is true, and the sync sends the outer
    // closure's launching with the command. So the prefix does not read launching: a forged false would let the launch
    // through.
    [Test]
    public void LandingConfirm_TakesNothingAForgedClosureControls()
    {
        Assert.That(Hook("LandingConfirmCancel", "Prefix").GetParameters(), Is.Empty);
    }

    [Test]
    public void LandingConfirm_TargetsLambda5_OfTheLaunchClosure()
    {
        Probe("SetLambda", "LaunchClosure");

        var target = (MethodBase)Hook("LandingConfirmCancel", "TargetMethod").Invoke(null, null)!;

        Assert.That(target.DeclaringType!.Name, Is.EqualTo("LaunchClosure"));
        Assert.That(Probe("AskedLambda"), Is.EqualTo("CompPilotConsole.StartChoosingDestination_NewTemp#5"));
    }

    [TestCase("NoTileClosure")]
    [TestCase("NoLaunchingClosure")]
    public void LandingConfirm_AnotherClosure_FailsAtPatchTime(string closure)
    {
        Probe("SetLambda", closure);

        var e = Assert.Throws<TargetInvocationException>(() =>
            Hook("LandingConfirmCancel", "TargetMethod").Invoke(null, null))!;

        Assert.That(e.InnerException!.Message, Does.Contain("StartChoosingDestination_NewTemp"));
        Assert.That(e.InnerException.Message, Does.Contain(closure));
    }

    // ---- The launch picker: CompPilotConsole.StartChoosingDestination_NewTemp(bool launching) ----

    // The pre-launch confirmation's confirm (lambda 0 of RitualOutcomeEffectWorker_GravshipLaunch.Apply) runs in a
    // command. The picker does not open, and the session the confirmation opened at the engine's tile closes.
    [Test]
    public void ChooseDestination_Launching_InACommand_FlagOff_IsCancelled()
    {
        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), true]), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
        Assert.That(Probe("Shown"), Is.EqualTo("T:GRAV-PILOT|RejectInput|historical=False"));
        Assert.That(Probe("ClosedTiles"), Is.EqualTo("7 before takeoff"));
    }

    // A launch ritual under way when the flag turns off finishes in the map tick; on a map with a grav anchor its outcome
    // opens the picker there.
    [Test]
    public void ChooseDestination_Launching_InTheMapTick_FlagOff_IsCancelled()
    {
        Probe("SetExecutingCmds", false);
        Probe("SetTicking", true);

        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), true]), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(GravPilotLine));
        Assert.That(Probe("ClosedTiles"), Is.EqualTo("7 before takeoff"));
    }

    [Test]
    public void ChooseDestination_FlagOn_Runs()
    {
        Probe("SetAllowed", true);

        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), true]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
        Assert.That(Probe("ClosedTiles"), Is.EqualTo(""));
    }

    // The view-range gizmo passes launching false and only shows the range.
    [Test]
    public void ChooseDestination_NotLaunching_Runs()
    {
        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), false]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
        Assert.That(Probe("ClosedTiles"), Is.EqualTo(""));
    }

    // The interface's own call is neither a command nor the tick.
    [Test]
    public void ChooseDestination_OutsideACommandAndTheTick_Runs()
    {
        Probe("SetExecutingCmds", false);

        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), true]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
        Assert.That(Probe("ClosedTiles"), Is.EqualTo(""));
    }

    [Test]
    public void ChooseDestination_OutsideAMultiplayerGame_Runs()
    {
        Probe("LeaveTheGame");
        Probe("SetTicking", true);

        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", 7), true]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // Without an engine the game's method returns at once; the cancel still skips it and closes nothing.
    [Test]
    public void ChooseDestination_WithoutAnEngine_ClosesNothing()
    {
        Assert.That(Prefix("ChooseDestinationCancel", [Probe("NewConsole", (object?)null), true]), Is.False);
        Assert.That(Probe("ClosedTiles"), Is.EqualTo(""));
    }

    // ---- C6: Building_VoidMonolith.Activate(Pawn), in the map tick ----

    [Test]
    public void Activate_WithTheActivateJob_TowardVoidAwakening_IsCancelled()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetExecutingCmds", false);

        Assert.That(Activate("ActivateMonolith"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(MonoAwakenLine));
    }

    // The debug "Dev activate" gizmo (SyncDelegates.cs:272, Building_VoidMonolith.cs:674-681) is the only caller of
    // Activate inside a command, and it hands Activate a random colonist with any job.
    [Test]
    public void Activate_InACommand_WithAnotherJob_TowardVoidAwakening_IsCancelled()
    {
        Probe("SetNext", "VoidAwakened");

        Assert.That(Activate("Other"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(MonoAwakenLine));
    }

    [Test]
    public void Activate_InACommand_WithAnotherJob_FlagOn_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetAllowed", true);

        Assert.That(Activate("Other"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void Activate_InACommand_WithAnotherJob_BelowVoidAwakening_Runs()
    {
        Probe("SetNext", "Waking");

        Assert.That(Activate("Other"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // Review Focus 5: the scenario's auto-activation in the map tick hands Activate a colonist with another job, and a
    // skip there would repeat every tick.
    [Test]
    public void Activate_WithAnotherJob_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetExecutingCmds", false);

        Assert.That(Activate("Other"), Is.True);
        Assert.That(Activate(null), Is.True, "a pawn without a job");
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void Activate_WithoutAPawn_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetExecutingCmds", false);

        Assert.That(Prefix("MonolithActivateCancel", [null]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void Activate_FlagOn_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetAllowed", true);

        Assert.That(Activate("ActivateMonolith"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void Activate_BelowVoidAwakening_Runs()
    {
        Probe("SetNext", "Waking");

        Assert.That(Activate("ActivateMonolith"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // A single-player game has no game comp to read; the map tick runs Activate there too.
    [Test]
    public void Activate_OutsideAMultiplayerGame_Runs()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("LeaveTheGame");

        Assert.That(Activate("ActivateMonolith"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // ---- ARCHON-MOVE: the accept of a quest that founds a colony (ArchonexusAcceptCancel) ----

    private bool Accept(bool foundsAColony) => Prefix("ArchonexusAcceptCancel", [Probe("NewQuest", foundsAColony)]);

    [Test]
    public void ArchonAccept_InACommand_FlagOff_IsCancelled()
    {
        Assert.That(Accept(foundsAColony: true), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(ArchonLine));
        Assert.That(Probe("Shown"), Is.EqualTo("T:ARCHON-MOVE|RejectInput|historical=False"));
    }

    [Test]
    public void ArchonAccept_FlagOn_Runs()
    {
        Probe("SetAllowed", true);

        Assert.That(Accept(foundsAColony: true), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // The interface's own call, which the sync intercepts and sends, is not a command.
    [Test]
    public void ArchonAccept_OutsideACommand_Runs()
    {
        Probe("SetExecutingCmds", false);

        Assert.That(Accept(foundsAColony: true), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void ArchonAccept_OfAnotherQuest_Runs()
    {
        Assert.That(Accept(foundsAColony: false), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void ArchonAccept_OutsideAMultiplayerGame_Runs()
    {
        Probe("LeaveTheGame");

        Assert.That(Accept(foundsAColony: true), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // A refused accept must not reach the owner stamp, which writes before the original runs.
    [Test]
    public void ArchonAccept_RunsBeforeTheOwnerStamp()
    {
        int PriorityOf(string file, string type)
        {
            var attributes = ClientSource.Root(file).DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.Text == type).AttributeLists.SelectMany(l => l.Attributes)
                .Single(a => a.Name.ToString() == "HarmonyPriority");
            var text = attributes.ArgumentList!.Arguments.Single().ToString().Replace(" ", "");
            return text switch
            {
                "Priority.First" => HarmonyLib.Priority.First,
                "Priority.First+1" => HarmonyLib.Priority.First + 1,
                _ => throw new AssertionException("priority " + text),
            };
        }

        Assert.That(PriorityOf("Guardrails/UnsafeActionCancels.cs", "ArchonexusAcceptCancel"),
            Is.GreaterThan(PriorityOf("Factions/QuestOwners.cs", "StampQuestOwnerOnAccept")));
        var patch = ClientSource.Root("Guardrails/UnsafeActionCancels.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ArchonexusAcceptCancel");
        Assert.That(string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c))),
            Does.Contain("[HarmonyPatch(typeof(Quest),nameof(Quest.Accept))]"));
    }

    // ---- ORBIT-TRAVEL: a launch to orbit (OrbitTravelCancel) ----

    // The destination tile of the launch is an argument of the method, as the prefix reads it (__args).
    private bool Launch(string arrival, string layer = "orbit") =>
        Prefix("OrbitTravelCancel", [Probe("NewArrival", arrival), new object[] { Probe("NewTile", layer, 7) }]);

    // Every arrival action that makes a map, and the one that lands in an orbit map that already exists.
    [TestCase("space")]
    [TestCase("siteOrbit")]
    [TestCase("attack")]
    [TestCase("ship")]
    [TestCase("land")]
    public void OrbitLaunch_InACommand_FlagOff_IsCancelled(string arrival)
    {
        Assert.That(Launch(arrival), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
        Assert.That(Probe("Shown"), Is.EqualTo("T:ORBIT-TRAVEL|RejectInput|historical=False"));
    }

    [TestCase("space")]
    [TestCase("land")]
    public void OrbitLaunch_FlagOn_Runs(string arrival)
    {
        Probe("SetAllowed", true);

        Assert.That(Launch(arrival), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [TestCase("space")]
    [TestCase("land")]
    public void OrbitLaunch_OutsideACommand_Runs(string arrival)
    {
        Probe("SetExecutingCmds", false);

        Assert.That(Launch(arrival), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // A launch with no action to an orbit tile that holds a map lands in that map (TravellingTransporters.Arrived).
    [Test]
    public void OrbitLaunch_WithNoAction_ToATileThatHoldsAMap_IsCancelled()
    {
        Probe("AddMapAt", 7);

        Assert.That(Launch(null!), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
    }

    [Test]
    public void OrbitLaunch_WithNoAction_ToAnEmptyOrbitTile_Runs()
    {
        Probe("AddMapAt", 8);

        Assert.That(Launch(null!), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // ---- a colony's own home in orbit (I1) ----

    // Landing in a colony's home map makes no new map, so the way back to a colony that lives in orbit is not refused:
    // pods, a shuttle, "land in existing map", a visit and a launch with no action, for its own home and for another colony's.
    [TestCase("land")]
    [TestCase("space")]
    [TestCase("siteOrbit")]
    [TestCase("ship")]
    [TestCase("none")]
    public void OrbitLaunch_ToAColonysHomeMap_Runs_OwnOrAnothers(string arrival)
    {
        Probe("AddHomeMapAt", 7);

        Assert.That(Launch(arrival == "none" ? null! : arrival), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    // A home on another tile does not exempt this tile, and a map that is no home (a generated location, or a visited
    // site of a real faction) stays refused. A forged launch names an action and a tile, never a home.
    [TestCase("land")]
    [TestCase("space")]
    [TestCase("none")]
    public void OrbitLaunch_ToAGeneratedLocation_OrWithAHomeElsewhere_IsCancelled(string arrival)
    {
        Probe("AddHomeMapAt", 8);
        Probe("AddMapAt", 7);

        Assert.That(Launch(arrival == "none" ? null! : arrival), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
    }

    [TestCase("land")]
    [TestCase("none")]
    public void OrbitLaunch_ToAMapOfARealFactionThatIsNoHome_IsCancelled(string arrival)
    {
        Probe("AddForeignMapAt", 7);

        Assert.That(Launch(arrival == "none" ? null! : arrival), Is.False);
    }

    [Test]
    public void AForgedLand_ToAnOrbitTileWithNoMap_IsCancelled()
    {
        Probe("AddHomeMapAt", 8);

        Assert.That(Launch("land"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
    }

    // The layer def's space flag covers a space layer that is not Orbit; the guards grey the same tiles.
    [TestCase("space")]
    [TestCase("land")]
    public void AModdedSpaceLayer_IsRefusedLikeOrbit(string arrival)
    {
        Assert.That(Launch(arrival, "modded"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
    }

    // ---- where the block applies (ruling 4) ----

    // The hash patch applied and multifaction off: a launch to orbit is as in 0.1.2.
    [TestCase("space")]
    [TestCase("land")]
    [TestCase("siteOrbit")]
    public void WithTheHashPatchApplied_AndMultifactionOff_AnOrbitLaunchRuns(string arrival)
    {
        Probe("SetHashPatch", true);
        Probe("SetMultifaction", false);

        Assert.That(Launch(arrival), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void WithTheHashPatchApplied_AndMultifactionOff_ALaunchWithNoAction_ToAMap_Runs()
    {
        Probe("SetHashPatch", true);
        Probe("AddMapAt", 7);

        Assert.That(Launch(null!), Is.True);
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void ExceptWithThePatchAppliedAndMultifactionOff_AnOrbitLaunchIsCancelled(bool hashPatch, bool multifaction)
    {
        Probe("SetHashPatch", hashPatch);
        Probe("SetMultifaction", multifaction);

        Assert.That(Launch("space"), Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo(OrbitLine));
    }

    // The same actions on the surface, and the actions that make no map in orbit (a gift), are not orbit travel.
    [TestCase("space")]
    [TestCase("siteSurface")]
    [TestCase("attack")]
    [TestCase("land")]
    public void ASurfaceLaunch_InACommand_FlagOff_Runs(string arrival)
    {
        Assert.That(Launch(arrival, "surface"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [TestCase("gift")]
    [TestCase("form")]
    public void AnOrbitLaunch_ThatMakesNoMap_FlagOff_Runs(string arrival)
    {
        Assert.That(Launch(arrival), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void ALaunch_WithNoTileArgument_Runs()
    {
        Assert.That(Prefix("OrbitTravelCancel", [Probe("NewArrival", "space"), new object[] { "not a tile", 3 }]), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OrbitLaunch_OutsideAMultiplayerGame_Runs()
    {
        Probe("LeaveTheGame");

        Assert.That(Launch("space"), Is.True);
        Assert.That(Probe("Logged"), Is.Null);
    }

    [Test]
    public void OrbitLaunch_PatchesTheFourLaunches_EachWithAnArrivalActionParameter()
    {
        var targets = ((IEnumerable<MethodBase>)Hook("OrbitTravelCancel", "TargetMethods").Invoke(null, null)!).ToList();

        Assert.That(targets.Select(t => t.DeclaringType!.Name + "." + t.Name), Is.EqualTo(new[]
        {
            "CompLaunchable.TryLaunch", "CaravanShuttleUtility.LaunchShuttle", "ShipJob_Wait.Launch",
            "RoyalTitlePermitWorker_CallShuttle.LaunchLocal",
        }));
        Assert.That(targets, Has.All.Matches<MethodBase>(t => t.GetParameters().Any(p => p.Name == "arrivalAction")));
        Assert.That(Probe("AskedLocalFunc"), Is.EqualTo("RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan/Launch"));
    }

    // The gift prefixes rewrite the arrival action first when they run first; a refused launch must not be rewritten.
    [Test]
    public void OrbitLaunch_RunsBeforeTheGiftPrefixes()
    {
        int PriorityOf(string file, string type)
        {
            var attribute = ClientSource.Root(file).DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.Text == type).AttributeLists.SelectMany(l => l.Attributes)
                .Single(a => a.Name.ToString() == "HarmonyPriority");
            return attribute.ArgumentList!.Arguments.Single().ToString().Replace(" ", "") switch
            {
                "Priority.First" => HarmonyLib.Priority.First,
                "Priority.First+1" => HarmonyLib.Priority.First + 1,
                var other => throw new AssertionException("priority " + other),
            };
        }

        var cancel = PriorityOf("Guardrails/UnsafeActionCancels.cs", "OrbitTravelCancel");
        Assert.That(cancel, Is.GreaterThan(PriorityOf("Persistent/PodGiftPatches.cs", "GiftLaunchOnOtherPaths")));
        Assert.That(cancel, Is.GreaterThan(PriorityOf("Persistent/PodGiftPatches.cs", "GiftLaunchInCommand")));
    }

    // ---- C3: the launch ritual's session is not created (CancelDialogBeginRitual) ----

    // The cancel comes before the dialog's PostOpen, which fills the assignments and notifies the outcome comps, so a
    // cancelled dialog changes nothing.
    [Test]
    public void GravshipRitualDialog_FlagOff_CreatesNoSession()
    {
        Assert.That(RitualDialog(gravship: true), Is.False);

        Assert.That(Ritual("Sessions"), Is.EqualTo(""));
        Assert.That(Ritual("PostOpenCalls"), Is.EqualTo(0), "the cancel comes before PostOpen");
        Assert.That(Ritual("Opened"), Is.EqualTo(0));
        Assert.That(Ritual("Logged"), Is.EqualTo(GravRitualLine));
        Assert.That(Ritual("Shown"), Is.EqualTo("T:GRAV-RITUAL|RejectInput|historical=False"));
    }

    // JobDriver_PilotConsole opens the launch ritual in the map tick: a pilot job ordered while the flag was on.
    [Test]
    public void GravshipRitualDialog_InTheMapTick_FlagOff_CreatesNoSession()
    {
        Ritual("SetExecutingCmds", false);
        Ritual("SetTicking", true);

        Assert.That(RitualDialog(gravship: true), Is.False);
        Assert.That(Ritual("Sessions"), Is.EqualTo(""));
        Assert.That(Ritual("Logged"), Is.EqualTo(GravRitualLine));
    }

    [Test]
    public void GravshipRitualDialog_FlagOn_CreatesTheSession()
    {
        Ritual("SetAllowed", true);

        Assert.That(RitualDialog(gravship: true), Is.False, "the session takes the dialog's place");
        Assert.That(Ritual("Sessions"), Is.EqualTo("gravship"));
        Assert.That(Ritual("PostOpenCalls"), Is.EqualTo(1));
        Assert.That(Ritual("Logged"), Is.Null);
    }

    [Test]
    public void OtherRitualDialog_FlagOff_CreatesTheSession()
    {
        Assert.That(RitualDialog(gravship: false), Is.False);
        Assert.That(Ritual("Sessions"), Is.EqualTo("other"));
        Assert.That(Ritual("Logged"), Is.Null);
    }

    // The interface's own dialog is not a command: it opens as before, and the guard has greyed out its gizmo.
    [Test]
    public void GravshipRitualDialog_InTheInterface_IsLeftToTheGame()
    {
        Ritual("SetExecutingCmds", false);

        Assert.That(RitualDialog(gravship: true), Is.True);
        Assert.That(Ritual("Sessions"), Is.EqualTo(""));
        Assert.That(Ritual("Logged"), Is.Null);
    }

    // ---- C4: the launch ritual does not begin (RitualSession.Start) ----

    // A session saved while the flag was on, or a forged Start: the session goes, and neither the gravship options nor
    // the ritual's action (behavior.TryExecuteOn) run.
    [Test]
    public void GravshipSessionStart_FlagOff_RemovesTheSession_AndDoesNotRunTheAction()
    {
        StartSession(gravship: true);

        Assert.That(Ritual("Sessions"), Is.EqualTo(""), "Remove() ran");
        Assert.That(Ritual("ActionCalls"), Is.EqualTo(0));
        Assert.That(Ritual("BehaviorOptions"), Is.EqualTo("False,False,False"));
        Assert.That(Ritual("Logged"), Is.EqualTo(GravRitualLine));
        Assert.That(Ritual("Shown"), Is.EqualTo("T:GRAV-RITUAL|RejectInput|historical=False"));
    }

    [Test]
    public void GravshipSessionStart_FlagOn_RunsTheAction()
    {
        Ritual("SetAllowed", true);

        StartSession(gravship: true);

        Assert.That(Ritual("ActionCalls"), Is.EqualTo(1));
        Assert.That(Ritual("BehaviorOptions"), Is.EqualTo("True,True,True"));
        Assert.That(Ritual("Sessions"), Is.EqualTo(""), "the action returned true");
        Assert.That(Ritual("Logged"), Is.Null);
    }

    // D7: a colony sitter does not start a gravship launch. The start does nothing and keeps the session: no Remove, no
    // ritual setting, no action, no unsafe-actions cancel (it consumes nothing, and the owner's setup survives).
    [Test]
    public void GravshipSessionStart_ForASitter_DoesNothing_AndKeepsTheSession()
    {
        Ritual("SetAllowed", true);
        Ritual("SetSitting", true);

        StartSession(gravship: true);

        Assert.That(Ritual("Asked"), Is.EqualTo("Gravship launch"));
        Assert.That(Ritual("ActionCalls"), Is.EqualTo(0));
        Assert.That(Ritual("BehaviorOptions"), Is.EqualTo("False,False,False"));
        Assert.That(Ritual("Sessions"), Is.EqualTo("gravship"), "the session stays for the owner");
        Assert.That(Ritual("Logged"), Is.Null);
    }

    [Test]
    public void GravshipSessionStart_ForANonSitter_AsksTheGuard_AndRuns()
    {
        Ritual("SetAllowed", true);

        StartSession(gravship: true);

        Assert.That(Ritual("Asked"), Is.EqualTo("Gravship launch"));
        Assert.That(Ritual("ActionCalls"), Is.EqualTo(1));
    }

    [Test]
    public void OtherSessionStart_ForASitter_RunsTheAction_AndNeverAsksTheGuard()
    {
        Ritual("SetSitting", true);

        StartSession(gravship: false);

        Assert.That(Ritual("Asked"), Is.EqualTo(""));
        Assert.That(Ritual("ActionCalls"), Is.EqualTo(1));
    }

    [Test]
    public void OtherSessionStart_FlagOff_RunsTheAction()
    {
        StartSession(gravship: false);

        Assert.That(Ritual("ActionCalls"), Is.EqualTo(1));
        Assert.That(Ritual("Logged"), Is.Null);
    }

    // ---- The table and the source ----

    // A cancel class is compiled from the client's own source: the Guardrails cancels into the first assembly, C3 and C4
    // into the second. A stand-in cannot take a listed name, because the class must also be declared exactly once in
    // the cancel sources, and a stand-in of the same name and namespace would not compile beside it.
    [Test]
    public void EveryTableEntry_NamesItsCancelClasses()
    {
        var declared = CancelSources.SelectMany(f => ClientSource.Root(f).DescendantNodes()
            .OfType<ClassDeclarationSyntax>()).Select(c => c.Identifier.Text).ToList();

        foreach (var entry in UnsafeActionTable.All)
        {
            Assert.That(entry.CancelClasses, Is.Not.Null.And.Not.Empty, entry.Id);
            foreach (var name in entry.CancelClasses)
            {
                Assert.That(asm.GetType(Ns + name) ?? ritualAsm.GetType(PersistentNs + name), Is.Not.Null,
                    $"{entry.Id} names {name}");
                Assert.That(declared.Count(d => d == name), Is.EqualTo(1),
                    $"{entry.Id} names {name}, declared once in the cancel sources");
            }
        }

        Assert.That(UnsafeActionTable.Get("GRAV-RITUAL").CancelClasses,
            Is.EqualTo(new[] { "CancelDialogBeginRitual", "RitualSession" }));
        Assert.That(UnsafeActionTable.Get("GRAV-PILOT").CancelClasses,
            Is.EqualTo(new[] { "OrderedJobCancel", "ChooseDestinationCancel", "LandingConfirmCancel" }));
        Assert.That(UnsafeActionTable.Get("MONO-AWAKEN").CancelClasses,
            Is.EqualTo(new[] { "OrderedJobCancel", "MonolithOrderActivationCancel", "MonolithActivateCancel" }));
        Assert.That(UnsafeActionTable.Get("ARCHON-MOVE").CancelClasses, Is.EqualTo(new[] { "ArchonexusAcceptCancel" }));
        Assert.That(UnsafeActionTable.Get("ORBIT-TRAVEL").CancelClasses, Is.EqualTo(new[] { "OrbitTravelCancel" }));
    }

    [Test]
    public void EveryCancelClass_IsListed()
    {
        var listed = UnsafeActionTable.All.SelectMany(e => e.CancelClasses).ToHashSet();
        var inFile = CancelClasses().Select(c => c.Identifier.Text).ToList();

        Assert.That(inFile, Is.EquivalentTo(new[]
        {
            "OrderedJobCancel", "MonolithOrderActivationCancel", "ChooseDestinationCancel", "LandingConfirmCancel",
            "MonolithActivateCancel", "ArchonexusAcceptCancel", "OrbitTravelCancel",
        }));
        Assert.That(listed, Is.EquivalentTo(inFile.Concat(new[] { "CancelDialogBeginRitual", "RitualSession" })));
    }

    // A cancel only skips the method: it draws no random number, sends nothing and calls no ordered-job method.
    [Test]
    public void TheCancels_DrawNoRandomNumber_AndCallNoSyncedOrSimulationMethod()
    {
        var root = ClientSource.Root("Guardrails/UnsafeActionCancels.cs");
        var calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() != "nameof")
            .Select(i => i.Expression.ToString())
            .ToList();
        var names = root.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(i => !i.Ancestors().OfType<InvocationExpressionSyntax>().Any(n => n.Expression.ToString() == "nameof"))
            .Select(i => i.Identifier.Text)
            .ToList();

        foreach (var word in new[]
                 {
                     "TryTakeOrderedJob", "SyncMethod", "SyncDelegate", "SyncField", "Rand", "TickManager", "ExecuteCmd",
                 })
        {
            Assert.That(calls, Has.None.Contains(word), $"calls {word}");
            Assert.That(names, Has.None.EqualTo(word), $"names {word}");
        }
    }

    // ---- Driving the compiled prefixes ----

    private (bool runs, bool result) OrderedJob(string jobDef)
    {
        var args = new[] { Probe("NewJob", jobDef), (object)true };
        var runs = (bool)Hook("OrderedJobCancel", "Prefix").Invoke(null, args)!;
        return (runs, (bool)args[1]!);
    }

    private bool Activate(string? curJob) => Prefix("MonolithActivateCancel", [Probe("NewPawn", curJob)]);

    private bool Prefix(string cancel, object?[]? args = null) =>
        (bool)Hook(cancel, "Prefix").Invoke(null, args ?? [])!;

    private MethodInfo Hook(string cancel, string method)
    {
        var type = asm.GetType(Ns + cancel);
        Assert.That(type, Is.Not.Null, cancel);
        var hook = type!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(hook, Is.Not.Null, $"{cancel}.{method}");
        return hook!;
    }

    private object? Probe(string method, params object?[] args) =>
        asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // CancelDialogBeginRitual.Prefix, the WindowStack.Add prefix, with a new ritual dialog on the probe's map.
    private bool RitualDialog(bool gravship)
    {
        var type = ritualAsm.GetType(PersistentNs + "CancelDialogBeginRitual");
        Assert.That(type, Is.Not.Null);
        var prefix = type!.GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        return (bool)prefix.Invoke(null, [Ritual("NewDialog", gravship)])!;
    }

    // A ritual session on the probe's map, then its Start, as the command runs it on every client.
    private void StartSession(bool gravship)
    {
        var session = Ritual("NewSession", gravship)!;
        session.GetType().GetMethod("Start", BindingFlags.Instance | BindingFlags.Public)!.Invoke(session, null);
    }

    private object? Ritual(string method, params object?[] args) =>
        ritualAsm.GetType("Probe.Ritual")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!
            .Invoke(null, args);

    private static List<ClassDeclarationSyntax> CancelClasses() =>
        ClientSource.Root("Guardrails/UnsafeActionCancels.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() == "HarmonyPatch"))
            .ToList();

    // Stand-ins for the game and client types that UnsafeActions.cs and the cancels read, with the members they use,
    // and a probe. MpMethodUtil.GetLambda returns the method the probe picks. The table stand-in returns "T:" + id.
    private const string GameStandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Reflection;
        using HarmonyLib;

        namespace Verse
        {
            public static class Log
            {
                public static string Last;
                public static void Message(string text) => Last = text;
                public static string LastError;
                public static void Error(string text) => LastError = text;
            }

            public class MessageTypeDef { public string defName; }

            public static class Messages
            {
                public static string Last;
                public static void Message(string text, MessageTypeDef def, bool historical = true) =>
                    Last = text + "|" + def.defName + "|historical=" + historical;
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

            public static class TextStandIns
            {
                public static string CapitalizeFirst(this string s) => s;
                public static string Formatted(this string s, object arg) => string.Format(s, arg);
            }

            public static class Find
            {
                public static RimWorld.GameComponent_Anomaly Anomaly;
                public static List<Map> Maps = new List<Map>();
            }

            public class JobDef { public string defName; }

            // Vanilla's CurJobDef is CurJob?.def (Verse/Pawn.cs:229).
            public class Pawn { public JobDef CurJobDef; }

            // ParentFaction and homeOf stand for the parent's faction and for MapRouting.IsHomeOf's answer.
            public class Map { public RimWorld.Planet.PlanetTile Tile; public RimWorld.Faction ParentFaction; public RimWorld.Faction homeOf; }
        }

        namespace RimWorld.Planet
        {
            public struct PlanetTile
            {
                public int id; public PlanetLayerDef LayerDef;
                public bool Valid => id >= 0;
                public static bool operator ==(PlanetTile a, PlanetTile b) => a.id == b.id;
                public static bool operator !=(PlanetTile a, PlanetTile b) => a.id != b.id;
                public override bool Equals(object o) => o is PlanetTile t && t.id == id;
                public override int GetHashCode() => id;
            }

            public class PlanetLayerDef { public string defName; public bool isSpace; }
            public class Site { public PlanetTile Tile; }
            public class MapParent
            {
                public Verse.Map map;
                public bool HasMap => map != null;
                public Verse.Map Map => map;
            }

            // GeneratesMap as in the game: the actions that make a map say true, the landing in an existing map and the
            // gift, visit and trade say false.
            public abstract class TransportersArrivalAction { public abstract bool GeneratesMap { get; } }
            public class TransportersArrivalAction_VisitSpace : TransportersArrivalAction { public override bool GeneratesMap => true; }
            public class TransportersArrivalAction_LandInSpecificCell : TransportersArrivalAction { public override bool GeneratesMap => false; }
            public class TransportersArrivalAction_AttackSettlement : TransportersArrivalAction { public override bool GeneratesMap => true; }
            public class TransportersArrivalAction_TransportShip : TransportersArrivalAction { public override bool GeneratesMap => true; }
            public class TransportersArrivalAction_GiveGift : TransportersArrivalAction { public override bool GeneratesMap => false; }
            public class TransportersArrivalAction_FormCaravan : TransportersArrivalAction { public override bool GeneratesMap => false; }

            public class TransportersArrivalAction_VisitSite : TransportersArrivalAction
            {
                private Site site;
                public override bool GeneratesMap => true;
                public TransportersArrivalAction_VisitSite(Site site) { this.site = site; }
            }

            public class Caravan { }

            // The four launches that carry an arrival action, with the parameter name the cancel's prefix reads.
            public static class CaravanShuttleUtility
            {
                public static void LaunchShuttle(Caravan caravan, PlanetTile destinationTile, TransportersArrivalAction arrivalAction) { }
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class PlayerFactions { public static bool IsReal(RimWorld.Faction f) => f != null; }
            public static class MapRouting { public static bool IsHomeOf(Verse.Map map, RimWorld.Faction f) => map.homeOf == f; }
        }

        namespace Multiplayer.Client.Patches
        {
            public static class LocationGeneratorLayerKeyPatch { public static bool Applied; }
        }

        namespace Multiplayer.Client.Persistent
        {
            // The client's GravshipTravelUtils.CloseSessionAt closes the GravshipTravelSession at a tile, if there is one
            // (with onlyBeforeTakeoff, only one that waits before takeoff).
            public static class GravshipTravelUtils
            {
                public static List<string> closed = new List<string>();
                public static void CloseSessionAt(RimWorld.Planet.PlanetTile tile, bool onlyBeforeTakeoff = false) =>
                    closed.Add(tile.id + (onlyBeforeTakeoff ? " before takeoff" : ""));
            }
        }

        namespace Verse.AI
        {
            public enum JobTag { Misc }

            public class Job { public JobDef def; }

            public class Pawn_JobTracker
            {
                public bool TryTakeOrderedJob(Job job, JobTag? tag = JobTag.Misc, bool requestQueueing = false) => true;
                public bool TryTakeOrderedJobPrioritizedWork(Job job, object giver, object cell) => true;
            }
        }

        namespace RimWorld
        {
            using Verse;

            public static class MessageTypeDefOf
            {
                public static MessageTypeDef RejectInput = new MessageTypeDef { defName = "RejectInput" };
            }

            public static class JobDefOf
            {
                public static JobDef PilotConsole = new JobDef { defName = "PilotConsole" };
                public static JobDef ActivateMonolith = new JobDef { defName = "ActivateMonolith" };
            }

            public class MonolithLevelDef
            {
                public string defName;
                public string activateFloatMenuText;
            }

            public static class PlanetLayerDefOf
            {
                public static RimWorld.Planet.PlanetLayerDef Orbit = new RimWorld.Planet.PlanetLayerDef { defName = "Orbit", isSpace = true };
                public static RimWorld.Planet.PlanetLayerDef Surface = new RimWorld.Planet.PlanetLayerDef { defName = "Surface" };
                public static RimWorld.Planet.PlanetLayerDef ModdedSpace = new RimWorld.Planet.PlanetLayerDef { defName = "ModdedSpace", isSpace = true };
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

            public class Faction { }

            public class QuestPart { }
            public class QuestPart_NewColony : QuestPart { }
            public class QuestPart_Other : QuestPart { }

            public class Quest
            {
                public List<QuestPart> PartsListForReading = new List<QuestPart>();
                public void Accept(Pawn by) { }
            }

            public static class MonolithLevelDefOf
            {
                public static MonolithLevelDef VoidAwakened;
            }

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

            // The closures of StartChoosingDestination_NewTemp in the shape 1.6.4871 compiles them: the method's own
            // closure holds launching; the launch closure holds the tile and a reference to it.
            public class Building_GravEngine { public Map Map; }

            public class CompPilotConsole
            {
                public Building_GravEngine engine;

                public void StartChoosingDestination_NewTemp(bool launching = true) { }

                public class BodyClosure { public bool launching; public int curTile; }

                public class LaunchClosure
                {
                    public int tile;
                    public BodyClosure locals1;
                    public void Launch() { }
                }

                public class NoTileClosure
                {
                    public BodyClosure locals1;
                    public void Launch() { }
                }

                public class OtherBody { public int curTile; }

                public class NoLaunchingClosure
                {
                    public int tile;
                    public OtherBody locals1;
                    public void Launch() { }
                }
            }
        }

        namespace Multiplayer.Client.Guardrails
        {
            // The pairs of guard and cancel: both applied or neither (UnsafeActionPairs). Here both are applied.
            internal static class OrbitPair { public static bool Whole = true; }
            internal static class ArchonexusPair { public static bool Whole = true; }
        }

        namespace Multiplayer.Client.Util
        {
            public static class MpMethodUtil
            {
                public static MethodInfo Next;
                public static string Asked;

                public static MethodInfo GetLambda(Type parentType, string parentMethod = null,
                    MethodType parentMethodType = MethodType.Normal, Type[] parentArgs = null, int lambdaOrdinal = 0)
                {
                    Asked = parentType.Name + "." + parentMethod + "#" + lambdaOrdinal;
                    return Next;
                }

                public static MethodInfo GetLocalFunc(Type parentType, string parentMethod = null,
                    MethodType parentMethodType = MethodType.Normal, Type[] parentArgs = null, string localFunc = null)
                {
                    Asked = parentType.Name + "." + parentMethod + "/" + localFunc;
                    return typeof(RimWorld.RoyalTitlePermitWorker_CallShuttle).GetMethod("LaunchLocal");
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static bool ExecutingCmds;
                public static bool Ticking;
                public static MultiplayerGameComp GameComp;
            }

            public class MultiplayerGameComp
            {
                public bool unsafeActionsAllowed;
                public bool multifaction;
            }
        }

        namespace Multiplayer.Common
        {
            public static class UnsafeActionTable
            {
                public static string TooltipOf(string id) => "T:" + id;
            }
        }

        namespace Probe
        {
            using Verse;
            using Verse.AI;
            using RimWorld;
            using RimWorld.Planet;
            using global::Multiplayer.Client.Persistent;
            using MP = global::Multiplayer.Client.Multiplayer;

            public static class Game
            {
                private static readonly MonolithLevelDef Waking = new MonolithLevelDef { defName = "Waking" };
                private static readonly MonolithLevelDef Embraced = new MonolithLevelDef { defName = "Embraced" };
                private static readonly MonolithLevelDef Awakened = new MonolithLevelDef { defName = "VoidAwakened" };
                private static readonly JobDef Other = new JobDef { defName = "Other" };

                public static void Reset()
                {
                    MP.Client = new object();
                    MP.ExecutingCmds = true;
                    MP.Ticking = false;
                    MP.GameComp = new global::Multiplayer.Client.MultiplayerGameComp();
                    global::Multiplayer.Client.Patches.LocationGeneratorLayerKeyPatch.Applied = false;
                    Log.Last = null;
                    Messages.Last = null;
                    Find.Maps.Clear();
                    Find.Anomaly = new GameComponent_Anomaly { LevelDef = Waking, NextLevelDef = Embraced };
                    MonolithLevelDefOf.VoidAwakened = Awakened;
                    SetLambda("LaunchClosure");
                    GravshipTravelUtils.closed.Clear();
                }

                public static void SetTicking(bool value) => MP.Ticking = value;

                // A pilot console whose engine stands on a map at this tile; null: a console without an engine.
                public static CompPilotConsole NewConsole(int? tile) => new CompPilotConsole
                {
                    engine = tile == null
                        ? null
                        : new Building_GravEngine { Map = new Map { Tile = new PlanetTile { id = tile.Value } } },
                };

                public static string ClosedTiles() => string.Join(",", GravshipTravelUtils.closed);

                // "VoidAwakened": the next level is void awakening. "Waking": another level is next. "none": no next
                // level and no VoidAwakened def, as without the Anomaly DLC.
                public static void SetNext(string next)
                {
                    Find.Anomaly.NextLevelDef = next switch
                    {
                        "VoidAwakened" => Awakened,
                        "Waking" => Embraced,
                        _ => null,
                    };
                    MonolithLevelDefOf.VoidAwakened = next == "none" ? null : Awakened;
                }

                public static void SetAllowed(bool value) => MP.GameComp.unsafeActionsAllowed = value;
                public static void SetMultifaction(bool value) => MP.GameComp.multifaction = value;
                public static void SetHashPatch(bool value) => global::Multiplayer.Client.Patches.LocationGeneratorLayerKeyPatch.Applied = value;
                public static void SetExecutingCmds(bool value) => MP.ExecutingCmds = value;

                // A single-player game: no session, no game comp, no command.
                public static void LeaveTheGame()
                {
                    MP.Client = null;
                    MP.GameComp = null;
                    MP.ExecutingCmds = false;
                }

                public static string Logged() => Log.Last;
                public static string Shown() => Messages.Last;

                public static JobDef Def(string name) => name switch
                {
                    "PilotConsole" => JobDefOf.PilotConsole,
                    "ActivateMonolith" => JobDefOf.ActivateMonolith,
                    "Other" => Other,
                    _ => null,
                };

                public static Job NewJob(string def) => new Job { def = Def(def) };
                public static Pawn NewPawn(string curJob) => new Pawn { CurJobDef = curJob == null ? null : Def(curJob) };

                public static void SetLambda(string closure) =>
                    global::Multiplayer.Client.Util.MpMethodUtil.Next =
                        typeof(CompPilotConsole).GetNestedType(closure).GetMethod("Launch");

                public static string AskedLambda() => global::Multiplayer.Client.Util.MpMethodUtil.Asked;
                public static string AskedLocalFunc() => global::Multiplayer.Client.Util.MpMethodUtil.Asked;

                // An arrival action by kind; null for no action at all.
                public static TransportersArrivalAction NewArrival(string kind) => kind switch
                {
                    "space" => new TransportersArrivalAction_VisitSpace(),
                    "siteOrbit" or "siteSurface" => new TransportersArrivalAction_VisitSite(null),
                    "land" => new TransportersArrivalAction_LandInSpecificCell(),
                    "attack" => new TransportersArrivalAction_AttackSettlement(),
                    "ship" => new TransportersArrivalAction_TransportShip(),
                    "gift" => new TransportersArrivalAction_GiveGift(),
                    "form" => new TransportersArrivalAction_FormCaravan(),
                    _ => null,
                };

                // A destination tile on the named layer.
                public static PlanetTile NewTile(string layer, int id) => new PlanetTile
                {
                    id = id,
                    LayerDef = layer == "orbit" ? PlanetLayerDefOf.Orbit : layer == "modded" ? PlanetLayerDefOf.ModdedSpace : PlanetLayerDefOf.Surface,
                };

                // A map with no home flag: a generated location.
                public static void AddMapAt(int id) => Find.Maps.Add(new Map { Tile = new PlanetTile { id = id } });

                // A colony's home map: a parent faction that is a real player faction and the home answer. The rule reads
                // neither whose colony issues the launch nor whose home it is, so one probe stands for own and another's.
                public static void AddHomeMapAt(int id)
                {
                    var faction = new Faction();
                    Find.Maps.Add(new Map { Tile = new PlanetTile { id = id }, ParentFaction = faction, homeOf = faction });
                }

                // A map whose parent faction is a real faction's but that is no home (a site that a colony visits).
                public static void AddForeignMapAt(int id) =>
                    Find.Maps.Add(new Map { Tile = new PlanetTile { id = id }, ParentFaction = new Faction() });

                // A quest with one ordinary part, and the part that founds a colony when asked.
                public static Quest NewQuest(bool foundsAColony)
                {
                    var quest = new Quest();
                    quest.PartsListForReading.Add(new QuestPart_Other());
                    if (foundsAColony) quest.PartsListForReading.Add(new QuestPart_NewColony());
                    return quest;
                }
            }
        }
        """;

    // Stand-ins for what UnsafeActions.cs, RitualPatches.cs and RitualSession.cs read, and a probe. The ritual dialogs
    // keep the fields CancelDialogBeginRitual copies; the session manager and CreateRitualSession behave as the client's
    // (Persistent/SessionManager.cs, Comp/Map/MultiplayerMapComp.cs:71-85), and MpComp finds the comp by map as
    // Util/Extensions.cs does. The table stand-in returns "T:" + id.
    private const string RitualStandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Multiplayer.API
        {
            [AttributeUsage(AttributeTargets.Method)]
            public class SyncMethodAttribute : Attribute { }

            public class SyncWorker
            {
                public bool isWriting;
                public void Write<T>(T obj) { }
                public T Read<T>() => default;
            }

            public abstract class Session
            {
                public virtual Verse.Map Map => null;
                public virtual bool IsCurrentlyPausing(Verse.Map map) => false;
                public virtual Verse.FloatMenuOption GetBlockingWindowOptions(RimWorld.ColonistBar.Entry entry) => null;
                protected static void SwitchToMapOrWorld(Verse.Map map) { }
            }

            public abstract class SemiPersistentSession : Session
            {
                protected SemiPersistentSession(Verse.Map map) { }
                public abstract void Sync(SyncWorker sync);
            }
        }

        namespace UnityEngine
        {
            public struct Color
            {
                public float r, g, b;
                public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; }
                public static Color white => new Color(1f, 1f, 1f);
            }

            public static class GUI { public static Color color; }
        }

        namespace Verse
        {
            public class Map { }
            public class Pawn { }
            public class TargetInfo { }
            public class LocalTargetInfo { }

            public static class Log
            {
                public static string Last;
                public static string LastError;
                public static void Message(string text) => Last = text;
                public static void Error(string text) => LastError = text;
            }

            public class MessageTypeDef { public string defName; }

            public static class Messages
            {
                public static string Last;
                public static void Message(string text, MessageTypeDef def, bool historical = true) =>
                    Last = text + "|" + def.defName + "|historical=" + historical;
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

            public static class TextStandIns
            {
                public static string CapitalizeFirst(this string s) => s;
                public static string Formatted(this string s, object arg) => string.Format(s, arg);
                public static string Translate(this string key) => key;
                public static string ToStringSafe<T>(this T obj) => obj == null ? "null" : obj.ToString();
            }

            public class Window { public object soundAppear = "appear"; }

            public class WindowStack
            {
                public List<Window> added = new List<Window>();
                public void Add(Window window) => added.Add(window);
            }

            public static class Find
            {
                public static RimWorld.GameComponent_Anomaly Anomaly;
                public static WindowStack WindowStack = new WindowStack();
            }

            public static class Widgets
            {
                public enum DraggableResult { Idle, Pressed, Dragged, DraggedThenPressed }
                public static DraggableResult ButtonTextWorker(string label) => DraggableResult.Idle;
            }

            public static class DraggableResultUtility
            {
                public static bool AnyPressed(this Widgets.DraggableResult result) =>
                    result == Widgets.DraggableResult.Pressed || result == Widgets.DraggableResult.DraggedThenPressed;
            }
        }

        namespace RimWorld
        {
            using Verse;

            public static class MessageTypeDefOf
            {
                public static MessageTypeDef RejectInput = new MessageTypeDef { defName = "RejectInput" };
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
            }

            public class ColonistBar { public struct Entry { public Map map; } }

            public class RitualBehaviorWorker { }

            public class RitualBehaviorWorker_GravshipLaunch : RitualBehaviorWorker
            {
                public bool forceVisitorsToLeave;
                public bool boardColonyAnimals;
                public bool boardColonyMechs;
            }

            public class Precept_Ritual { public RitualBehaviorWorker behavior; }
            public class Precept_Role { }
            public class RitualObligation { }
            public class RitualOutcomeEffectDef { }
            public class RitualRoleAssignments { }

            public class Dialog_BeginRitual : Window
            {
                public delegate bool ActionCallback(RitualRoleAssignments assignments);
                public delegate bool PawnFilter(Pawn pawn, bool voluntary, bool allowOtherIdeos);

                public static int postOpenCalls;

                public Map map;
                public Precept_Ritual ritual;
                public TargetInfo target;
                public RitualObligation obligation;
                public RitualOutcomeEffectDef outcome;
                public List<string> extraInfos;
                public ActionCallback action;
                public string ritualLabel;
                public string confirmText;
                public Pawn organizer;
                public RitualRoleAssignments assignments;

                // Vanilla fills the assignments and notifies the outcome comps here (Dialog_BeginRitual.cs:532-544).
                public virtual void PostOpen() => postOpenCalls++;
                public virtual void Start() { }
            }

            public class Dialog_BeginGravshipLaunch : Dialog_BeginRitual
            {
                public bool forceVisitorsToLeave = true;
                public bool boardColonyAnimals = true;
                public bool boardColonyMechs = true;
            }

            public class Command_Ritual { public bool alsoClickIfOtherInGroupClicked = true; }

            public class CompAbilityEffect { }
            public class CompAbilityEffect_StartRitual : CompAbilityEffect { }

            public class Ability
            {
                public List<CompAbilityEffect> EffectComps = new List<CompAbilityEffect>();
                public bool QueueCastingJob(LocalTargetInfo target, LocalTargetInfo destination) => true;
            }
        }

        namespace Multiplayer.Common
        {
            public static class UnsafeActionTable
            {
                public static string TooltipOf(string id) => "T:" + id;
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static bool ExecutingCmds;
                public static bool Ticking;
                public static MultiplayerGameComp GameComp;
                public static MultiplayerGame game = new MultiplayerGame();
            }

            public class MultiplayerGameComp { public bool unsafeActionsAllowed; }

            public class MultiplayerGame
            {
                public List<MultiplayerMapComp> mapComps = new List<MultiplayerMapComp>();
            }

            public static class TickPatch { public static bool currentExecutingCmdIssuedBySelf; }

            public struct LocalOnlyScope : IDisposable
            {
                public static LocalOnlyScope Enter() => new LocalOnlyScope();
                public void Dispose() { }
            }

            public static class MpUtil
            {
                public static To ShallowCopy<From, To>(From from, To to) where To : From => to;
            }

            public class MultiplayerMapComp
            {
                public Verse.Map map;
                public Persistent.SessionManager sessionManager = new Persistent.SessionManager();

                public Persistent.RitualSession CreateRitualSession(Persistent.RitualData data)
                {
                    var ritualSession = sessionManager.GetFirstOfType<Persistent.RitualSession>();
                    if (ritualSession == null)
                    {
                        ritualSession = new Persistent.RitualSession(map, data);
                        sessionManager.AddSession(ritualSession);
                    }
                    return ritualSession;
                }
            }

            public static class Extensions
            {
                public static MultiplayerMapComp MpComp(this Verse.Map map) =>
                    Multiplayer.game.mapComps.FirstOrDefault(c => c.map == map);
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            using Session = global::Multiplayer.API.Session;

            public class MpRitualAssignments : RimWorld.RitualRoleAssignments { public RitualSession session; }

            public class RitualData
            {
                public RimWorld.Precept_Ritual ritual;
                public Verse.TargetInfo target;
                public RimWorld.RitualObligation obligation;
                public RimWorld.RitualOutcomeEffectDef outcome;
                public List<string> extraInfos;
                public RimWorld.Dialog_BeginRitual.ActionCallback action;
                public string ritualLabel;
                public string confirmText;
                public Verse.Pawn organizer;
                public MpRitualAssignments assignments;
                public bool isGravshipRitual;
                public bool forceVisitorsToLeave;
                public bool boardColonyAnimals;
                public bool boardColonyMechs;
            }

            public class SessionManager
            {
                public List<Session> sessions = new List<Session>();
                public bool AddSession(Session session) { sessions.Add(session); return true; }
                public bool RemoveSession(Session session) => sessions.Remove(session);
                public T GetFirstOfType<T>() where T : Session => sessions.OfType<T>().FirstOrDefault();
            }

            public class RitualBeginProxy : RimWorld.Dialog_BeginRitual
            {
                public static RitualBeginProxy drawing;

                public RitualSession Session => map.MpComp().sessionManager.GetFirstOfType<RitualSession>();

                public RitualBeginProxy(RimWorld.RitualRoleAssignments assignments, string ritualLabel,
                    RimWorld.Precept_Ritual ritual, Verse.TargetInfo target, Verse.Map map, ActionCallback action,
                    Verse.Pawn organizer, RimWorld.RitualObligation obligation, PawnFilter filter = null,
                    string okButtonText = null, List<Verse.Pawn> requiredPawns = null,
                    Dictionary<string, Verse.Pawn> forcedForRole = null, RimWorld.RitualOutcomeEffectDef outcome = null,
                    List<string> extraInfoText = null, Verse.Pawn selectedPawn = null)
                {
                    this.map = map;
                    this.ritual = ritual;
                    this.action = action;
                }
            }
        }

        // D7: the sitter guard RitualSession.Start asks; the real one is run by SitterGuardWiringTest
        namespace Multiplayer.Client.Factions
        {
            public static class SitterGuard
            {
                public static bool sitting;
                public static List<string> asked = new List<string>();
                public static bool Refuses(string what) { asked.Add(what); return sitting; }
            }
        }

        namespace Probe
        {
            using Verse;
            using RimWorld;
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.Persistent;
            using MP = global::Multiplayer.Client.Multiplayer;

            public static class Ritual
            {
                private static Map map;
                private static RitualBehaviorWorker_GravshipLaunch behavior;
                private static int actionCalls;

                public static void Reset()
                {
                    MP.Client = new object();
                    MP.ExecutingCmds = true;
                    MP.Ticking = false;
                    MP.GameComp = new MultiplayerGameComp();
                    MP.game = new MultiplayerGame();
                    map = new Map();
                    MP.game.mapComps.Add(new MultiplayerMapComp { map = map });
                    behavior = new RitualBehaviorWorker_GravshipLaunch();
                    actionCalls = 0;
                    Dialog_BeginRitual.postOpenCalls = 0;
                    TickPatch.currentExecutingCmdIssuedBySelf = true;
                    Find.WindowStack = new WindowStack();
                    Log.Last = null;
                    Log.LastError = null;
                    Messages.Last = null;
                    global::Multiplayer.Client.Factions.SitterGuard.sitting = false;
                    global::Multiplayer.Client.Factions.SitterGuard.asked.Clear();
                }

                public static void SetSitting(bool value) => global::Multiplayer.Client.Factions.SitterGuard.sitting = value;
                public static string Asked() => string.Join("|", global::Multiplayer.Client.Factions.SitterGuard.asked);

                public static void SetAllowed(bool value) => MP.GameComp.unsafeActionsAllowed = value;
                public static void SetExecutingCmds(bool value) => MP.ExecutingCmds = value;
                public static void SetTicking(bool value) => MP.Ticking = value;

                // The ritual's action: in the game it is behavior.TryExecuteOn (Precept_GravshipLaunch.cs:17-21).
                private static bool Action(RitualRoleAssignments assignments)
                {
                    actionCalls++;
                    return true;
                }

                public static Window NewDialog(bool gravship)
                {
                    var dialog = gravship ? new Dialog_BeginGravshipLaunch() : new Dialog_BeginRitual();
                    dialog.map = map;
                    dialog.ritual = new Precept_Ritual { behavior = behavior };
                    dialog.assignments = new RitualRoleAssignments();
                    dialog.action = Action;
                    return dialog;
                }

                // The data a gravship dialog would hand its session: every option on, while the behavior's are off.
                public static RitualSession NewSession(bool gravship)
                {
                    var data = new RitualData
                    {
                        ritual = new Precept_Ritual { behavior = behavior },
                        action = Action,
                        assignments = new MpRitualAssignments(),
                        isGravshipRitual = gravship,
                        forceVisitorsToLeave = gravship,
                        boardColonyAnimals = gravship,
                        boardColonyMechs = gravship,
                    };
                    var session = new RitualSession(map, data);
                    map.MpComp().sessionManager.AddSession(session);
                    return session;
                }

                public static string Sessions() =>
                    string.Join(",", map.MpComp().sessionManager.sessions.OfType<RitualSession>()
                        .Select(s => s.data.isGravshipRitual ? "gravship" : "other"));

                public static int ActionCalls() => actionCalls;
                public static int PostOpenCalls() => Dialog_BeginRitual.postOpenCalls;
                public static int Opened() => Find.WindowStack.added.Count;

                public static string BehaviorOptions() =>
                    behavior.forceVisitorsToLeave + "," + behavior.boardColonyAnimals + "," + behavior.boardColonyMechs;

                public static string Logged() => Log.Last;
                public static string Shown() => Messages.Last;
            }
        }
        """;
}
