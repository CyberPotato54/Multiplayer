using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// The rig rows of the colony sitter (v0.1.3, item B): R-SIT1 `sitter-take`, R-SIT2 `sitter-back`, R-SIT3 `sitter-refuse`, R-SIT4
/// `sitter-grant`, R-SIT5 `sitter-join` and R-SIT6 `sitter-guards`. They are new and unproven until rig round 5.
///
/// Frame: the solo frame of the held caravan rows on a seed with async time, multifaction and two colonies, with the server's
/// `factions = "Owned"` and `holdMaps = true` (the sitter needs both). The admin puts A and B into their colonies. A grants B
/// (`/sitter HarnessB 2`), then leaves with a quit save; B stays and, once A's colony is held, takes it (`/sitter take`). The
/// steps of a row start at ActAt, after both have joined. Each plan ends with `expect-no-error`; the digests and the rig's
/// verdict apply to every row with no extra step.
public static class SitterScenarios
{
    public const string TakeRow = "sitter-take", BackRow = "sitter-back", RefuseRow = "sitter-refuse", GrantRow = "sitter-grant",
        JoinRow = "sitter-join", GuardsRow = "sitter-guards";

    public static readonly IReadOnlyList<string> Names = [TakeRow, BackRow, RefuseRow, GrantRow, JoinRow, GuardsRow];

    /// A's row steps start at this timer of play, after B has joined (the value of RowsAScenarios.ActAt).
    public const int ActAt = RowsAScenarios.ActAt;

    /// The timers of the frame. The refusals of a colony's owner check come first (R-SIT3, both players present); A grants at
    /// GrantAt and leaves at QuitAt; B takes TakeAfterQuit timers after the quit step, when A's exit and the server's pause have
    /// surely happened (the precondition `owner-away` proves it: a take while a member is in the game is refused). The hold is
    /// the server's pause, which begins when A's presence is lost, a few seconds after the exit of its process.
    public const int BindAt = ActAt + 100, ForgeBanishAt = ActAt + 300, ForgeRead1At = ActAt + 700, ForgeAbandonAt = ActAt + 800,
        ForgeRead2At = ActAt + 1200, GrantAt = ActAt + 1300, QuitAt = ActAt + 1500, TakeAfterQuit = 2400, TakeAt = QuitAt + TakeAfterQuit;

    /// The timers after the take at which the rows read and act while B sits.
    public const int SatReadAfter = 600, TryGap = 400, ReadGap = 300, MessageReadAfter = 200;

    /// The seconds A stays away, from the exit of its process. A returns after B has finished the part of the row that needs the
    /// colony away (R-SIT1, R-SIT3, R-SIT4, R-SIT5: B ends the sit itself or the row needs it open), and during the sit in R-SIT2.
    public static int ReturnDelaySeconds(string scenario) => scenario switch
    {
        TakeRow => 260, BackRow => 200, RefuseRow => 300, GrantRow => 200, JoinRow => 420, _ => 0,
    };

    // The timers the A plan needs after its return, at the pace of the rig (the paces of 30 to 53 timers a second).
    private const int FastTimersPerSecond = 53;

    // A's process restart and load take up to 90 s on top of the delay (the viewer rows measured 60 to 90 s for a rejoin).
    private const int ReturnLoadSeconds = 90;

    // R-SIT3's A walks the caravan off B's settlement tile to the valid empty tile that the game's own estimate (terrain, night rest)
    // gives the shortest walk before it settles, so its second plan has SettleWalkTimers more than the others. The seed run's walk from
    // A to B took about 2,700 timers (caravan-goto at 12,133, arrived at 14,837; `arrived=14837` is the timer of the arrival, not the
    // length of the trip). `bind-settle-tile` writes the precondition `settle-walk` when its estimate is longer than this.
    public const int SettleWalkTimers = SitterRows.SettleWalkTimers;

    private static int A2Length(string scenario) => scenario switch { RefuseRow => 5200 + SettleWalkTimers, _ => 3200 };

    public static int DefaultTicks(string scenario) => scenario == GuardsRow
        ? ActAt + 2400
        : QuitAt + FastTimersPerSecond * (ReturnDelaySeconds(scenario) + ReturnLoadSeconds) + A2Length(scenario);

