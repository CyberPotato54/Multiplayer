using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The arguments of expect-quest: the QuestScriptDef of the quests' root, the owner faction (null with
/// AnyFaction), the least and the most count (null: no upper bound) and the map a part must name (null: any).</summary>
public sealed record QuestCheck(string Root, int? FactionId, bool AnyFaction, int Min, int? Max, int? MapId);

/// <summary>One entry of a faction's incident queue as the read key queue writes it: the IncidentDef, the target (a map
/// id, world, caravan or none), the fire tick and whether it tried to fire.</summary>
public sealed record QueueEntry(string Def, string Target, int FireTick, bool Tried);

/// <summary>The pure halves of the DLC rows' check and drive verbs (A234 L7): argument rules, judges and check texts.
/// The driver reads the game and calls these.</summary>
public static class DlcChecks
{
    private const string MapPrefix = "map:";

    // ---- expect-quest <root> <factionId|$name|any> <min> [max] [map:<id>] ----

    /// <summary>The parsed arguments of a step whose $names the runner has filled; throws ArgumentException.</summary>
    public static QuestCheck ParseQuest(IReadOnlyList<string> args) =>
        ReadQuest(args, names: false, out var reason) ?? throw new ArgumentException(reason);

    /// <summary>The reason the plan's arguments are refused, or null; a $name stands for a number.</summary>
    public static string? CheckQuest(IReadOnlyList<string> args)
    {
        ReadQuest(args, names: true, out var reason);
        return reason;
    }

    private static QuestCheck? ReadQuest(IReadOnlyList<string> args, bool names, out string? reason)
    {
        const string verb = "expect-quest";
        reason = null;
        if (args.Count < 3 || args.Count > 5)
            return Refuse(verb, $"takes 3 to 5 arguments, got {args.Count}", out reason);
        int? mapId = null;
        var last = args[args.Count - 1];
        var counted = args.Count;
        if (args.Count > 3 && last.StartsWith(MapPrefix, StringComparison.Ordinal))
        {
            var value = last.Substring(MapPrefix.Length);
            if (TryCount(value, out var id))
                mapId = id;
            else if (!(names && IsName(value)))
                return Refuse(verb, $"map: needs a map id, got '{last}'", out reason);
            else
                mapId = -1;
            counted--;
        }
        if (counted == 5)
            return Refuse(verb, $"map: needs a map id, got '{last}'", out reason);
        if (!IsDefName(args[0]))
            return Refuse(verb, $"the root must be one def name, got '{args[0]}'", out reason);

        int? faction = null;
        var any = args[1] == "any";
        if (!any)
        {
            if (TryCount(args[1], out var f))
                faction = f;
            else if (names && IsName(args[1]))
                faction = -1;
            else
                return Refuse(verb, $"the faction must be a faction id, a $name or any, got '{args[1]}'", out reason);
        }
        if (!TryCount(args[2], out var min))
            return Refuse(verb, $"min must be an integer of 0 or more, got '{args[2]}'", out reason);
        int? max = null;
        if (counted == 4)
        {
            if (!TryCount(args[3], out var most))
                return Refuse(verb, $"max must be an integer of 0 or more, got '{args[3]}'", out reason);
            if (min > most)
                return Refuse(verb, $"min {min} is above max {most}", out reason);
            max = most;
        }
        return new QuestCheck(args[0], faction, any, min, max, mapId);
    }

    /// <summary>The check text, for example "quests of MechanoidSignal owned by faction 18 on map 1: expected 1 to 1,
    /// found 0".</summary>
    public static string QuestText(QuestCheck check, int count)
    {
        var owner = check.AnyFaction ? "any faction" : "faction " + Number(check.FactionId ?? -1);
        var map = check.MapId == null ? "" : " on map " + Number(check.MapId.Value);
        return $"quests of {check.Root} owned by {owner}{map}: expected {Range(check.Min, check.Max)}, found {Number(count)}";
    }

    // ---- quest-clock <root> <mapId|$name> <signal> ----

    /// <summary>The reason the arguments are refused, or null.</summary>
    public static string? CheckQuestClock(IReadOnlyList<string> args)
    {
        const string verb = "quest-clock";
        if (args.Count != 3)
            return $"{verb} takes 3 arguments, got {args.Count}";
        if (!IsDefName(args[0]))
            return $"{verb}: the root must be one def name, got '{args[0]}'";
        if (!TryCount(args[1], out _) && !IsName(args[1]))
            return $"{verb}: the map must be a map id or a $name, got '{args[1]}'";
        if (!IsSignal(args[2]))
            return $"{verb}: the signal must be [a-z0-9-]+, got '{args[2]}'";
        return null;
    }

    /// <summary>The offer expired on its tick of the map's clock: the last sample at which the offer still stood read a
    /// tick before acceptanceExpireTick, and the sample that saw it expired reads acceptanceExpireTick or later
    /// (Quest.TicksUntilExpiry is 0 from that tick on). The watcher samples once a frame and a map plays several ticks
    /// between two samples, so the expiry falls inside one sampling step. A tolerance on the tick difference cannot
    /// tell that step from a fault; the bracket can, at any speed.</summary>
    public static bool ClockHolds(int expireTick, int lastOpenMapTick, int endMapTick) =>
        lastOpenMapTick < expireTick && endMapTick >= expireTick;

    public static string ClockText(string root, int questId, int expireTick, int lastOpenMapTick, int endMapTick) =>
        $"quest {Number(questId)} of {root}: offer expires at map tick {Number(expireTick)}, " +
        $"still open at map tick {Number(lastOpenMapTick)}, expired at map tick {Number(endMapTick)}";

    // ---- pit-stage ----

    /// <summary>The ticks before collapseTick from which PitGate.CollapseStage reads 2 (vanilla's
    /// CollapseStageTwoDurationTicks, decompile RimWorld/PitGate.cs:22).</summary>
    public const int PitStageTwoTicks = 3600;

    /// <summary>PitGate.CollapseStage on a given clock: 1 while collapseTick is 3,600 or more ticks ahead, else 2
    /// (decompile RimWorld/PitGate.cs:74-84).</summary>
    public static int PitStage(int collapseTick, int ticks) => collapseTick - ticks >= PitStageTwoTicks ? 1 : 2;

    // ---- quest-parts ----

    /// <summary>The part types of a quest for the `quest-parts` event line: the short type names (no namespace), distinct
    /// and sorted ordinally, joined by commas; none without a part.</summary>
    public static string QuestPartNames(IEnumerable<string> typeNames)
    {
        var names = typeNames.Select(n => n.Substring(n.LastIndexOf('.') + 1)).Distinct().ToList();
        names.Sort(System.StringComparer.Ordinal);
        return names.Count == 0 ? "none" : string.Join(",", names);
    }

