using System.Reflection;
using FluentAssertions;

namespace Tests;

/// <summary>
/// v0.1.3 final check I1 and I2: the owner functions of the owner check, run as compiled (the real CommandOwners.cs and
/// SessionIssuer.cs with stand-ins for the game's types). The owner of a map parent that is not a settlement (the escape
/// ship carries the abandon comp) is its faction, and the owner of a prisoner is the colony that holds it.
/// </summary>
[TestFixture]
public class CommandOwnersBehaviourTest
{
    private const string StandIns = """
        using System;
        using System.Collections.Generic;

        namespace Multiplayer.API { public abstract class Session { public int SessionId; } }

        namespace Verse
        {
            public class Map { public RimWorld.Faction owner; }
            public class Pawn { public RimWorld.Faction Faction; public RimWorld.Faction HostFaction; }
            public class Thing { public Map Map; }
            public static class Find { public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager(); }
            public static class Log { public static void Warning(string text) { } }
        }

        namespace RimWorld
        {
            public class Faction { public int loadID; public bool IsPlayer { get; set; } = true; }
            public class FactionManager { public List<Faction> AllFactionsListForReading = new List<Faction>(); }
        }

        namespace RimWorld.Planet
        {
            public class WorldObject { public RimWorld.Faction Faction; }
            public class MapParent : WorldObject { public Verse.Map Map; }
            public class Settlement : MapParent { }
            public class EscapeShip : MapParent { }
            public class Caravan : WorldObject { }
        }

        namespace RimWorld { public class Building_ShipComputerCore : Verse.Thing { } }

        namespace Multiplayer.Client
        {
            public class MultiplayerGameComp { public bool multifaction = true; }
            public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }
            public static class Multiplayer
            {
                public static object Client = new object();
                public static MultiplayerGame game = new MultiplayerGame();
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting { public static RimWorld.Faction OwnerOf(Verse.Map map) => map?.owner; }
        }
        """;

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() =>
        asm = ClientCompile.Compile("CommandOwnersUnderTest",
            ["Factions/CommandOwners.cs", "Persistent/SessionIssuer.cs"], StandIns);

    private object New(string type, params (string Field, object? Value)[] fields)
    {
        var t = asm.GetType(type)!;
        var o = Activator.CreateInstance(t)!;
        foreach (var (f, v) in fields)
        {
            var m = t.GetField(f) ?? (MemberInfo?)t.GetField(f, BindingFlags.Public | BindingFlags.Instance);
            if (m is FieldInfo fi) fi.SetValue(o, v);
            else t.GetProperty(f)!.SetValue(o, v);
        }
        return o;
    }

    private object Faction(int id, bool isPlayer = true) =>
        New("RimWorld.Faction", ("loadID", id), ("IsPlayer", isPlayer));

    private object? Owner(string function, object arg) =>
        asm.GetType("Multiplayer.Client.Factions.CommandOwners")!.GetMethod(function)!
            .Invoke(null, [null, new[] { arg }]);

    // a function whose owner comes from the target of the command (the building the method is called on)
    private object? OwnerOfTarget(string function, object target) =>
        asm.GetType("Multiplayer.Client.Factions.CommandOwners")!.GetMethod(function)!
            .Invoke(null, [target, Array.Empty<object>()]);

    // a static method's owner: the command has no target, the thing is the first argument
    private object? OwnerOfFirstArg(string function, object arg) =>
        asm.GetType("Multiplayer.Client.Factions.CommandOwners")!.GetMethod(function)!
            .Invoke(null, [null, new[] { arg }]);

    // the owner check of the handler: the faction of the running command against the owner
    private bool Allows(object? owner, object issuer)
    {
        var helper = asm.GetType("Multiplayer.Client.Persistent.SessionIssuer")!;
        var find = asm.GetType("Verse.Find")!;
        var manager = find.GetField("FactionManager")!.GetValue(null)!;
        var list = (System.Collections.IList)manager.GetType().GetField("AllFactionsListForReading")!.GetValue(manager)!;
        list.Clear();
        list.Add(issuer);
        helper.GetField("executingFactionId")!.SetValue(null, (int?)(int)issuer.GetType().GetField("loadID")!.GetValue(issuer)!);
        return (bool)helper.GetMethod("Allows", [asm.GetType("RimWorld.Faction")!, typeof(string)])!.Invoke(null, [owner, "Banish"])!;
    }

    // ---- I1 ----

    [Test]
    public void TheOwnerOfASettlement_IsItsFaction()
    {
        var a = Faction(10);
        Owner("OfSettlement", New("RimWorld.Planet.Settlement", ("Faction", a))).Should().BeSameAs(a);
    }

