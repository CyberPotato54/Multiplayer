using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// OD-7 (v0.1.3 DLC final fixes): WorldComponent_LocationGenerator.WorldComponentTick refills the generated locations of a
/// planet layer at GenTicks.IsTickInterval(planetLayer.GetHashCode().HashOffset(), 90000). PlanetLayer has no GetHashCode
/// override, so the offset is the object's identity hash, which differs on every PC. The transpiler replaces that one call by
/// the layer's id (saved with the world, equal on every PC and after a save and load), with the pattern of
/// FishShadowComponent_MapComponentTick_Patch: exactly one match, else one error and the method unchanged. The class is
/// compiled from the client file next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class LocationGeneratorLayerKeyTest
{
    private const string File = "Patches/Odyssey.cs";
    private const string Class = "LocationGeneratorLayerKeyPatch";

    private const string Stubs = """
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class PlanetLayer { public int layerId; public int LayerID { get { return layerId; } } }
        public class WorldComponent_LocationGenerator { public void WorldComponentTick() { } }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, File, Class);

    private static MethodInfo ObjectHash => typeof(object).GetMethod(nameof(GetHashCode))!;

    private static List<CodeInstruction> Body(int hashCalls)
    {
        var body = new List<CodeInstruction> { new(OpCodes.Nop) };
        for (int i = 0; i < hashCalls; i++)
            body.Add(new CodeInstruction(OpCodes.Callvirt, ObjectHash));
        body.Add(new CodeInstruction(OpCodes.Ret));
        return body;
    }

    private static List<CodeInstruction> Run(AnomalyStubCode code, List<CodeInstruction> body) =>
        ((IEnumerable<CodeInstruction>)code.Call(Class, "Transpiler", body)!).ToList();

    private static object Layer(AnomalyStubCode code, int id)
    {
        var layer = Activator.CreateInstance(code.Type("PlanetLayer"))!;
        layer.GetType().GetField("layerId")!.SetValue(layer, id);
        return layer;
    }

    private static bool Applied(AnomalyStubCode code) => code.Get<bool>(Class, "Applied");

    [Test]
    public void TheOneHashCall_BecomesTheLayerKey_AndTheMarkerIsSet()
    {
        var code = Code();
        var key = code.Type(Class).GetMethod("LayerKey", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = Run(code, Body(1));

        Assert.That(result, Has.Count.EqualTo(3));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[1].operand, Is.SameAs(key));
        Assert.That(Applied(code), Is.True);
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);
    }

    [TestCase(0)]
    [TestCase(2)]
    public void AnyOtherNumberOfHashCalls_LogsOneError_ChangesNothing_AndTheMarkerIsFalse(int calls)
    {
        var code = Code();
        var body = Body(calls);

        var result = Run(code, body);

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(body.Select(i => i.opcode)));
        Assert.That(result.Where(i => i.opcode == OpCodes.Callvirt).Select(i => i.operand), Is.All.EqualTo(ObjectHash));
        Assert.That(Applied(code), Is.False);
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain(Class).And.Contain($"found {calls}"));
    }

    // Harmony runs the transpiler again when a later patch lands on the method: the marker is what the last run found.
    [Test]
    public void TheMarker_IsWhatTheLastRunFound()
    {
        var code = Code();

        Run(code, Body(1));
        Assert.That(Applied(code), Is.True);
        Run(code, Body(2));
        Assert.That(Applied(code), Is.False);
        Run(code, Body(1));
        Assert.That(Applied(code), Is.True);
    }

    [Test]
    public void InMultiplayer_TheKeyIsTheLayersId_SoTwoObjectsOfOneIdAgree_AndTwoIdsDiffer()
    {
        var code = Code();

        Assert.That(code.Call(Class, "LayerKey", Layer(code, 3)), Is.EqualTo(3));
        Assert.That(code.Call(Class, "LayerKey", Layer(code, 3)), Is.EqualTo(code.Call(Class, "LayerKey", Layer(code, 3))));
        Assert.That(code.Call(Class, "LayerKey", Layer(code, 1)), Is.Not.EqualTo(code.Call(Class, "LayerKey", Layer(code, 2))));
    }

    [Test]
    public void InSinglePlayer_TheGamesOwnHashStands()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        var layer = Layer(code, 5);

        Assert.That(code.Call(Class, "LayerKey", layer), Is.EqualTo(layer.GetHashCode()));
    }

    [Test]
    public void ThePatch_TargetsTheLocationGeneratorsTick()
    {
        var patch = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == Class);
        Assert.That(string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c))),
            Is.EqualTo("[HarmonyPatch(typeof(WorldComponent_LocationGenerator),nameof(WorldComponent_LocationGenerator.WorldComponentTick))]"));
    }
}
