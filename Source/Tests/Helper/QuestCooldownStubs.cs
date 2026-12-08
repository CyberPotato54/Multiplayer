using System.Reflection;
using HarmonyLib;

namespace Tests;

/// <summary>
/// Stand-ins with the shape of the game's and the mod's types that QuestCooldownStamps and EpicQuestGate read (checked against the
/// decompile of game 1.6.4871), so the client files compile next to them and run in a test. The real colony stamp table and the
/// real cooldown rule are the Common source text.
/// </summary>
internal static class QuestCooldownStubs
{
    public const string Types = """
        public class ConcurrentDictionary<K, V> : Dictionary<K, V> { public V GetOrAdd(K key, Func<K, V> make) { V v; if (!TryGetValue(key, out v)) { v = make(key); this[key] = v; } return v; } }
        public class Faction { public int loadID; public bool real; public static Faction OfPlayer; }
        public class FactionManager { public Dictionary<int, Faction> byId = new Dictionary<int, Faction>(); public Faction GetById(int id) { Faction f; return byId.TryGetValue(id, out f) ? f : null; } }
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public interface IIncidentTarget { StoryState StoryState { get; } }
        public class World : IIncidentTarget { public StoryState story = new StoryState(); public StoryState StoryState { get { return story; } } }
        public class MapStub : IIncidentTarget { public StoryState story = new StoryState(); public StoryState StoryState { get { return story; } } }
        public static class ColonyContext { public static List<Quest> QuestsOfColony(QuestManager m) { return m.items; } }
        public class QuestScriptDef { public float rootSelectionWeight = 1f; public string defName; public float minRefireDays; public bool epic; public bool IsEpic { get { return epic; } } public bool randomlySelectable = true; public bool IsRootRandomSelected { get { return rootSelectionWeight > 0f && randomlySelectable; } } }
        public enum QuestState { NotYetAccepted, Ongoing, EndedSuccess }
        public class Quest { public int id; public QuestScriptDef root; public int owner = -1; public int appearanceTick; public QuestState State; }
        public class QuestManager { public List<Quest> items = new List<Quest>(); public List<Quest> QuestsListForReading { get { return items; } } }
        public static class Find { public static World World = new World(); public static FactionManager FactionManager = new FactionManager(); public static QuestManager QuestManager = new QuestManager(); public static TickManager TickManager = new TickManager(); }
        public class GameComp { public bool multifaction = true; }
        public class MultiplayerGame { public GameComp gameComp = new GameComp(); }
        public static class Multiplayer { public static object Client = new object(); public static MultiplayerGame game = new MultiplayerGame(); }
        public static class PlayerFactions { public static bool IsReal(Faction f) { return f != null && f.real; } public static IEnumerable<Faction> AllReal() { return Find.FactionManager.byId.Values.Where(f => f.real).OrderBy(f => f.loadID); } }
        public static class ColonyStamps { public static ColonyStampTable Table = new ColonyStampTable(); }
        public static class QuestOwners
        {
            public static int? OwnerOf(Quest q) { return q == null || q.owner < 0 ? (int?)null : q.owner; }
            public static int colonyCalls;
            public static int? ColonyOf(Quest q) { colonyCalls++; return OwnerOf(q); }
        }
        public static class FactionAddContext { public static bool InTickOrCommand = true; }
        public static class AsyncWorldTimeComp { public static bool tickingWorld = true; }
        public static class ClockStamps { public static int world; public static int WorldClock() { return world; } }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class IncidentParms { public bool forced; public object target; }
        public class IncidentWorker { public IncidentDef def; }
        public class IncidentWorker_GiveQuest : IncidentWorker { }
        public class IncidentWorker_GiveQuest_Map : IncidentWorker_GiveQuest { }
        public class IncidentWorker_MakeGameCondition : IncidentWorker { }
        public class IncidentDef { public string defName; public float minRefireDays; public IncidentWorker Worker; public List<IncidentDef> RefireCheckIncidents; public TagList targetTags = new TagList(); }
        public class TagList : List<object> { public bool throws; public new bool Contains(object o) { if (throws) throw new InvalidOperationException("modded"); return base.Contains(o); } }
        public static class IncidentTargetTagDefOf { public static object World = new object(); }
        public static class DefDatabase<T> { public static List<T> AllDefsListForReading = new List<T>(); }
        public static class StubDefs { public static void Add(IncidentDef def) { DefDatabase<IncidentDef>.AllDefsListForReading.Add(def); } }
        public class FiringIncident { public IncidentDef def; public IncidentParms parms; }
        public class StoryState { public object Target; public Dictionary<IncidentDef, int> lastFireTicks = new Dictionary<IncidentDef, int>(); }
        """;

    /// <summary>The real rule and table, as the stand-in compilation's own copy.</summary>
    public static string CommonTypes => CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/QuestCooldownRule.cs", "Multifaction/CallReplacement.cs");

    public static string All => Types + "\n" + CommonTypes;

    public static object New(AnomalyStubCode code, string type) => Activator.CreateInstance(code.Type(type))!;

    public static void SetField(object target, string name, object? value) =>
        target.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)!.SetValue(target, value);

    public static object Faction(AnomalyStubCode code, int id, bool real = true)
    {
        var faction = New(code, "Faction");
        SetField(faction, "loadID", id);
        SetField(faction, "real", real);
        var manager = code.Get<object>("Find", "FactionManager");
        ((System.Collections.IDictionary)manager.GetType().GetField("byId")!.GetValue(manager)!).Add(id, faction);
        return faction;
    }

    public static void InForce(AnomalyStubCode code, object? faction) => code.Set("Faction", "OfPlayer", faction);

    public static StubTable Table(AnomalyStubCode code) => new(code.Get<object>("ColonyStamps", "Table"));

    public static object Root(AnomalyStubCode code, string name, float days)
    {
        var root = New(code, "QuestScriptDef");
        SetField(root, "defName", name);
        SetField(root, "minRefireDays", days);
        return root;
    }

    public static object Quest(AnomalyStubCode code, object root, int owner, int id = 1)
    {
        var quest = New(code, "Quest");
        SetField(quest, "root", root);
        SetField(quest, "owner", owner);
        SetField(quest, "id", id);
        return quest;
    }
}
