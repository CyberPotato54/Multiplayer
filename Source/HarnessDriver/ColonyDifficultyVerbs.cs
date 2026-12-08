using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Multiplayer.Harness.Shared;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies, and no lambda of Mp takes or captures one. These verbs send
    // the colony difficulty commands as the window sends them (difficulty-set, storyteller-set), past the interface as a
    // modified client would (forge-*), and the read keys of the colony difficulty rows read the same state the rule reads.

    /// <summary>difficulty-set factionId difficultyDef [field=value ...] and forge-difficulty-set: builds the draft as the
    /// colony window does (a copy of the colony's live dials, taken under the draft's sync switch, then the named dials) and sends
    /// ColonyDifficulty.Apply with the colony's own storyteller def. difficulty-set refuses a colony that is not this PC's
    /// player's (in a game with colonies), so a plan typo cannot pass as the forged row; forge-difficulty-set sends the same
    /// command for any colony, as a modified client could.</summary>
    internal sealed class DifficultySetVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly bool forge;

        public DifficultySetVerb(PlanRunner runner, bool forge)
        {
            this.runner = runner;
            this.forge = forge;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var verb = forge ? "forge-difficulty-set" : "difficulty-set";
            if (!Mp.Playing())
                throw new InvalidOperationException(verb + " needs a playing client, state is " + Mp.ClientState());
            if (DifficultyRig.CheckSet(verb, args) is { } refusal)
                throw new ArgumentException(refusal);
            var id = VerbArgs.Int("faction id", args[0]);
            var dials = new List<string>();
            for (var i = 2; i < args.Count; i++)
                dials.Add(args[i]);
            var sent = Mp.SendDifficulty(id, args[1], null, dials, forge ? Mp.DifficultySender.Forged : Mp.DifficultySender.Own);
            runner.Events.Write("difficulty-send", ("verb", verb), ("faction", id.ToString(CultureInfo.InvariantCulture)),
                ("def", args[1]), ("storyteller", sent.Storyteller), ("dials", dials.Count == 0 ? "none" : string.Join(",", dials)),
                ("sent", sent.Hash));
        }
    }

    /// <summary>storyteller-set factionId StorytellerDef: Apply with the colony's own difficulty def and dials and another
    /// storyteller def.</summary>
    internal sealed class StorytellerSetVerb : Verb
    {
        private readonly PlanRunner runner;

        public StorytellerSetVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("storyteller-set needs a playing client, state is " + Mp.ClientState());
            if (DifficultyRig.CheckColonyAndDef("storyteller-set", "storyteller def", args) is { } refusal)
                throw new ArgumentException(refusal);
            var id = VerbArgs.Int("faction id", args[0]);
            var sent = Mp.SendDifficulty(id, null, args[1], new List<string>(), Mp.DifficultySender.Own);
            runner.Events.Write("difficulty-send", ("verb", "storyteller-set"), ("faction", id.ToString(CultureInfo.InvariantCulture)),
                ("def", sent.DifficultyDef), ("storyteller", sent.Storyteller), ("dials", "none"), ("sent", sent.Hash));
        }
    }

    /// <summary>forge-admin-apply factionId difficultyDef: the admin command, which the server drops from a player who is not an
    /// admin (the rig's server has none). The dials are the colony's own, with the difficulty def of the argument.</summary>
    internal sealed class ForgeAdminApplyVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeAdminApplyVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-admin-apply needs a playing client, state is " + Mp.ClientState());
            if (DifficultyRig.CheckColonyAndDef("forge-admin-apply", "difficulty def", args) is { } refusal)
                throw new ArgumentException(refusal);
            var id = VerbArgs.Int("faction id", args[0]);
            var sent = Mp.SendDifficulty(id, args[1], null, new List<string>(), Mp.DifficultySender.Admin);
            runner.Events.Write("difficulty-send", ("verb", "forge-admin-apply"), ("faction", id.ToString(CultureInfo.InvariantCulture)),
                ("def", args[1]), ("storyteller", sent.Storyteller), ("dials", "none"), ("sent", sent.Hash));
        }
    }

    /// <summary>forge-difficulty-mode free|locked: the host-only mode switch, which the server drops from a non-admin.</summary>
    internal sealed class ForgeDifficultyModeVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeDifficultyModeVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-difficulty-mode needs a playing client, state is " + Mp.ClientState());
            if (DifficultyRig.CheckMode(args) is { } refusal)
                throw new ArgumentException(refusal);
            Mp.SendDifficultyMode(args[0] == "locked");
            runner.Events.Write("difficulty-mode-send", ("mode", args[0]));
        }
    }

    /// <summary>difficulty-draft factionId: opens the colony difficulty window for the colony, which builds its draft in the
    /// constructor (a copy of the live dials taken with sync off), checks that the draft equals the live dials, and closes the
    /// window. The window is opened and closed without a draw: a batch client has no frame to draw it in, so the sync switch of
    /// the draw itself (the picker) is a hand check on a windowed client. The step fails when the draft differs from the live
    /// dials (sync was on while it was built, so the copy stayed empty) or when the sync switch is set after the build.</summary>
    internal sealed class DifficultyDraftVerb : Verb
    {
        private readonly PlanRunner runner;

        public DifficultyDraftVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("difficulty-draft needs a playing client, state is " + Mp.ClientState());
            if (DifficultyRig.CheckColonyOnly("difficulty-draft", args) is { } refusal)
                throw new ArgumentException(refusal);
            var id = VerbArgs.Int("faction id", args[0]);
            var draft = Mp.ProbeDraft(id);
            runner.Events.Write("difficulty-draft", ("faction", id.ToString(CultureInfo.InvariantCulture)), ("equal", draft.Equal ? "true" : "false"),
                ("dontSyncAfterBuild", draft.DontSyncAfterBuild ? "true" : "false"), ("dontSyncAfterClose", draft.DontSyncAfterClose ? "true" : "false"));
            if (!draft.Equal)
                throw new InvalidOperationException("difficulty-draft: the draft the window built differs from the colony's live dials");
            if (draft.DontSyncAfterBuild || draft.DontSyncAfterClose)
                throw new InvalidOperationException("difficulty-draft: Multiplayer.dontSync is left set");
        }
    }

    /// <summary>set-classic-mortars: makes the game's difficulty the custom one and sets classicMortars on it, on every PC, by
    /// sending the debug action `harnessclassicmortars` (the way allow-violent-quests sends its action). The field is a host-only
    /// dial of the game and the rig's server has no admin, so the 0.1.2 path that a host takes to set it cannot be sent; this puts
    /// the same state on every PC of a game without colonies (cd-plain), where the load step must leave it alone. The switch to
    /// the custom difficulty is part of it: a built-in difficulty is rebuilt from its def at every load (Storyteller.ExposeData),
    /// so a dial set on one reads the def's value after a reload with or without the product's load step, and only a custom
    /// difficulty (which the game saves whole) can show the load step at work. Harness only: it needs the server's debug mode.</summary>
    internal sealed class SetClassicMortarsVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;

        public SetClassicMortarsVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("set-classic-mortars needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("set-classic-mortars needs the server's debug mode");
            Mp.CustomDifficultyDef(); // refuses here, on the sending PC, a game whose custom def is not the one the rows read
            inner.Begin(new List<string> { Mp.ClassicMortarsLabel });
            runner.Events.Write("set-classic-mortars", ("value", "true"));
        }

        public override bool Poll() => inner.Poll();
    }

    /// <summary>set-world-classic-mortars: gives the world default (the spectator's storyteller) a custom difficulty with classic mortars
    /// on and pins every colony to it, on every PC, by sending the debug action `harnessworlddefault`. This is the state an admin's
    /// change of the world default leaves (AdminApply of the spectator: the assignment, then ColonyDifficulty.PinEveryColony, the
    /// product's own function), which the rig cannot send because AdminApply is host only and its server has no admin. The world
    /// default must be a custom difficulty because a built-in one is rebuilt from its def at a load, which would lose the value
    /// before the load step could copy it. Harness only: it needs the server's debug mode.</summary>
    internal sealed class SetWorldClassicMortarsVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;

        public SetWorldClassicMortarsVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("set-world-classic-mortars needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("set-world-classic-mortars needs the server's debug mode");
            Mp.CustomDifficultyDef();
            inner.Begin(new List<string> { Mp.WorldDefaultLabel });
            runner.Events.Write("set-world-classic-mortars", ("value", "true"));
        }

        public override bool Poll() => inner.Poll();
    }

    internal static partial class Mp
    {
        /// <summary>The label of the debug action HarnessWorldDefault.</summary>
        public const string WorldDefaultLabel = "harnessworlddefault";

        /// <summary>The debug action that set-world-classic-mortars sends; it runs on every PC inside the debug command.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessworlddefault", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessWorldDefault()
        {
            var world = MP.WorldComp;
            var spectator = world == null ? null : world.spectatorFaction;
            if (spectator == null || !world.factionData.TryGetValue(spectator.loadID, out var data) || data.storyteller == null)
            {
                Log.Error("[harness] harnessworlddefault: this game has no world default (the spectator's storyteller)");
                return;
            }

            var custom = CustomDifficultyDef();
            var difficulty = DraftSync.Run(() => new Difficulty(custom));
            difficulty.classicMortars = true;
            data.storyteller.difficultyDef = custom;
            data.storyteller.difficulty = difficulty;
            var colonies = new List<Storyteller>();
            foreach (var each in world.factionData.Values)
                if (each.storyteller != null && each.storyteller.difficulty != null)
                    colonies.Add(each.storyteller);
            ColonyDifficulty.PinEveryColony(colonies, data.storyteller);
        }

        /// <summary>The label of the debug action HarnessClassicMortars.</summary>
        public const string ClassicMortarsLabel = "harnessclassicmortars";

        /// <summary>The debug action that set-classic-mortars sends; it runs on every PC inside the debug command.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessclassicmortars", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessClassicMortars()
        {
            var teller = Find.Storyteller;
            var custom = CustomDifficultyDef();
            if (teller.difficultyDef != custom || teller.difficulty == null)
            {
                teller.difficultyDef = custom;
                teller.difficulty = DraftSync.Run(() => new Difficulty(custom));
            }

            teller.difficulty.classicMortars = true;
        }

        /// <summary>The game's custom difficulty def (the one with isCustom). The rows read its name as
        /// DifficultyRig.CustomDefName; a game where it is named otherwise fails here with the name, not on a read.</summary>
        public static DifficultyDef CustomDifficultyDef()
        {
            DifficultyDef found = null;
            foreach (var candidate in DefDatabase<DifficultyDef>.AllDefs)
                if (candidate.isCustom)
                {
                    found = candidate;
                    break;
                }

            if (found == null)
                throw new InvalidOperationException("the game has no custom difficulty def");
            if (found.defName != DifficultyRig.CustomDefName)
                throw new InvalidOperationException("the custom difficulty def is named " + found.defName + ", the rows read " +
                                                    DifficultyRig.CustomDefName);
            return found;
        }

        public enum DifficultySender { Own, Forged, Admin }

        public struct SentDifficulty
        {
            public string Storyteller;
            public string DifficultyDef;
            public string Hash;
        }

        public struct DraftResult
        {
            public bool Equal;
            public bool DontSyncAfterBuild;
            public bool DontSyncAfterClose;
        }

        private const BindingFlags AllFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // The colony's storyteller on this PC: its own, from the world's faction data, or the one game storyteller when the game
        // has no colonies (the plain seed).
        private static Storyteller TellerOf(int factionId)
        {
            if (MP.GameComp == null || !MP.GameComp.multifaction)
                return Find.Storyteller;
            return MP.WorldComp.factionData.TryGetValue(factionId, out var data) ? data.storyteller : null;
        }

        private static int? ColonyId(string text)
        {
            var real = new List<int>();
            foreach (var faction in PlayerFactions.AllReal())
                real.Add(faction.loadID);
            var spectator = MP.WorldComp?.spectatorFaction;
            return DifficultyRig.Resolve(text, real, spectator == null ? (int?)null : spectator.loadID);
        }

        private static Storyteller TellerOfRef(string text)
        {
            var id = ColonyId(text);
            return id == null ? null : TellerOf(id.Value);
        }

        private static string DialValue(Difficulty difficulty, string name)
        {
            var field = typeof(Difficulty).GetField(name, AllFields);
            if (field == null)
                return "nofield";
            var value = field.GetValue(difficulty);
            if (value == null)
                return "null";
            if (value is bool flag)
                return DifficultyRig.FormatBool(flag);
            if (value is float number)
                return DifficultyRig.FormatFloat(number);
            return value.ToString();
        }

        private static string DialLine(Difficulty difficulty)
        {
            var values = new List<string>();
            foreach (var dial in DifficultyRig.Dials)
                values.Add(DialValue(difficulty, dial.Name));
            var playstyle = difficulty.AnomalyPlaystyleDef;
            return DifficultyRig.Line(values, playstyle == null ? "none" : playstyle.defName);
        }

        /// <summary>Sends the colony difficulty command of the verb: the draft is a copy of the colony's live dials built as the
        /// window builds it, with the named dials set; the difficulty def and the storyteller def are the arguments, else the
        /// colony's own.</summary>
        public static SentDifficulty SendDifficulty(int factionId, string difficultyDefName, string storytellerDefName,
            IReadOnlyList<string> dials, DifficultySender sender)
        {
            var colony = FactionById(factionId);
            if (colony == null)
                throw new InvalidOperationException("no faction with id " + factionId.ToString(CultureInfo.InvariantCulture));
            if (sender == DifficultySender.Own && MP.GameComp.multifaction && factionId != MyFactionId())
                throw new InvalidOperationException("difficulty-set is for this player's own colony " +
                    MyFactionId().ToString(CultureInfo.InvariantCulture) + ", not " + factionId.ToString(CultureInfo.InvariantCulture) +
                    "; forge-difficulty-set sends it for another colony");
            var teller = TellerOf(factionId);
            if (teller == null)
                throw new InvalidOperationException("faction " + factionId.ToString(CultureInfo.InvariantCulture) + " has no storyteller");

            var difficultyDef = difficultyDefName == null
                ? teller.difficultyDef
                : difficultyDefName == DifficultyRig.CustomDefName
                    ? CustomDifficultyDef()
                    : DefDatabase<DifficultyDef>.GetNamedSilentFail(difficultyDefName);

            if (difficultyDef == null)
                throw new ArgumentException("no difficulty def " + difficultyDefName);
            var storytellerDef = storytellerDefName == null
                ? teller.def
                : DefDatabase<StorytellerDef>.GetNamedSilentFail(storytellerDefName);
            if (storytellerDef == null)
                throw new ArgumentException("no storyteller def " + storytellerDefName);

            var assignments = DifficultyRig.ParseAssignments(dials, 0, out var reason);
            if (assignments == null)
                throw new ArgumentException(reason);

            // The window's own build: the copy of the live dials, taken with the draft's sync switch.
            var live = teller.difficulty;
            var draft = DraftSync.Run(() => DifficultyCopy.Of(live, difficultyDef));
            foreach (var assignment in assignments)
            {
                var field = typeof(Difficulty).GetField(assignment.Dial.Name, AllFields);
                if (field == null)
                    throw new InvalidOperationException("Difficulty has no field " + assignment.Dial.Name + " on this game version");
                if (field.FieldType == typeof(bool))
                    field.SetValue(draft, assignment.Flag);
                else
                    field.SetValue(draft, field.FieldType == typeof(float?) ? (float?)assignment.Number : assignment.Number);
            }

            var result = new SentDifficulty
            {
                Storyteller = storytellerDef.defName, DifficultyDef = difficultyDef.defName,
                Hash = DifficultyRig.Hash(DialLine(draft)),
            };
            switch (sender)
            {
                case DifficultySender.Admin:
                    ColonyDifficulty.AdminApply(colony, storytellerDef, difficultyDef, draft);
                    break;
                default:
                    ColonyDifficulty.Apply(colony, storytellerDef, difficultyDef, draft);
                    break;
            }

            return result;
        }

        public static void SendDifficultyMode(bool locked) =>
            MP.GameComp.SetColonyDifficultyMode((byte)(locked ? ColonyDifficultyMode.Locked : ColonyDifficultyMode.Free));

        /// <summary>Opens the colony difficulty window for the colony (its constructor builds the draft), reads the draft, closes
        /// the window.</summary>
        public static DraftResult ProbeDraft(int factionId)
        {
            var colony = FactionById(factionId);
            if (colony == null)
                throw new InvalidOperationException("no faction with id " + factionId.ToString(CultureInfo.InvariantCulture));
            var teller = TellerOf(factionId);
            if (teller == null)
                throw new InvalidOperationException("faction " + factionId.ToString(CultureInfo.InvariantCulture) + " has no storyteller");

            var result = new DraftResult();
            ColonyDifficultyWindow.Open(colony);
            var window = Find.WindowStack.WindowOfType<ColonyDifficultyWindow>();
            if (window == null)
                throw new InvalidOperationException("the colony difficulty window did not open (it opens in a game with colonies only)");
            try
            {
                var field = typeof(ColonyDifficultyWindow).GetField("draftValues", AllFields);
                if (field == null)
                    throw new InvalidOperationException("the window has no draftValues field on this build");
                var draft = (Difficulty)field.GetValue(window);
                result.Equal = draft != null && DifficultyNormalizer.Equal(draft, teller.difficulty);
                result.DontSyncAfterBuild = MP.dontSync;
            }
            finally
            {
                window.Close(false);
            }

            result.DontSyncAfterClose = MP.dontSync;
            return result;
        }

        // ---- the read keys ----

        public static string StorytellerDefText(string subject)
        {
            var teller = TellerOfRef(subject);
            return teller == null || teller.def == null ? "none" : teller.def.defName;
        }

        public static string DifficultyDefText(string subject)
        {
            var teller = TellerOfRef(subject);
            return teller == null || teller.difficultyDef == null ? "none" : teller.difficultyDef.defName;
        }

        public static string DialText(string subject)
        {
            var colon = subject.IndexOf(':');
            var teller = TellerOfRef(subject.Substring(0, colon));
            return teller == null || teller.difficulty == null ? "none" : DialValue(teller.difficulty, subject.Substring(colon + 1));
        }

        public static string DialLineText(string subject, bool hash)
        {
            var teller = TellerOfRef(subject);
            if (teller == null || teller.difficulty == null)
                return "none";
            var line = DialLine(teller.difficulty);
            return hash ? DifficultyRig.Hash(line) : line;
        }

        /// <summary>The class names of the colony's storyteller comps, in order, joined by commas.</summary>
        public static string CompsText(string subject)
        {
            var teller = TellerOfRef(subject);
            if (teller == null || teller.storytellerComps == null)
                return "none";
            var names = new StringBuilder();
            foreach (var comp in teller.storytellerComps)
            {
                if (names.Length > 0)
                    names.Append(',');
                names.Append(comp.GetType().Name);
            }

            return names.Length == 0 ? "none" : names.ToString();
        }

        /// <summary>The ticks left of the colony's cooldown as this PC counts them (zero without a record or when it is over), or
        /// -1 for no colony.</summary>
        public static string CooldownLeftText(string subject)
        {
            var id = ColonyId(subject);
            if (id == null || MP.WorldComp == null)
                return "-1";
            var last = MP.WorldComp.colonyDifficulty.Table.Get(id.Value);
            if (last == null)
                return "0";
            var left = ColonyDifficultyRule.TicksLeft(last.Value, MP.AsyncWorldTime.worldTicks);
            return (left < 0 ? 0 : left).ToString(CultureInfo.InvariantCulture);
        }

        public static string LastChangeText(string subject)
        {
            var id = ColonyId(subject);
            var last = id == null || MP.WorldComp == null ? null : MP.WorldComp.colonyDifficulty.Table.Get(id.Value);
            return last == null ? "none" : last.Value.ToString(CultureInfo.InvariantCulture);
        }

        public static string DifficultyModeText() =>
            MP.GameComp == null ? "none" : ColonyDifficulty.ModeNow().ToString().ToLowerInvariant();

        public static string SameDifficultyText(string subject)
        {
            var colon = subject.IndexOf(':');
            var first = TellerOfRef(subject.Substring(0, colon));
            var second = TellerOfRef(subject.Substring(colon + 1));
            if (first == null || second == null || first.difficulty == null || second.difficulty == null)
                return "none";
            return ReferenceEquals(first.difficulty, second.difficulty) ? "true" : "false";
        }

        /// <summary>The number of pairs of faction data (the colonies and the spectator) whose storytellers hold the same Difficulty
        /// object on this PC: zero when every colony has its own.</summary>
        public static string DifficultyAliasesText()
        {
            if (MP.WorldComp == null || !MP.GameComp.multifaction)
                return "0";
            var objects = new List<Difficulty>();
            foreach (var data in MP.WorldComp.factionData.Values)
                if (data.storyteller != null && data.storyteller.difficulty != null)
                    objects.Add(data.storyteller.difficulty);
            var pairs = 0;
            for (var i = 0; i < objects.Count; i++)
                for (var j = i + 1; j < objects.Count; j++)
                    if (ReferenceEquals(objects[i], objects[j]))
                        pairs++;
            return pairs.ToString(CultureInfo.InvariantCulture);
        }

        public static string ColoniesText()
        {
            var count = 0;
            foreach (var faction in PlayerFactions.AllReal())
                count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        // The threat points of a map under its owner's dials: the map's owner faction is pushed as the map's tick pushes it
        // (AsyncTimeComp.PreContext also swaps in the map's clock and random state, which this does not: the read is at world time), the function runs, and the push is popped in a finally, which restores the world comp's and the
        // map's faction (a read that restores, not one that never writes). The owner is chosen here with the same rule as PreContext:
        // a read of this key therefore cannot see a map tick that pushes the wrong faction (see "What the rows do not cover").
        //
        // With probe the owner's storyteller holds, for the one call, a copy of its difficulty whose threat scale is the range
        // maximum (DifficultyRig.ProbeThreatScale), and the live difficulty is put back in the same finally: the points the map
        // would have under the owner's other dials and the largest scale the picker sends. That reading does not depend on whether
        // the colony's own threat scale landed, which makes it a seed fact that a row can use as a precondition.
        private static float ThreatPointsOf(Map map, bool probe)
        {
            var parent = map.ParentFaction;
            var owner = !MP.GameComp.multifaction || parent != null && parent.IsPlayer ? parent : MP.WorldComp.spectatorFaction;
            map.PushFaction(owner, force: true);
            var teller = Find.Storyteller;
            var live = teller.difficulty;
            try
            {
                if (probe)
                {
                    var copy = DifficultyCopy.Of(live);
                    copy.threatScale = DifficultyRig.ProbeThreatScale;
                    teller.difficulty = copy;
                }

                return StorytellerUtility.DefaultThreatPointsNow(map);
            }
            finally
            {
                teller.difficulty = live;
                map.PopFaction();
            }
        }

        public static string ThreatPointsText(string subject, bool probe)
        {
            var map = PodArgs.TryFindMap(VerbArgs.Int("map id", subject));
            return map == null ? "nomap" : DifficultyRig.WholePoints(ThreatPointsOf(map, probe));
        }

        public static string ThreatRatioText(string subject)
        {
            var colon = subject.IndexOf(':');
            var first = PodArgs.TryFindMap(VerbArgs.Int("map id", subject.Substring(0, colon)));
            var second = PodArgs.TryFindMap(VerbArgs.Int("map id", subject.Substring(colon + 1)));
            if (first == null || second == null)
                return "nomap";
            return DifficultyRig.Percent(ThreatPointsOf(first, probe: false), ThreatPointsOf(second, probe: false));
        }

        public static string DontSyncText() => MP.dontSync ? "true" : "false";
    }
}