    public static int MinTicks(string scenario) => DefaultTicks(scenario);

    public static int ExtraMinutes(string scenario) =>
        !Names.Contains(scenario) || scenario == GuardsRow ? 0 : ReturnDelaySeconds(scenario) / 60 + 2;

    public static bool NeedsDebugMode(string scenario) => false;

    /// A text when the launch modes cannot carry the row, else null. R-SIT3's `sitter-try enter` builds the settlement's float menu
    /// options (the Enter order is the synced action of an option), and a batch instance has no GUI text: `Verse.Text` throws "You can
    /// only call GUI functions from inside OnGUI" for the whole process (rig round 6: B step 33 `error plan`). B sends the verb, so B is
    /// windowed; `--mixed` windows only A and does not help, `--windowed` is the command.
    public static string? ModeRefusal(string scenario, LaunchMode a, LaunchMode b) =>
        scenario == RefuseRow && b != LaunchMode.Windowed
            ? $"{scenario} sends the caravan's Enter order with `sitter-try enter`, which builds float menu options, and a batch instance " +
              "has no GUI text (Verse.Text throws: you can only call GUI functions from inside OnGUI): run it with --windowed " +
              "(--mixed makes only A windowed, and B sends the order)"
            : null;

    public static string? Refusal(string scenario, SeedInfo seed) =>
        !Names.Contains(scenario) ? null
        : !seed.Multifaction || !seed.AsyncTime || seed.Colonies is not { Count: >= 2 }
            ? $"{scenario} needs a seed with async time, multifaction and two colonies"
            : null;

    /// The first fact the row reads that the facts lack, else null. R-SIT3 sends A's caravan to B's map and settles it.
    public static string? MissingFact(string scenario, SeedFacts? facts) =>
        scenario == RefuseRow && (facts == null || !facts.Has("caravan")) ? "caravan" : null;

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        if (!Names.Contains(o.Scenario))
            throw new ArgumentException($"unknown row '{o.Scenario}'", nameof(o));
        if (Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (o.Solo != null)
            throw new ArgumentException($"--solo does not apply to {o.Scenario}", nameof(o));
        if (o.Checkpoints > 0)
            throw new ArgumentException($"--checkpoints does not apply to {o.Scenario}", nameof(o));
        if (o.DevMode != null)
            throw new ArgumentException($"--devmode does not apply to {o.Scenario}", nameof(o));
        return StartShift.Apply(o, o.Scenario switch
        {
            GuardsRow => Guards(o),
            TakeRow => Take(o),
            BackRow => Back(o),
            RefuseRow => Refuse(o),
            GrantRow => Grant(o),
            _ => Join(o),
        });
    }

    // ---- helpers ----

    private static PlanStep At(int timer, string verb, params string[] args) => Timer(timer, verb, args);

    private static IEnumerable<PlanStep> ViewSteps(int map) =>
        [When(Playing(), "world-view", "off"), When(Playing(), "view-map", Num(map))];

    private static void End(List<PlanStep> steps, int n, bool unknownOnly = false)
    {
        steps.Add(unknownOnly
            ? Timer(n - 120, "expect-no-error", DlcChecks.UnknownOnly)
            : Timer(n - 120, "expect-no-error"));
        AddEnd(steps, n);
    }

    private static List<PlanStep> Frame(Roles r, string role, int speed)
    {
        var steps = StartSteps(r, role, speed);
        steps.AddRange(ViewSteps(r.MapOf(role)));
        steps.Add(When(Playing(), "mark", "start"));
        return steps;
    }

    private static string Maps(Roles r) => $"{Num(Math.Min(r.AMap, r.BMap))},{Num(Math.Max(r.AMap, r.BMap))}";

    private static void Read(List<PlanStep> steps, int at, string key, string subject, string expected) =>
        steps.Add(At(at, "expect-read", key, subject, expected));

    private static void ReadAfter(List<PlanStep> steps, int timers, string key, string subject, string expected) =>
        steps.Add(timers == 0
            ? When(Playing(), "expect-read", key, subject, expected)
            : After(timers, "expect-read", key, subject, expected));

