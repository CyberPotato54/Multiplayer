using System.Reflection;
using HarmonyLib;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// Final review F4: at startup the client checks that every cancel class of UnsafeActionTable got its Harmony patch, and
/// logs one error naming each class that did not. The decision is UnsafeActionTable.CancelsNotInPlace in Common. The
/// client half, Client/Guardrails/UnsafeActionPatchCheck.cs, reads Harmony's patch info; it is compiled with stand-in
/// cancel classes and run against real Harmony patches.
/// </summary>
[TestFixture]
public class UnsafeActionPatchCheckTest
{
    private static readonly string[] EveryCancel =
    [
        "CancelDialogBeginRitual", "RitualSession", "OrderedJobCancel", "ChooseDestinationCancel", "LandingConfirmCancel",
        "MonolithOrderActivationCancel", "MonolithActivateCancel",
        "ArchonexusAcceptCancel", "OrbitTravelCancel",
    ];

    // RitualSession's cancel (C4) is code in RitualSession.Start, so the class is no patch class.
    private static readonly string[] PatchClasses = EveryCancel.Where(c => c != "RitualSession").ToArray();

    // ---- The decision (Common) ----

    [Test]
    public void TheTable_ListsTheseCancelClasses()
    {
        Assert.That(UnsafeActionTable.All.SelectMany(e => e.CancelClasses).Distinct(), Is.EqualTo(EveryCancel));
    }

    [Test]
    public void EveryPatchApplied_NothingIsMissing()
    {
        var missing = UnsafeActionTable.CancelsNotInPlace(PatchClasses, ["RitualSession"]);

        Assert.That(missing, Is.Empty);
        Assert.That(UnsafeActionTable.CancelsNotInPlaceError(missing), Is.Null);
    }

    [Test]
    public void APatchThatDidNotApply_IsNamed()
    {
        var missing = UnsafeActionTable.CancelsNotInPlace(PatchClasses.Where(c => c != "ChooseDestinationCancel").ToList(),
            ["RitualSession"]);

        Assert.That(missing, Is.EqualTo(new[] { "ChooseDestinationCancel" }));
    }

    // OrderedJobCancel serves GRAV-PILOT and MONO-AWAKEN.
    [Test]
    public void AClassListedTwice_IsNamedOnce()
    {
        var missing = UnsafeActionTable.CancelsNotInPlace(PatchClasses.Where(c => c != "OrderedJobCancel").ToList(),
            ["RitualSession"]);

        Assert.That(missing, Is.EqualTo(new[] { "OrderedJobCancel" }));
    }

    // A listed class that the client neither patched nor holds as plain code, such as a renamed class.
    [Test]
    public void AClassTheClientDoesNotHold_IsNamed()
    {
        var missing = UnsafeActionTable.CancelsNotInPlace(PatchClasses, []);

        Assert.That(missing, Is.EqualTo(new[] { "RitualSession" }));
    }

    [Test]
    public void NothingPatched_NamesEveryClass_InTableOrder()
    {
        Assert.That(UnsafeActionTable.CancelsNotInPlace([], []), Is.EqualTo(EveryCancel));
    }

    [Test]
    public void TheError_NamesEachMissingClass()
    {
        var error = UnsafeActionTable.CancelsNotInPlaceError(["ChooseDestinationCancel", "MonolithActivateCancel"]);

        Assert.That(error, Is.EqualTo(
            "These unsafe action cancels did not get their Harmony patch: ChooseDestinationCancel, " +
            "MonolithActivateCancel. While allowUnsafeActions is off, this game does not cancel those actions, and a " +
            "forged order can desync the game."));
    }

    // ---- The client half, against real Harmony patches ----

    private Assembly asm = null!;
    private Harmony harmony = null!;

