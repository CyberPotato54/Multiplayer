using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// ODY-12 (v0.1.3 DLC small items): the launch menu of pods and shuttles offers orbit destinations that are not safe in
/// multiplayer yet. The five guard postfixes (space destination, site in orbit, settlement in orbit, an orbit map that
/// exists, for pods and for a shuttle) make each live option dead with the guard's tooltip. The classes are compiled
/// from the client file next to stand-ins and driven by reflection; GuardrailTableTest covers the shape every guard shares.
/// </summary>
[TestFixture]
public class OrbitTravelGuardTest
{
    private const string File = "Guardrails/OrbitTravelGuard.cs";

    private const string Stubs = """
        public class FloatMenuOption
        {
            public System.Action action; public string Label;
            public FloatMenuOption(string label, System.Action action) { Label = label; this.action = action; }
        }
        public class PlanetLayerDef { public string defName; public bool isSpace; }
        public static class PlanetLayerDefOf
        {
            public static PlanetLayerDef Orbit = new PlanetLayerDef { defName = "Orbit", isSpace = true };
            public static PlanetLayerDef Surface = new PlanetLayerDef { defName = "Surface" };
            public static PlanetLayerDef ModdedSpace = new PlanetLayerDef { defName = "ModdedSpace", isSpace = true };
        }
        public struct PlanetTile { public PlanetLayerDef LayerDef; public bool valid; public bool Valid { get { return valid; } } }
        public class Faction { }
        public class Map { public Faction ParentFaction; public Faction homeOf; }
        public class MapParent
        {
            public PlanetTile Tile; public Map map;
            public bool HasMap { get { return map != null; } }
            public Map Map { get { return map; } }
        }
        public class Site : MapParent { }
        public class Settlement : MapParent { }
        public static class PlayerFactions { public static bool IsReal(Faction f) { return f != null; } }
        public static class MapRouting { public static bool IsHomeOf(Map map, Faction f) { return map.homeOf == f; } }
        public static class LocationGeneratorLayerKeyPatch { public static bool Applied; }
        public class MultiplayerGameComp { public bool multifaction; }
        public static class OrbitPair { public static bool Whole = true; }
        public static class Multiplayer { public static bool InInterface = true; public static MultiplayerGameComp GameComp = new MultiplayerGameComp(); }
        public static class UnsafeActions
        {
            public static bool Allowed;
            public static IEnumerable<FloatMenuOption> Dead(IEnumerable<FloatMenuOption> options, Func<FloatMenuOption, bool> which, string tooltip)
            {
                foreach (var option in options)
                    if (option.action != null && which(option)) yield return new FloatMenuOption(option.Label + ": " + tooltip, null);
                    else yield return option;
            }
        }
        public static class UnsafeActionTable { public static string TooltipOf(string id) { return "T:" + id; } }
        public static class Driver
        {
            public static IEnumerable<FloatMenuOption> Options() { return new List<FloatMenuOption> { new FloatMenuOption("Launch to Orbit", () => { }), new FloatMenuOption("Launch to Far: Out of range", null) }; }
            public static string Describe(IEnumerable<FloatMenuOption> options) { return string.Join(";", options.Select(o => o.Label + "|" + (o.action == null ? "dead" : "live"))); }
            static PlanetLayerDef Layer(string layer) { return layer == "orbit" ? PlanetLayerDefOf.Orbit : layer == "modded" ? PlanetLayerDefOf.ModdedSpace : PlanetLayerDefOf.Surface; }

            // A map parent of the named kind at a valid tile on the named layer, holding a map of the named kind:
            // "none", "home" (its parent's colony home), "otherHome" (a home of another faction's colony) or "generated" (a
            // generated location: a parent faction that is not a real player faction and no home).
            public static MapParent Parent(string kind, string layer, string map)
            {
                MapParent parent = kind == "site" ? new Site() : kind == "settlement" ? (MapParent)new Settlement() : new MapParent();
                parent.Tile = new PlanetTile { valid = true, LayerDef = Layer(layer) };
                var own = new Faction();
                if (map == "home") parent.map = new Map { ParentFaction = own, homeOf = own };
                else if (map == "otherHome") { var other = new Faction(); parent.map = new Map { ParentFaction = other, homeOf = other }; }
                else if (map == "generated") parent.map = new Map();
                return parent;
            }

            public static string Run(string guard, MapParent parent)
            {
                switch (guard)
                {
                    case "space": return Call(typeof(OrbitTravelGuard), new object[] { parent, Options() }, 1);
                    case "site": return Call(typeof(OrbitTravelSiteGuard), new object[] { parent, Options() }, 1);
                    case "settlement": return Call(typeof(OrbitTravelAttackGuard), new object[] { parent, Options() }, 1);
                    case "pods": return Call(typeof(OrbitTravelMapGuard), new object[] { parent, Options() }, 1);
                    default: return Call(typeof(OrbitTravelShuttleMapGuard), new object[] { parent, Options() }, 1);
                }
            }

            static string Call(Type guard, object[] args, int resultIndex)
            {
                guard.GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                return Describe((IEnumerable<FloatMenuOption>)args[resultIndex]);
            }

            public static string Space()
            {
                var args = new object[] { null, Options() };
                typeof(OrbitTravelGuard).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                return Describe((IEnumerable<FloatMenuOption>)args[1]);
            }
            public static string SiteAt(bool inOrbit, bool nullSite = false)
            {
                var site = nullSite ? null : new Site { Tile = new PlanetTile { valid = true, LayerDef = inOrbit ? PlanetLayerDefOf.Orbit : PlanetLayerDefOf.Surface } };
                var args = new object[] { site, Options() };
                typeof(OrbitTravelSiteGuard).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                return Describe((IEnumerable<FloatMenuOption>)args[1]);
            }
            public static string SettlementAt(bool inOrbit, bool nullSettlement = false)
            {
                var settlement = nullSettlement ? null : new Settlement { Tile = new PlanetTile { valid = true, LayerDef = inOrbit ? PlanetLayerDefOf.Orbit : PlanetLayerDefOf.Surface } };
                var args = new object[] { settlement, Options() };
                typeof(OrbitTravelAttackGuard).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                return Describe((IEnumerable<FloatMenuOption>)args[1]);
            }
            // A map parent's own options, for pods (OrbitTravelMapGuard) or a shuttle (OrbitTravelShuttleMapGuard).
            public static string MapParentAt(bool shuttle, bool inOrbit, bool valid = true)
            {
                var parent = new MapParent { Tile = new PlanetTile { valid = valid, LayerDef = inOrbit ? PlanetLayerDefOf.Orbit : PlanetLayerDefOf.Surface } };
                var args = new object[] { parent, Options() };
                (shuttle ? typeof(OrbitTravelShuttleMapGuard) : typeof(OrbitTravelMapGuard)).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                return Describe((IEnumerable<FloatMenuOption>)args[1]);
            }
        }
        """;

