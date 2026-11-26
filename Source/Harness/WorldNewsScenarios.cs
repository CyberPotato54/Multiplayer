using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rows of the world news lane (design-world-messages-r2 section 8.3) as two plans, server settings and rig
/// actions. They run on the seed two-colony-trade. WM1, WM2 and WM2b take A's caravan `$caravan`, which stands at B's
/// tile, home to A's tile `$aTile`; the arrival's message is raised in the world tick. After the arrival each role
/// checks that, counting from the seed's start tick, A's archive holds a message naming the caravan and the spectator
/// faction's archive holds none. WM5
/// (`world-news-wide`) fires a world condition and checks the History view on both roles after its end. A plan names
/// the ids of the seed by `$name` (ExchangeScenarios.MakeFilled); `$spectators` is bound during the run by
/// `bind-spectators`.
public static class WorldNewsScenarios
{
    public static readonly IReadOnlyList<string> Names =
        ["world-news", "world-news-away", "world-news-replay", "world-news-wide"];

    /// The facts each row reads from the seed, in the order the row needs them.
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Required =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["world-news"] = RowFacts,
            ["world-news-away"] = RowFacts,
            ["world-news-replay"] = RowFacts,
            ["world-news-wide"] = ["bFaction"],
        };

    private static IReadOnlyList<string> RowFacts => ["aFaction", "bFaction", "aMap", "bMap", "aTile", "caravan"];

    /// The caravan run of econ-seed-c took about 11,000 ticks (ledger line 1516); the way home is as long.
    private const int RunTicks = 24000;

    /// WM1's checkpoint, after the arrival and its checks on both roles.
    public const int CheckpointTick = 21000;

    // The checks wait this many timers after the arrival (WM1) or after A's return (WM2), so the arrival's message is
    // in the archive and the catch-up is over.
    private const int ArrivalWait = 120, ReturnWait = 600;

    // WM2 and WM2b: A quits 300 timers after it sends the caravan, well before the arrival, and returns 300 s after its
    // exit, so the arrival comes while A is away. B waits at `when event end` past the run's end until A has marked
    // its own, as the rig ends only when every role has marked end.
    private const int QuitAfter = 300, ReturnDelaySeconds = 300;

    /// The ticks a run of the row plays when --ticks is not given.
    public static int DefaultTicks(string scenario) => scenario == Wide ? WideTicks : RunTicks;

    /// Whether the row builds with god mode or the debug tools (`--debugmode`); WM5 sends a debug tree command, WM1,
    /// WM2 and WM2b use neither.
    public static bool NeedsDebugMode(string scenario) => scenario == Wide;

    private const string Wide = "world-news-wide";

    // WM5's budget. The aurora lasts WideDuration world ticks, or ends 200 ticks after every map is bright
    // (GameCondition_Aurora.GameConditionTick), so it ends well inside. The checks wait for the end, so an end that
    // came late would hold both roles past the end mark until it came; the run then overruns this length and stays
    // inside the rig's budget.
    private const int WideTicks = 18000;

    // WM5's trigger: the condition Aurora added to the world for WideDuration ticks (one hour, the shortest child of the
    // debug tree's "Add Game Condition..."), and the word of its end message, "The aurora is ending."
    // (Core GameConditionDefs/GameConditions_Misc.xml, GameConditionDef Aurora, endMessage).
    private const string WideCondition = "Aurora", WideWord = "aurora";

    private const int WideDuration = 2500;

    // B adds the condition this many timers after it leaves its map for the world view.
    private const int FireAfter = 300;

    /// A text when the seed cannot carry the caravan row, else null: WM1, WM2 and WM2b bound their checks at the seed's
    /// start tick (SeedInfo.StartTick), so a seed without it is refused. Null for every other scenario.
    public static string? Refusal(string scenario, SeedInfo seed) =>
        scenario is "world-news" or "world-news-away" or "world-news-replay" && seed.StartTick == null
            ? $"{scenario} needs the seed's start tick (tickManager/ticksGame of its world/000_save), " +
              $"which seed {seed.Name} lacks"
            : null;

    /// The first fact the row reads that the facts lack (every fact when there are none), else null; null for a
    /// scenario that is not a world news row.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        if (!Required.TryGetValue(scenario, out var names)) return null;
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown world news scenario '{o.Scenario}'", nameof(o));
        if (Scenarios.Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo != null)
            throw new ArgumentException("--solo belongs to pods-usable and caravan-delivery", nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        if (MissingFact(o.Scenario, o.Facts) is { } missing)
            throw new ArgumentException(
                $"{o.Scenario} reads the fact {missing}, which the facts of seed {o.Seed.Name} lack", nameof(o));

        // The marks of a plan count from the seed's start timer (StartShift).
        return StartShift.Apply(o, o.Scenario switch
        {
            "world-news" => WorldNews(o),
            "world-news-away" => Away(o, consoleJoinPoint: true),
            "world-news-replay" => Away(o, consoleJoinPoint: false),
            _ => WorldWide(o),
        });
    }

    // WM5 `world-news-wide` (design 6.8): news about the whole world reaches every player's History tab.
    //
    // The trigger is the condition Aurora added to the world for 2,500 ticks by B through the Map tab's "Add Game
    // Condition..." node (DebugActionsMapManagement.AddGameCondition, child "Aurora", grandchild "1 hour"), as one
    // synced debug tree command with no map: `world-condition Aurora 2500`. Its action makes the condition
    // (GameConditionMaker.MakeCondition, Duration 2500) and registers it on Find.CurrentMap's GameConditionManager, or
    // on Find.World's when there is no current map, inside B's command under B's faction (AsyncWorldTimeComp.ExecuteCmd
    // pushes the command's faction). It sends no letter. The world's manager ticks in the world tick under the
    // spectator faction (AsyncWorldTimeComp.PreContext; World.WorldTick, GameConditionManager.GameConditionManagerTick),
    // and GameCondition.End raises the end message "The aurora is ending." (Messages.Message, no look targets) there.
    //
    // Not the incident Aurora (A219 rig run: `world-incident Aurora` refused on every build). In multiplayer
    // GameConditionIncidentTargetPatch (Source/Client/Patches/Patches.cs) lets an incident whose worker is
    // IncidentWorker_MakeGameCondition or IncidentWorker_Aurora take only a Map_PlayerHome target, and those are the
    // workers of all three world incidents of 1.6.4871 (Core Storyteller/Incidents_World_Conditions.xml: Eclipse,
    // SolarFlare, Aurora; no other def has the World target tag but quests), so none can take Find.World. No vanilla
    // quest makes a world condition (QuestNode_GameCondition.targetWorld is set by no QuestScriptDef).
    //
    // WM5 has no letter-stack check. No vanilla world condition sends a letter at its end, and the debug action sends no
    // start letter. W5's "a world-wide letter is kept on every PC" rests on the unit tests (WorldNewsViewTest), not on
    // this row.
    //
    // The action reads the view: Find.CurrentMap on every PC that runs the command. A PC that views a map puts the
    // condition on that map, and the PCs diverge. So both roles leave their maps for the world view with no current map
    // (`world-view nomap`, the view the client itself restores for a player who views no map) and keep it, A as soon as
    // it plays (before B can send anything) and B before it fires; world-condition refuses with a current map. A
    // standalone server writes no join point on a join and ignores the world travel request (map streaming is off), so
    // nothing reloads A's view meanwhile. B fires after it plays, so it runs its own command live and never replays it
    // in a catch-up.
    //
    // "Aurora" is also a vanilla animal name (Names/Animal_Female.txt), and a seed may hold an earlier natural aurora,
    // so each role first checks that its History view holds no message with the word, `expect-news view message
    // text:aurora 0 0`: A right after it leaves its map, B right before it fires.
    //
    // Timers: B fires 300 timers after it leaves its map; the aurora then lasts at most 2,500 world ticks (see
    // WideTicks). Each role watches the world's Aurora condition from the start and checks its History view 120 timers
    // after the condition ended: `expect-news view message text:aurora 1`.
    //
    // Expected: on the fix both roles list the item in the History view, so both pass. On the control build (base
    // 636271f0, no WorldNewsView) the History tab reads the own archive only and the message is in the spectator's, so
    // both roles `fail check` on the check after the end.
    private static ScenarioPlan WorldWide(ScenarioOptions o)
    {
        var n = o.Ticks;
        var a = ExchangeScenarios.AStart(o);
        a.Add(When(Playing(), "wait-condition", WideCondition, "ended"));
        a.Add(When(Playing(), "world-view", "nomap"));
        a.Add(NoAuroraYet());
        a.AddRange(ChecksAfterTheEnd());
        AddEnd(a, n);

        var b = new List<PlanStep> { When(Playing(), "devmode", "1"), When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "wait-condition", WideCondition, "ended"));
        b.Add(When(Playing(), "world-view", "nomap"));
        b.Add(NoAuroraYet());
        b.Add(After(FireAfter, "world-condition", WideCondition,
            WideDuration.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        b.AddRange(ChecksAfterTheEnd());
        AddEnd(b, n);

        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a),
            ExchangeScenarios.MakeFilled("b", o, b), ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), []);
    }

    // The baseline before the fire: the History view holds no message with the word yet.
    private static PlanStep NoAuroraYet() =>
        When(Playing(), "expect-news", "view", "message", "text:" + WideWord, "0", "0");

    // The mark on the condition's end, then the History view check ArrivalWait timers after it.
    private static IEnumerable<PlanStep> ChecksAfterTheEnd()
    {
        yield return Event("ended", "mark", "ended");
        yield return After(ArrivalWait, "expect-news", "view", "message", "text:" + WideWord, "1");
    }

    // WM1: A sends its caravan home while both play. Each role marks the arrival it sees, checks the two archives 120
    // timers later, and both compare a save hash at 21,000.
    private static ScenarioPlan WorldNews(ScenarioOptions o)
    {
        var n = o.Ticks;
        var a = ExchangeScenarios.AStart(o);
        a.Add(When(Playing(), "bind-spectators"));
        a.Add(When(Playing(), "caravan-goto", "$caravan", "$aTile"));
        a.Add(When(Playing(), "wait-caravan", "$caravan", "$aTile", "home"));
        a.AddRange(ChecksAfterArrival("home", Since(o)));
        a.Add(TickStep(CheckpointTick, "xml"));
        AddEnd(a, n);

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        b.Add(When(Playing(), "bind-spectators"));
        b.Add(When(Playing(), "wait-caravan", "$caravan", "$aTile", "home"));
        b.AddRange(ChecksAfterArrival("home", Since(o)));
        b.Add(TickStep(CheckpointTick, "xml"));
        AddEnd(b, n);

        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a),
            ExchangeScenarios.MakeFilled("b", o, b), ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), [],
            CheckpointTicks: [CheckpointTick]);
    }

    // WM2 and WM2b: A sends its caravan home and quits with the quit save; B plays on at speed 3 and checks after the
    // arrival. A returns 300 s after its exit, after the arrival (about 11,000 ticks), and checks its own archive 600
    // timers after it plays. In WM2 a console join point 2 s after B's caravan event lets A load the world after the
    // arrival; in WM2b A's return loads the latest join point before the arrival and replays it. The rig starts B
    // only once A plays, and A quits 300 timers after its caravan order, so B is most likely not playing yet: under
    // WhenLast A's client then asks for the quit save (QuitSaveFlow.ShouldSave) and the server makes a quit-save join
    // point after the caravan order, unless it wrote one in the last 30 s (JoinPointRequestLimiter.HandleQuit). When
    // B already plays, the client does not ask, and the latest join point is the seed's own (the row has no autosave).
    private static ScenarioPlan Away(ScenarioOptions o, bool consoleJoinPoint)
    {
        var n = o.Ticks;
        var a = ExchangeScenarios.AStart(o);
        a.Add(When(Playing(), "caravan-goto", "$caravan", "$aTile"));
        a.Add(After(QuitAfter, "quit-save"));
        a.Add(When(MenuCondition(), "quit"));

        var b = new List<PlanStep> { When(Playing(), "join-faction", "$bFaction") };
        b.AddRange(SpeedStepPlaying(3, o.Seed));
        b.Add(When(Playing(), "bind-spectators"));
        b.Add(When(Playing(), "wait-caravan", "$caravan", "$aTile", "caravan"));
        b.AddRange(ChecksAfterArrival("caravan", Since(o)));
        AddEnd(b, n);

        var a2 = new List<PlanStep> { When(Playing(), "join-faction", "$aFaction") };
        a2.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        a2.Add(When(Playing(), "bind-spectators"));
        a2.AddRange(Checks(ReturnWait, Since(o)));
        AddEnd(a2, n);

        var actions = new List<RigAction>();
        if (consoleJoinPoint)
            actions.Add(new ConsoleAfterEvent("b", "caravan", 2, "joinpoint"));
        actions.Add(new RestartInstanceAfterQuit("a", ExchangeScenarios.MakeFilled("a", o, a2),
            DelaySeconds: ReturnDelaySeconds));

        // A row that tests the quit save sets saveOnQuit to WhenLast (docs/harness.md, the quit-window spike).
        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a),
            ExchangeScenarios.MakeFilled("b", o, b), ExchangeScenarios.Settings(o, 0f, AutosaveUnit.Days), actions,
            ClientSaveOnQuit: "WhenLast");
    }

    // The mark on the arrival's signal, then the two checks ArrivalWait timers after it. Without the mark the timer +=
    // would count from wait-caravan, which finishes at once.
    private static IEnumerable<PlanStep> ChecksAfterArrival(string signal, string since)
    {
        yield return Event(signal, "mark", "home");
        foreach (var step in Checks(ArrivalWait, since))
            yield return step;
    }

    // Since the seed's start, A's archive holds at least one message naming the caravan and the spectator faction's
    // archive holds none. The bound is the world's game tick the seed was saved at (SeedInfo.StartTick, the T of
    // archive-census): the client sets the world's clock to it on load, so the arrival, raised in the world tick,
    // carries a later tick on every role, A's return included, and the seed's own entries an earlier one. On
    // two-colony-trade that leaves out the spectator's message on the caravan (tick 88758, an econ-seed-c arrival)
    // and faction 16's "formed" message (tick 1), so each check counts only the run's own arrival. A bound taken when a
    // role starts to play would be wrong for A's return in WM2 and WM2b, which joins after the arrival.
    private static IEnumerable<PlanStep> Checks(int wait, string since)
    {
        yield return After(wait, "expect-archive", "$aFaction", "message", "caravan:$caravan", "1", since);
        yield return When(Playing(), "expect-archive", "$spectators", "message", "caravan:$caravan", "0", "0", since);
    }

    // The since argument of the checks; Build refuses a seed without the tick before any plan (Refusal).
    private static string Since(ScenarioOptions o) =>
        "since:" + o.Seed.StartTick!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static PlanStep After(int timers, string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.TimerAfter, timers), verb, args);
}