    // A leaves: the grant, the quit save, the exit. `anyway` (the windowed rows with the seed's caravan out): the quit save stops at the
    // leave list (the caravan warning), which a windowed instance leaves to a person; the step presses its Leave anyway (rig round 8).
    private static void Leave(List<PlanStep> a, int grantAt = GrantAt, bool anyway = false)
    {
        a.Add(At(grantAt, "chat", "/sitter", "HarnessB", "2"));
        a.Add(anyway ? At(QuitAt, "quit-save", LeaveCheckLine.AnywayArgument) : At(QuitAt, "quit-save"));
        a.Add(When(MenuCondition(), "quit"));
    }

    // A's return: its colony, the speed that starts its map, a mark.
    private static List<PlanStep> Return(Roles r, int speed)
    {
        var a2 = new List<PlanStep> { When(Playing(), "join-faction", Num(r.AFaction)) };
        a2.AddRange(ReturnSpeedSteps(r.AMap, speed));
        a2.Add(When(Playing(), "mark", "start"));
        return a2;
    }

    // B's take: A is away (a precondition: the run says so, never fails on a take the rig made too early), then the command.
    private static void Take(List<PlanStep> b, Roles r)
    {
        b.Add(At(TakeAt, "precondition", "held-maps", "-", Num(r.AMap), "owner-away"));
        b.Add(At(TakeAt, "chat", "/sitter", "take"));
    }

    // B sits A's colony: the faction it holds and the saved table say so.
    private static void SatReads(List<PlanStep> b, Roles r, int at)
    {
        Read(b, at, "own-faction", "-", Num(r.AFaction));
        Read(b, at, "sitting", "-", Num(r.AFaction));
        Read(b, at, "sitters", "-", "!none");
    }

    private static ScenarioPlan Finish(ScenarioOptions o, Roles r, List<PlanStep> a, List<PlanStep>? a2, List<PlanStep> b)
    {
        var n = o.Ticks;
        End(b, n, unknownOnly: o.Scenario == JoinRow);
        var actions = new List<RigAction>
        {
            FactionAdd(o),
            new ConsoleAt(0, "faction add HarnessB " + Num(r.BFaction)),
        };
        if (a2 != null)
        {
            End(a2, n, unknownOnly: true);
            actions.Add(new RestartInstanceAfterQuit("a", ExchangeScenarios.MakeFilled("a", o, a2),
                DelaySeconds: ReturnDelaySeconds(o.Scenario)));
        }
        else
            End(a, n);

        return new ScenarioPlan(o.Scenario, n, ExchangeScenarios.MakeFilled("a", o, a), ExchangeScenarios.MakeFilled("b", o, b),
            SoloSettings(o, new SoloOptions(Factions: "Owned"), "day", o.DebugMode), actions, null, null, "WhenLast")
        {
            JoinPointBeforeRejoin = o.Scenario == JoinRow,
        };
    }

    // The reads every row opens with: the guards are all in place and no sit exists.
    private static void Opening(List<PlanStep> steps, int at = ActAt)
    {
        Read(steps, at, "sitter-guards", "-", "ok");
        Read(steps, at, "sitters", "-", "none");
    }

    // ---- R-SIT6 `sitter-guards`: every guard is in place, the startup wrote no sitter error ----

    // Both play, nobody sits. `sitter-guards` reads `ok` only when SitterGuard.MissingGuards is empty; every missing guard is also
    // logged as one error line ("Sitter guard ... is not applied: ..."). That line is a known error of this row only
    // (RowKnownErrors), so the row's own failed check is the verdict (`fail check`) and not `inconclusive error-unknown`; the end
    // check, which counts every error, fails on the line too. Every other row treats the line as unknown.
    private static ScenarioPlan Guards(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = Frame(r, "a", o.Speed);
        var b = Frame(r, "b", o.Speed);
        foreach (var role in new[] { a, b })
        {
            Opening(role);
            Read(role, ActAt, "sitting", "-", "none");
        }

        Read(a, ActAt, "own-faction", "-", Num(r.AFaction));
        Read(b, ActAt, "own-faction", "-", Num(r.BFaction));
        return Finish(o, r, a, null, b);
    }

    // ---- R-SIT1 `sitter-take` ----

