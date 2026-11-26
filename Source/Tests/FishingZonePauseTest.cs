using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// OD2-FISH-1. Zone_Fishing.PausedDueToResourceCount rechecks and writes pausedDueToResourceCount and
// lastPauseCheckTicks once 60 ticks have passed (decompile RimWorld/Zone_Fishing.cs:116-127, recheck :224-239), and
// ITab_Fishing.FillTab calls RecheckPausedDueToResourceCount itself (decompile ITab_Fishing.cs:77, :84, :94). Those
// interface reads changed the simulation's flag on the looking PC only. The prefixes keep the interface from writing
// it; the settings commands recheck on every PC instead. The fixture compiles the client's patch file with stand-ins
// and runs the prefixes as Harmony would; the source tests pin the settings commands' PostApply.
[TestFixture]
public class FishingZonePauseTest
{
    private const string PatchSource = "Patches/FishingZonePause.cs";
    private const string FieldsSource = "Syncing/Game/SyncFields.FishingZone.cs";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileThePatch()
    {
        asm = ClientCompile.Compile("FishingZonePauseUnderTest", [PatchSource], GameStandIns);
    }

    [TearDown]
    public void LeaveTheInterface() => SetInInterface(false);

    [Test]
    public void InTheInterface_TheGetterReturnsTheStoredFlagAndSkipsTheBody()
    {
        SetInInterface(true);
        var zone = Zone(storedFlag: false);

        var args = new object?[] { zone, true };
        var runBody = (bool)Prefix("FishingZonePausedGetter").Invoke(null, args)!;

        Assert.That(runBody, Is.False, "the getter's body, which rechecks and writes the flag, is skipped");
        Assert.That(args[1], Is.False, "the stored flag is the result");

        zone.GetType().GetField("pausedDueToResourceCount")!.SetValue(zone, true);
        args = [zone, false];
        Prefix("FishingZonePausedGetter").Invoke(null, args);
        Assert.That(args[1], Is.True);
    }

    [Test]
    public void InTheInterface_TheRecheckIsSkipped()
    {
        SetInInterface(true);

        Assert.That((bool)Prefix("FishingZoneRecheck").Invoke(null, [])!, Is.False);
    }

    [Test]
    public void OutsideTheInterface_BothPrefixesRunTheVanillaBody()
    {
        SetInInterface(false);
        var args = new object?[] { Zone(storedFlag: true), false };

        Assert.That((bool)Prefix("FishingZonePausedGetter").Invoke(null, args)!, Is.True);
        Assert.That(args[1], Is.False, "the result is left to the vanilla getter");
        Assert.That((bool)Prefix("FishingZoneRecheck").Invoke(null, [])!, Is.True);
    }

    [Test]
    public void ThePrefixesTargetTheGetterAndTheRecheck()
    {
        var root = ClientSource.Root(PatchSource);
        string Attribute(string type) => Squash(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type).AttributeLists.Single().ToString());