    [Test]
    public void TheOwnerOfAMapParentThatIsNotASettlement_IsItsFaction_SoTheEscapeShipCanBeAbandoned()
    {
        var a = Faction(10);
        var ship = New("RimWorld.Planet.EscapeShip", ("Faction", a));

        Owner("OfSettlement", ship).Should().BeSameAs(a);
        Allows(Owner("OfSettlement", ship), a).Should().BeTrue("the owner's own abandon must pass");
    }

    // ---- I2 ----

    [Test]
    public void ACaptiveOfAnotherColony_BelongsToTheColonyThatHoldsIt_SoTheHoldersBanishPasses()
    {
        var home = Faction(10);
        var holder = Faction(20);
        var prisoner = New("Verse.Pawn", ("Faction", home), ("HostFaction", holder));

        Owner("OfPawn", prisoner).Should().BeSameAs(holder);
        Allows(Owner("OfPawn", prisoner), holder).Should().BeTrue("the holder banishes its prisoner");
    }

    [Test]
    public void ACaptiveOfAnotherColony_CannotBeBanishedByItsHomeColony()
    {
        var home = Faction(10);
        var holder = Faction(20);
        var prisoner = New("Verse.Pawn", ("Faction", home), ("HostFaction", holder));

        Allows(Owner("OfPawn", prisoner), home).Should().BeFalse("a modified client of the home colony must not free the prisoner");
    }

    [Test]
    public void AFreeColonistOrSlave_BelongsToItsOwnFaction()
    {
        var a = Faction(10);
        Owner("OfPawn", New("Verse.Pawn", ("Faction", a))).Should().BeSameAs(a);
        Owner("OfPawn", New("Verse.Pawn", ("Faction", a), ("HostFaction", a))).Should().BeSameAs(a);
    }

    [Test]
    public void ACaptiveOfNoColony_HeldByAColony_BelongsToTheHolder()
    {
        var holder = Faction(20);
        var raider = Faction(30, isPlayer: false);

        Owner("OfPawn", New("Verse.Pawn", ("Faction", raider), ("HostFaction", holder))).Should().BeSameAs(holder);
    }

    [Test]
    public void APawnOfNoColony_AndNotHeld_HasNoPlayerOwner()
    {
        var raider = Faction(30, isPlayer: false);
        var owner = Owner("OfPawn", New("Verse.Pawn", ("Faction", raider)));

        Allows(owner, Faction(10)).Should().BeFalse();
    }

    // ---- I3: the ship to the stars ----

    private object ShipOnMapOf(object? owner) =>
        New("RimWorld.Building_ShipComputerCore", ("Map", owner == null ? null : New("Verse.Map", ("owner", owner))));

    [Test]
    public void TheOwnerOfAShipLaunch_IsTheOwnerOfTheMapTheShipStandsOn()
    {
        var a = Faction(10);

        OwnerOfTarget("OfThingMap", ShipOnMapOf(a)).Should().BeSameAs(a);
    }

    [Test]
    public void AnotherColony_CannotLaunchAShipOnAMapItDoesNotOwn_AndTheOwnerCan()
    {
        var owner = Faction(10);
        var other = Faction(20);
        var ship = ShipOnMapOf(owner);

        Allows(OwnerOfTarget("OfThingMap", ship), owner).Should().BeTrue();
        Allows(OwnerOfTarget("OfThingMap", ship), other).Should().BeFalse("any colony could launch another colony's ship");
    }

    [Test]
    public void AShipOnAMapOfNoColony_IsLaunchedByNoColony()
    {
        var ship = ShipOnMapOf(null);

        OwnerOfTarget("OfThingMap", ship).Should().BeNull();
        Allows(OwnerOfTarget("OfThingMap", ship), Faction(10)).Should().BeFalse();
    }

    // ---- Re-review minor 4: the ship reactor ----

    [Test]
    public void TheReactorOfAShip_CanBeStartedByTheColonyThatOwnsItsMap_AndByNoOtherColony()
    {
        var owner = Faction(10);
        var other = Faction(20);
        var part = ShipOnMapOf(owner);

        Allows(OwnerOfFirstArg("OfFirstArgThingMap", part), owner).Should().BeTrue("a sitter acts as the colony he sits for");
        Allows(OwnerOfFirstArg("OfFirstArgThingMap", part), other).Should().BeFalse("any colony could start another colony's reactor");
    }

    [Test]
    public void TheReactorOfAShipOnAMapOfNoColony_IsStartedByNoColony()
    {
        var part = ShipOnMapOf(null);

        OwnerOfFirstArg("OfFirstArgThingMap", part).Should().BeNull();
        Allows(OwnerOfFirstArg("OfFirstArgThingMap", part), Faction(10)).Should().BeFalse();
    }
}
