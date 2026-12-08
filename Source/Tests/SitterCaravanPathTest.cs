using System.Reflection;
using FluentAssertions;

namespace Tests;

/// <summary>
/// v0.1.3 final check I4: the compiled SitterCaravanPath prefix, run with stand-ins for the game's types. A sitter's caravan
/// order whose arrival action enters a map of another colony (Enter, the escape ship, a site) is refused where the order is
/// given, as the attack arrival action is: on arrival the colony's pawns would unload everything onto that map, or the
/// caravan would arrive drafted. The sitter judgement itself is a stand-in here (SitterGuardWiringTest runs the real one).
/// </summary>
[TestFixture]
public class SitterCaravanPathTest
{
    private const string StandIns = """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public class Map { public RimWorld.Faction owner; }
            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) => errors.Add(text);
            }
        }

        namespace RimWorld { public class Faction { public int loadID; public bool IsPlayer { get; set; } = true; } }

        namespace RimWorld.Planet
        {
            public struct PlanetTile { }
            public class WorldObject { public RimWorld.Faction Faction; }
            public class MapParent : WorldObject { public bool HasMap; public Verse.Map Map; }
            public class Settlement : MapParent { }
            public class Site : MapParent { }
            public abstract class CaravanArrivalAction { }
            public class CaravanArrivalAction_AttackSettlement : CaravanArrivalAction { }
            public class CaravanArrivalAction_Enter : CaravanArrivalAction
            {
                private MapParent mapParent;
                public CaravanArrivalAction_Enter(MapParent mapParent) { this.mapParent = mapParent; }
            }
            public class CaravanArrivalAction_VisitEscapeShip : CaravanArrivalAction
            {
                private MapParent target;
                public CaravanArrivalAction_VisitEscapeShip(MapParent target) { this.target = target; }
            }
            public class CaravanArrivalAction_VisitSite : CaravanArrivalAction
            {
                private Site site;
                public CaravanArrivalAction_VisitSite(Site site) { this.site = site; }
            }
            public class CaravanArrivalAction_VisitSettlement : CaravanArrivalAction
            {
                private Settlement settlement;
                public CaravanArrivalAction_VisitSettlement(Settlement settlement) { this.settlement = settlement; }
            }
            public class Caravan_PathFollower
            {
                public bool StartPath(PlanetTile destTile, CaravanArrivalAction arrivalAction, bool repathImmediately = false, bool resetPauseStatus = true) => true;
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public static class SessionIssuer { public static RimWorld.Faction executing; public static RimWorld.Faction ExecutingFaction => executing; }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting { public static RimWorld.Faction OwnerOf(Verse.Map map) => map?.owner; }

            public static class SitterGuard
            {
                public static bool Active = true;
                public static bool sitting = true;
                public static List<string> refusals = new List<string>();
                public static List<string> missing = new List<string>();
                public static bool Refuses(string what) { if (sitting) refusals.Add(what); return sitting; }
                public static void NoteMissing(string name) => missing.Add(name);
            }
        }
        """;

    private Assembly asm = null!;
    private Type Patch => asm.GetType("Multiplayer.Client.Factions.SitterCaravanPath")!;

    private static Assembly CompileWith(string standIns) =>
        ClientCompile.CompileText("SitterCaravanPathUnderTest", [File.ReadAllText(ClientSource.File("Factions/SitterCaravanPath.cs"))], standIns);

    [OneTimeSetUp]
    public void Compile() => asm = CompileWith(StandIns);

    private object New(string type, params object?[] args) => Activator.CreateInstance(asm.GetType(type)!, args)!;

    private object Faction(int id) { var f = New("RimWorld.Faction"); f.GetType().GetField("loadID")!.SetValue(f, id); return f; }

    private void Set(string type, string field, object? value) =>
        asm.GetType(type)!.GetField(field)!.SetValue(null, value);

    private T Get<T>(string type, string field) => (T)asm.GetType(type)!.GetField(field)!.GetValue(null)!;

    private const string Guard = "Multiplayer.Client.Factions.SitterGuard";

    [SetUp]
    public void Fresh()
    {
        Set(Guard, "Active", true);
        Set(Guard, "sitting", true);
        Get<List<string>>(Guard, "refusals").Clear();
        Set("Multiplayer.Client.Persistent.SessionIssuer", "executing", null);
        PrepareOf(asm).Should().BeTrue();
    }