    // A grants B and leaves. B takes: its faction is A's, the saved table says so, the hold on A's map stays until B presses the
    // speed on it, then A's map ticks (its clock rises) and B's own colony, which nobody is in, is held. B gives the sit up with
    // /sitter back: B is in its own colony again, A's colony is held again and so is B's own until B presses its speed. A returns after that.
    private static ScenarioPlan Take(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = Frame(r, "a", o.Speed);
        Opening(a);
        Leave(a);
        var a2 = Return(r, o.Speed);
        a2.Add(After(600, "expect-read", "own-faction", "-", Num(r.AFaction)));
        a2.Add(When(Playing(), "expect-read", "sitters", "-", "none"));
        a2.Add(When(Playing(), "expect-read", "sitting", "-", "none"));
        a2.Add(At(o.Ticks - 400, "expect-read", "held-maps", "-", "none"));

        var b = Frame(r, "b", o.Speed);
        Opening(b);
        Take(b, r);
        var t = TakeAt + SatReadAfter;
        SatReads(b, r, t);
        Read(b, t, "held-maps", "-", Maps(r));
        Read(b, t, "map-ticks", Num(r.AMap), "*>m0");
        // B presses the speed on A's map: the hold lifts for it, A's map ticks; B's own colony stays held (nobody is in it).
        b.AddRange(ReturnSpeedSteps(r.AMap, o.Speed));
        b.Add(After(300, "expect-read", "held-maps", "-", Num(r.BMap)));
        b.Add(After(600, "expect-read", "map-ticks", Num(r.AMap), "!$m0"));
        b.Add(At(TakeAt + 2400, "chat", "/sitter", "back"));
        b.Add(After(600, "expect-read", "own-faction", "-", Num(r.BFaction)));
        ReadAfter(b, 0, "sitting", "-", "none");
        ReadAfter(b, 0, "sitters", "-", "none");
        // Both maps are held right after the give-up: A's colony (nobody of it is in) and B's own, which was held while B sat
        // and starts again only when a player of it plays (the server's "Welcome back ... It is paused" line). Round 6 read this
        // as A's map alone and failed; the product rule is the one above.
        ReadAfter(b, 0, "held-maps", "-", Maps(r));
        b.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        b.Add(After(300, "expect-read", "held-maps", "-", Num(r.AMap)));
        b.Add(At(o.Ticks - 400, "expect-read", "held-maps", "-", "none"));
        b.Add(At(o.Ticks - 400, "expect-read", "own-faction", "-", Num(r.BFaction)));
        return Finish(o, r, a, a2, b);
    }

    // ---- R-SIT2 `sitter-back` ----

    // B takes and plays A's map. A returns while B sits: the server ends the sit, B is moved to its own colony, the table is empty
    // on both, A's own colony is A's again, and A is told by mail. The mail line is a leg precondition (the live line reaches a
    // member who is online at that second; otherwise the mail waits in the mailbox, which the server tests cover).
    private static ScenarioPlan Back(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = Frame(r, "a", o.Speed);
        Opening(a);
        Leave(a);
        var a2 = Return(r, o.Speed);
        a2.Add(After(600, "expect-read", "own-faction", "-", Num(r.AFaction)));
        a2.Add(When(Playing(), "expect-read", "sitters", "-", "none"));
        a2.Add(When(Playing(), "expect-read", "sitting", "-", "none"));
        a2.Add(At(o.Ticks - 400, "precondition", "chat-lines", "(a_member_was_back)", ">=1", "mail-live", "leg"));

        var b = Frame(r, "b", o.Speed);
        Opening(b);
        Take(b, r);
        SatReads(b, r, TakeAt + SatReadAfter);
        b.AddRange(ReturnSpeedSteps(r.AMap, o.Speed));
        // The poll of the server ends the sit within seconds of A's return: the moment B reads it back is the event `readmatch`
        // (its timer is in B's events next to A's `playing`). The reads at the end decide.
        b.Add(At(TakeAt + 1500, "wait-read", "own-faction", "-", Num(r.BFaction), "back"));
        // B's own colony runs again once the sit is over: its own map's speed, long after the slowest return of A.
        b.Add(At(o.Ticks - 1500, "speed", Num(o.Speed), Num(r.BMap)));
        b.Add(At(o.Ticks - 1500, "resume-paused", Num(r.BMap), Num(o.Speed)));
        b.Add(At(o.Ticks - 400, "cancel-read", "back"));
        b.Add(At(o.Ticks - 400, "expect-read", "own-faction", "-", Num(r.BFaction)));
        b.Add(At(o.Ticks - 400, "expect-read", "sitting", "-", "none"));
        b.Add(At(o.Ticks - 400, "expect-read", "sitters", "-", "none"));
        b.Add(At(o.Ticks - 400, "expect-read", "held-maps", "-", "none"));
        return Finish(o, r, a, a2, b);
    }