    /// <summary>The fields of the `quest-parts` event line for a root and the raw part type names of its quest. Each name
    /// becomes a valid event token: a character outside [A-Za-z0-9_.,`+-] turns into `_` (nested and generic names such as
    /// `Outer+Inner` and ``QuestPart_Foo`1`` stay as they are), and an empty list or empty names give `none`. The event
    /// writer's own Sanitize already turns whitespace into `_` and an empty value into `-`; this function also maps `=` and the
    /// other characters outside the set and gives `none` for an empty list, so the line reads the same everywhere.</summary>
    public static (string Key, string Value)[] QuestPartsEvent(string root, IEnumerable<string> typeNames)
    {
        var parts = QuestPartNames(typeNames.Select(QuestPartToken));
        return [("root", root), ("parts", parts.Length == 0 ? "none" : parts)];
    }

    private static string QuestPartToken(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '.' or ',' or '`' or '+' or '-'))
                chars[i] = '_';
        }
        return new string(chars);
    }

    // ---- letter-note ----

    /// <summary>The note of a gift letter: the text between the quotes of the note format ("Their note: "{0}""), whose
    /// closing quote is the last one of the text, so a quote the note holds stays; none without a note. The format's
    /// text before {0} opens the note and the text after it closes it, quotes included.</summary>
    public static string LetterNote(string text, string noteFormat)
    {
        var slot = noteFormat.IndexOf("{0}", System.StringComparison.Ordinal);
        if (slot < 0)
            return "none";
        var open = noteFormat.Substring(0, slot);
        var close = noteFormat.Substring(slot + 3);
        var start = text.IndexOf(open, System.StringComparison.Ordinal);
        if (start < 0)
            return "none";
        start += open.Length;
        var end = close.Length == 0 ? text.Length : text.LastIndexOf(close, System.StringComparison.Ordinal);
        return end >= start ? text.Substring(start, end - start) : "none";
    }

    // ---- expect-no-error ----

    /// <summary>No error since the mark: the total now equals the total at the mark.</summary>
    public static bool NoErrorHolds(int since, int now) => now == since;

    public static string NoErrorText(int since, int now) =>
        $"{Number(now - since)} errors since the mark: {Number(since)} at the mark, {Number(now)} now";

    /// <summary>The argument of `expect-no-error unknown`, which counts only the errors no known pattern covers.
    /// </summary>
    public const string UnknownOnly = "unknown";

    /// <summary>The reason the arguments of expect-no-error are refused, or null: none, or `unknown`.</summary>
    public static string? CheckNoError(IReadOnlyList<string> args) =>
        args.Count == 0 || args.Count == 1 && args[0] == UnknownOnly
            ? null
            : $"expect-no-error: the argument must be {UnknownOnly}, got '{string.Join(" ", args)}'";

    /// <summary>The text of `expect-no-error unknown`: the unknown errors since the mark, and the known ones it left
    /// out (every error since the mark minus the unknown ones).</summary>
    public static string NoUnknownErrorText(int since, int now, int sinceUnknown, int nowUnknown) =>
        $"{Number(nowUnknown - sinceUnknown)} unknown errors since the mark: {Number(sinceUnknown)} at the mark, " +
        $"{Number(nowUnknown)} now; {Number(now - since - (nowUnknown - sinceUnknown))} known errors left out";

    // ---- the unsafe action cancels (plan U) ----

    /// <summary>The line every client logs (Log.Message, Client/Guardrails/UnsafeActions.Cancel) when a cancel point
    /// skips the unsafe action with the id. The read key `cancels` counts it.</summary>
    public static string CancelLine(string id) => $"Unsafe action {id} was cancelled: the server does not allow it.";

    /// <summary>An unsafe action id of UnsafeActionTable: upper case words joined by hyphens (MONO-AWAKEN).</summary>
    public static bool IsUnsafeId(string s) =>
        s.Length > 0 && s[0] != '-' && s[s.Length - 1] != '-' && !s.Contains("--") &&
        s.All(c => c is >= 'A' and <= 'Z' or '-');

    // ---- expect-read <key> <subject> <expected> and wait-read <key> <subject> <expected> <signal> ----

    /// <summary>What a read key takes as its subject.</summary>
    public enum ReadSubject
    {
        None, Thing, Window, FactionPair, Zone, Index, QuestRoot, UnsafeId, JobDef, FactionQueue, Map, LetterDef,
        MapThing, FactionLetter, FactionQueueDef, PawnJob, Colony, ColonyDial, ColonyPair, MapPair,
        RefusalReason, SitterRefusalReason, ChatText, PatchName, ScenarioDef, MapCondition, ColonyStamp, LogWarning,
    }

    /// <summary>The keys of expect-read and wait-read and their subjects, in the plan's table order. The driver's
    /// DlcReads reads each on this PC.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, ReadSubject>> ReadKeys =
    [
        new("anomaly-level", ReadSubject.None),
        new("forage", ReadSubject.Thing),
        new("dig", ReadSubject.Thing),
        new("thing-cell", ReadSubject.Thing),
        new("map-held", ReadSubject.Thing),
        new("window", ReadSubject.Window),
        new("ransom-letters", ReadSubject.Thing),
        new("goodwill", ReadSubject.FactionPair),
        new("world-ticks", ReadSubject.None),
        new("growth-session", ReadSubject.Thing),
        new("fish-pause", ReadSubject.Zone),
        new("ransom-target", ReadSubject.Index),
        new("quests", ReadSubject.QuestRoot),
        new("unsafe-actions", ReadSubject.None),
        new("cancels", ReadSubject.UnsafeId),
        new("job-count", ReadSubject.JobDef),
        new("pawn-job", ReadSubject.PawnJob),
        new("queue", ReadSubject.FactionQueue),
        new("queue-fire", ReadSubject.FactionQueueDef),
        new("map-ticks", ReadSubject.Map),
        new("history-letters", ReadSubject.LetterDef),
        new("pit-stage", ReadSubject.Thing),
        new("route-cursor", ReadSubject.None),
        new("thing-count", ReadSubject.MapThing),
        new("archive-letters", ReadSubject.FactionLetter),
        new("growth-option", ReadSubject.Thing),
        new("caravans", ReadSubject.None),
        new("caravan-of", ReadSubject.Thing),
        new("transfer-count", ReadSubject.Thing),
        new("has-quest", ReadSubject.Thing),
        new("trade-sessions", ReadSubject.None),
        new("traders", ReadSubject.Map),
        new("map-condition", ReadSubject.MapCondition),
        new("name-state", ReadSubject.Thing),
        new("newborns", ReadSubject.Map),
        new("naming-near", ReadSubject.Thing),
        new("once-fired", ReadSubject.FactionQueueDef),
        new("home-age", ReadSubject.Colony),
        new("free-colonists", ReadSubject.Colony),
        new("home-extreme", ReadSubject.Colony),
        new("empire-hostile", ReadSubject.Colony),
        new("empire-favor", ReadSubject.None),
        new("title-holders", ReadSubject.Colony),
        new("quest-owner", ReadSubject.QuestRoot),
        new("quest-handed", ReadSubject.QuestRoot),
        new("quest-offer-left", ReadSubject.QuestRoot),
        new("quest-state", ReadSubject.QuestRoot),
        new("quest-verdict", ReadSubject.QuestRoot),
        new("claims", ReadSubject.None),
        new("claim-reason", ReadSubject.Thing),
        new("letter-text", ReadSubject.Thing),
        new("letter-note", ReadSubject.Thing),
        new("letter-from", ReadSubject.Thing),
        new("viewers", ReadSubject.Map),
        new("own-faction", ReadSubject.None),
        new("held-active", ReadSubject.None),
        new("held-objects", ReadSubject.None),
        new("held-maps", ReadSubject.None),
        new("caravan-pos", ReadSubject.Thing),
        new("caravan-food", ReadSubject.Thing),
        new("caravan-health", ReadSubject.Thing),
        new("caravan-rot", ReadSubject.Thing),
        new("pods-progress", ReadSubject.None),
        new("caravan-path", ReadSubject.Thing),
        new("caravan-rest", ReadSubject.Thing),
        new("caravan-rotting", ReadSubject.Thing),
        new("colonists", ReadSubject.Map),
        new("storyteller-def", ReadSubject.Colony),
        new("difficulty-def", ReadSubject.Colony),
        new("dial", ReadSubject.ColonyDial),
        new("dial-line", ReadSubject.Colony),
        new("dial-hash", ReadSubject.Colony),
        new("comps", ReadSubject.Colony),
        new("cooldown-left", ReadSubject.Colony),
        new("last-change", ReadSubject.Colony),
        new("difficulty-mode", ReadSubject.None),
        new("same-difficulty", ReadSubject.ColonyPair),
        new("difficulty-aliases", ReadSubject.None),
        new("colonies", ReadSubject.None),
        new("threat-ratio", ReadSubject.MapPair),
        new("dont-sync", ReadSubject.None),
        new("refusals", ReadSubject.RefusalReason),
        new("threat-points", ReadSubject.Map),
        new("threat-probe", ReadSubject.Map),
        new("sitters", ReadSubject.None),
        new("sitting", ReadSubject.None),
        new("pawn-alive", ReadSubject.Thing),
        new("sitter-guards", ReadSubject.None),
        new("sitter-refusals", ReadSubject.SitterRefusalReason),
        new("sitter-messages", ReadSubject.None),
        new("chat-lines", ReadSubject.ChatText),
        new("patch", ReadSubject.PatchName),
        new("ritual-gaps", ReadSubject.Colony),
        new("ritual-gap-count", ReadSubject.Colony),
        new("colony-ticks", ReadSubject.Colony),
        new("repair-phase", ReadSubject.Map),
        new("ritual-age", ReadSubject.Colony),
        new("ritual-corpse-age", ReadSubject.Colony),
        new("clock-gap", ReadSubject.Map),
        new("ritual-corpse-skew", ReadSubject.Colony),
        new("scanner-signal", ReadSubject.Thing),
        new("orbit-launch", ReadSubject.Thing),
        new("orbit-possible", ReadSubject.Thing),
        new("launch-state", ReadSubject.Thing),
        new("colony-pawns", ReadSubject.Colony),
        new("creation-refused", ReadSubject.ScenarioDef),
        new("pocket-speed", ReadSubject.None),
        new("pocket-clock", ReadSubject.None),
        new("pocket-count", ReadSubject.None),
        new("next-map-id", ReadSubject.None),
        new("vat-state", ReadSubject.Thing),
        new("vat-occupied", ReadSubject.Thing),
        new("current-map", ReadSubject.None),
        new("pods-state", ReadSubject.None),
        new("quest-gen-faction", ReadSubject.QuestRoot),
        new("quest-gen-mode", ReadSubject.QuestRoot),
        new("quest-gen-spectator", ReadSubject.None),
        new("quest-gen-story", ReadSubject.None),
        new("quest-gen-story-spectator", ReadSubject.None),
        new("quest-cooldown", ReadSubject.FactionQueueDef),
        new("quest-weight", ReadSubject.FactionQueueDef),
        new("epic-open", ReadSubject.Colony),
        new("epic-gate-last", ReadSubject.Colony),
        new("colony-stamp", ReadSubject.ColonyStamp),
        new("log-warnings", ReadSubject.LogWarning),
        new("map-size", ReadSubject.Map),
        new("portal-gap", ReadSubject.Map),
        new("portal-move", ReadSubject.None),
        new("portal-raw", ReadSubject.None),
    ];

    /// <summary>The expected text that every read matches: the check records the value for a comparison of the two
    /// roles' check texts (a value neither role knows in advance).</summary>
    public const string AnyValue = "*";

    /// <summary>The start of an expected text that records the value and keeps it under a name: `*>name` holds like
    /// `*` and binds the value to $name, so a later expect-read can take `$name` as its expected text and compare two
    /// readings of one role at different timers. expect-read only.</summary>
    public const string BindPrefix = "*>";

    /// <summary>The start of an expected text that must differ from a reading: `!text` holds when the read is not
    /// `text`. The plan names a kept reading with it (`!$corpseCell`, which the runner substitutes before the check),
    /// so a role's later reading must have moved off its earlier one. A wait-read takes it too.</summary>
    public const string DiffersPrefix = "!";

    /// <summary>The comparison prefixes of an expected text, longest first: `&gt;=N`, `&lt;=N`, `&gt;N`, `&lt;N`. The read
    /// and N are whole numbers; the check holds when the read stands in that relation to N. N is a number or a `$name`
    /// (the runner substitutes it before the check, as for `!$name`). A wait-read takes them too.</summary>
    public static readonly IReadOnlyList<string> CompareOps = [">=", "<=", ">", "<"];

    public static string? CompareOp(string expected) =>
        CompareOps.FirstOrDefault(op => expected.StartsWith(op, StringComparison.Ordinal));

    /// <summary>The start of an expected text that bounds a reading from both sides: `~N/W` (N a whole number or a
    /// `$name`, W a whole number) holds when the read is a whole number from N - W up to N. A role keeps a reading with
    /// `*>name`, acts, and reads again: the reading may only have fallen by the ticks that passed. expect-read only.</summary>
    public const string WithinPrefix = "~";

    private static bool SplitWithin(string expected, out string limit, out string width)
    {
        var slash = expected.LastIndexOf('/');
        limit = slash < 0 ? "" : expected.Substring(WithinPrefix.Length, slash - WithinPrefix.Length);
        width = slash < 0 ? "" : expected.Substring(slash + 1);
        return slash > WithinPrefix.Length;
    }

    /// <summary>The most digits a compare operand holds, so the number fits a long (ReadHolds parses it as one).</summary>
    public const int CompareMaxDigits = 18;

    private static bool AsciiDigits(string text) =>
        text.Length > 0 && text.Length <= CompareMaxDigits && text.All(c => c is >= '0' and <= '9');

    // ASCII digits only: char.IsDigit also takes the digits of other scripts, which long.TryParse then refuses at run time
    private static bool CompareOperandOk(string text) =>
        text.Length > 0 && (AsciiDigits(text) || text[0] == '-' && AsciiDigits(text.Substring(1)) ||
                            text[0] == '$' && PlanText.IsBindName(text.Substring(1)));

    /// <summary>The name after `*>` in the expected text, or null when it is not a keep (`*>` alone and a bad name are
    /// refused by CheckRead).</summary>
    public static string? ReadBindName(string expected) =>
        expected.StartsWith(BindPrefix, StringComparison.Ordinal) && PlanText.IsBindName(expected.Substring(BindPrefix.Length))
            ? expected.Substring(BindPrefix.Length)
            : null;

    /// <summary>The reason the arguments of expect-read (3) or wait-read (4, the last a signal) are refused, or null.
    /// A $name stands for an id.</summary>
    public static string? CheckRead(string verb, IReadOnlyList<string> args)
    {
        var count = verb == "wait-read" ? 4 : 3;
        if (args.Count != count)
            return $"{verb} takes {count} arguments, got {args.Count}";
        var key = args[0];
        var entry = ReadKeys.FirstOrDefault(k => k.Key == key);
        if (entry.Key == null)
            return $"{verb}: the key must be one of {string.Join(", ", ReadKeys.Select(k => k.Key))}, got '{key}'";
        var subject = args[1];
        var bad = entry.Value switch
        {
            ReadSubject.None => subject == "-" ? null : "takes - as its subject",
            ReadSubject.Thing => IdOrName(subject) ? null : "needs a thing id",
            ReadSubject.Window => IsDefName(subject) ? null : "needs a window type name",
            ReadSubject.FactionPair => IsPair(subject) ? null : "needs <factionId>:<otherFactionId>",
            ReadSubject.Zone => IdOrName(subject) ? null : "needs a zone id",
            ReadSubject.QuestRoot => IsDefName(subject) ? null : "needs a quest root def name",
            ReadSubject.UnsafeId => IsUnsafeId(subject) ? null : "needs an unsafe action id",
            ReadSubject.JobDef => IsDefName(subject) ? null : "needs a job def name",
            ReadSubject.FactionQueue => IsQueueSubject(subject) ? null : "needs <factionId> or spectator, alone or with :<IncidentDef>",
            ReadSubject.Map => IdOrName(subject) ? null : "needs a map id",
            ReadSubject.LetterDef => IsDefName(subject) ? null : "needs a letter def name",
            ReadSubject.MapThing => IsIdDef(subject) ? null : "needs <mapId>:<ThingDef>",
            ReadSubject.MapCondition => IsIdDef(subject) ? null : "needs <mapId>:<GameConditionDef>",
            ReadSubject.FactionLetter => IsIdDef(subject) ? null : "needs <factionId>:<LetterDef>",
            ReadSubject.FactionQueueDef => IsIdDef(subject) ? null : "needs <factionId>:<IncidentDef>",
            ReadSubject.PawnJob => IsIdDef(subject) ? null : "needs <pawnId>:<JobDef>",
            ReadSubject.ColonyStamp => IsColonyStamp(subject) ? null : "needs <factionId>:quest:<QuestScriptDef> or <factionId>:incident:<IncidentDef>",
            ReadSubject.Colony => DifficultyRig.IsColonyRef(subject) ? null : "needs a faction id, spectator or newest",
            ReadSubject.ColonyDial => DifficultyRig.IsColonyDial(subject) ? null : "needs <colony>:<dial>",
            ReadSubject.ColonyPair => DifficultyRig.IsColonyPair(subject) ? null : "needs <colony>:<colony>",
            ReadSubject.MapPair => DifficultyRig.IsMapPair(subject) ? null : "needs <mapId>:<mapId>",
            ReadSubject.RefusalReason => RefusalLines.Keys.Contains(subject) ? null : "needs one of " + string.Join(", ", RefusalLines.Keys),
            ReadSubject.SitterRefusalReason => SitterRows.Keys.Contains(subject) ? null : "needs one of " + string.Join(", ", SitterRows.Keys),
            ReadSubject.ChatText => SitterRows.IsChatText(subject) ? null : "needs a text of letters, digits and _ ( ) . , ' : / -",
            ReadSubject.ScenarioDef => IsDefName(subject) ? null : "needs a scenario def name",
            ReadSubject.LogWarning => LogWarnings.Keys.Contains(subject) ? null : "needs one of " + string.Join(", ", LogWarnings.Keys),
            ReadSubject.PatchName => PatchRows.IsName(subject) ? null : "needs one of " + string.Join(", ", PatchRows.Names),
            _ => TryCount(subject, out var n) && n >= 1 || IsName(subject) ? null : "needs a letter number of 1 or more",
        };
        if (bad != null)
            return $"{verb}: {key} {bad}, got '{subject}'";
        if (args[2].StartsWith(BindPrefix, StringComparison.Ordinal))
        {
            if (verb != "expect-read")
                return $"{verb}: {BindPrefix} is for expect-read, got '{args[2]}'";
            if (ReadBindName(args[2]) == null)
                return $"{verb}: the name after {BindPrefix} must be a bind name, got '{args[2]}'";
        }
        if (args[2].StartsWith(DiffersPrefix, StringComparison.Ordinal))
        {
            if (args[2].Length == 1)
                return $"{verb}: the text after {DiffersPrefix} must not be empty, got '{args[2]}'";
        }
        if (CompareOp(args[2]) is { } op)
        {
            if (!CompareOperandOk(args[2].Substring(op.Length)))
                return $"{verb}: the text after {op} must be a whole number or a $name, got '{args[2]}'";
        }
        if (args[2].StartsWith(WithinPrefix, StringComparison.Ordinal))
        {
            if (verb != "expect-read")
                return $"{verb}: {WithinPrefix} is for expect-read, got '{args[2]}'";
            if (!SplitWithin(args[2], out var limit, out var width) || !CompareOperandOk(limit) || !AsciiDigits(width))
                return $"{verb}: the text after {WithinPrefix} must be <whole number or $name>/<width>, got '{args[2]}'";
        }
        if (count == 4 && !IsSignal(args[3]))
            return $"{verb}: the signal must be [a-z0-9-]+, got '{args[3]}'";
        return null;
    }

    /// <summary>The reason the arguments of cancel-read (one signal name) are refused, or null.</summary>
    public static string? CheckCancelRead(IReadOnlyList<string> args)
    {
        const string verb = "cancel-read";
        if (args.Count != 1)
            return $"{verb} takes 1 arguments, got {args.Count}";
        if (!IsSignal(args[0]))
            return $"{verb}: the signal must be [a-z0-9-]+, got '{args[0]}'";
        return null;
    }

    /// <summary>The scope word of a precondition that leaves the other legs of the row to decide.</summary>
    public const string LegScope = "leg";

    /// <summary>The reason the arguments of precondition (key subject expected name [leg]) are refused, or null. The read is the
    /// one of expect-read, without a keep (`*>name`); the name is a signal-style word the event carries.</summary>
    public static string? CheckPrecondition(IReadOnlyList<string> args)
    {
        const string verb = "precondition";
        if (args.Count < 4 || args.Count > 5)
            return $"{verb} takes 4 to 5 arguments, got {args.Count}";
        if (!IsSignal(args[3]))
            return $"{verb}: the name must be [a-z0-9-]+, got '{args[3]}'";
        if (args.Count == 5 && args[4] != LegScope)
            return $"{verb}: the fifth argument is {LegScope} or absent, got '{args[4]}'";
        if (args[2].StartsWith(BindPrefix, StringComparison.Ordinal))
            return $"{verb}: a precondition keeps no reading, got '{args[2]}'";
        if (args[2].StartsWith(WithinPrefix, StringComparison.Ordinal))
            return $"{verb}: {WithinPrefix} is for expect-read, got '{args[2]}'";
        var read = CheckRead("expect-read", args.Take(3).ToList());
        return read == null ? null : verb + read.Substring("expect-read".Length);
    }

    public static string PreconditionText(string name, string key, string subject, string expected, string read) =>
        $"{name}: {ReadText(key, subject, expected, read)}";

    private static bool IsPair(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 2 && IdOrName(parts[0]) && IdOrName(parts[1]);
    }

    /// <summary>A read holds when its text equals the expected text exactly, or the expected text is AnyValue or a keep
    /// (`*>name`), or the expected text is `!text` and the read differs from `text`, or the expected text is a
    /// comparison (`&gt;N`, `&gt;=N`, `&lt;N`, `&lt;=N`) and the read is a whole number in that relation to N (a read that
    /// is no number fails).</summary>
    public static bool ReadHolds(string expected, string read)
    {
        if (expected.StartsWith(WithinPrefix, StringComparison.Ordinal))
        {
            if (!SplitWithin(expected, out var limitText, out var widthText) ||
                !long.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var upper) ||
                !long.TryParse(widthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) ||
                !long.TryParse(read, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seen))
                return false;
            return seen <= upper && seen >= upper - width;
        }

        if (CompareOp(expected) is { } op)
        {
            if (!long.TryParse(expected.Substring(op.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) ||
                !long.TryParse(read, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                return false;
            return op switch { ">" => value > limit, ">=" => value >= limit, "<" => value < limit, _ => value <= limit };
        }
        return expected == AnyValue || expected.StartsWith(BindPrefix, StringComparison.Ordinal) ||
               (expected.Length > 1 && expected.StartsWith(DiffersPrefix, StringComparison.Ordinal)
                   ? !string.Equals(expected.Substring(DiffersPrefix.Length), read, StringComparison.Ordinal)
                   : string.Equals(expected, read, StringComparison.Ordinal));
    }

    public static string ReadText(string key, string subject, string expected, string read) =>
        $"{key} {subject}: expected {expected}, read {read}";

    // ---- view-map <mapId|$name> [x,z] ----

    public static string? CheckViewMap(IReadOnlyList<string> args)
    {
        const string verb = "view-map";
        if (args.Count < 1 || args.Count > 2)
            return $"{verb} takes 1 to 2 arguments, got {args.Count}";
        if (!IdOrName(args[0]))
            return $"{verb}: the map must be a map id or a $name, got '{args[0]}'";
        if (args.Count == 2)
        {
            // A $name stands for a whole cell (a `*>name` read of thing-cell keeps one as x,z).
            var parts = args[1].Split(',');
            if (!IsName(args[1]) && (parts.Length != 2 || !IdOrName(parts[0]) || !IdOrName(parts[1])))
                return $"{verb}: the cell must be x,z, got '{args[1]}'";
        }
        return null;
    }

    // ---- bind-thing <name> <ThingDefName> <mapId|$name> [newest|oldest] ----

    public static string? CheckBindThing(IReadOnlyList<string> args)
    {
        const string verb = "bind-thing";
        if (args.Count < 3 || args.Count > 5)
            return $"{verb} takes 3 to 5 arguments, got {args.Count}";
        if (!PlanText.IsBindName(args[0]))
            return $"{verb}: the name must be a bind name, got '{args[0]}'";
        if (!IsDefName(args[1]))
            return $"{verb}: the def must be one def name, got '{args[1]}'";
        if (!IdOrName(args[2]))
            return $"{verb}: the map must be a map id or a $name, got '{args[2]}'";
        if (args.Count >= 4 && args[3] != "newest" && args[3] != "oldest")
            return $"{verb}: the order must be newest or oldest, got '{args[3]}'";
        if (args.Count == 5 && args[4] != SoftWord)
            return $"{verb}: the last argument is {SoftWord} or absent, got '{args[4]}'";
        return null;
    }

    /// <summary>The last word of bind-thing that makes a miss no error: the name is bound to <see cref="MissId"/>, a thing id that
    /// no thing has (int.MaxValue: a count-shaped id, which the read checks accept, where a negative one is refused), so the reads that follow say `gone` and a precondition on them ends the run inconclusive.</summary>
    public const string SoftWord = "soft";

    public const string MissId = "2147483647";

    /// <summary>The reason the arguments of signal-after (timers, signal) are refused, or null.</summary>
    public static string? CheckSignalAfter(IReadOnlyList<string> args)
    {
        const string verb = "signal-after";
        if (args.Count != 2)
            return $"{verb} takes 2 arguments, got {args.Count}";
        if (!int.TryParse(args[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var timers) ||
            timers < 1 || timers > 1000000)
            return $"{verb}: the timers must be a whole number from 1 to 1000000, got '{args[0]}'";
        if (!IsSignal(args[1]))
            return $"{verb}: the signal must be [a-z0-9-]+, got '{args[1]}'";
        return null;
    }

    /// <summary>The highest (newest) or lowest (oldest) thing id, or null when there is none.</summary>
    public static int? PickThing(IEnumerable<int> ids, bool newest)
    {
        int? picked = null;
        foreach (var id in ids)
            if (picked == null || (newest ? id > picked.Value : id < picked.Value))
                picked = id;
        return picked;
    }

    // ---- the drive verbs (Task 6) ----

    /// <summary>The argument counts of the drive verbs, which Plan.cs repeats.</summary>
    public static readonly IReadOnlyDictionary<string, int> DriveCounts = new Dictionary<string, int>
    {
        ["animal-column"] = 3, ["fish-zone"] = 2, ["fish-tab"] = 2, ["save-menu"] = 1, ["order-job"] = 3,
        ["gizmo-click"] = 2, ["gizmo-click-soft"] = 2, ["dialog-option"] = 2, ["expect-gizmo"] = 3, ["expect-option"] = 4,
        ["psychic-ritual"] = 2, ["forge-pilot"] = 2, ["forge-activate"] = 2,
        ["bind-caravan-pawn"] = 3, ["transfer-count"] = 2,
        ["form-open"] = 1, ["form-instant"] = 1, ["caravan-enter"] = 2,
        ["set-has-quest"] = 2, ["bind-trader"] = 2, ["bind-newborn"] = 2, ["select-thing"] = 1,
    };

    /// <summary>The reason the arguments of a drive verb are refused, or null. A $name stands for an id.</summary>
    public static string? CheckDrive(string verb, IReadOnlyList<string> args)
    {
        if (!DriveCounts.TryGetValue(verb, out var count))
            return $"{verb} is no drive verb";
        if (args.Count != count)
            return $"{verb} takes {count} arguments, got {args.Count}";
        string? Need(bool ok, string what) => ok ? null : $"{verb}: {what}";
        string? Thing(string arg, string what) => Need(IdOrName(arg), $"the {what} must be a thing id or a $name, got '{arg}'");
        string? Def(string arg, string what) => Need(IsDefName(arg), $"the {what} must be one def name, got '{arg}'");
        return verb switch
        {
            "animal-column" => Need(args[0] is "forage" or "dig", $"the column must be forage or dig, got '{args[0]}'") ??
                               Thing(args[1], "pawn") ??
                               Need(args[2] is "on" or "off", $"the value must be on or off, got '{args[2]}'"),
            "fish-zone" => Need(IdOrName(args[0]), $"the map must be a map id or a $name, got '{args[0]}'") ??
                           Need(TryCount(args[1], out var cells) && cells is >= 1 and <= 400,
                               $"the cells must be 1 to 400, got '{args[1]}'"),
            "fish-tab" => Need(IdOrName(args[0]), $"the zone must be a zone id or a $name, got '{args[0]}'") ??
                          Need(TryCount(args[1], out var seconds) && seconds is >= 1 and <= 3600,
                              $"the seconds must be 1 to 3600, got '{args[1]}'"),
            "save-menu" => Need(args[0].Length > 0 && args[0].All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
                                    or >= '0' and <= '9' or '-' or '_'),
                $"the name must be letters, digits, hyphens and underscores, got '{args[0]}'"),
            "order-job" => Thing(args[0], "pawn") ?? Def(args[1], "job") ?? Thing(args[2], "target"),
            "select-thing" => Thing(args[0], "thing"),
            "gizmo-click" or "gizmo-click-soft" => Thing(args[0], "thing") ?? GizmoWord(verb, args[1]),
            "dialog-option" => Def(args[0], "window type") ??
                               Need(TryCount(args[1], out _), $"the option must be an index of 0 or more, got '{args[1]}'"),
            "expect-gizmo" => Thing(args[0], "thing") ?? GizmoWord(verb, args[1]) ??
                              Need(args[2] is "enabled" or "disabled" or "guarded" or "absent",
                                  $"the state must be enabled, disabled, guarded or absent, got '{args[2]}'"),
            "expect-option" => Thing(args[0], "thing") ?? Thing(args[1], "pawn") ??
                               Need(args[3] is "live" or "dead" or "absent",
                                   $"the state must be live, dead or absent, got '{args[3]}'"),
            "forge-pilot" => Thing(args[0], "pawn") ?? Thing(args[1], "console"),
            "forge-activate" => Thing(args[0], "pawn") ?? Thing(args[1], "monolith"),
            "bind-caravan-pawn" => CheckBindCaravanPawn(args),
            "set-has-quest" => Thing(args[0], "pawn") ??
                               Need(args[1] is "0" or "1", $"the value must be 0 or 1, got '{args[1]}'"),
            "bind-trader" or "bind-newborn" =>
                Need(PlanText.IsBindName(args[0]), $"the name must be a bind name, got '{args[0]}'") ??
                Need(IdOrName(args[1]), $"the map must be a map id or a $name, got '{args[1]}'"),
            "form-open" => Need(IdOrName(args[0]), $"the map must be a map id or a $name, got '{args[0]}'"),
            "form-instant" => Need(IdOrName(args[0]), $"the map must be a map id or a $name, got '{args[0]}'"),
            "caravan-enter" => Need(IdOrName(args[0]), $"the caravan must be a caravan id or a $name, got '{args[0]}'") ??
                               Need(IdOrName(args[1]), $"the map must be a map id or a $name, got '{args[1]}'"),
            "transfer-count" => Thing(args[0], "thing") ??
                                Need(TryCount(args[1], out _), $"the count must be a whole number of 0 or more, got '{args[1]}'"),
            _ => Thing(args[0], "spot") ?? Def(args[1], "ritual"),
        };
    }

    // ---- bind-caravan-pawn <name> <caravanId|$name> first|last ----

    /// <summary>The reason the arguments of bind-caravan-pawn are refused, or null: a bind name, a caravan id or $name,
    /// and which end of the caravan's pawn list to take.</summary>
    public static string? CheckBindCaravanPawn(IReadOnlyList<string> args)
    {
        const string verb = "bind-caravan-pawn";
        if (args.Count != 3)
            return $"{verb} takes 3 arguments, got {args.Count}";
        if (!PlanText.IsBindName(args[0]))
            return $"{verb}: the name must be a bind name, got '{args[0]}'";
        if (!IdOrName(args[1]))
            return $"{verb}: the caravan must be a caravan id or a $name, got '{args[1]}'";
        if (args[2] != "first" && args[2] != "last")
            return $"{verb}: the end must be first or last, got '{args[2]}'";
        return null;
    }

    // ---- the name reads (dlc-baby) ----

    /// <summary>GAME TEXT: the translation key of the word a newborn of a player faction is named with until a player
    /// names it. The game gives a baby the name triple ("Baby", nick, last) with "Baby".Translate().CapitalizeFirst()
    /// (PawnBioAndNameGenerator.GiveAppropriateBioAndNameTo), and the mod's default-name rule tests the same word
    /// (BabyNamingDeadline.Apply, SetBabyName). The driver translates this key and passes the result as the
    /// placeholder.</summary>
    public const string BabyNameKey = "Baby";

    /// <summary>The read key name-state: none without a name; placeholder for a name triple whose first name is the
    /// placeholder word, or dead when that pawn is dead (the product's tick never runs for a dead pawn, so a placeholder
    /// on it says nothing about the product); else named (any other triple, and a single name), also on a dead pawn: the
    /// name was set while it lived, which is the product's work (rig round 1, A15: a named baby died before the read and
    /// both builds read dead).</summary>
    public static string NameState(bool hasName, bool isTriple, string first, string placeholderFirst, bool dead = false) =>
        !hasName ? "none" : isTriple && first == placeholderFirst ? (dead ? "dead" : "placeholder") : "named";

    /// <summary>The ticks before the deadline from which naming-near reads near.</summary>
    public const int NamingNearTicks = 600;

    /// <summary>The read key naming-near, from the pawn's naming deadline and its map's clock: none without the map
    /// (mapTicks below 0), cleared when the deadline is below 0 (the pawn was named, or never had one), due once the
    /// clock is past the deadline, near with NamingNearTicks or fewer ticks left, else far.</summary>
    public static string NamingNear(int deadline, int mapTicks) =>
        mapTicks < 0 ? "none" : deadline < 0 ? "cleared" : mapTicks > deadline ? "due"
            : deadline - mapTicks <= NamingNearTicks ? "near" : "far";

    /// <summary>The text of the pawn-read event: the pawn's id, its full name and whether it lives, so a baby that died
    /// before its deadline reads as that and not as a product failure, and two roles that bound different pawns differ.
    /// none when the pawn is missing, unnamed when it has no name. Both roles write it at one tick, and the rig compares
    /// the two texts.</summary>
    public static string PawnReadText(bool found, int id, string? fullName, bool dead) =>
        !found ? "none" : $"id={Number(id)} " + (string.IsNullOrEmpty(fullName) ? "unnamed" : fullName) +
                          (dead ? " (dead)" : " (alive)");

    /// <summary>The reason set-has-quest refuses, or null: it needs the server's debug mode, the Odyssey DLC (without
    /// it TradeUtility.ReceiveQuestFromTrader returns at once and the flag could never clear, which would read as a
    /// product failure) and a pawn that is a trader.</summary>
    public static string? SetHasQuestRefusal(bool debugMode, bool odysseyActive, bool isTrader, string pawn) =>
        !debugMode ? "set-has-quest is test-only and needs the server's debug mode"
        : !odysseyActive ? "set-has-quest needs the Odyssey DLC: without it the trade gives no quest and hasQuest never clears"
        : !isTrader ? $"set-has-quest: thing {pawn} is no trader"
        : null;

    // ---- caravan-enter: the player's Enter click ----

    /// <summary>GAME TEXT: the start of the float menu option the game gives a caravan at a map's settlement. The game's
    /// key EnterMap reads "Enter {0}" (CaravanArrivalAction_Enter.GetFloatMenuOptions). The first run confirms the word
    /// in the instance's language; a wrong word lists the labels in the refusal.</summary>
    public const string EnterWord = "Enter";

    /// <summary>GAME TEXT: the mark of the extra option that dev mode adds to every caravan option, "&lt;label&gt; (Dev:
    /// instantly)" (CaravanArrivalActionUtility.GetFloatMenuOptions). It skips the pather, so it is not the player's
    /// plain click and caravan-enter leaves it out.</summary>
    public const string DevOptionMark = "(Dev:";

    /// <summary>The index of the one option that starts with the Enter word and is no dev option, or -1 with the
    /// refusal: none starts with it, or two do (the refusal lists every label).</summary>
    public static int EnterOptionIndex(IReadOnlyList<string> labels, out string? refusal)
    {
        refusal = null;
        var found = new List<int>();
        for (var i = 0; i < labels.Count; i++)
            if (labels[i].StartsWith(EnterWord, StringComparison.OrdinalIgnoreCase) &&
                labels[i].IndexOf(DevOptionMark, StringComparison.Ordinal) < 0)
                found.Add(i);
        if (found.Count == 1)
            return found[0];
        refusal = (found.Count == 0 ? $"no option starts with '{EnterWord}'" : $"{found.Count} options start with '{EnterWord}'") +
                  $"; labels: {string.Join(", ", labels)}";
        return -1;
    }

    /// <summary>The gizmo word that names the thing's own targeting command instead of a label word: the one
    /// Command_Action whose icon is the thing's ITargetingSource.UIIcon. The void monolith's Activate command is that
    /// command (decompile Building_VoidMonolith.cs:647-665: it carries UIIcon and its action begins targeting with the
    /// monolith). Its label is the level's activateGizmoText, so a label word cannot name it at every level. The mod
    /// finds the same command by the same type and icon (MonolithActivation.IsActivateGizmo); the MONO-AWAKEN guard's
    /// rule (UnsafeActions.IsActivateGizmo) adds "not disabled yet", which a read must not add, since it reads the
    /// command after the guard.</summary>
    public const string TargeterWord = "@targeter";

    /// <summary>For each candidate icon (null for a command that is no Command_Action), whether it is the thing's
    /// targeting icon. A thing without a targeting icon throws, so `@targeter absent` cannot pass because the icon did
    /// not load (a batch instance) while the command is there.</summary>
    public static List<bool> TargeterFlags<T>(T? icon, IReadOnlyList<T?> candidates, Func<T, T, bool> same)
        where T : class
    {
        if (icon == null)
            throw new InvalidOperationException(
                $"{TargeterWord}: the thing has no targeting icon to find its command by");
        var flags = new List<bool>();
        foreach (var candidate in candidates)
            flags.Add(candidate != null && same(candidate, icon));
        return flags;
    }

    /// <summary>The unsafe action whose guard greys out the targeting command of a thing of this class, or null.
    /// Only the void monolith has one (MONO-AWAKEN, Client/Guardrails/MonoAwakenGizmoGuard.cs).</summary>
    public static string? GuardIdFor(string thingClass) =>
        thingClass == "Building_VoidMonolith" ? "MONO-AWAKEN" : null;

    /// <summary>Whether a disabled command's reason is the guard's own tooltip (UnsafeActionTable.TooltipOf of the
    /// thing's guard id). Another entry's tooltip, a vanilla reason or no guard reads disabled, not guarded.</summary>
    public static bool IsGuardReason(string? reason, string? guardTooltip) =>
        guardTooltip != null && reason == guardTooltip;

    private static string? GizmoWord(string verb, string word) =>
        word.StartsWith("@", StringComparison.Ordinal) && word != TargeterWord
            ? $"{verb}: the gizmo must be a label word or {TargeterWord}, got '{word}'"
            : null;

    /// <summary>What the player sees of a gizmo: absent, disabled or enabled.</summary>
    public static string GizmoState(bool found, bool disabled) => !found ? "absent" : disabled ? "disabled" : "enabled";

    /// <summary>As GizmoState, and guarded when the gizmo is disabled with its own guard's tooltip as its reason
    /// (IsGuardReason; the driver tells it from vanilla's reasons and from other entries' tooltips).</summary>
    public static string GizmoState(bool found, bool disabled, bool guarded) =>
        found && disabled && guarded ? "guarded" : GizmoState(found, disabled);

    /// <summary>Whether a read gizmo state meets the expected one. A guarded gizmo is disabled too, so `disabled`
    /// accepts both; `guarded` accepts only a gizmo greyed out by an unsafe action guard.</summary>
    public static bool GizmoMeets(string expected, string found) =>
        expected == found || expected == "disabled" && found == "guarded";

    /// <summary>The index of the one command the gizmo word names, or -1 with the refusal. A label word matches as
    /// MatchOne. The targeter word takes the one command whose `targeter` entry is true (its icon is the thing's
    /// targeting icon); the refusal then lists the labels, so an absent read shows what the thing offered.</summary>
    public static int FindGizmo(IReadOnlyList<string> labels, IReadOnlyList<bool> targeter, string word,
        out string? refusal)
    {
        if (word != TargeterWord)
            return MatchOne(labels, word, out refusal);
        refusal = null;
        var found = new List<int>();
        for (var i = 0; i < targeter.Count; i++)
            if (targeter[i])
                found.Add(i);
        if (found.Count == 1)
            return found[0];
        refusal = found.Count == 0
            ? $"no command carries the thing's targeting icon; labels: {string.Join(", ", labels)}"
            : $"two commands carry the thing's targeting icon: {string.Join(", ", found.Select(i => labels[i]))}";
        return -1;
    }

    /// <summary>What the player gets from a float menu option: absent, live (it has an action and is not disabled) or
    /// dead.</summary>
    public static string OptionState(bool found, bool hasAction, bool disabled) =>
        !found ? "absent" : hasAction && !disabled ? "live" : "dead";

    /// <summary>The index of the one label that holds the word in any case, or -1 with the refusal: none holds it
    /// (with the labels) or two do (with both).</summary>
    public static int MatchOne(IReadOnlyList<string> labels, string word, out string? refusal)
    {
        refusal = null;
        var found = new List<int>();
        for (var i = 0; i < labels.Count; i++)
            if (labels[i].IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                found.Add(i);
        if (found.Count == 1)
            return found[0];
        refusal = found.Count == 0
            ? $"no label holds '{word}'; labels: {string.Join(", ", labels)}"
            : $"two labels hold '{word}': {string.Join(", ", found.Select(i => labels[i]))}";
        return -1;
    }

    // ---- queue-incident <factionId|$name> <mapId|$name> <delayTicks> <IncidentDef> (R1 lane I2) ----

    /// <summary>The longest delay queue-incident takes: ten days.</summary>
    public const int MaxQueueDelay = 600000;

    /// <summary>The reason the arguments are refused, or null. A $name stands for an id.</summary>
    public static string? CheckQueueIncident(IReadOnlyList<string> args)
    {
        const string verb = "queue-incident";
        if (args.Count != 4)
            return $"{verb} takes 4 arguments, got {args.Count}";
        if (!IdOrName(args[0]))
            return $"{verb}: the faction must be a faction id or a $name, got '{args[0]}'";
        if (!IdOrName(args[1]))
            return $"{verb}: the map must be a map id or a $name, got '{args[1]}'";
        if (!TryCount(args[2], out var delay) || delay > MaxQueueDelay)
            return $"{verb}: the delay must be 0 to {Number(MaxQueueDelay)} ticks, got '{args[2]}'";
        if (!IsDefName(args[3]))
            return $"{verb}: the incident must be one def name, got '{args[3]}'";
        return null;
    }

    // ---- the read key queue: <factionId> or spectator, alone or with :<IncidentDef> ----

    /// <summary>The queue subject that names the spectator faction's queue on the reading PC (R-INCIDENT-ROUTE).</summary>
    public const string SpectatorQueue = "spectator";

    /// <summary>The subject of the read key queue: a faction id, a $name or spectator, alone or with :IncidentDef.</summary>
    private static bool IsQueueSubject(string subject)
    {
        var colon = subject.IndexOf(':');
        var faction = colon < 0 ? subject : subject.Substring(0, colon);
        return (IdOrName(faction) || faction == SpectatorQueue) && (colon < 0 || IsDefName(subject.Substring(colon + 1)));
    }

    /// <summary>The faction id (null for spectator) and the def (null without one) of a subject whose $names the
    /// runner has filled; throws ArgumentException.</summary>
    public static void ParseQueueSubject(string subject, out int? factionId, out string? def)
    {
        var colon = subject.IndexOf(':');
        var faction = colon < 0 ? subject : subject.Substring(0, colon);
        def = colon < 0 ? null : subject.Substring(colon + 1);
        factionId = null;
        if (def != null && !IsDefName(def))
            throw new ArgumentException($"queue: the subject must be <factionId> or spectator, alone or with :<IncidentDef>, got '{subject}'");
        if (faction == SpectatorQueue)
            return;
        if (!TryCount(faction, out var id))
            throw new ArgumentException($"queue: the subject must be <factionId> or spectator, alone or with :<IncidentDef>, got '{subject}'");
        factionId = id;
    }

    /// <summary>The read of a faction's queue. Without a def: every entry in the queue's order as
    /// def@target@fireTick, with @tried for an entry that tried to fire, joined by commas, or "empty". With a def: the
    /// count of that def's entries, so a row checks that an entry still waits (1) or has gone (0).</summary>
    public static string QueueText(IReadOnlyList<QueueEntry> entries, string? def)
    {
        if (def != null)
            return Number(entries.Count(e => e.Def == def));
        if (entries.Count == 0)
            return "empty";
        return string.Join(",", entries.Select(e =>
            e.Def + "@" + e.Target + "@" + Number(e.FireTick) + (e.Tried ? "@tried" : "")));
    }

    /// <summary>The fire tick of the first entry of the def in the queue, or none: the value `queue-fire` reads.</summary>
    public static string QueueFireText(IReadOnlyList<QueueEntry> entries, string def)
    {
        foreach (var entry in entries)
            if (entry.Def == def)
                return Number(entry.FireTick);
        return "none";
    }

    // ---- the subjects <id>:<DefName> (thing-count, archive-letters) ----

    /// <summary>An id or a $name, then quest or incident, then one def name, separated by colons (the key of a colony stamp).</summary>
    private static bool IsColonyStamp(string subject)
    {
        var parts = subject.Split(':');
        return parts.Length == 3 && IdOrName(parts[0]) && (parts[1] == "quest" || parts[1] == "incident") && IsDefName(parts[2]);
    }

    /// <summary>An id or a $name, a colon and one def name.</summary>
    private static bool IsIdDef(string subject)
    {
        var colon = subject.IndexOf(':');
        return colon > 0 && IdOrName(subject.Substring(0, colon)) && IsDefName(subject.Substring(colon + 1));
    }

    /// <summary>The id and the def of an &lt;id&gt;:&lt;DefName&gt; subject whose $name the runner has filled; throws
    /// ArgumentException.</summary>
    public static (int Id, string Def) ParseIdDef(string key, string subject)
    {
        var colon = subject.IndexOf(':');
        if (colon <= 0 || !TryCount(subject.Substring(0, colon), out var id) || !IsDefName(subject.Substring(colon + 1)))
            throw new ArgumentException($"{key}: the subject must be <id>:<DefName>, got '{subject}'");
        return (id, subject.Substring(colon + 1));
    }

    // ---- shared ----

    private static T? Refuse<T>(string verb, string text, out string? reason) where T : class
    {
        reason = verb + ": " + text;
        return null;
    }

    private static QuestCheck? Refuse(string verb, string text, out string? reason) =>
        Refuse<QuestCheck>(verb, text, out reason);

    internal static string Range(int min, int? max) =>
        max == null ? Number(min) + " or more" : Number(min) + " to " + Number(max.Value);

    internal static bool TryCount(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    internal static bool IsName(string text) => text.Length > 1 && text[0] == '$';

    internal static bool IdOrName(string text) => TryCount(text, out _) || IsName(text);

    /// <summary>One def name: letters, digits and underscores.</summary>
    internal static bool IsDefName(string s) =>
        s.Length > 0 && s.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');

    /// <summary>A signal or event name: [a-z0-9-]+.</summary>
    internal static bool IsSignal(string s) =>
        s.Length > 0 && s.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