    private const string Dead = "Launch to Orbit: T:ORBIT-TRAVEL|dead;Launch to Far: Out of range|dead";
    private const string Live = "Launch to Orbit|live;Launch to Far: Out of range|dead";

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(Stubs,
        (File, new[] { "OrbitTravelGuard", "OrbitTravelSiteGuard", "OrbitTravelAttackGuard", "OrbitTravelMapGuard", "OrbitTravelShuttleMapGuard" }),
        ("Guardrails/OrbitTravelRule.cs", new[] { "OrbitTravelRule" }));

    [Test]
    public void ASpaceDestination_LosesItsAction_AndNamesTheTooltip() =>
        Assert.That(Code().Call("Driver", "Space"), Is.EqualTo(Dead));

    [Test]
    public void ASiteInOrbit_LosesItsAction() =>
        Assert.That(Code().Call("Driver", "SiteAt", true, false), Is.EqualTo(Dead));

    [Test]
    public void ASiteOnTheSurface_KeepsItsOptions() =>
        Assert.That(Code().Call("Driver", "SiteAt", false, false), Is.EqualTo(Live));

    [Test]
    public void NoSite_KeepsItsOptions() =>
        Assert.That(Code().Call("Driver", "SiteAt", true, true), Is.EqualTo(Live));

    [Test]
    public void ASettlementInOrbit_LosesItsAttackOptions_OnTheSurfaceItKeepsThem()
    {
        Assert.That(Code().Call("Driver", "SettlementAt", true, false), Is.EqualTo(Dead));
        Assert.That(Code().Call("Driver", "SettlementAt", false, false), Is.EqualTo(Live));
        Assert.That(Code().Call("Driver", "SettlementAt", true, true), Is.EqualTo(Live));
    }

    // The "Land in existing map" options of an orbit map, for pods and for a shuttle.
    [TestCase(false)]
    [TestCase(true)]
    public void AnOrbitMapParent_LosesItsLandingOptions_ASurfaceOneKeepsThem(bool shuttle)
    {
        Assert.That(Code().Call("Driver", "MapParentAt", shuttle, true, true), Is.EqualTo(Dead));
        Assert.That(Code().Call("Driver", "MapParentAt", shuttle, false, true), Is.EqualTo(Live));
        Assert.That(Code().Call("Driver", "MapParentAt", shuttle, true, false), Is.EqualTo(Live), "an invalid tile has no layer");
    }

