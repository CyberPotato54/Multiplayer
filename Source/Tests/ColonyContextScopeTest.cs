using FluentAssertions;

namespace Tests;

/// <summary>
/// ColonyContext.Actor() and Current() (batch 1 review): Actor is a whitelist. InInterface is also false while the game reloads,
/// while the program is not Playing and during a long event, so "not in the interface" let the local viewer's colony into a
/// simulated value. The client file is compiled next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class ColonyContextScopeTest
{
    private const string Stubs = """
        public class Faction { public int loadID; public static Faction OfPlayer; }
        public class Map { public Faction owner; }
        public class Quest { public int colony; }
        public class QuestManager { public List<Quest> QuestsListForReading = new List<Quest>(); }
        public static class QuestOwners { public static int? ColonyOf(Quest q) { return q.colony == 0 ? (int?)null : q.colony; } }
        public class FactionManager { public Faction GetById(int id) { return Registry.All.First(f => f.loadID == id); } }
        public static class Find { public static FactionManager FactionManager = new FactionManager(); }
        public static class Registry { public static List<Faction> All = new List<Faction>(); }
        public static class PlayerFactions { public static IEnumerable<Faction> AllReal() { return Registry.All; } }
        public static class MapRouting { public static Faction OwnerOf(Map map) { return map == null ? null : map.owner; } }
        public class MultiplayerGameComp { public bool multifaction; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }
        public static class Multiplayer
        {
            public static object Client = new object(); public static bool Ticking; public static bool ExecutingCmds; public static bool InInterface;
            public static Map MapContext; public static MultiplayerGame game = new MultiplayerGame();
        }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs + "\n" + CommonText.Of("Multifaction/ColonyContextRule.cs"), ("Factions/ColonyContext.cs", ["ColonyContext"]));

    private static object NewFaction(AnomalyStubCode code, int id)
    {
        var faction = Activator.CreateInstance(code.Type("Faction"))!;
        code.Type("Faction").GetField("loadID")!.SetValue(faction, id);
        ((System.Collections.IList)code.Get<object>("Registry", "All")).Add(faction);
        return faction;
    }

    private static int? Id(object? faction) => faction == null ? null : (int)faction.GetType().GetField("loadID")!.GetValue(faction)!;

    // A viewer who is colony 5, with colony 6 owning the map the context holds.
    private static AnomalyStubCode Setup(bool ticking = false, bool command = false, bool inInterface = false, bool client = true,
        bool mapContext = false)
    {
        var code = Code();
        var viewer = NewFaction(code, 5);
        var other = NewFaction(code, 6);
        code.Type("Faction").GetField("OfPlayer")!.SetValue(null, viewer);
        code.Set("Multiplayer", "Client", client ? new object() : null);
        code.Set("Multiplayer", "Ticking", ticking);
        code.Set("Multiplayer", "ExecutingCmds", command);
        code.Set("Multiplayer", "InInterface", inInterface);
        if (mapContext)
        {
            var map = Activator.CreateInstance(code.Type("Map"))!;
            code.Type("Map").GetField("owner")!.SetValue(map, other);
            code.Set("Multiplayer", "MapContext", map);
        }

        return code;
    }

    private static int? Actor(AnomalyStubCode code) => Id(code.Call("ColonyContext", "Actor"));

    private static int? Current(AnomalyStubCode code) => Id(code.Call("ColonyContext", "Current"));

    [Test]
    public void InATick_TheActorIsTheMapsOwner() => Actor(Setup(ticking: true, mapContext: true)).Should().Be(6);

    [Test]
    public void InATickWithNoMap_TheActorIsTheContextFaction() => Actor(Setup(ticking: true)).Should().Be(5);

    [Test]
    public void InACommand_TheActorIsTheCommandsMapOwner() => Actor(Setup(command: true, mapContext: true)).Should().Be(6);

    [Test]
    public void WithNoClient_TheActorIsTheOnePlayerColony() => Actor(Setup(client: false)).Should().Be(5);

    [Test]
    public void InTheInterface_TheActorIsNobody_ButCurrentIsTheViewer()
    {
        var code = Setup(inInterface: true);

        Actor(code).Should().BeNull();
        Current(code).Should().Be(5);
    }

    [Test]
    public void WhileReloadingOrLoadingOrInALongEvent_NeitherTheActorNorCurrentIsTheViewer()
    {
        // InInterface is false in these states and no tick or command runs: the local viewer must not reach a value.
        var code = Setup();

        Actor(code).Should().BeNull();
        Current(code).Should().BeNull();
    }

    [Test]
    public void WhileReloading_AMapContextStillGivesItsOwnerToADisplayReader_ButNotToAWriter()
    {
        var code = Setup(mapContext: true);

        Actor(code).Should().BeNull();
        Current(code).Should().Be(6, "the routing owner of a map the context holds is synced state, not the viewer");
    }

    [Test]
    public void QuestsOfColony_InAMultifactionTick_ReturnsTheColonysQuestsInTheManagersOrder_AndNoUnownedOne()
    {
        var code = Setup(ticking: true, mapContext: true);
        code.Get<object>("Multiplayer", "game").GetType().GetField("gameComp")!.GetValue(code.Get<object>("Multiplayer", "game"))!
            .GetType().GetField("multifaction")!.SetValue(code.Get<object>("Multiplayer", "game").GetType().GetField("gameComp")!.GetValue(code.Get<object>("Multiplayer", "game")), true);
        var manager = Activator.CreateInstance(code.Type("QuestManager"))!;
        var list = (System.Collections.IList)manager.GetType().GetField("QuestsListForReading")!.GetValue(manager)!;
        var colonies = new[] { 5, 6, 0, 6, 5 };
        foreach (var colony in colonies)
        {
            var quest = Activator.CreateInstance(code.Type("Quest"))!;
            quest.GetType().GetField("colony")!.SetValue(quest, colony);
            list.Add(quest);
        }

        var seen = ((System.Collections.IList)code.Call("ColonyContext", "QuestsOfColony", manager)!).Cast<object>().ToList();

        seen.Should().HaveCount(2);
        seen[0].Should().BeSameAs(list[1]);
        seen[1].Should().BeSameAs(list[3]);
    }
}
