using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rig row of the map generation owner fix (v0.1.3, release blocker): `mf-mapgen-dials`.
///
/// The defect. In a game with colonies each client generated a new map under the difficulty dials of its own local colony
/// (`Find.Storyteller` is the local colony's during a long event), so two colonies with different dials built the same map
/// differently on different clients: a desync. The fix generates a map under the world data of the colony that owns it (the colony
/// that settles it), on every client.
///
/// The proof is ore. `GenStep_RocksFromGrid` (in Base_Player) scatters the ore lumps of a map that is not the starting map and
/// multiplies their count by `Current.Game.storyteller.difficulty.nomadicMineableResourcesFactor`, with no random draw to make a
/// result depend on luck: a factor of 0 gives no lump at all, a factor of 2 on a hilly tile gives dozens. (Rig runs X3 to X6 tried
/// cave hives and read 0 on every build: the number of hives is a random draw per tile that the tile may never win.)
///
/// The row. Frame of the colony difficulty rows on the two-colony seed (async time, multifaction, both colonies on Peaceful and
/// Cassandra, factor 1, A plays the host colony, B joins its own, dev mode, `mark start`). A sets its colony's factor to 0 and B
/// sets its colony's to 2 (`difficulty-set` each: both are real changes). B forms a caravan from one of its colonists
/// (`form-instant`, a debug button, so the run needs the server's debug mode) and each colony sends a caravan to the nearest valid
/// empty tile with plain rock (`bind-settle-tile ... rock teleport`, `caravan-goto`, `caravan-teleport`, `wait-caravan`): B's own
/// and A's seed caravan. B settles first; A waits until its own client has B's map, then binds and settles. The map of B's
/// settlement is made under B's factor, the map of A's under A's, on both clients.
///
/// The claims, on both roles at the same timer: the `MineableSteel` count of A's map is 0 (a client that built it under B's factor
/// counts some); that of B's map is not `none` and, as a leg precondition, at least 1 (a hilly tile with ore: a miss ends the run
/// inconclusive, never a pass); `log-warnings faction-context` is 0. The rig compares the readings of the two roles taken at the
/// same timer and the digests it takes the whole run, so a client whose map differs fails there as well. Then a console join point
/// and B's rejoin, gated on the join point as dlc-qctx3 gates its own (rig runs X5 and X6: a rejoin sent before the join point
/// existed replayed the settles from the seed). Each plan ends with `expect-no-error`.
///
/// No verb of this row writes world state locally: a write that is not in the command log is not in a replay (Law 2).
///
/// Not covered: a site visit and an attack on a settlement (the other flows of the fix) and a gravship landing.
public static class MapGenDialsScenarios
{
    public const string Row = "mf-mapgen-dials";

    public static readonly IReadOnlyList<string> Names = [Row];

    public const string TradeSeed = "two-colony-trade";

    /// A's row steps start at this timer of play, after B has joined.
    public const int ActAt = ColonyDifficultyScenarios.ActAt;

    /// The timers of the frame: both colonies set their dials, both read them back, B forms its caravan (the held caravan rows' steps),
    /// then the caravans travel.
    public const int DialAt = ActAt + 300, FormOpenAt = ActAt + 100, CountAt = ActAt + 300, FormAt = ActAt + 900,
        CarIdAt = ActAt + 1500, DialReadAt = ActAt + 1500, WalkAt = ActAt + 1800;

    /// The timers A waits after it sees B's map before it settles, so that B has kept the id of the next map first, and the timers
    /// between the order of a travel and its teleport.
    public const int SettleGap = 600, TeleportGap = 120;

    /// The first claims come 4,000 timers after the two travels: the settle gap (600), the quiet wait (2,000) and the generation. The
    /// join point comes 300 timers after them, the reads after B's rejoin 3,000 timers after the join point, and the end 1,800 timers
    /// after that.
    public const int FirstReadAfterWalk = 4000, JoinPointAfter = 300, ReadAfterJoin = 3000, EndAfter = 1800, QuietTimers = 2000;