    // ---- R-SIT3 `sitter-refuse` ----

    // Phase 1, both present: B, no sitter and no owner, forges a banish and an abandon on A's colony (the owner check refuses them: the
    // pawn is alive, the map stands, one `owner` line each on both PCs). Phase 2, B sits A's colony: banish, abandon, the caravan's
    // Enter order at B's own map and the settle are refused by the sitter guard: one log line each on each PC, one message on the
    // actor, nothing half done (the pawn lives, the map and the caravan stand). Phase 3, A returns: its own settle, banish and
    // abandon work in a multifaction game (and write no refusal line). The pawn of every banish is A's oldest human on A's map.
    private static ScenarioPlan Refuse(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var aMap = Num(r.AMap);

        var a = Frame(r, "a", o.Speed);
        Opening(a);
        a.Add(At(BindAt, "bind-thing", "ap", "Human", aMap, "oldest"));
        Read(a, ForgeRead1At, "pawn-alive", "$ap", "1");
        Read(a, ForgeRead1At, "sitter-refusals", "owner", "1");
        Read(a, ForgeRead1At, "sitter-refusals", "any", "0");
        Read(a, ForgeRead2At, "colonists", aMap, ">=1");
        Read(a, ForgeRead2At, "sitter-refusals", "owner", "2");

        Leave(a, anyway: true);
        var a2 = Return(r, o.Speed);
        a2.Add(When(Playing(), "bind-thing", "ap", "Human", aMap, "oldest"));
        a2.Add(After(300, "expect-read", "own-faction", "-", Num(r.AFaction)));
        a2.Add(When(Playing(), "expect-read", "sitters", "-", "none"));
        // A's rejoin replays B's four phase 2 refusals into A's counter (rig round 10), so `any` is no longer 0 here: keep what it reads after the
        // return and expect it unchanged. The guard's refusal and the owner's own commands count under no `any` line.
        a2.Add(When(Playing(), "expect-read", "sitter-refusals", "any", "*>r0"));
        // The owner's own commands. The seed's caravan stands on B's settlement tile, where the game's Settle button is disabled (the
        // synced command refuses that tile, and vanilla's body would send every player to the main menu), so the caravan first
        // walks to the nearest valid empty tile (2 to 3 tiles away, measured from the caravan) and settles there: a new map, the
        // caravan gone. Then a colonist is banished, then the home map is abandoned: the colony keeps the new settlement, so the
        // game does not end. Each step waits for the result of the one before it (a wait-read signal), as the walk's length is
        // not fixed.
        // First the product's guard on the rig: the same settle, forced from the tile of B's settlement (the verb would not send it, it is a bad
        // plan), is refused on this client and the other: the caravan stays where it is, no map is made, one guard line is counted.
        a2.Add(When(Playing(), "expect-read", "caravan-pos", "$caravan", "*>c0"));
        a2.Add(When(Playing(), "expect-read", "next-map-id", "-", "*>m1"));
        a2.Add(When(Playing(), "sitter-try", "settle", "$caravan", SitterRows.ForceArgument));
        a2.Add(After(900, "expect-read", "caravan-pos", "$caravan", "$c0"));
        a2.Add(When(Playing(), "expect-read", "next-map-id", "-", "$m1"));
        a2.Add(When(Playing(), "expect-read", "sitter-refusals", "guard", "1"));
        a2.Add(When(Playing(), "expect-read", "sitter-refusals", "any", "$r0"));
        a2.Add(When(Playing(), "bind-settle-tile", "settleTile", "$caravan"));
        a2.Add(When(Playing(), "caravan-goto", "$caravan", "$settleTile"));
        a2.Add(When(Playing(), "wait-caravan", "$caravan", "$settleTile", "onsettletile"));
        a2.Add(Event("onsettletile", "sitter-try", "settle", "$caravan"));
        a2.Add(Event("onsettletile", "wait-read", "caravan-pos", "$caravan", "none", "settled"));
        a2.Add(Event("settled", "expect-read", "caravan-pos", "$caravan", "none"));
        a2.Add(Event("settled", "expect-read", "next-map-id", "-", ">$m1"));
        a2.Add(Event("settled", "sitter-try", "banish", "$ap"));
        a2.Add(Event("settled", "wait-read", "pawn-alive", "$ap", "0", "banished"));
        a2.Add(Event("banished", "expect-read", "pawn-alive", "$ap", "0"));
        a2.Add(Event("banished", "expect-read", "sitter-refusals", "any", "$r0"));
        a2.Add(Event("banished", "expect-read", "sitter-refusals", "owner", "0"));
        a2.Add(Event("banished", "sitter-try", "abandon", aMap));
        a2.Add(Event("banished", "wait-read", "colonists", aMap, "none", "abandoned"));
        a2.Add(Event("abandoned", "expect-read", "colonists", aMap, "none"));
        a2.Add(Event("abandoned", "expect-read", "sitter-refusals", "any", "$r0"));

        var b = Frame(r, "b", o.Speed);
        Opening(b);
        b.Add(At(BindAt, "bind-thing", "ap", "Human", aMap, "oldest"));
        b.Add(At(ForgeBanishAt, "sitter-try", "banish", "$ap"));
        Read(b, ForgeRead1At, "pawn-alive", "$ap", "1");
        Read(b, ForgeRead1At, "sitter-refusals", "owner", "1");
        Read(b, ForgeRead1At, "sitter-refusals", "any", "0");
        b.Add(At(ForgeAbandonAt, "sitter-try", "abandon", aMap));
        // `colonists` counts the viewer's own free colonists (Faction.OfPlayer of this PC): B, in its own colony, reads 0 on A's map, so
        // here the read only says the map still stands (a gone map reads none). Phase 2 reads the count while B sits A's colony.
        Read(b, ForgeRead2At, "colonists", aMap, "!none");
        Read(b, ForgeRead2At, "sitter-refusals", "owner", "2");
        Take(b, r);
        var t = TakeAt + SatReadAfter;
        // The row needs the sit but does not test the take (R-SIT1 does): a take that did not happen ends the run inconclusive.
        b.Add(At(t, "precondition", "sitting", "-", Num(r.AFaction), "sat-in"));
        b.Add(At(t, "precondition", "caravan-pos", "$caravan", "!none", "caravan-real"));
        Read(b, t, "sitter-messages", "-", "0");
        Read(b, t, "caravan-pos", "$caravan", "*>c0");
        b.Add(At(t + TryGap, "sitter-try", "banish", "$ap"));
        // the actor sees the message once (the game drops a same-frame duplicate; the one line above counts the judgements); the message
        // lives about 13 s, so it is read 200 timers after the refusal (about 7 s at 30 timers a second)
        Read(b, t + TryGap + MessageReadAfter, "sitter-messages", "-", "1");
        var u = t + TryGap + ReadGap;
        Read(b, u, "pawn-alive", "$ap", "1");
        Read(b, u, "sitter-refusals", "banish", "1");
        Read(b, u, "sitter-refusals", "any", "1");
        b.Add(At(u + TryGap, "sitter-try", "abandon", aMap));
        var v = u + TryGap + ReadGap;
        Read(b, v, "colonists", aMap, ">=1");
        Read(b, v, "sitter-refusals", "abandon", "1");
        Read(b, v, "sitter-refusals", "any", "2");
        b.Add(At(v + TryGap, "sitter-try", "enter", "$caravan", Num(r.BMap)));
        var w = v + TryGap + ReadGap;
        Read(b, w, "caravan-pos", "$caravan", "$c0");
        Read(b, w, "sitter-refusals", "enter", "1");
        Read(b, w, "sitter-refusals", "any", "3");
        b.Add(At(w + TryGap, "sitter-try", "settle", "$caravan"));
        var x = w + TryGap + ReadGap;
        Read(b, x, "caravan-pos", "$caravan", "$c0");
        Read(b, x, "sitter-refusals", "settle", "1");
        Read(b, x, "sitter-refusals", "any", "4");
        Read(b, x, "sitting", "-", Num(r.AFaction));
        Read(b, x, "sitters", "-", "!none");
        // After A's return and the owner's commands: the pawn is gone from the colony, the caravan settled and the home map is gone.
        b.Add(At(o.Ticks - 400, "expect-read", "own-faction", "-", Num(r.BFaction)));
        b.Add(At(o.Ticks - 400, "expect-read", "pawn-alive", "$ap", "0"));
        b.Add(At(o.Ticks - 400, "expect-read", "caravan-pos", "$caravan", "none"));
        b.Add(At(o.Ticks - 400, "expect-read", "colonists", aMap, "none"));
        b.Add(At(o.Ticks - 400, "expect-read", "sitters", "-", "none"));
        return Finish(o, r, a, a2, b);
    }

