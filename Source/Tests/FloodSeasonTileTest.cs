using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// OD2-FLOOD-1. IncidentWorker_SeasonalFlooding.CanFireNowSub takes the season from
// Find.WorldGrid.LongLatOf(Find.WorldSelector.SelectedTile) (decompile RimWorld/IncidentWorker_SeasonalFlooding.cs:31,
// one site). The world selection is per PC, so the storyteller's check differed by PC. The transpiler replaces the
// SelectedTile read with FloodSeasonTile, which answers the target map's tile in MP. The suite has the game only as
// reference assemblies, so the transpiler is pinned by its source and the replacement is run against stand-ins.
[TestFixture]
public class FloodSeasonTileTest
{
    private const string Source = "Patches/Determinism.cs";
    private const string PatchClass = "SeasonalFlooding_SeasonFromTargetMap";

    private const string Stubs = """
        public struct PlanetTile { public int tileId; public PlanetTile(int id) { tileId = id; } }
        public class WorldSelector { public PlanetTile SelectedTile; }
        public class Map { public PlanetTile Tile; }
        public class World { }
        public class IncidentParms { public object target; }
        public static class Multiplayer { public static object Client; }
        """;

    private static ImplCompile.Compiled Code() =>
        ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "FloodSeasonTile"));

    private static int Tile(ImplCompile.Compiled code, object target)
    {
        var selector = Activator.CreateInstance(code.Stub("WorldSelector"))!;
        code.Stub("WorldSelector").GetField("SelectedTile")!.SetValue(selector, TileOf(code, 7));
        var parms = Activator.CreateInstance(code.Stub("IncidentParms"))!;
        code.Stub("IncidentParms").GetField("target")!.SetValue(parms, target);

        var result = code.Call("FloodSeasonTile", selector, parms)!;
        return (int)code.Stub("PlanetTile").GetField("tileId")!.GetValue(result)!;
    }

    private static object TileOf(ImplCompile.Compiled code, int id) => Activator.CreateInstance(code.Stub("PlanetTile"), id)!;

    private static object MapAt(ImplCompile.Compiled code, int id)
    {
        var map = Activator.CreateInstance(code.Stub("Map"))!;
        code.Stub("Map").GetField("Tile")!.SetValue(map, TileOf(code, id));
        return map;
    }

    [Test]
    public void InMultiplayer_IsTheTargetMapsTile()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", new object());

        Assert.That(Tile(code, MapAt(code, 42)), Is.EqualTo(42));
    }

    [Test]
    public void WithoutAClient_IsTheSelectedTile()
    {
        var code = Code();

        Assert.That(Tile(code, MapAt(code, 42)), Is.EqualTo(7));
    }

    [Test]
    public void ANonMapTarget_IsTheSelectedTile()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", new object());

        Assert.That(Tile(code, Activator.CreateInstance(code.Stub("World"))!), Is.EqualTo(7));
        Assert.That(Tile(code, null!), Is.EqualTo(7));
    }

    [Test]
    public void TheTranspiler_ReplacesTheSelectedTileOnce_AndLogsWhenTheCountDiffers()
    {
        var patch = ClientSource.Root(Source).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == PatchClass);
        Assert.That(Squash(patch.AttributeLists.Single().ToString()), Is.EqualTo(
            "[HarmonyPatch(typeof(IncidentWorker_SeasonalFlooding),nameof(IncidentWorker_SeasonalFlooding.CanFireNowSub))]"));

        var transpiler = ClientSource.Method(Source, PatchClass, "Transpiler").ToString();
        Assert.That(transpiler, Does.Contain("nameof(WorldSelector.SelectedTile)"));
        Assert.That(transpiler, Does.Contain("OpCodes.Ldarg_1"));
        Assert.That(transpiler, Does.Contain("nameof(FloodSeasonTile)"));
        Assert.That(transpiler, Does.Contain("const int expectedPatches = 1;"));
        Assert.That(transpiler, Does.Not.Contain("throw "));

        var check = ClientSource.Method(Source, PatchClass, "Transpiler").DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "patched!=expectedPatches");
        Assert.That(ClientSource.Calls(check.Statement), Is.EqualTo(new[] { "Log.Error" }));
    }

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
