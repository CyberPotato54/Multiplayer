using System.Reflection;
using HarmonyLib;

namespace Tests;

/// <summary>
/// Multiplayer keeps one HaulDestinationManager per faction on a map and swaps it in with the faction context. A haul
/// destination building gets the faction push of its own faction at SpawnSetup and DeSpawn (ThingMethodPatches), and
/// FactionContext.Push pushes nothing for no faction or a non-player faction. A ruin's sarcophagus therefore registered
/// in the faction data current at its spawn (at a load, the map's currentFactionId) and was removed under the faction
/// current at its despawn (in a colony's map tick, that colony's faction): vanilla logged "Removing haul destination
/// that isn't registered" and the entry stayed in the first faction's list (R-MONO2, Sarcophagus12875). A building
/// claimed while spawned is not registered again and met the same miss under its new faction's push. The fixture
/// compiles the client's patch with stand-ins and patches the stand-in manager with Harmony, as the client does.
/// </summary>
[TestFixture]
public class FactionlessHaulDestinationTest
{
    private const string PatchSource = "Comp/Map/FactionlessHaulDestinations.cs";

    private Assembly asm = null!;
    private Harmony harmony = null!;

    [OneTimeSetUp]
    public void CompileAndPatch()
    {
        asm = ClientCompile.Compile("FactionlessHaulDestinationUnderTest", [PatchSource], GameStandIns);
        harmony = new Harmony("tests.factionless-haul-destination." + Guid.NewGuid().ToString("N"));
        harmony.PatchAll(asm);
    }

    [OneTimeTearDown]
    public void Unpatch() => harmony.UnpatchAll(harmony.Id);

    [SetUp]
    public void FreshMap() => Call("Reset");

    private const int A = 16;
    private const int B = 18;

    [Test]
    public void AFactionlessDestination_RegisteredUnderA_RemovedUnderB_LeavesNoEntryAndNoError()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus12875", null)!;
        Register(A, sarcophagus);