    [Test]
    public void WithTheFlagOn_NothingChanges()
    {
        var code = Code();
        code.Set("UnsafeActions", "Allowed", true);
        Assert.That(code.Call("Driver", "Space"), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "SiteAt", true, false), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "SettlementAt", true, false), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "MapParentAt", false, true, true), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "MapParentAt", true, true, true), Is.EqualTo(Live));
    }

    [Test]
    public void OutsideTheInterface_NothingChanges()
    {
        var code = Code();
        code.Set("Multiplayer", "InInterface", false);
        Assert.That(code.Call("Driver", "Space"), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "SiteAt", true, false), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "SettlementAt", true, false), Is.EqualTo(Live));
        Assert.That(code.Call("Driver", "MapParentAt", false, true, true), Is.EqualTo(Live));
    }

    // ---- a colony's own home map in orbit (I1) ----

    private static readonly string[] Guards = { "space", "site", "settlement", "pods", "shuttle" };

    private static string Kind(string guard) => guard is "site" or "settlement" ? guard : "parent";

    private static string At(AnomalyStubCode code, string guard, string layer, string map) =>
        (string)code.Call("Driver", "Run", guard, code.Call("Driver", "Parent", Kind(guard), layer, map))!;

    // A landing in a colony's home is not a new map: the way back to a colony that lives in orbit stays live, in every
    // guard, for its own home and for another colony's home (a visit that makes no map, as on the surface).
    [TestCase("space")]
    [TestCase("site")]
    [TestCase("settlement")]
    [TestCase("pods")]
    [TestCase("shuttle")]
    public void AColonysHomeMapInOrbit_KeepsItsOptions_OwnOrAnothers(string guard)
    {
        Assert.That(At(Code(), guard, "orbit", "home"), Is.EqualTo(Live));
        Assert.That(At(Code(), guard, "orbit", "otherHome"), Is.EqualTo(Live));
    }

    // Everything else in orbit stays refused: a generated location (with or without a map) and a modded space layer.
    [TestCase("space")]
    [TestCase("site")]
    [TestCase("settlement")]
    [TestCase("pods")]
    [TestCase("shuttle")]
    public void AGeneratedOrbitLocation_AndAModdedSpaceLayer_StayDead(string guard)
    {
        Assert.That(At(Code(), guard, "orbit", "generated"), Is.EqualTo(Dead));
        Assert.That(At(Code(), guard, "orbit", "none"), Is.EqualTo(Dead));
        Assert.That(At(Code(), guard, "modded", "none"), Is.EqualTo(Dead), "the layer def's isSpace covers a modded space layer");
        Assert.That(At(Code(), guard, "modded", "generated"), Is.EqualTo(Dead));
    }

    [TestCase("site")]
    [TestCase("settlement")]
    [TestCase("pods")]
    [TestCase("shuttle")]
    public void AMapParentOnTheSurface_KeepsItsOptions(string guard) =>
        Assert.That(At(Code(), guard, "surface", "none"), Is.EqualTo(Live));

    // ---- where the block applies (ruling 4): the hash patch's flag and multifaction ----

    private static void Rule(AnomalyStubCode code, bool hashPatchApplied, bool multifaction)
    {
        code.Set("LocationGeneratorLayerKeyPatch", "Applied", hashPatchApplied);
        code.Get<object>("Multiplayer", "GameComp").GetType().GetField("multifaction")!
            .SetValue(code.Get<object>("Multiplayer", "GameComp"), multifaction);
    }

    // With the hash patch applied and multifaction off, a launch to orbit is as in 0.1.2: every option stays live.
    [TestCase("space")]
    [TestCase("site")]
    [TestCase("settlement")]
    [TestCase("pods")]
    [TestCase("shuttle")]
    public void WithTheHashPatchApplied_AndMultifactionOff_NothingIsGreyed(string guard)
    {
        var code = Code();
        Rule(code, hashPatchApplied: true, multifaction: false);

        Assert.That(At(code, guard, "orbit", "generated"), Is.EqualTo(Live));
        Assert.That(At(code, guard, "orbit", "none"), Is.EqualTo(Live));
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void ExceptWithThePatchAppliedAndMultifactionOff_TheBlindIsOn(bool hashPatchApplied, bool multifaction)
    {
        foreach (var guard in Guards)
        {
            var code = Code();
            Rule(code, hashPatchApplied, multifaction);

            Assert.That(At(code, guard, "orbit", "generated"), Is.EqualTo(Dead), guard);
        }
    }

    [Test]
    public void ThePatches_TargetTheTwoOptionIterators_AndHoldTheTableId()
    {
        string Attribute(string type) => string.Concat(ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type).AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(Attribute("OrbitTravelGuard"), Is.EqualTo(
            "[HarmonyPatch(typeof(TransportersArrivalAction_VisitSpace),nameof(TransportersArrivalAction_VisitSpace.GetFloatMenuOptions))]"));
        Assert.That(Attribute("OrbitTravelSiteGuard"), Is.EqualTo(
            "[HarmonyPatch(typeof(TransportersArrivalAction_VisitSite),nameof(TransportersArrivalAction_VisitSite.GetFloatMenuOptions))]"));
        Assert.That(Attribute("OrbitTravelAttackGuard"), Is.EqualTo(
            "[HarmonyPatch(typeof(TransportersArrivalAction_AttackSettlement),nameof(TransportersArrivalAction_AttackSettlement.GetFloatMenuOptions))]"));
        Assert.That(Attribute("OrbitTravelMapGuard"), Is.EqualTo(
            "[HarmonyPatch(typeof(MapParent),nameof(MapParent.GetTransportersFloatMenuOptions))]"));
        Assert.That(Attribute("OrbitTravelShuttleMapGuard"), Is.EqualTo(
            "[HarmonyPatch(typeof(MapParent),nameof(MapParent.GetShuttleFloatMenuOptions))]"));
    }
}
