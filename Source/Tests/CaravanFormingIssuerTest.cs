using System.Reflection;

namespace Tests;

/// <summary>
/// v0.1.2: only the players of the caravan forming session's faction act in it, as the window's gates allow
/// (CaravanFormingPatches, DisableCaravanForm*ForOtherFactions). The fixture runs the session's real owner and two of
/// its synced bodies through SessionIssuer; the wiring test covers every synced entry point.
/// </summary>
[TestFixture]
public class CaravanFormingIssuerTest
{
    private const string File = "Persistent/CaravanFormingSession.cs";
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() =>
        asm = IssuerArea.Compile(File, "Multiplayer.Client", "CaravanFormingSession",
            """
            public Faction faction;
            public List<TransferableOneWay> transferables = new List<TransferableOneWay>();
            public bool uiDirty;
            public bool autoSelectTravelSupplies;
            """,
            "namespace RimWorld { public class TransferableOneWay : Transferable { } }",
            "IssuerOwner", "Reset", "SetAutoSelectTravelSupplies");

    [SetUp]
    public void Fresh() => IssuerArea.Reset(asm);

    private object Session(object owner)
    {
        var session = Activator.CreateInstance(asm.GetType("Multiplayer.Client.CaravanFormingSession")!)!;
        IssuerArea.Set(session, "faction", owner);
        var tr = Activator.CreateInstance(asm.GetType("RimWorld.TransferableOneWay")!)!;
        tr.GetType().GetProperty("CountToTransfer")!.SetValue(tr, 5);
        ((System.Collections.IList)IssuerArea.Get(session, "transferables")!).Add(tr);
        return session;
    }

    private static int Count(object session) =>
        (int)((System.Collections.IList)IssuerArea.Get(session, "transferables")!)[0]!.GetType()
            .GetProperty("CountToTransfer")!.GetValue(((System.Collections.IList)IssuerArea.Get(session, "transferables")!)[0])!;

    [Test]
    public void TheSessionsFaction_ResetsTheCounts()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        IssuerArea.Call(session, "Reset");