        Remove(B, sarcophagus);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Holds(A, sarcophagus), Is.False);
        Assert.That(Holds(B, sarcophagus), Is.False);
        Assert.That(Call("CurrentFaction"), Is.EqualTo(B), "the context is back");
        Assert.That(Call("Depth"), Is.EqualTo(0), "every push has its pop");
    }

    [Test]
    public void TheEntryLeavesUnderTheFactionThatHoldsIt()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus12875", null)!;
        Register(A, sarcophagus);

        Remove(B, sarcophagus);

        Assert.That(Call("Removals"), Is.EqualTo($"Sarcophagus12875@{A}"));
    }

    [Test]
    public void ANonPlayerFactionsDestination_IsRemovedFromTheListThatHoldsIt()
    {
        var shelf = Call("NewDestination", "Shelf1", "pirates")!;
        Register(A, shelf);

        Remove(B, shelf);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Holds(A, shelf), Is.False);
    }

    [Test]
    public void EveryFactionListThatHoldsIt_LosesTheEntry()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus1", null)!;
        Register(A, sarcophagus);
        Register(20, sarcophagus);

        Remove(B, sarcophagus);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Holds(A, sarcophagus), Is.False);
        Assert.That(Holds(20, sarcophagus), Is.False);
        Assert.That(Call("Removals"), Is.EqualTo($"Sarcophagus1@{A},Sarcophagus1@20"), "in faction id order");
    }

    [Test]
    public void AFactionlessDestinationInTheCurrentList_IsRemovedFromItAlone()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus1", null)!;
        Register(A, sarcophagus);
        Register(B, sarcophagus);

        Remove(B, sarcophagus);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Holds(B, sarcophagus), Is.False);
        Assert.That(Holds(A, sarcophagus), Is.True, "vanilla removes from the current list");
    }

    // Claiming a spawned building (Thing.SetFaction) does not register it again, so a ruin building claimed by colony B
    // stays in the list current at its spawn and is removed under B's push at its despawn.
    [Test]
    public void AClaimedDestination_RegisteredBeforeTheClaim_LeavesNoEntryAndNoError()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus1", null)!;
        Register(A, sarcophagus);
        Call("Claim", sarcophagus, B);

        Remove(B, sarcophagus);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Holds(A, sarcophagus), Is.False);
        Assert.That(Call("Removals"), Is.EqualTo($"Sarcophagus1@{A}"));
    }

    // A zone is no Thing: its faction data owns it, and Zone registers and removes it in that data. A miss there keeps
    // vanilla's error.
    [Test]
    public void AZoneDestination_KeepsVanillasError()
    {
        var zone = Call("NewZone", "Stockpile1")!;
        Call("RegisterZone", A, zone);

        Call("RemoveZone", B, zone);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Call("HoldsZone", A, zone), Is.True);
    }

    [Test]
    public void AFactionlessDestinationNoListHolds_KeepsVanillasError()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus1", null)!;

        Remove(B, sarcophagus);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Errors()[0], Does.StartWith("Removing haul destination that isn't registered"));
    }

    [Test]
    public void WithoutMultiplayer_VanillaRuns()
    {
        var sarcophagus = Call("NewDestination", "Sarcophagus1", null)!;
        Register(A, sarcophagus);
        Call("SetClient", false);

        Remove(B, sarcophagus);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Holds(A, sarcophagus), Is.True);
    }

    // ---- The haul source list (Q3 follow-up) ----

    [Test]
    public void AFactionlessSource_RegisteredUnderA_RemovedUnderB_LeavesNoEntryAndNoError()
    {
        var stand = Call("NewSource", "OutfitStand1")!;
        Call("RegisterSource", A, stand);

        Call("RemoveSource", B, stand);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Call("HoldsSource", A, stand), Is.False);
        Assert.That(Call("Removals"), Is.EqualTo($"OutfitStand1@{A}"));
        Assert.That(Call("CurrentFaction"), Is.EqualTo(B), "the context is back");
        Assert.That(Call("Depth"), Is.EqualTo(0), "every push has its pop");
    }

    [Test]
    public void ASourceInTheCurrentList_IsRemovedFromItAlone()
    {
        var stand = Call("NewSource", "OutfitStand1")!;
        Call("RegisterSource", A, stand);
        Call("RegisterSource", B, stand);

        Call("RemoveSource", B, stand);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Call("HoldsSource", B, stand), Is.False);
        Assert.That(Call("HoldsSource", A, stand), Is.True, "vanilla removes from the current list");
    }

    [Test]
    public void ASourceNoListHolds_KeepsVanillasError()
    {
        var stand = Call("NewSource", "OutfitStand1")!;

        Call("RemoveSource", B, stand);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Errors()[0], Does.StartWith("Removing haul source that isn't registered"));
    }

    [Test]
    public void AStorageBuilding_RegisteredUnderA_RemovedUnderB_LeavesNoEntryInEitherList()
    {
        var bookcase = Call("NewStorage", "Bookcase1")!;
        Call("RegisterStorage", A, bookcase);

        Call("RemoveStorage", B, bookcase);

        Assert.That(Errors(), Is.Empty);
        Assert.That(Call("HoldsStorage", A, bookcase), Is.False);
        Assert.That(Call("HoldsSource", A, bookcase), Is.False);
    }

    [Test]
    public void WithoutMultiplayer_TheSourceRemovalIsVanilla()
    {
        var stand = Call("NewSource", "OutfitStand1")!;
        Call("RegisterSource", A, stand);
        Call("SetClient", false);

        Call("RemoveSource", B, stand);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Call("HoldsSource", A, stand), Is.True);
    }

    // ---- Driving the stand-in map ----

    // Spawn: a destination without a pushed faction registers in the faction data current then.
    private void Register(int factionId, object destination) => Call("Register", factionId, destination);

    // Despawn: the removal runs in the current faction data, through the Harmony patch.
    private void Remove(int factionId, object destination) => Call("Remove", factionId, destination);

    private bool Holds(int factionId, object destination) => (bool)Call("Holds", factionId, destination)!;
    private List<string> Errors() => (List<string>)Call("Errors")!;

    private object? Call(string method, params object?[] args) =>
        asm.GetType("Probe.World")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    private const string GameStandIns =
        """
        using System.Collections.Generic;
        using System.Linq;

        namespace Verse
        {
            public class Map
            {
                public RimWorld.HaulDestinationManager haulDestinationManager;
                public global::Multiplayer.Client.MultiplayerMapComp mpComp;
            }

            public class Thing
            {
                public string label;
                public RimWorld.Faction Faction;
                public override string ToString() => label;
            }

            public static class Log { public static void Error(string text) => Probe.World.errors.Add(text); }

            public static class Find { public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager(); }
        }

        namespace RimWorld
        {
            public interface IHaulDestination { }
            public class FactionDef { public bool isPlayer; }
            public class Faction { public int loadID; public FactionDef def = new FactionDef(); }
            public class FactionManager { public List<Faction> all = new List<Faction>(); }
            public interface IHaulSource { }
            public class HaulBuilding : Verse.Thing, IHaulDestination { }
            public class SourceBuilding : Verse.Thing, IHaulSource { }
            public class StorageBuilding : Verse.Thing, IHaulDestination, IHaulSource { }
            public class Zone : IHaulDestination { public string label; public override string ToString() => label; }

            // Vanilla's add and remove (decompile HaulDestinationManager.cs) for a destination without a slot group.
            public sealed class HaulDestinationManager
            {
                public Verse.Map map;
                private readonly List<IHaulDestination> allHaulDestinationsInOrder = new List<IHaulDestination>();

                public HaulDestinationManager(Verse.Map map) { this.map = map; }

                public List<IHaulDestination> AllHaulDestinationsListForReading => allHaulDestinationsInOrder;

                public void AddHaulDestination(IHaulDestination haulDestination)
                {
                    if (allHaulDestinationsInOrder.Contains(haulDestination))
                    {
                        Verse.Log.Error("Double-added haul destination " + haulDestination);
                        return;
                    }
                    allHaulDestinationsInOrder.Add(haulDestination);
                }

                public void RemoveHaulDestination(IHaulDestination haulDestination)
                {
                    if (!allHaulDestinationsInOrder.Contains(haulDestination))
                    {
                        Verse.Log.Error("Removing haul destination that isn't registered " + haulDestination);
                        return;
                    }
                    allHaulDestinationsInOrder.Remove(haulDestination);
                    Probe.World.removals.Add(haulDestination + "@" + Probe.World.current?.loadID);
                }

                private readonly List<IHaulSource> allHaulSourcesInOrder = new List<IHaulSource>();
                public List<IHaulSource> AllHaulSourcesListForReading => allHaulSourcesInOrder;

                public void AddHaulSource(IHaulSource source)
                {
                    if (allHaulSourcesInOrder.Contains(source))
                    {
                        Verse.Log.Error("Double-added haul source " + source);
                        return;
                    }
                    allHaulSourcesInOrder.Add(source);
                }

                public void RemoveHaulSource(IHaulSource source)
                {
                    if (!allHaulSourcesInOrder.Remove(source))
                    {
                        Verse.Log.Error("Removing haul source that isn't registered " + source);
                        return;
                    }
                    Probe.World.removals.Add(source + "@" + Probe.World.current?.loadID);
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer { public static object Client = new object(); }

            public class FactionMapData { public RimWorld.HaulDestinationManager haulDestinationManager; }

            public class MultiplayerMapComp
            {
                public SortedDictionary<int, FactionMapData> factionData = new SortedDictionary<int, FactionMapData>();
            }

            public static class Extensions
            {
                public static MultiplayerMapComp MpComp(this Verse.Map map) => map.mpComp;

                public static RimWorld.Faction GetById(this RimWorld.FactionManager manager, int factionId) =>
                    manager.all.FirstOrDefault(f => f.loadID == factionId);
            }
        }

        namespace Multiplayer.Client.Factions
        {
            // FactionContext.Push and Pop with MultiplayerMapComp.SetFaction: no push for no faction, a non-player
            // faction or, without force, the faction already current; a push swaps the map's faction data in.
            public static class FactionExtensions
            {
                public static void PushFaction(this Verse.Map map, RimWorld.Faction f, bool force = false)
                {
                    if (f == null || !force && Probe.World.current == f || !f.def.isPlayer)
                    {
                        Probe.World.stack.Push(null);
                        return;
                    }
                    Probe.World.stack.Push(Probe.World.current);
                    Probe.World.Set(map, f);
                }

                public static RimWorld.Faction PopFaction(this Verse.Map map)
                {
                    var f = Probe.World.stack.Pop();
                    if (f != null) Probe.World.Set(map, f);
                    return f;
                }
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client.Factions;

            public static class World
            {
                public static List<string> errors = new List<string>();
                public static List<string> removals = new List<string>();
                public static Stack<RimWorld.Faction> stack = new Stack<RimWorld.Faction>();
                public static RimWorld.Faction current;
                public static Verse.Map map;

                public static void Reset()
                {
                    errors.Clear();
                    removals.Clear();
                    stack.Clear();
                    global::Multiplayer.Client.Multiplayer.Client = new object();

                    map = new Verse.Map { mpComp = new global::Multiplayer.Client.MultiplayerMapComp() };
                    Verse.Find.FactionManager.all.Clear();
                    foreach (var id in new[] { 16, 18, 20 })
                    {
                        var faction = new RimWorld.Faction { loadID = id, def = new RimWorld.FactionDef { isPlayer = true } };
                        Verse.Find.FactionManager.all.Add(faction);
                        map.mpComp.factionData[id] = new global::Multiplayer.Client.FactionMapData
                        {
                            haulDestinationManager = new RimWorld.HaulDestinationManager(map),
                        };
                    }
                    Set(map, Verse.Find.FactionManager.all[0]);
                }

                public static void Set(Verse.Map m, RimWorld.Faction f)
                {
                    current = f;
                    m.haulDestinationManager = m.mpComp.factionData[f.loadID].haulDestinationManager;
                }

                public static void SetClient(bool on) => global::Multiplayer.Client.Multiplayer.Client = on ? new object() : null;

                public static RimWorld.HaulBuilding NewDestination(string label, string factionName)
                {
                    RimWorld.Faction faction = factionName switch
                    {
                        null => null,
                        "colonyA" => Verse.Find.FactionManager.all[0],
                        _ => new RimWorld.Faction { loadID = 99, def = new RimWorld.FactionDef { isPlayer = false } },
                    };
                    return new RimWorld.HaulBuilding { label = label, Faction = faction };
                }

                private static RimWorld.Faction ById(int id) => Verse.Find.FactionManager.all.First(f => f.loadID == id);

                public static void Register(int factionId, RimWorld.HaulBuilding building)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.AddHaulDestination(building);
                }

                public static void Remove(int factionId, RimWorld.HaulBuilding building)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.RemoveHaulDestination(building);
                }

                public static RimWorld.SourceBuilding NewSource(string label) => new RimWorld.SourceBuilding { label = label };
                public static RimWorld.StorageBuilding NewStorage(string label) => new RimWorld.StorageBuilding { label = label };

                public static void RegisterSource(int factionId, RimWorld.IHaulSource source)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.AddHaulSource(source);
                }

                public static void RemoveSource(int factionId, RimWorld.IHaulSource source)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.RemoveHaulSource(source);
                }

                public static void RegisterStorage(int factionId, RimWorld.StorageBuilding building)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.AddHaulDestination(building);
                    map.haulDestinationManager.AddHaulSource(building);
                }

                // Thing.DeSpawn removes the destination first, then the source.
                public static void RemoveStorage(int factionId, RimWorld.StorageBuilding building)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.RemoveHaulDestination(building);
                    map.haulDestinationManager.RemoveHaulSource(building);
                }

                public static bool HoldsSource(int factionId, RimWorld.IHaulSource source) =>
                    map.mpComp.factionData[factionId].haulDestinationManager.AllHaulSourcesListForReading.Contains(source);

                public static bool HoldsStorage(int factionId, RimWorld.StorageBuilding b) =>
                    map.mpComp.factionData[factionId].haulDestinationManager.AllHaulDestinationsListForReading.Contains(b);

                public static void Claim(RimWorld.HaulBuilding building, int factionId) => building.Faction = ById(factionId);

                public static RimWorld.Zone NewZone(string label) => new RimWorld.Zone { label = label };

                public static void RegisterZone(int factionId, RimWorld.Zone zone)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.AddHaulDestination(zone);
                }

                public static void RemoveZone(int factionId, RimWorld.Zone zone)
                {
                    Set(map, ById(factionId));
                    map.haulDestinationManager.RemoveHaulDestination(zone);
                }

                public static bool HoldsZone(int factionId, RimWorld.Zone zone) =>
                    map.mpComp.factionData[factionId].haulDestinationManager.AllHaulDestinationsListForReading.Contains(zone);

                public static bool Holds(int factionId, RimWorld.HaulBuilding building) =>
                    map.mpComp.factionData[factionId].haulDestinationManager.AllHaulDestinationsListForReading.Contains(building);

                public static List<string> Errors() => errors;
                public static string Removals() => string.Join(",", removals);
                public static int CurrentFaction() => current.loadID;
                public static int Depth() => stack.Count;
            }
        }
        """;
}