    private static bool PrepareOf(Assembly a) =>
        (bool)a.GetType("Multiplayer.Client.Factions.SitterCaravanPath")!
            .GetMethod("Prepare", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;

    // true when the order goes on (the prefix lets the game's method run)
    private bool Goes(Assembly a, object? action)
    {
        var args = new object?[] { action, true };
        var runs = (bool)a.GetType("Multiplayer.Client.Factions.SitterCaravanPath")!
            .GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!;
        if (!runs) ((bool)args[1]!).Should().BeFalse("a refused order starts no path");
        return runs;
    }

    private object ParentWithMap(object? mapOwner, string type = "RimWorld.Planet.MapParent")
    {
        var parent = New(type);
        parent.GetType().GetField("HasMap")!.SetValue(parent, true);
        parent.GetType().GetField("Map")!.SetValue(parent, New("Verse.Map") is var map && SetOwner(map, mapOwner) ? map : null);
        return parent;
    }

    private static bool SetOwner(object map, object? owner) { map.GetType().GetField("owner")!.SetValue(map, owner); return true; }

    private object ParentWithoutMap(object? faction, string type = "RimWorld.Planet.MapParent")
    {
        var parent = New(type);
        parent.GetType().GetField("Faction")!.SetValue(parent, faction);
        return parent;
    }

    private object Enter(object parent) => New("RimWorld.Planet.CaravanArrivalAction_Enter", parent);

    private void ExecutingIs(object faction) => Set("Multiplayer.Client.Persistent.SessionIssuer", "executing", faction);

    [Test]
    public void ASittersCaravan_IsRefused_ForEnteringTheMapOfAnotherColony()
    {
        var mine = Faction(10);
        var other = Faction(20);
        ExecutingIs(mine);

        Goes(asm, Enter(ParentWithMap(other))).Should().BeFalse();
        Get<List<string>>(Guard, "refusals").Should().ContainSingle();
    }

    [Test]
    public void ASittersCaravan_MayEnterItsOwnColonysMap_AndAMapOfNoColony()
    {
        var mine = Faction(10);
        ExecutingIs(mine);

        Goes(asm, Enter(ParentWithMap(mine))).Should().BeTrue();
        Goes(asm, Enter(ParentWithMap(null))).Should().BeTrue("a site or a camp that no colony owns");
        Get<List<string>>(Guard, "refusals").Should().BeEmpty();
    }

    [Test]
    public void WhenTheMapDoesNotExistYet_TheParentsFactionJudges()
    {
        var mine = Faction(10);
        var other = Faction(20);
        var raiders = Faction(30);
        raiders.GetType().GetProperty("IsPlayer")!.SetValue(raiders, false);
        ExecutingIs(mine);

        Goes(asm, Enter(ParentWithoutMap(other))).Should().BeFalse();
        Goes(asm, Enter(ParentWithoutMap(mine))).Should().BeTrue();
        Goes(asm, Enter(ParentWithoutMap(raiders))).Should().BeTrue("a settlement of no colony");
        Goes(asm, Enter(ParentWithoutMap(null))).Should().BeTrue();
    }

    [Test]
    public void TheEscapeShipAndASite_AreJudgedLikeAnEnter()
    {
        var mine = Faction(10);
        var other = Faction(20);
        ExecutingIs(mine);

        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_VisitEscapeShip", ParentWithMap(other))).Should().BeFalse();
        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_VisitSite", ParentWithMap(other, "RimWorld.Planet.Site"))).Should().BeFalse();
        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_VisitEscapeShip", ParentWithMap(mine))).Should().BeTrue();
        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_VisitSite", ParentWithMap(null, "RimWorld.Planet.Site"))).Should().BeTrue();
    }

    [Test]
    public void AVisitOfASettlement_EntersNoMap_AndIsNotJudged()
    {
        ExecutingIs(Faction(10));

        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_VisitSettlement", ParentWithMap(Faction(20), "RimWorld.Planet.Settlement"))).Should().BeTrue();
    }

    [Test]
    public void TheAttackArrivalAction_IsStillRefused()
    {
        ExecutingIs(Faction(10));

        Goes(asm, New("RimWorld.Planet.CaravanArrivalAction_AttackSettlement")).Should().BeFalse();
    }

    [Test]
    public void ANonSitter_IsNeverRefused_AndAnEmptyTableReadsNothing()
    {
        ExecutingIs(Faction(10));
        Set(Guard, "sitting", false);

        Goes(asm, Enter(ParentWithMap(Faction(20)))).Should().BeTrue("the executing player is not a sitter");

        Set(Guard, "Active", false);
        Goes(asm, Enter(null!)).Should().BeTrue();
        Goes(asm, null).Should().BeTrue();
    }

    [Test]
    public void ANullArrivalAction_PassesTheOrder()
    {
        ExecutingIs(Faction(10));

        Goes(asm, null).Should().BeTrue();
    }

    [Test]
    public void AFieldTheGameNoLongerHas_IsLoud_Recorded_AndLeavesThatActionOpen()
    {
        var broken = CompileWith(StandIns.Replace("private MapParent mapParent;", "private MapParent renamed;")
            .Replace("this.mapParent = mapParent;", ""));
        var log = broken.GetType("Verse.Log")!.GetField("errors")!.GetValue(null) as List<string>;
        var guard = "Multiplayer.Client.Factions.SitterGuard";

        PrepareOf(broken).Should().BeTrue("the attack refusal and the other actions still work");

        log.Should().ContainSingle().Which.Should().Contain("CaravanArrivalAction_Enter");
        ((List<string>)broken.GetType(guard)!.GetField("missing")!.GetValue(null)!).Should().ContainSingle()
            .Which.Should().Contain("CaravanArrivalAction_Enter");
        var other = broken.GetType("RimWorld.Faction")!;
        var f = Activator.CreateInstance(other)!;
        broken.GetType("Multiplayer.Client.Persistent.SessionIssuer")!.GetField("executing")!.SetValue(null, f);
        var map = Activator.CreateInstance(broken.GetType("Verse.Map")!)!;
        var foreign = Activator.CreateInstance(other)!;
        broken.GetType("Verse.Map")!.GetField("owner")!.SetValue(map, foreign);
        var parent = Activator.CreateInstance(broken.GetType("RimWorld.Planet.MapParent")!)!;
        parent.GetType().GetField("HasMap")!.SetValue(parent, true);
        parent.GetType().GetField("Map")!.SetValue(parent, map);
        var enter = Activator.CreateInstance(broken.GetType("RimWorld.Planet.CaravanArrivalAction_Enter")!, parent)!;

        Goes(broken, enter).Should().BeTrue("without the field there is nothing to judge: fail open, loudly");
    }
}