    // ---- R-SIT4 `sitter-grant` ----

    public const string ClampText = "The_longest_sit_on_this_server_is_48_hours,_so_the_sit_is_48_hours.";
    public const string AccountsOffText = "Accounts_are_off_on_this_server";
    public const string HasSitterText = "This_colony_has_a_sitter_already.";
    public const string NoGrantText = "This_colony_has_no_sitter_grant.";
    public const string GrantedToSitterText = "lets_you_run";
    public const string SitterCannotGrantText = "A_sitter_cannot_let_anyone_sit.";
    public const string NotInColonyText = "You_are_not_in_a_colony_of_your_own.";

    // The grant rules, with the exact texts, in chat only. A grants for 999 hours (clamped to the server's limit, and it says so; the
    // accounts-off warning comes with it), grants again (refused: one grant per colony), B ends a grant of its own colony that has none
    // (refused). B takes; while sitting B cannot let anyone sit (`/sitter HarnessA 2 <A's faction>`: SitterCannotGrant) and cannot
    // invite (it is no member of the colony it runs: Spectators); the plain `/sitter HarnessA 2` is answered with Spectators too.
    // The texts are those of SitterTexts and FactionCommand; every count is exactly one on the PC that was answered, the
    // Spectators text one after the invite and two after the plain grant.
    private static ScenarioPlan Grant(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var a = Frame(r, "a", o.Speed);
        Opening(a);
        a.Add(At(ActAt + 100, "chat", "/sitter", "HarnessB", "999"));
        Read(a, ActAt + 500, "chat-lines", ClampText, "1");
        Read(a, ActAt + 500, "chat-lines", AccountsOffText, "1");
        a.Add(At(ActAt + 600, "chat", "/sitter", "HarnessB", "5"));
        Read(a, ActAt + 900, "chat-lines", HasSitterText, "1");
        a.Add(At(QuitAt, "quit-save"));
        a.Add(When(MenuCondition(), "quit"));
        var a2 = Return(r, o.Speed);
        a2.Add(After(600, "expect-read", "sitters", "-", "none"));

        var b = Frame(r, "b", o.Speed);
        Opening(b);
        Read(b, ActAt + 500, "chat-lines", GrantedToSitterText, "1");
        b.Add(At(ActAt + 700, "chat", "/sitter", "end"));
        Read(b, ActAt + 1000, "chat-lines", NoGrantText, "1");
        Take(b, r);
        var t = TakeAt + SatReadAfter;
        b.Add(At(t, "precondition", "sitting", "-", Num(r.AFaction), "sat-in"));
        // The grant with the colony's id reaches the sitter rule (SitterService.Grant: only a command with an explicit faction gets
        // past the member lookup), which answers SitterCannotGrant. Without the id the sitter, who is in no colony of his own, is
        // answered with the Spectators text, the same as /faction invite.
        b.Add(At(t, "chat", "/sitter", "HarnessA", "2", Num(r.AFaction)));
        b.Add(At(t + 100, "chat", "/faction", "invite", "HarnessA"));
        Read(b, t + 500, "chat-lines", SitterCannotGrantText, "1");
        Read(b, t + 500, "chat-lines", NotInColonyText, "1");
        b.Add(At(t + 600, "chat", "/sitter", "HarnessA", "2"));
        Read(b, t + 900, "chat-lines", NotInColonyText, "2");
        b.Add(At(t + 1000, "chat", "/sitter", "back"));
        b.Add(After(600, "expect-read", "own-faction", "-", Num(r.BFaction)));
        b.Add(At(o.Ticks - 1500, "speed", Num(o.Speed), Num(r.BMap)));
        b.Add(At(o.Ticks - 1500, "resume-paused", Num(r.BMap), Num(o.Speed)));
        return Finish(o, r, a, a2, b);
    }

