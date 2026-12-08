using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>Reads the plan text of G25.</summary>
public static class PlanParser
{
    private const string ExpectedWhen = "expected 'when <condition> do <verb> [args]'";

    public static Plan Parse(string text)
    {
        string? role = null, events = null, digest = null;
        var sample = 0;
        var sampleLine = 0;
        var headerChecked = false;
        var lastTick = -1;
        var savehashLines = new Dictionary<(string, int), int>();
        var steps = new List<PlanStep>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens[0] == "when")
            {
                if (!headerChecked)
                {
                    CheckHeader(digest, sample, sampleLine);
                    headerChecked = true;
                }
                var step = ParseStep(tokens, lineNo);
                if (step.Condition.Kind == ConditionKind.TickEquals)
                {
                    if (step.Condition.Number < lastTick)
                        throw new PlanException(lineNo,
                            $"tick == {step.Condition.Number} comes after tick == {lastTick}");
                    lastTick = step.Condition.Number;
                }
                // Two savehash steps at one tick would write one save-<tick>.sha from two workers (G60), and two
                // roundtrip steps would write one pair of before and after files.
                if (step.Verb == "savehash" || step.Verb == "roundtrip")
                {
                    var stepKey = (step.Verb, step.Condition.Number);
                    if (savehashLines.TryGetValue(stepKey, out var first))
                        throw new PlanException(lineNo,
                            $"{step.Verb} at tick == {step.Condition.Number} repeats the step of line {first}");
                    savehashLines[stepKey] = lineNo;
                }
                steps.Add(step);
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0 || line.Substring(0, eq).Trim().IndexOfAny(new[] { ' ', '\t' }) >= 0)
                throw new PlanException(lineNo, ExpectedWhen);
            if (steps.Count > 0)
                throw new PlanException(lineNo, "a header line after the first step");
            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1).Trim();
            switch (key)
            {
                case "role":
                    if (role != null)
                        throw new PlanException(lineNo, "duplicate header key 'role'");
                    if (!ValidName(value))
                        throw new PlanException(lineNo, $"invalid role '{value}'");
                    role = value;
                    break;
                case "events":
                    if (events != null)
                        throw new PlanException(lineNo, "duplicate header key 'events'");
                    events = value;
                    break;
                case "digest":
                    if (digest != null)
                        throw new PlanException(lineNo, "duplicate header key 'digest'");
                    digest = value;
                    break;
                case "sample":
                    if (sampleLine != 0)
                        throw new PlanException(lineNo, "duplicate header key 'sample'");
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out sample) ||
                        sample <= 0)
                        throw new PlanException(lineNo, "sample must be a positive integer");
                    sampleLine = lineNo;
                    break;
                default:
                    throw new PlanException(lineNo, $"unknown header key '{key}'");
            }
        }

        if (role == null)
            throw new PlanException(0, "missing role");
        if (events == null)
            throw new PlanException(0, "missing events");
        if (!headerChecked)
            CheckHeader(digest, sample, sampleLine);
        return new Plan(role, events, steps, digest, sample);
    }

    private static void CheckHeader(string? digest, int sample, int sampleLine)
    {
        if (sample > 0 && digest == null)
            throw new PlanException(sampleLine, "sample needs digest");
    }

    /// <summary>The per-verb argument rules of G48. S1's verbs add their cases with their driver verbs.</summary>
    private static void CheckArgs(string verb, string[] args, int lineNo)
    {
        switch (verb)
        {
            case "fault-state":
                if (args.Length == 1 && !TryNumber(args[0], out _))
                    throw new PlanException(lineNo,
                        $"fault-state: the thing id must be an integer >= 0, got '{args[0]}'");
                break;
            case "select-tile":
                if (!TryNumber(args[0], out var min) || !TryNumber(args[1], out var max) || min > max)
                    throw new PlanException(lineNo,
                        $"select-tile: the band must be two integers with 0 <= min <= max, got '{args[0]} {args[1]}'");
                break;
            case "quit-save":
                // `anyway` presses the leave list's Leave anyway also in a windowed instance (a batch instance always does).
                if (args.Length == 1 && args[0] != LeaveCheckLine.AnywayArgument)
                    throw new PlanException(lineNo, $"quit-save: the argument must be {LeaveCheckLine.AnywayArgument}, got '{args[0]}'");
                break;
            case "savehash":
            case "roundtrip":
                if (args.Length == 1 && args[0] != "xml")
                    throw new PlanException(lineNo, $"{verb}: the argument must be xml, got '{args[0]}'");
                break;
            case "host":
                if (!TryNumber(args[1], out var port) || port < 1 || port > 65535)
                    throw new PlanException(lineNo, $"host: the port must be 1 to 65535, got '{args[1]}'");
                if (args[2] != "0" && args[2] != "1")
                    throw new PlanException(lineNo, $"host: debug must be 0 or 1, got '{args[2]}'");
                break;
            case "seed":
                // The seventh argument is a time control (the mf-lw seed) or a ScenarioDef name (the mf-tribe seed);
                // the seed verb tells them apart by value.
                if (args.Length == 7 && args[6] != "EveryoneControls" && args[6] != "LowestWins" &&
                    args[6] != "HostOnly" && !IsDefName(args[6]))
                    throw new PlanException(lineNo,
                        "seed: the seventh argument must be a timeControl (EveryoneControls, LowestWins or HostOnly) " +
                        $"or a ScenarioDef name, got '{args[6]}'");
                break;
            case "visit":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo,
                        $"visit: the faction must be a faction id or a $name, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo, $"visit: the map must be a map id or a $name, got '{args[1]}'");
                if (!TryNumber(args[2], out var visitors) || visitors < 1)
                    throw new PlanException(lineNo, $"visit: the count must be 1 or more, got '{args[2]}'");
                break;
            case "visit-leave":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo,
                        $"visit-leave: the faction must be a faction id or a $name, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo,
                        $"visit-leave: the map must be a map id or a $name, got '{args[1]}'");
                break;
            case "link-read":
                if (!LinkReadName(args[0]))
                    throw new PlanException(lineNo,
                        $"link-read: the name must be letters, digits and hyphens, got '{args[0]}'");
                break;
            case "double":
                CheckDouble(args, lineNo);
                break;
            case "vote":
                if (!TryNumber(args[0], out var vote) || vote > 4)
                    throw new PlanException(lineNo, $"vote: the vote is 0 to 4, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo, $"vote: the map must be a map id or a $name, got '{args[1]}'");
                break;
            case "end-link":
            case "keep-link":
            case "link-again":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo, $"{verb}: the map must be a map id or a $name, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo,
                        $"{verb}: the faction must be a faction id or a $name, got '{args[1]}'");
                break;
            case "force-normal":
            case "hostile-clear":
            case "remove-map":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo, $"{verb}: the map must be a map id or a $name, got '{args[0]}'");
                break;
            case "set-relation":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo,
                        $"set-relation: the faction must be a faction id or a $name, got '{args[0]}'");
                if (args[1] != "hostile" && args[1] != "neutral")
                    throw new PlanException(lineNo,
                        $"set-relation: kind must be hostile or neutral, got '{args[1]}'");
                break;
            case "found-home":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo,
                        $"found-home: the tile must be a tile id or a $name, got '{args[0]}'");
                break;
            case "visit-limit":
                if (!TryNumber(args[0], out var limit) || limit < 1)
                    throw new PlanException(lineNo, $"visit-limit: the ticks must be 1 or more, got '{args[0]}'");
                break;
            case "visit-pods":
                if (!IdOrName(args[0]))
                    throw new PlanException(lineNo,
                        $"visit-pods: the from map must be a map id or a $name, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo,
                        $"visit-pods: the to map must be a map id or a $name, got '{args[1]}'");
                if (!TryNumber(args[2], out var pawns) || pawns < 1)
                    throw new PlanException(lineNo, $"visit-pods: the count must be 1 or more, got '{args[2]}'");
                break;
            case "probe":
                if (!LinkReadName(args[0]))
                    throw new PlanException(lineNo,
                        $"probe: the name must be letters, digits and hyphens, got '{args[0]}'");
                if (!IdOrName(args[1]))
                    throw new PlanException(lineNo, $"probe: the map must be a map id or a $name, got '{args[1]}'");
                break;
            case "devmode":
                if (args[0] != "0" && args[0] != "1")
                    throw new PlanException(lineNo, $"devmode: the value must be 0 or 1, got '{args[0]}'");
                break;
            case "world-view":
                if (args[0] != "on" && args[0] != "off" && args[0] != "nomap")
                    throw new PlanException(lineNo, $"world-view: the mode must be on, off or nomap, got '{args[0]}'");
                break;
            case "world-condition":
                if (!TryNumber(args[1], out var conditionTicks) || !DebugLabels.IsConditionDuration(conditionTicks))
                    throw new PlanException(lineNo,
                        $"world-condition: the ticks must be a multiple of 2500 from 2500 to 60000, got '{args[1]}'");
                break;
            case "devaction":
                if (DevActionArgs.Check(args) is { } devActionRefusal)
                    throw new PlanException(lineNo, devActionRefusal);
                break;
            case "expect-quest":
                if (DlcChecks.CheckQuest(args) is { } questRefusal)
                    throw new PlanException(lineNo, questRefusal);
                break;
            case "expect-no-error":
                if (DlcChecks.CheckNoError(args) is { } noErrorRefusal)
                    throw new PlanException(lineNo, noErrorRefusal);
                break;
            case "quest-clock":
                if (DlcChecks.CheckQuestClock(args) is { } clockRefusal)
                    throw new PlanException(lineNo, clockRefusal);
                break;
            case "expect-read":
            case "wait-read":
                if (DlcChecks.CheckRead(verb, args) is { } readRefusal)
                    throw new PlanException(lineNo, readRefusal);
                break;
            case "sitter-try":
                if (SitterRows.CheckSitterTry(args) is { } sitterTryRefusal)
                    throw new PlanException(lineNo, sitterTryRefusal);
                break;
            case "precondition":
                if (DlcChecks.CheckPrecondition(args) is { } preconditionRefusal)
                    throw new PlanException(lineNo, preconditionRefusal);
                break;
            case "cancel-read":
                if (DlcChecks.CheckCancelRead(args) is { } cancelRefusal)
                    throw new PlanException(lineNo, cancelRefusal);
                break;
            case "signal-after":
                if (DlcChecks.CheckSignalAfter(args) is { } afterRefusal)
                    throw new PlanException(lineNo, afterRefusal);
                break;
            case "difficulty-set":
            case "forge-difficulty-set":
                if (DifficultyRig.CheckSet(verb, args) is { } setRefusal)
                    throw new PlanException(lineNo, setRefusal);
                break;
            case "storyteller-set":
                if (DifficultyRig.CheckColonyAndDef(verb, "storyteller def", args) is { } tellerRefusal)
                    throw new PlanException(lineNo, tellerRefusal);
                break;
            case "forge-admin-apply":
                if (DifficultyRig.CheckColonyAndDef(verb, "difficulty def", args) is { } adminRefusal)
                    throw new PlanException(lineNo, adminRefusal);
                break;
            case "difficulty-draft":
                if (DifficultyRig.CheckColonyOnly(verb, args) is { } draftRefusal)
                    throw new PlanException(lineNo, draftRefusal);
                break;
            case "forge-difficulty-mode":
                if (DifficultyRig.CheckMode(args) is { } modeRefusal)
                    throw new PlanException(lineNo, modeRefusal);
                break;
            case "pit-collapse":
                RequireIdOrName("pit-collapse", "gate", "a thing id", args[0], lineNo);
                break;
            case "pawn-read":
                RequireIdOrName("pawn-read", "pawn", "a thing id", args[0], lineNo);
                break;
            case "queue-incident":
                if (DlcChecks.CheckQueueIncident(args) is { } queueRefusal)
                    throw new PlanException(lineNo, queueRefusal);
                break;
            case "view-map":
                if (DlcChecks.CheckViewMap(args) is { } viewRefusal)
                    throw new PlanException(lineNo, viewRefusal);
                break;
            case "caravan-teleport":
                if (SettleTileFilter.CheckTeleport(args) is { } teleportRefusal)
                    throw new PlanException(lineNo, teleportRefusal);
                break;
            case "bind-settle-tile":
                if (SettleTileFilter.Check(args) is { } settleTileRefusal)
                    throw new PlanException(lineNo, settleTileRefusal);
                break;
            case "bind-thing":
                if (DlcChecks.CheckBindThing(args) is { } bindRefusal)
                    throw new PlanException(lineNo, bindRefusal);
                break;
            case "animal-column":
            case "fish-zone":
            case "fish-tab":
            case "save-menu":
            case "order-job":
            case "gizmo-click":
            case "gizmo-click-soft":
            case "dialog-option":
            case "expect-gizmo":
            case "expect-option":
            case "psychic-ritual":
            case "forge-pilot":
            case "forge-activate":
            case "bind-caravan-pawn":
            case "transfer-count":
            case "form-open":
            case "form-instant":
            case "caravan-enter":
            case "set-has-quest":
            case "bind-trader":
            case "bind-newborn":
            case "select-thing":
                if (DlcChecks.CheckDrive(verb, args) is { } driveRefusal)
                    throw new PlanException(lineNo, driveRefusal);
                break;
            case "throttle":
                if (!TryNumber(args[0], out var throttleMs) || throttleMs < 1 || throttleMs > 500)
                    throw new PlanException(lineNo, $"throttle: ms must be 1 to 500, got '{args[0]}'");
                if (!TryNumber(args[1], out var throttleSeconds) || throttleSeconds < 1 || throttleSeconds > 3600)
                    throw new PlanException(lineNo, $"throttle: seconds must be 1 to 3600, got '{args[1]}'");
                break;
            case "god-mode":
                if (args[0] != "on" && args[0] != "off")
                    throw new PlanException(lineNo, $"god-mode: the value must be on or off, got '{args[0]}'");
                break;
            case "yard-build":
                if (args.Length >= 4 && args[3] != "nowait")
                    throw new PlanException(lineNo, $"yard-build: the fourth argument must be nowait, got '{args[3]}'");
                if (args.Length == 5 && args[4] != "optional")
                    throw new PlanException(lineNo,
                        $"yard-build: the fifth argument must be optional, got '{args[4]}'");
                break;
            case "expect-allowed":
                if (args[2] != "yes" && args[2] != "no")
                    throw new PlanException(lineNo, $"expect-allowed: the answer must be yes or no, got '{args[2]}'");
                break;
            case "stockpile":
                RequireIdOrName("stockpile", "map", "a map id", args[0], lineNo);
                if (!IsStockpileTarget(args[1]))
                    throw new PlanException(lineNo, "stockpile: the target must be a beacon thing id or a $name, " +
                                                    $"goods:<DefName>, x,z or x1,z1,x2,z2, got '{args[1]}'");
                break;
            case "deconstruct":
                RequireIdOrName("deconstruct", "map", "a map id", args[0], lineNo);
                if (!IsDefName(args[1]))
                    throw new PlanException(lineNo, $"deconstruct: the def must be one def name, got '{args[1]}'");
                break;
            case "expect-stock":
                RequireIdOrName("expect-stock", "faction", "a faction id", args[0], lineNo);
                RequireCount("expect-stock", "readout", args[1], lineNo);
                RequireCount("expect-stock", "groups", args[2], lineNo);
                if (args.Length == 4)
                    RequireCount("expect-stock", "unpowered", args[3], lineNo);
                break;
            case "wait-stock":
                RequireIdOrName("wait-stock", "faction", "a faction id", args[0], lineNo);
                RequireCount("wait-stock", "readout", args[1], lineNo);
                RequireCount("wait-stock", "groups", args[2], lineNo);
                RequireNumber("wait-stock", "the wait", args[3], lineNo);
                break;
            case "fault-count-later":
                RequireNumber("fault-count-later", "the distance", args[0], lineNo);
                break;
            case "vat-enter":
                if (VatRows.CheckEnter(args) is { } vatEnterRefusal)
                    throw new PlanException(lineNo, vatEnterRefusal);
                break;
            case "forge-create-faction":
                if (GravshipRows.CheckForge(args) is { } forgeCreateRefusal)
                    throw new PlanException(lineNo, forgeCreateRefusal);
                break;
            case "forge-set-faction":
                if (ForgedFaction.Check(args) is { } forgeRefusal)
                    throw new PlanException(lineNo, forgeRefusal);
                break;
            case "resume-paused":
                CheckResumePaused(args, lineNo);
                break;
            case "create-faction":
                if (CreateFactionArgs.Check(args) is { } createRefusal)
                    throw new PlanException(lineNo, "create-faction: " + createRefusal);
                break;
            case "static-read":
                if (!ReadTargets.Statics.Contains(args[0]))
                    throw new PlanException(lineNo,
                        $"static-read: the static must be one of {string.Join(", ", ReadTargets.Statics)}, got '{args[0]}'");
                break;
            case "cctor":
                if (!ReadTargets.ClassConstructors.Contains(args[0]))
                    throw new PlanException(lineNo,
                        $"cctor: the class must be one of {string.Join(", ", ReadTargets.ClassConstructors)}, got '{args[0]}'");
                if (args.Length == 2 && !TryNumber(args[1], out _))
                    throw new PlanException(lineNo, $"cctor: the timer bound must be an integer >= 0, got '{args[1]}'");
                break;
            case "build-free":
                if (!TryNumber(args[0], out _) && !(args[0].Length > 1 && args[0][0] == '$'))
                    throw new PlanException(lineNo, $"build-free: the map must be a map id or a $name, got '{args[0]}'");
                break;
            case "unforbid":
                if (!TryNumber(args[0], out _) && !(args[0].Length > 1 && args[0][0] == '$'))
                    throw new PlanException(lineNo,
                        $"unforbid: the map must be a map id or a $name, got '{args[0]}'");
                if (ColonyFood.CheckDefList(args[1]) is { } defs)
                    throw new PlanException(lineNo, "unforbid: " + defs);
                break;
            case "replay":
                if (!TryNumber(args[1], out _))
                    throw new PlanException(lineNo,
                        $"replay: ticks must be an integer >= 0, got '{args[1]}'");
                if (!TryNumber(args[2], out var speed) || speed < 1 || speed > 4)
                    throw new PlanException(lineNo, $"replay: speed must be 1 to 4, got '{args[2]}'");
                break;
        }
    }

    private static bool IdOrName(string s) => TryNumber(s, out _) || s.Length > 1 && s[0] == '$';

    // The name of a link reading: letters, digits and hyphens, as an event name's characters allow.
    private static bool LinkReadName(string s)
    {
        if (s.Length == 0)
            return false;
        foreach (var c in s)
            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-'))
                return false;
        return true;
    }

    // double kind a va b vb: two commands in one call, for two maps' speeds or two votes.
    private static void CheckDouble(string[] args, int lineNo)
    {
        if (args[0] != "speed" && args[0] != "vote")
            throw new PlanException(lineNo, $"double: kind must be speed or vote, got '{args[0]}'");
        if (!IdOrName(args[1]))
            throw new PlanException(lineNo, $"double: the map must be a map id or a $name, got '{args[1]}'");
        if (!IdOrName(args[3]))
            throw new PlanException(lineNo, $"double: the map must be a map id or a $name, got '{args[3]}'");
        foreach (var value in new[] { args[2], args[4] })
            if (!TryNumber(value, out var speed) || speed > 4)
                throw new PlanException(lineNo, $"double: the speed must be 0 to 4, got '{value}'");
    }

    private static void RequireIdOrName(string verb, string what, string kind, string arg, int lineNo)
    {
        if (!TryNumber(arg, out _) && !(arg.Length > 1 && arg[0] == '$'))
            throw new PlanException(lineNo, $"{verb}: the {what} must be {kind} or a $name, got '{arg}'");
    }

    /// A stockpile target: a beacon (a thing id or a $name), goods:DefName (the cells that hold things of that def),
    /// one cell x,z or the rectangle x1,z1,x2,z2.
    public static bool IsStockpileTarget(string arg)
    {
        if (TryNumber(arg, out _) || arg.Length > 1 && arg[0] == '$')
            return true;
        const string goods = "goods:";
        if (arg.StartsWith(goods, StringComparison.Ordinal))
            return IsDefName(arg.Substring(goods.Length));
        var parts = arg.Split(',');
        if (parts.Length != 2 && parts.Length != 4)
            return false;
        foreach (var part in parts)
            if (!TryNumber(part, out _))
                return false;
        return true;
    }

    private static void RequireCount(string verb, string what, string arg, int lineNo) =>
        RequireNumber(verb, "the least " + what, arg, lineNo);

    private static void RequireNumber(string verb, string phrase, string arg, int lineNo)
    {
        if (!TryNumber(arg, out _))
            throw new PlanException(lineNo, $"{verb}: {phrase} must be an integer of 0 or more, got '{arg}'");
    }

    // One def name: letters, digits and underscores.
    private static bool IsDefName(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_'))
                return false;
        return true;
    }

    // The target is the world, all (every map, those that open later too; ledger ruling A91), a map id or a $name the
    // runner binds; the speed is the plan's 1 to 4 (a 0 would hold the map, which is what the watcher undoes).
    private static void CheckResumePaused(string[] args, int lineNo)
    {
        var target = args[0];
        if (target != "world" && target != "all" && !TryNumber(target, out _) &&
            !(target.Length > 1 && target[0] == '$'))
            throw new PlanException(lineNo,
                $"resume-paused: the target must be world, all, a map id or a $name, got '{target}'");
        if (!TryNumber(args[1], out var speed) || speed < 1 || speed > 4)
            throw new PlanException(lineNo, $"resume-paused: the speed must be 1 to 4, got '{args[1]}'");
    }

    private static PlanStep ParseStep(string[] tokens, int lineNo)
    {
        var doAt = Array.IndexOf(tokens, "do", 1);
        if (doAt < 0 || doAt == tokens.Length - 1)
            throw new PlanException(lineNo, ExpectedWhen);

        var conditionTokens = new string[doAt - 1];
        Array.Copy(tokens, 1, conditionTokens, 0, conditionTokens.Length);
        var condition = ParseCondition(conditionTokens, lineNo);

        var verb = tokens[doAt + 1];
        if (!PlanVerbs.ArgCounts.TryGetValue(verb, out var counts))
            throw new PlanException(lineNo, $"unknown verb '{verb}'");
        var args = new string[tokens.Length - doAt - 2];
        Array.Copy(tokens, doAt + 2, args, 0, args.Length);
        if (args.Length < counts.Min || args.Length > counts.Max)
        {
            var expected = counts.Min == counts.Max ? $"{counts.Min}" : $"{counts.Min} to {counts.Max}";
            throw new PlanException(lineNo, $"{verb} takes {expected} arguments, got {args.Length}");
        }
        CheckArgs(verb, args, lineNo);
        if (condition.Kind == ConditionKind.TickEquals && !PlanVerbs.TickVerbs.Contains(verb))
            throw new PlanException(lineNo, $"{verb} cannot run at tick == N");
        if (condition.Kind != ConditionKind.TickEquals && PlanVerbs.TickOnlyVerbs.Contains(verb))
            throw new PlanException(lineNo, $"{verb} runs only at tick == N");
        return new PlanStep(condition, verb, args, lineNo);
    }

    private static PlanCondition ParseCondition(string[] t, int lineNo)
    {
        if (t.Length == 1 && t[0] == "menu")
            return new PlanCondition(ConditionKind.Menu);
        if (t.Length == 1 && t[0] == "playing")
            return new PlanCondition(ConditionKind.Playing);
        if (t.Length == 3 && t[0] == "timer" && t[1] == ">=" && TryNumber(t[2], out var atLeast))
            return new PlanCondition(ConditionKind.TimerAtLeast, atLeast);
        if (t.Length == 3 && t[0] == "timer" && t[1] == "+=" && TryNumber(t[2], out var after))
            return new PlanCondition(ConditionKind.TimerAfter, after);
        if (t.Length == 3 && t[0] == "tick" && t[1] == "==" && TryNumber(t[2], out var tick))
            return new PlanCondition(ConditionKind.TickEquals, tick);
        if (t.Length == 2 && t[0] == "event" && ValidName(t[1]))
            return new PlanCondition(ConditionKind.Event, 0, t[1]);
        throw new PlanException(lineNo, $"unknown condition '{string.Join(" ", t)}'");
    }

    private static bool TryNumber(string s, out int n) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);

    /// <summary>Roles and event names match [a-z0-9-]+.</summary>
    private static bool ValidName(string s)
    {
        if (s.Length == 0)
            return false;
        foreach (var c in s)
            if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-'))
                return false;
        return true;
    }
}