    /// The first claims come after the two travels (B's, then A's, which starts when B's map exists): each is a teleport, a settle and a
    /// map generation, given TravelTimers. The rig run X1 showed the nearest tiles 42,339 and 54,163 ticks away, so no walk fits a
    /// budget; the caravans are sent with the game's own debug teleport.
    public const int TravelTimers = 3000;

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Required =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [Row] = ["aFaction", "bFaction", "aMap", "bMap", "caravan"],
        };

    public static int FirstReadAt => WalkAt + 2 * TravelTimers + FirstReadAfterWalk;

    /// The guard's minutes are for 50 timers a second; this row also waits for a join point and B's reload.
    public static int ExtraMinutes(string scenario) => Names.Contains(scenario) ? 6 : 0;

    public static int DefaultTicks(string scenario) => FirstReadAt + JoinPointAfter + ReadAfterJoin + EndAfter;

    public static int MinTicks(string scenario) => DefaultTicks(scenario);

    /// B forms its caravan with the debug button.
    public static bool NeedsDebugMode(string scenario) => Names.Contains(scenario);

    public static string? SeedOf(string scenario) => Names.Contains(scenario) ? TradeSeed : null;

    /// A text when the seed cannot carry the row, else null; null for a scenario that is not this row.
    public static string? Refusal(string scenario, SeedInfo seed)
    {
        if (!Names.Contains(scenario))
            return null;
        if (!seed.Multifaction)
            return $"{scenario} needs a seed with multifaction";
        if (!seed.AsyncTime)
            return $"{scenario} needs a seed with async time";
        if (seed.Colonies is not { Count: >= 2 })
            return $"{scenario} needs a seed with two colonies";
        return seed.Name == TradeSeed ? null : $"{scenario} runs on the seed {TradeSeed}, not {seed.Name}";
    }

    /// The first fact the row reads that the facts lack, else null.
    public static string? MissingFact(string scenario, SeedFacts? facts)
    {
        if (!Required.TryGetValue(scenario, out var names))
            return null;
        foreach (var name in names)
            if (facts == null || !facts.Has(name))
                return name;
        return null;
    }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown map generation scenario '{o.Scenario}'", nameof(o));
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
        return StartShift.Apply(o, Dials(o));
    }

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);


    private static ScenarioPlan Dials(ScenarioOptions o)
    {
        var a = ColonyDifficultyScenarios.AFrame(o, holdsB: false);
        var b = ColonyDifficultyScenarios.BFrame(o);

        // The seed's colonies are on Peaceful (factor 1): A's 0 and B's 2 are both real changes. The world default's factor is kept
        // and must stay what it was (A's change moves only A's colony: the seed's own dials are the third dial set).
        foreach (var role in new[] { a, b })
        {
            role.Add(At(ActAt + 100, "expect-read", "next-map-id", "-", "*>m0"));
            role.Add(At(ActAt + 100, "expect-read", "dial", "spectator:nomadicMineableResourcesFactor", "*>wdNomad"));
            role.Add(At(ActAt + 100, "precondition", "dial", "$aFaction:nomadicMineableResourcesFactor", "!0", "a-factor-not-0-at-start"));
            role.Add(At(ActAt + 100, "precondition", "dial", "$bFaction:nomadicMineableResourcesFactor", "!2", "b-factor-not-2-at-start"));
        }

        // B's caravan, as the held caravan rows form theirs: a second colonist stays on the map.
        b.Add(At(ActAt, "precondition", "colonists", "$bMap", ">=2", "b-colonists"));
        b.Add(At(ActAt, "bind-thing", "bp", "Human", "$bMap", "oldest"));
        b.Add(At(FormOpenAt, "form-open", "$bMap"));
        b.Add(At(CountAt, "transfer-count", "$bp", "1"));
        a.Add(At(DialAt, "difficulty-set", "$aFaction", "Custom", "nomadicMineableResourcesFactor=0"));
        b.Add(At(DialAt, "difficulty-set", "$bFaction", "Custom", "nomadicMineableResourcesFactor=2"));
        b.Add(At(FormAt, "form-instant", "$bMap"));
        b.Add(At(CarIdAt, "expect-read", "caravan-of", "$bp", "*>bcar"));

        foreach (var role in new[] { a, b })
        {
            role.Add(At(DialReadAt, "expect-read", "dial", "$aFaction:nomadicMineableResourcesFactor", "0"));
            role.Add(At(DialReadAt, "expect-read", "dial", "$bFaction:nomadicMineableResourcesFactor", "2"));
        }

        // B sends its caravan to the nearest tile with plain rock and settles it. The caravan is ordered there (`caravan-goto`) and then
        // teleported with the game's own debug command (dev gizmos need god mode, on only around the click): the nearest tiles were
        // 42,339 and 54,163 ticks away in rig run X1. When its client has the new map it keeps the id of the next one and waits for A's.
        b.Add(At(WalkAt, "bind-settle-tile", "bRock", "$bcar", SettleTileFilter.Rock, SettleTileFilter.Teleport));
        b.Add(When(Playing(), "caravan-goto", "$bcar", "$bRock"));
        b.Add(When(Playing(), "wait-caravan", "$bcar", "$bRock", "onb"));
        b.Add(When(Playing(), "signal-after", Num(TeleportGap), "btp"));
        b.Add(Event("btp", "god-mode", "on"));
        b.Add(Event("btp", "caravan-teleport", "$bcar"));
        b.Add(Event("btp", "god-mode", "off"));
        b.Add(Event("onb", "sitter-try", "settle", "$bcar"));
        b.Add(Event("onb", "wait-read", "next-map-id", "-", ">$m0", "bsettled"));
        b.Add(Event("bsettled", "expect-read", "next-map-id", "-", "*>m1"));
        b.Add(Event("bsettled", "wait-read", "next-map-id", "-", ">$m1", "adone"));
        b.Add(Event("adone", "expect-read", "caravan-pos", "$bcar", "none"));

        // A cannot bind before B has settled: both caravans start on the same tile, so the nearest tile is the same for both and B's
        // settle would take it (the review's F1). A waits until its client has B's map, gives B's client time to keep the next id, then
        // binds (a tile with a map, and the tiles next to B's settlement, are not valid, so the pick is another tile), sends the seed's
        // caravan there (it stands on B's settlement) the same way and settles.
        a.Add(At(WalkAt, "wait-read", "next-map-id", "-", ">$m0", "bdone"));
        a.Add(Event("bdone", "expect-read", "next-map-id", "-", "*>m1"));
        a.Add(Event("bdone", "signal-after", Num(SettleGap), "aok"));
        a.Add(Event("aok", "bind-settle-tile", "aRock", "$caravan", SettleTileFilter.Rock, SettleTileFilter.Teleport));
        a.Add(Event("aok", "caravan-goto", "$caravan", "$aRock"));
        a.Add(Event("aok", "wait-caravan", "$caravan", "$aRock", "ona"));
        a.Add(Event("aok", "signal-after", Num(TeleportGap), "atp"));
        a.Add(Event("atp", "god-mode", "on"));
        a.Add(Event("atp", "caravan-teleport", "$caravan"));
        a.Add(Event("atp", "god-mode", "off"));
        a.Add(Event("ona", "sitter-try", "settle", "$caravan"));
        a.Add(Event("ona", "wait-read", "next-map-id", "-", ">$m1", "adone"));
        a.Add(Event("adone", "expect-read", "caravan-pos", "$caravan", "none"));

        // The claims, at the same timer on both roles. B's map is the one made first: its id is the next id that was kept before
        // anyone settled (m0), A's is the next one (m1). The maps stand 2,000 timers with no desync before the first claim (the rig
        // compares the digests the whole run), and the world default's factor is as it was.
        var readAt = FirstReadAt;
        foreach (var role in new[] { a, b })
        {
            role.Add(Event("adone", "signal-after", Num(QuietTimers), "quiet"));
            role.Add(Event("quiet", "expect-read", "next-map-id", "-", ">$m1"));
            role.Add(At(readAt, "precondition", "thing-count", "$m0:MineableSteel", ">=1", "b-map-has-steel", DlcChecks.LegScope));
            role.Add(At(readAt, "expect-read", "thing-count", "$m0:MineableSteel", "!none"));
            role.Add(At(readAt, "expect-read", "thing-count", "$m1:MineableSteel", "0"));
            role.Add(At(readAt, "expect-read", "log-warnings", LogWarnings.FactionContext, "0"));
            role.Add(At(readAt, "expect-read", "dial", "spectator:nomadicMineableResourcesFactor", "$wdNomad"));
        }

        // The join point is every client's save and reload. B reloads only once the rig saw the join point complete (rig runs X5 and
        // X6: a rejoin 100 timers after the console join point was served the old seed save and replayed the settles); the step sits
        // on the rig's signal, as dlc-qctx3's does. The two maps are the first two made after the seed's own, so their ids are known
        // without a bind. A restarted B counts log lines from 0.
        var joinAt = readAt + JoinPointAfter;
        var afterAt = joinAt + ReadAfterJoin;
        var first = o.Seed.MapIds.Max() + 1;
        b.Add(Event(JoinOrderCheck.DoneSignal, "rejoin"));
        b.AddRange(SpeedStepPlaying(o.Speed, o.Seed));
        foreach (var role in new[] { a, b })
        {
            role.Add(At(afterAt, "expect-read", "thing-count", Num(first) + ":MineableSteel", "!none"));
            role.Add(At(afterAt, "expect-read", "thing-count", Num(first + 1) + ":MineableSteel", "0"));
            role.Add(At(afterAt, "expect-read", "log-warnings", LogWarnings.FactionContext, "0"));
        }

        ColonyDifficultyScenarios.End(a, o.Ticks);
        // B's restart at the rejoin repeats known startup lines, which the counting form takes as new errors.
        ColonyDifficultyScenarios.End(b, o.Ticks, unknownOnly: true);
        return ColonyDifficultyScenarios.Finish(o, a, b, [new ConsoleAt(joinAt, "joinpoint")]) with { JoinPointBeforeRejoin = true };
    }
}