        Assert.That(Count(session), Is.EqualTo(0));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(true));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void AnotherPlayerFaction_ChangesNothingAndLogsOnce()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "Reset");
        IssuerArea.Call(session, "SetAutoSelectTravelSupplies", true);

        Assert.That(Count(session), Is.EqualTo(5));
        Assert.That(IssuerArea.Get(session, "uiDirty"), Is.EqualTo(false));
        Assert.That(IssuerArea.Get(session, "autoSelectTravelSupplies"), Is.EqualTo(false));
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(2), "one warning per refused command");
    }

    [Test]
    public void WithoutMultifaction_AnyIssuerActs()
    {
        var session = Session(IssuerArea.A(asm));
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        IssuerArea.Call(session, "SetAutoSelectTravelSupplies", true);

        Assert.That(IssuerArea.Get(session, "autoSelectTravelSupplies"), Is.EqualTo(true));
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    // ---- The map a session is opened on (CaravanFormingMapRule) ----
    // The interface offers a faction its own colony map and a map where it has free colonists spawned (the reform gizmo,
    // for example a visiting caravan on another colony's map). Nothing else.

    private const string MapRuleStandIns = """
        namespace Verse
        {
            public partial class Map
            {
                public MapPawns mapPawns = new MapPawns();
                public RimWorld.Faction owner;
            }

            public class MapPawns
            {
                public List<Pawn> spawned = new List<Pawn>();
                public List<Pawn> SpawnedPawnsInFaction(RimWorld.Faction faction) => spawned.Where(p => p.Faction == faction).ToList();
            }

            public class Pawn
            {
                public RimWorld.Faction Faction;
                public bool IsFreeColonist;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting
            {
                public static RimWorld.Faction OwnerOf(Verse.Map map) => map?.owner;
            }
        }

        namespace Probe
        {
            public static class Maps
            {
                public static Verse.Map OwnedBy(RimWorld.Faction owner) => new Verse.Map { owner = owner };

                public static void Add(Verse.Map map, RimWorld.Faction faction, bool colonist) =>
                    map.mapPawns.spawned.Add(new Verse.Pawn { Faction = faction, IsFreeColonist = colonist });

                public static bool Allows(RimWorld.Faction faction, Verse.Map map) =>
                    global::Multiplayer.Client.Persistent.CaravanFormingMapRule.Allows(faction, map);
            }
        }
        """;

    private Assembly mapAsm = null!;

    [OneTimeSetUp]
    public void CompileTheMapRule() =>
        mapAsm = ClientCompile.Compile("CaravanFormingMapRuleUnderTest",
            ["Persistent/CaravanFormingMapRule.cs", "Persistent/FactionOnMap.cs", "Persistent/SessionIssuer.cs"], IssuerArea.StandIns(MapRuleStandIns));

    private bool MapAllows(object? faction, object? map) =>
        (bool)IssuerArea.Static(mapAsm, "Probe.Maps", "Allows", faction, map)!;

    private object MapOwnedBy(object owner) => IssuerArea.Static(mapAsm, "Probe.Maps", "OwnedBy", owner)!;

    [Test]
    public void TheMapRule_AllowsTheFactionsOwnMap()
    {
        IssuerArea.Reset(mapAsm);
        IssuerArea.Static(mapAsm, "Probe.Issuer", "SetMultifaction", true);

        Assert.That(MapAllows(IssuerArea.A(mapAsm), MapOwnedBy(IssuerArea.A(mapAsm))), Is.True);
        Assert.That(IssuerArea.Warnings(mapAsm), Is.Empty);
    }

    [Test]
    public void TheMapRule_AllowsAVisitingFactionWithColonistsOnAnotherColonysMap()
    {
        IssuerArea.Reset(mapAsm);
        IssuerArea.Static(mapAsm, "Probe.Issuer", "SetMultifaction", true);
        var map = MapOwnedBy(IssuerArea.B(mapAsm));
        IssuerArea.Static(mapAsm, "Probe.Maps", "Add", map, IssuerArea.A(mapAsm), true);

        Assert.That(MapAllows(IssuerArea.A(mapAsm), map), Is.True, "the visiting caravan's faction reforms there");
        Assert.That(IssuerArea.Warnings(mapAsm), Is.Empty);
    }

    [Test]
    public void TheMapRule_RefusesAMapTheFactionIsNotOnAndLogsOnce()
    {
        IssuerArea.Reset(mapAsm);
        IssuerArea.Static(mapAsm, "Probe.Issuer", "SetMultifaction", true);
        var map = MapOwnedBy(IssuerArea.B(mapAsm));
        // Another faction's colonist and a colonist-less pawn of the sender do not count
        IssuerArea.Static(mapAsm, "Probe.Maps", "Add", map, IssuerArea.Raiders(mapAsm), true);
        IssuerArea.Static(mapAsm, "Probe.Maps", "Add", map, IssuerArea.A(mapAsm), false);

        Assert.That(MapAllows(IssuerArea.A(mapAsm), map), Is.False);
        Assert.That(IssuerArea.Warnings(mapAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheMapRule_InASingleFactionGame_PassesAMapWithoutASpawnedColonist()
    {
        IssuerArea.Reset(mapAsm);
        // The interface offers forming where mapPawns.ColonistCount > 0, which counts unspawned colonists too
        var map = MapOwnedBy(IssuerArea.B(mapAsm));

        Assert.That(MapAllows(IssuerArea.A(mapAsm), map), Is.True);
        Assert.That(IssuerArea.Warnings(mapAsm), Is.Empty);
        Assert.That(MapAllows(IssuerArea.A(mapAsm), null), Is.False, "a null map is refused in any game");
        Assert.That(IssuerArea.Warnings(mapAsm), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheMapRule_RefusesANullMapAndANullFactionWithoutThrowing()
    {
        IssuerArea.Reset(mapAsm);
        IssuerArea.Static(mapAsm, "Probe.Issuer", "SetMultifaction", true);

        Assert.That(MapAllows(IssuerArea.A(mapAsm), null), Is.False);
        Assert.That(MapAllows(null, MapOwnedBy(IssuerArea.A(mapAsm))), Is.False);
        Assert.That(IssuerArea.Warnings(mapAsm), Has.Count.EqualTo(2));
    }

    [Test]
    public void EverySyncedEntryPoint_GoesThroughTheOwnerCheck()
    {
        IssuerArea.AssertSessionWiring(File, "CaravanFormingSession", "faction",
            ["ChooseRoute", "TryReformCaravan", "TryFormAndSendCaravan", "Reset", "SetAutoSelectTravelSupplies"],
            new Dictionary<string, string>
            {
                ["Cancel"] = "the pausing dialogs list lets every player cancel a session that pauses the map",
                ["DebugTryFormCaravanInstantly"] = "debug only: the server takes it only from dev mode players",
            });

        // Opening a session: the faction it is opened for is the issuer's own
        var start = ClientSource.Method("Persistent/CaravanFormingPatches.cs", "DialogFormCaravanCtorPatch", "StartFormingCaravan");
        Assert.That(IssuerArea.FirstStatement(start), Is.EqualTo("if(!SessionIssuer.Allows(faction,\"Caravanforming\"))return;"));
        // ... and the map must be one the faction is on, checked before the session is created
        Assert.That(IssuerArea.Squash(start.Body!.Statements[1].ToString()), Is.EqualTo("if(!CaravanFormingMapRule.Allows(faction,map))return;"));

        Assert.That(IssuerArea.EntryPointsTouching("CaravanFormingSession"), Is.EquivalentTo(new[]
        {
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.ChooseRoute",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.TryReformCaravan",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.TryFormAndSendCaravan",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.DebugTryFormCaravanInstantly",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.Reset",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.Cancel",
            "Persistent/CaravanFormingSession.cs: CaravanFormingSession.SetAutoSelectTravelSupplies",
        }));
    }
}