        Assert.That(Attribute("FishingZonePausedGetter"),
            Is.EqualTo("[HarmonyPatch(typeof(Zone_Fishing),nameof(Zone_Fishing.PausedDueToResourceCount),MethodType.Getter)]"));
        Assert.That(Attribute("FishingZoneRecheck"),
            Is.EqualTo("[HarmonyPatch(typeof(Zone_Fishing),nameof(Zone_Fishing.RecheckPausedDueToResourceCount))]"));
    }

    // I-6 (A251, L4 review I3): Zone_Fishing.ExposeData does not save lastPauseCheckTicks (decompile
    // RimWorld/Zone_Fishing.cs:31, :384-395), so a PC that loads a join point rechecked at its first read while the
    // PCs that kept running answered the cached flag for up to 59 more ticks. In multiplayer a postfix saves it, with
    // vanilla's initial value as the default, so a 5707 save without the key loads as before.
    [Test]
    public void InMultiplayer_TheZoneSavesItsLastPauseCheck()
    {
        var zone = Zone(storedFlag: false);
        var looked = Looked();
        looked.Clear();
        SetClient(new object());

        Postfix("FishingZoneSavesPauseCheck").Invoke(null, [zone]);

        Assert.That(looked, Is.EqualTo(new[] { "mpLastPauseCheckTicks=" + int.MinValue }));
        Assert.That(zone.GetType().GetField("lastPauseCheckTicks")!.GetValue(zone), Is.EqualTo(4321),
            "the value goes through the zone's own field");
    }

    [Test]
    public void WithoutAClient_TheZoneSavesNothingMore()
    {
        var zone = Zone(storedFlag: false);
        var looked = Looked();
        looked.Clear();
        SetClient(null);

        Postfix("FishingZoneSavesPauseCheck").Invoke(null, [zone]);

        Assert.That(looked, Is.Empty);
        Assert.That(zone.GetType().GetField("lastPauseCheckTicks")!.GetValue(zone), Is.EqualTo(int.MinValue));
    }

    [Test]
    public void ThePauseCheckSave_PostfixesExposeData()
    {
        var type = ClientSource.Root(PatchSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FishingZoneSavesPauseCheck");

        Assert.That(Squash(type.AttributeLists.Single().ToString()),
            Is.EqualTo("[HarmonyPatch(typeof(Zone_Fishing),nameof(Zone_Fishing.ExposeData))]"));
        Assert.That(type.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text),
            Is.EqualTo(new[] { "Postfix" }));
    }

    // SyncField.PostApply assigns (Client/Syncing/Handler/SyncField.cs), so a second PostApply on the buffered group
    // would replace the text buffer refresh. The recheck is chained into the one lambda.
    [Test]
    public void TheBufferedGroup_HasOnePostApply_ThatRefreshesAndRechecks()
    {
        var statement = Assignment("SyncFishingZoneValuesBufferedPostApply");

        var postApplies = statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "PostApply" }).ToList();
        Assert.That(postApplies, Has.Count.EqualTo(1));

        var lambda = postApplies[0].ArgumentList.Arguments.Single().Expression;
        var calls = ClientSource.Calls(lambda);
        Assert.That(calls, Does.Contain("UpdateFishingTabTextfieldBuffers"));
        Assert.That(calls, Does.Contain("RecheckFishingZonePause"));
    }

    [Test]
    public void TheSettingsGroup_RechecksAfterApply()
    {
        Assert.That(Squash(Assignment("SyncFishingZoneValues").ToString()),
            Does.EndWith(".PostApply((fishZone,_)=>RecheckFishingZonePause(fishZone));"));
    }

    [Test]
    public void TheRecheckHelper_RechecksTheZone()
    {
        var helper = ClientSource.Method(FieldsSource, "SyncFields", "RecheckFishingZonePause");
        Assert.That(Squash(helper.Body?.ToString() ?? helper.ExpressionBody!.ToString()),
            Does.Contain("(zoneasZone_Fishing)?.RecheckPausedDueToResourceCount();"));
    }

    // ---- helpers ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static ExpressionStatementSyntax Assignment(string field)
    {
        var init = ClientSource.Method(FieldsSource, "SyncFields", "InitFishingZone");
        return init.Body!.Statements.OfType<ExpressionStatementSyntax>()
            .Single(s => s.Expression is AssignmentExpressionSyntax a && a.Left.ToString() == field);
    }

    private MethodInfo Prefix(string type) =>
        asm.GetType("Multiplayer.Client.Patches." + type)!
            .GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private MethodInfo Postfix(string type) =>
        asm.GetType("Multiplayer.Client.Patches." + type)!
            .GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private List<string> Looked() => (List<string>)asm.GetType("Verse.Scribe_Values")!.GetField("looked")!.GetValue(null)!;

    private void SetClient(object? client) =>
        asm.GetType("Multiplayer.Client.Multiplayer")!.GetField("Client")!.SetValue(null, client);

    private void SetInInterface(bool value) =>
        asm.GetType("Multiplayer.Client.Multiplayer")!.GetField("InInterface")!.SetValue(null, value);

    private object Zone(bool storedFlag)
    {
        var zone = Activator.CreateInstance(asm.GetType("RimWorld.Zone_Fishing")!)!;
        zone.GetType().GetField("pausedDueToResourceCount")!.SetValue(zone, storedFlag);
        return zone;
    }

    // Stand-ins for the game and client members FishingZonePause.cs reads. The stand-in getter answers true, so a test
    // sees whether the prefix's result or the vanilla body's is used.
    // Scribe_Values.Look records its label and default and, as a load does, writes Loaded through the ref.
    private const string GameStandIns =
        """
        namespace Verse
        {
            public static class Scribe_Values
            {
                public static System.Collections.Generic.List<string> looked = new System.Collections.Generic.List<string>();
                public static int Loaded = 4321;

                public static void Look<T>(ref T value, string label, T defaultValue = default, bool forceSave = false)
                {
                    looked.Add(label + "=" + defaultValue);
                    value = (T)(object)Loaded;
                }
            }
        }

        namespace RimWorld
        {
            public class Zone_Fishing
            {
                public bool pausedDueToResourceCount;
                public int lastPauseCheckTicks = int.MinValue;
                public bool PausedDueToResourceCount => true;
                public void RecheckPausedDueToResourceCount() { }
                public void ExposeData() { }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static bool InInterface;
                public static object Client;
            }
        }
        """;
}