    // ---- R-SIT5 `sitter-join` ----

    public const int JoinPointAfterTake = 1500, JoinRejoinGap = RowsAScenarios.JoinPointGap;

    // A sit is open and a join point is taken: B reloads from it in process (it has to take the colony again: the grant stays, the
    // connection was lost). The refusals hold on the reloaded game: after the new take the table names B again and the banish is
    // refused again, on the same PC's second line. The row does not prove the saved lists: a standalone server sends its whole
    // table to every joiner (PlayerManager.SendInitDataCommand), so the table B reads after the load is the server's, and the
    // retake replaces it anyway. The saved lists are covered by unit tests only.
    private static ScenarioPlan Join(ScenarioOptions o)
    {
        var r = RolesOf(o);
        var aMap = Num(r.AMap);
        var a = Frame(r, "a", o.Speed);
        Opening(a);
        Leave(a);
        var a2 = Return(r, o.Speed);
        a2.Add(After(600, "expect-read", "sitters", "-", "none"));

        var b = Frame(r, "b", o.Speed);
        Opening(b);
        b.Add(At(BindAt, "bind-thing", "ap", "Human", aMap, "oldest"));
        Take(b, r);
        var t = TakeAt + SatReadAfter;
        b.Add(At(t, "precondition", "sitting", "-", Num(r.AFaction), "sat-in"));
        Read(b, t, "sitting", "-", "*>s0");
        b.Add(At(t + TryGap, "sitter-try", "banish", "$ap"));
        Read(b, t + TryGap + ReadGap, "pawn-alive", "$ap", "1");
        Read(b, t + TryGap + ReadGap, "sitter-refusals", "banish", "1");
        var rejoin = TakeAt + JoinPointAfterTake + JoinRejoinGap;
        b.Add(At(rejoin, "rejoin"));
        b.AddRange(OwnSpeedSteps(r.BMap, o.Speed));
        b.AddRange(ViewSteps(r.BMap));
        // What the loaded game holds before B takes the colony again: recorded, not judged (the server's own table, sent at B's
        // join, has been applied by then; the reading proves nothing about the saved lists).
        b.Add(After(RowsAScenarios.SettleTimers, "expect-read", "sitting", "-", "*"));
        ReadAfter(b, 0, "sitters", "-", "*");
        b.Add(When(Playing(), "chat", "/sitter", "take"));
        b.Add(After(600, "expect-read", "sitting", "-", "$s0"));
        ReadAfter(b, 0, "sitters", "-", "!none");
        ReadAfter(b, 0, "sitter-guards", "-", "ok");
        b.Add(When(Playing(), "bind-thing", "ap", "Human", aMap, "oldest"));
        b.Add(When(Playing(), "sitter-try", "banish", "$ap"));
        b.Add(After(300, "expect-read", "pawn-alive", "$ap", "1"));
        ReadAfter(b, 0, "sitter-refusals", "banish", "2");
        b.Add(When(Playing(), "chat", "/sitter", "back"));
        b.Add(After(600, "expect-read", "own-faction", "-", Num(r.BFaction)));
        b.AddRange(ReturnSpeedSteps(r.BMap, o.Speed));
        var plan = Finish(o, r, a, a2, b);
        return plan with { Actions = [.. plan.Actions, new ConsoleAt(TakeAt + JoinPointAfterTake, "joinpoint")] };
    }
}