    [OneTimeSetUp]
    public void CompileTheCheck()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("UnsafeActionPatchCheckUnderTest", ["Guardrails/UnsafeActionPatchCheck.cs"],
            StandIns, typeof(UnsafeActionTable).Assembly.Location, mscorlib);
    }

    [SetUp]
    public void NewHarmony()
    {
        harmony = new Harmony("tests.patch-check." + Guid.NewGuid().ToString("N"));
        asm.GetType("Verse.Log")!.GetField("LastError")!.SetValue(null, null);
    }

    [TearDown]
    public void Unpatch() => harmony.UnpatchAll(harmony.Id);

    [Test]
    public void Client_EveryCancelPatched_LogsNoError()
    {
        PatchAllBut();

        Run(harmony);

        Assert.That(LastError(), Is.Null);
    }

    [Test]
    public void Client_ACancelWithoutItsPatch_LogsOneErrorNamingIt()
    {
        PatchAllBut("ChooseDestinationCancel", "LandingConfirmCancel");

        Run(harmony);

        Assert.That(LastError(), Is.EqualTo(UnsafeActionTable.CancelsNotInPlaceError(
            ["ChooseDestinationCancel", "LandingConfirmCancel"])));
        Assert.That(asm.GetType("Verse.Log")!.GetField("Errors")!.GetValue(null), Is.EqualTo(1));
    }

    // Only the client's own Harmony instance counts: another mod's patch from a class of the same name does not.
    [Test]
    public void Client_APatchByAnotherHarmony_DoesNotCount()
    {
        PatchAllBut("ChooseDestinationCancel");
        var other = new Harmony("tests.patch-check.other." + Guid.NewGuid().ToString("N"));
        try
        {
            other.CreateClassProcessor(asm.GetType("Multiplayer.Client.Guardrails.ChooseDestinationCancel")).Patch();

            Run(harmony);

            Assert.That(LastError(), Does.Contain("ChooseDestinationCancel"));
        }
        finally
        {
            other.UnpatchAll(other.Id);
        }
    }

    // The cancels are annotated patches, so the check runs once they are all applied.
    [Test]
    public void TheClient_RunsTheCheck_AfterTheAnnotatedPatches()
    {
        var body = ClientSource.Method("MultiplayerStatic.cs", "MultiplayerStatic", "DoPatches").ToString();

        var annotated = body.IndexOf("harmony.CreateClassProcessor(type).Patch();", StringComparison.Ordinal);
        var check = body.IndexOf("Guardrails.UnsafeActionPatchCheck.Run(harmony, typeof(MultiplayerStatic).Assembly);",
            StringComparison.Ordinal);
        Assert.That(annotated, Is.GreaterThanOrEqualTo(0));
        Assert.That(check, Is.GreaterThan(annotated));
    }

    private void PatchAllBut(params string[] skipped)
    {
        foreach (var name in PatchClasses.Where(c => !skipped.Contains(c)))
        {
            var type = asm.GetTypes().Single(t => t.Name == name);
            harmony.CreateClassProcessor(type).Patch();
        }
    }

    private void Run(Harmony h)
    {
        asm.GetType("Verse.Log")!.GetField("Errors")!.SetValue(null, 0);
        asm.GetType("Multiplayer.Client.Guardrails.UnsafeActionPatchCheck")!
            .GetMethod("Run", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, [h, asm]);
    }

    private string? LastError() => (string?)asm.GetType("Verse.Log")!.GetField("LastError")!.GetValue(null);

    // The cancel classes under their client names and namespaces, each a Harmony patch class on a stand-in method, and
    // RitualSession as plain code.
    private const string StandIns =
        """
        using System.Runtime.CompilerServices;
        using HarmonyLib;

        namespace Verse
        {
            public static class Log
            {
                public static string LastError;
                public static int Errors;
                public static void Error(string text) { LastError = text; Errors++; }
            }
        }

        namespace Probe
        {
            public class Target
            {
                [MethodImpl(MethodImplOptions.NoInlining)]
                public void Run() { }
            }
        }

        namespace Multiplayer.Client.Guardrails
        {
            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class OrderedJobCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class ChooseDestinationCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class LandingConfirmCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class MonolithOrderActivationCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class MonolithActivateCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class ArchonexusAcceptCancel { static bool Prefix() => true; }

            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class OrbitTravelCancel { static bool Prefix() => true; }
        }

        namespace Multiplayer.Client.Persistent
        {
            [HarmonyPatch(typeof(Probe.Target), nameof(Probe.Target.Run))]
            static class CancelDialogBeginRitual { static bool Prefix() => true; }

            public class RitualSession { public void Start() { } }
        }
        """;
}
