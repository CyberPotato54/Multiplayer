using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. This file reads RimWorld and Verse types and reaches
    // the mod through Mp. The verbs of the DLC rows (A234 L7, design-dlc-pack sections 8 and 11).

    /// <summary>devaction label [child ...] [at x,z | pawn id] [map id | world | ui]: runs one vanilla debug action as this
    /// PC's synced debug command (DevActionArgs has the grammar).
    ///
    /// The node is resolved on this PC first (Mp.DebugNodePathMatching): the top label loosely, each child by
    /// DebugLabels.ChildMatches, down to a leaf. A path that does not resolve, that two children match, or that ends on
    /// a node with children fails the step before anything is sent, because DebugSync.HandleCmd drops an unknown path
    /// silently and a node with children would open the debug window on every PC.
    ///
    /// Scope world: the action runs as a debug tree command with no map (Mp.SendDebugTree). Its action reads
    /// Find.CurrentMap on every PC, so the verb refuses while this PC has a current map, and every other role must view
    /// no map (world-view nomap) when the command runs there. Only an Action node runs at the world. The world
    /// selection is cleared first, so the command carries no selected world object.
    ///
    /// Scope ui: the debug window's own click on an Action node (DebugActionNode.Enter), in whatever view this PC has,
    /// so the mod's MpDebugAction (DebugActionNodeEnter) chooses the command's map from this PC's view through the same Enter and wrapper as a click
    /// (DebugCommandScopePolicy). The other scopes send the command themselves and skip that choice. The PC needs a
    /// current map (the world view over it is the case the row tests); the selections are cleared first.
    ///
    /// Scope map (the viewed map, or map id; at x,z for a cell, else the map's center): the command goes through
    /// Mp.SendDebugTool with the map and the forced cell, tool or action alike. DebugSync.HandleCmd enters the node in
    /// the map's command context, where Find.CurrentMap is the command's map. "Do incident" takes its target from the
    /// command (DebugIncidentTargetPatch), so another role's view does not matter to it. Inside a map command the other
    /// actions read the command's map too; only global debug commands that read Find.CurrentMap read each PC's view (the
    /// open set in docs/harness.md, R-DBGT1), so the rows keep every role off the world view (world-view off) when such a
    /// command runs, and the verb refuses while this PC is in it. The map must be this PC's
    /// current map, because a child list is built on the sender under its own view. The map selection is cleared first.
    /// A pawn tool (ToolMapForPawns) needs pawn id.
    ///
    /// Scope pawn id: the pawn is looked up by thing id on the scope's map and must be spawned there. A pawn tool acts
    /// on whoever stands on the forced cell when the command runs (DebugActionNode.Enter: PawnsAt(UI.MouseCell())), and
    /// a pawn walks between the send and the run. So the verb first pins the pawn with the vanilla "Toggle Movement"
    /// tool (pather.debugDisabled), sent at the pawn's current cell. It sends again only when the pawn stands on
    /// another cell than the last send, or 600 timer ticks after a send at the same cell, because a second toggle that
    /// lands after the first would free the pawn again; it gives up after 20 sends. A pawn whose debugDisabled is
    /// already true is not toggled. Once pinned, the action is sent once at the pawn's cell. The pin is left on: the
    /// rows never need the pawn to walk afterwards (R-BIO1's Kidnap unspawns it). Another node type in pawn scope is
    /// sent at the pawn's cell without the pin.
    ///
    /// The step writes devactionsent and finishes once the action is sent. The plan's next check step judges the
    /// effect; the verb never does, as the action is vanilla code.</summary>
    internal sealed class DevActionVerb : Verb
    {
        private const int PinInterval = 30, PinMaxSends = 20, PinResendTimers = 600;

        private readonly PlanRunner runner;
        private DevActionArgs args;
        private string path;
        private string pinPath;
        private bool needsPin;
        private Map map;
        private Pawn pawn;
        private int frames;
        private int pinSends;
        private IntVec3 lastPinCell = IntVec3.Invalid;
        private int lastPinTimer;
        private bool sent;

        public DevActionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 60f;

        public override bool Poll()
        {
            if (sent)
                return true;
            if (pawn.Destroyed || !pawn.Spawned || pawn.Map != map)
                throw new InvalidOperationException("devaction: the pawn " + args.Pawn + " left map " +
                                                    DevAction.Id(map.uniqueID) + " before the action was sent");
            if (!needsPin || pawn.pather.debugDisabled)
            {
                Find.Selector.ClearSelection();
                var cell = pawn.Position;
                DevAction.WriteSent(runner, args, path, DevAction.Id(map.uniqueID), DevAction.CellText(cell), args.Pawn);
                Mp.SendDebugTool(path, map, cell);
                sent = true;
                return true;
            }
            if (frames++ % PinInterval != 0)
                return false;
            var at = pawn.Position;
            if (at == lastPinCell && Mp.Timer() < lastPinTimer + PinResendTimers)
                return false;
            if (pinSends >= PinMaxSends)
                throw new InvalidOperationException("devaction: the pawn " + args.Pawn + " did not stand still after " +
                                                    DevAction.Id(pinSends) + " sends");
            Find.Selector.ClearSelection();
            Mp.SendDebugTool(pinPath, map, at);
            pinSends++;
            lastPinCell = at;
            lastPinTimer = Mp.Timer();
            runner.Events.Write("devactionpin", ("pawn", args.Pawn), ("cell", DevAction.CellText(at)),
                ("send", DevAction.Id(pinSends)));
            return false;
        }

        public override void Begin(IReadOnlyList<string> stepArgs)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("devaction needs a playing client, state is " + Mp.ClientState());
            args = DevActionArgs.Parse(stepArgs);
            path = DevAction.Resolve(args, out var actionType);

            if (args.Scope == DevActionScope.World)
            {
                if (Find.CurrentMap != null)
                    throw new InvalidOperationException(
                        "devaction world needs no current map: world-view nomap on every role");
                if (actionType != DevAction.ActionNode)
                    throw new InvalidOperationException("devaction world runs an Action node, " + args.Label +
                                                        " is a " + actionType);
                Find.WorldSelector.ClearSelection();
                DevAction.WriteSent(runner, args, path, "world", "-");
                Mp.SendDebugTree(path);
                sent = true;
                return;
            }

            if (args.Scope == DevActionScope.Click)
            {
                if (Find.CurrentMap == null)
                    throw new InvalidOperationException("devaction ui needs a current map: the click sends a map command with it");
                if (actionType != DevAction.ActionNode)
                    throw new InvalidOperationException("devaction ui clicks an Action node, " + args.Label + " is a " +
                                                        actionType);
                Find.Selector.ClearSelection();
                Find.WorldSelector.ClearSelection();
                DevAction.WriteSent(runner, args, path, "ui", "-");
                Mp.ClickDebugNode(path);
                sent = true;
                return;
            }

            map = DevAction.MapOf(args);
            if (actionType == DevAction.PawnTool && args.Scope != DevActionScope.Pawn)
                throw new InvalidOperationException(args.Label + " acts on a pawn: give pawn <id>");
            if (actionType == DevAction.WorldTool)
                throw new InvalidOperationException(args.Label + " is a world tool, which devaction does not drive");

            if (args.Scope == DevActionScope.Pawn)
            {
                pawn = PodArgs.FindThing(map, VerbArgs.Int("pawn id", args.Pawn)) as Pawn;
                if (pawn == null || !pawn.Spawned)
                    throw new InvalidOperationException("devaction: no spawned pawn " + args.Pawn + " on map " +
                                                        DevAction.Id(map.uniqueID));
                needsPin = DevActionArgs.NeedsPin(actionType);
                if (needsPin)
                {
                    pinPath = Mp.DebugNodePathMatching(DevAction.ToggleMovement, new string[0], out var refusal);
                    if (pinPath == null)
                        throw new InvalidOperationException("devaction: the pin tool: " + refusal);
                    if (Mp.DebugNodeActionType(pinPath) != DevAction.PawnTool)
                        throw new InvalidOperationException("devaction: " + pinPath + " is not a pawn tool");
                }
                return;
            }

            var cell = args.Scope == DevActionScope.Cell ? new IntVec3(args.X, 0, args.Z) : map.Center;
            if (!cell.InBounds(map))
                throw new InvalidOperationException("devaction: the cell " + DevAction.CellText(cell) +
                                                    " is outside map " + DevAction.Id(map.uniqueID));
            Find.Selector.ClearSelection();
            DevAction.WriteSent(runner, args, path, DevAction.Id(map.uniqueID), DevAction.CellText(cell));
            Mp.SendDebugTool(path, map, cell);
            sent = true;
        }
    }

    /// <summary>The parts the devaction steps share.</summary>
    internal static class DevAction
    {
        public const string ActionNode = "Action", PawnTool = "ToolMapForPawns", WorldTool = "ToolWorld";

        /// <summary>The normalized label of the vanilla pawn tool "T: Toggle Movement" (DebugActionsMisc
        /// .ToggleMovement, which flips pather.debugDisabled).</summary>
        public const string ToggleMovement = "togglemovement";

        /// <summary>The resolved path and its node's action type; throws with the refusal of
        /// Mp.DebugNodePathMatching.</summary>
        public static string Resolve(DevActionArgs a, out string actionType)
        {
            var path = Mp.DebugNodePathMatching(a.Label, a.Children, out var refusal);
            if (path == null)
                throw new InvalidOperationException("devaction: " + refusal);
            actionType = Mp.DebugNodeActionType(path);
            if (actionType == null)
                throw new InvalidOperationException("devaction: the path " + path + " does not resolve as a command");
            return path;
        }

        /// <summary>The map of a map scope: map id, else this PC's current map. Throws while this PC is in the world
        /// view, without a current map, or when the map is not the current map.</summary>
        public static Map MapOf(DevActionArgs a)
        {
            if (WorldRendererUtility.WorldSelected)
                throw new InvalidOperationException(
                    "devaction on a map needs world-view off on every role: Do incident reads the world view");
            var current = Find.CurrentMap;
            if (current == null)
                throw new InvalidOperationException("devaction on a map needs a current map");
            if (a.Map == null)
                return current;
            var map = PodArgs.FindMap(VerbArgs.Int("map id", a.Map));
            if (map != current)
                throw new InvalidOperationException("devaction: map " + a.Map + " is not this PC's current map " +
                                                    Id(current.uniqueID) + ": view-map " + a.Map + " first");
            return map;
        }

        public static void WriteSent(PlanRunner runner, DevActionArgs a, string path, string map, string cell,
            string pawn = "-") =>
            runner.Events.Write("devactionsent", ("label", a.Label), ("scope", a.Scope.ToString()), ("map", map),
                ("cell", cell), ("pawn", pawn), (EventLine.TextKey, "node=" + path));

        public static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

        public static string CellText(IntVec3 cell) => Id(cell.x) + "," + Id(cell.z);
    }

    /// <summary>The error total at the plan's last mark step (0, the process start, before any), for expect-no-error. The mark drains the
    /// error queue first, so an error logged before the mark's frame does not count after it.</summary>
    internal static class ErrorMarks
    {
        public static int Since { get; private set; }

        /// <summary>The unknown error total at the same mark (ErrorWatch.UnknownTotal), for expect-no-error unknown.
        /// </summary>
        public static int SinceUnknown { get; private set; }

        public static void Note(PlanRunner runner)
        {
            var watch = ErrorWatch.Instance;
            if (watch == null)
                return;
            watch.Drain(runner.Events);
            Since = watch.Total;
            SinceUnknown = watch.UnknownTotal;
        }
    }

    /// <summary>expect-no-error: drains the error queue, so an error logged on the frame of the check counts, then
    /// compares the error total with the one at the last mark step (ErrorMarks; 0, the error watch's install at the
    /// process start, when there is none) and writes one check event. A reviewed known error (Harness/KnownErrors.cs) counts too: the row author
    /// puts the check where no error is expected. With the argument unknown it counts only the errors that no known
    /// pattern of the rig's known-patterns.txt covers (ErrorWatch.UnknownTotal against ErrorMarks.SinceUnknown), and the
    /// text names the known ones it left out; the step fails without that file. A count never fails the step.</summary>
    internal sealed class ExpectNoErrorVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectNoErrorVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var watch = ErrorWatch.Instance;
            if (watch == null)
                throw new InvalidOperationException("expect-no-error needs the error watch");
            if (args.Count == 1 && watch.KnownPatterns == null)
                throw new InvalidOperationException("expect-no-error unknown needs the rig's " +
                                                    KnownErrorLines.FileName + " beside the plan");
            watch.Drain(runner.Events);
            var since = ErrorMarks.Since;
            var now = watch.Total;
            if (args.Count == 0)
            {
                Checks.Write(runner, "expect-no-error", DlcChecks.NoErrorHolds(since, now),
                    DlcChecks.NoErrorText(since, now));
                return;
            }
            var sinceUnknown = ErrorMarks.SinceUnknown;
            var nowUnknown = watch.UnknownTotal;
            Checks.Write(runner, "expect-no-error", DlcChecks.NoErrorHolds(sinceUnknown, nowUnknown),
                DlcChecks.NoUnknownErrorText(since, now, sinceUnknown, nowUnknown));
        }
    }

    /// <summary>expect-quest root factionId|any min [max] [map:id]: counts the quests of Find.QuestManager whose root
    /// is the QuestScriptDef, whose colony (Mp.QuestColonyOf, the rule of the important quest gate) is the faction
    /// (any counts every quest, those without a colony too), and with map: only those with a part whose MapParent field
    /// holds that map, and writes one check event (the note counts the quests of the root with no colony as
    /// owner=none). A bad argument fails the step; a count never does.</summary>
    internal sealed class ExpectQuestVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectQuestVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-quest needs a playing client, state is " + Mp.ClientState());
            var check = DlcChecks.ParseQuest(args);
            var count = 0;
            var noColony = 0;
            foreach (var quest in Find.QuestManager.QuestsListForReading)
            {
                if (quest?.root == null || quest.root.defName != check.Root)
                    continue;
                var owner = Mp.QuestColonyOf(quest);
                if (owner == null)
                    noColony++;
                if (!check.AnyFaction && owner != check.FactionId)
                    continue;
                if (check.MapId != null && !QuestMaps.Names(quest, check.MapId.Value))
                    continue;
                count++;
            }
            var note = noColony == 0 ? "" : " (" + DevAction.Id(noColony) + " of the root with owner=none)";
            Checks.Write(runner, "expect-quest", ArchiveCheck.Holds(count, check.Min, check.Max),
                DlcChecks.QuestText(check, count) + note);
        }
    }

    /// <summary>expect-read key subject expected: reads one value on this PC (DlcReads, the key table of
    /// DlcChecks.ReadKeys) and writes one check event that holds when the text equals the expected text. With
    /// `*>name` as the expected text it holds and binds the text to $name for a later expect-read. A bad argument
    /// fails the step; a read never does.</summary>
    internal sealed class ExpectReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-read needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckRead("expect-read", args) is { } refusal)
                throw new ArgumentException(refusal);
            var read = DlcReads.Read(args[0], args[1]);
            // quest-verdict names the parts the rule judged, on its own event line (the check text stays the verdict).
            if (args[0] == "quest-verdict")
                runner.Events.Write("quest-parts", DlcChecks.QuestPartsEvent(args[1], Mp.QuestPartTypeNames(args[1])));
            Checks.Write(runner, "expect-read", DlcChecks.ReadHolds(args[2], read),
                DlcChecks.ReadText(args[0], args[1], args[2], read));
            if (DlcChecks.ReadBindName(args[2]) is { } keep)
                runner.Bind(keep, read);
        }
    }

    /// <summary>select-thing thingId: selects the spawned thing alone, as a click on it does (the selection a view memory remembers),
    /// without changing the map in view or any game state. Writes a `select` event with the thing and the count now selected.</summary>
    internal sealed class SelectThingVerb : Verb
    {
        private readonly PlanRunner runner;

        public SelectThingVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("select-thing", args);
            var thing = Drive.SpawnedThing("select-thing", args[0]);
            Find.Selector.ClearSelection();
            Find.Selector.Select(thing, playSound: false, forceDesignatorDeselect: false);
            runner.Events.Write("select", ("thing", args[0]),
                ("selected", Find.Selector.NumSelected.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>precondition key subject expected name [leg]: reads one value as expect-read does, but a failed read is no failed check:
    /// it writes a `precondition` event (`name`, `ok`, `scope`, `text`), and the verdict ends the run inconclusive instead of fail.
    /// Without `leg` the whole run is inconclusive; with `leg` only when no other check failed. It records the reading either way, so
    /// the operator sees what a met precondition read.</summary>
    internal sealed class PreconditionVerb : Verb
    {
        private readonly PlanRunner runner;

        public PreconditionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("precondition needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckPrecondition(args) is { } refusal)
                throw new ArgumentException(refusal);
            var read = DlcReads.Read(args[0], args[1]);
            Checks.WritePrecondition(runner, args[3], DlcChecks.ReadHolds(args[2], read),
                args.Count == 5 ? DlcChecks.LegScope : "run", DlcChecks.PreconditionText(args[3], args[0], args[1], args[2], read));
        }
    }

    /// <summary>wait-read key subject expected signal: finishes at once. A watcher reads the value every frame while
    /// the client plays and, the first time it equals the expected text, writes readmatch, raises the signal and binds
    /// it to the timer.</summary>
    internal sealed class WaitReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public WaitReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (DlcChecks.CheckRead("wait-read", args) is { } refusal)
                throw new ArgumentException(refusal);
            runner.gameObject.AddComponent<ReadWatcher>().Init(runner, args[0], args[1], args[2], args[3]);
        }
    }

    /// <summary>cancel-read signal: ends every wait-read watcher of the runner whose signal is that name, so a watcher
    /// whose event never came stops reading the game once the window it was for is over. A watcher that has fired or
    /// never existed is no error; the readcancel event says how many live watchers the step ended.</summary>
    internal sealed class CancelReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public CancelReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (DlcChecks.CheckCancelRead(args) is { } refusal)
                throw new ArgumentException(refusal);
            var count = 0;
            foreach (var watcher in runner.gameObject.GetComponents<ReadWatcher>())
                if (watcher.Signal == args[0] && watcher.Cancel())
                    count++;
            foreach (var timer in runner.gameObject.GetComponents<SignalAfterWatcher>())
                if (timer.Signal == args[0] && timer.Cancel())
                    count++;
            runner.Events.Write("readcancel", ("signal", args[0]), ("count", count.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>signal-after timers signal: finishes at once. A watcher raises the signal (and binds it to the timer, as wait-read
    /// does) once `timers` timers of play passed since the step, with no read: the bound of a wait whose read may never match.
    /// cancel-read ends it like a wait-read watcher.</summary>
    internal sealed class SignalAfterVerb : Verb
    {
        private readonly PlanRunner runner;

        public SignalAfterVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (DlcChecks.CheckSignalAfter(args) is { } refusal)
                throw new ArgumentException(refusal);
            runner.gameObject.AddComponent<SignalAfterWatcher>().Init(runner, VerbArgs.Int("timers", args[0]), args[1]);
        }
    }

    internal sealed class SignalAfterWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private string signal;
        private int due = -1, timers;
        private bool over;

        public string Signal => signal;

        public bool Cancel()
        {
            if (over)
                return false;
            over = true;
            Destroy(this);
            return true;
        }

        public void Init(PlanRunner runner, int timers, string signal)
        {
            this.runner = runner;
            this.timers = timers;
            this.signal = signal;
        }

        private void Update()
        {
            if (over || runner == null || !Mp.Playing())
                return;
            var timer = Mp.Timer();
            if (due < 0)
                due = timer + timers;
            if (timer < due)
                return;
            over = true;
            var text = timer.ToString(CultureInfo.InvariantCulture);
            runner.Events.Write("signalafter", ("signal", signal), ("timers", timers.ToString(CultureInfo.InvariantCulture)), ("timer", text));
            runner.Signal(signal);
            runner.Bind(signal, text);
            Destroy(this);
        }
    }

    internal sealed class ReadWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private string key, subject, expected, signal;
        private bool over;

        /// <summary>The signal the watcher raises.</summary>
        public string Signal => signal;

        /// <summary>Ends the watcher at once (Destroy takes effect after the frame's Update calls); true when it was still
        /// live.</summary>
        public bool Cancel()
        {
            if (over)
                return false;
            over = true;
            Destroy(this);
            return true;
        }

        public void Init(PlanRunner runner, string key, string subject, string expected, string signal)
        {
            this.runner = runner;
            this.key = key;
            this.subject = subject;
            this.expected = expected;
            this.signal = signal;
        }

        private void Update()
        {
            if (over || runner == null || !Mp.Playing())
                return;
            var read = DlcReads.Read(key, subject);
            if (!DlcChecks.ReadHolds(expected, read))
                return;
            over = true;
            var timer = Mp.Timer().ToString(CultureInfo.InvariantCulture);
            runner.Events.Write("readmatch", ("key", key), ("subject", subject), ("value", read), ("signal", signal),
                ("timer", timer));
            runner.Signal(signal);
            runner.Bind(signal, timer);
            Destroy(this);
        }
    }

    /// <summary>queue-incident factionId mapId delayTicks IncidentDef (R1 lane I2): queues the incident for the map in
    /// the faction's own queue through the client's debug-only synced QueuedIncidentDebug.QueueIncident, so every PC
    /// queues the same entry (the game has no synced way, and a local Add desyncs). The command is a world command: its
    /// fire tick is the world's TicksGame plus the delay, which the client's Add prefix moves onto the map's clock. The
    /// step checks the def, the map and the faction's queue on this PC, writes queueincident with the queue's entry
    /// count before the send, and finishes once sent. The read key queue judges the effect.</summary>
    internal sealed class QueueIncidentVerb : Verb
    {
        private readonly PlanRunner runner;

        public QueueIncidentVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("queue-incident needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckQueueIncident(args) is { } refusal)
                throw new ArgumentException(refusal);
            var factionId = VerbArgs.Int("faction id", args[0]);
            var mapId = VerbArgs.Int("map id", args[1]);
            var delay = VerbArgs.Int("delay", args[2]);
            var def = DefDatabase<IncidentDef>.GetNamedSilentFail(args[3]);
            if (def == null)
                throw new ArgumentException("queue-incident: no incident def is named '" + args[3] + "'");
            PodArgs.FindMap(mapId);
            var entries = Mp.QueuedIncidents(factionId);
            if (entries == null)
                throw new InvalidOperationException("queue-incident: faction " + args[0] + " has no queue in the faction data");
            runner.Events.Write("queueincident", ("faction", args[0]), ("map", args[1]), ("delay", args[2]),
                ("def", def.defName), ("before", DevAction.Id(entries.Count)));
            Mp.QueueIncident(factionId, mapId, delay, def);
        }
    }

    /// <summary>harbinger-check (R-INCIDENT-ROUTE): makes the world's next tick run its harbinger tree check
    /// (Mp.ForceHarbingerCheck, a synced, debug-only world command that runs on every PC). The check itself runs in the
    /// world's tick under the spectator, as in play. Writes harbingercheck with the timer, before the send.</summary>
    internal sealed class HarbingerCheckVerb : Verb
    {
        private readonly PlanRunner runner;

        public HarbingerCheckVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("harbinger-check needs a playing client, state is " + Mp.ClientState());
            runner.Events.Write("harbingercheck", ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            Mp.ForceHarbingerCheck();
        }
    }

    /// <summary>pit-collapse thingId: begins the collapse of the pit gate (Mp.BeginPitGateCollapse), which is a synced,
    /// debug-only call and so runs on every PC. Writes pitcollapse with the thing and the timer, before the send.
    /// </summary>
    internal sealed class PitCollapseVerb : Verb
    {
        private readonly PlanRunner runner;

        public PitCollapseVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("pit-collapse needs a playing client, state is " + Mp.ClientState());
            var id = VerbArgs.Int("thing id", args[0]);
            runner.Events.Write("pitcollapse", ("thing", args[0]), ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            Mp.BeginPitGateCollapse(id);
        }
    }

    /// <summary>The values of DlcChecks.ReadKeys as this PC sees them. Each reads state and draws nothing; a missing
    /// thing, pawn, zone or faction reads as a fixed word (gone, none), never as an exception.</summary>
    internal static class DlcReads
    {
        public static string Read(string key, string subject)
        {
            switch (key)
            {
                case "anomaly-level":
                    return Find.Anomaly == null ? "none" : Find.Anomaly.LevelDef.defName;
                case "forage":
                case "dig":
                {
                    var pawn = FindAnyThing(Int(subject)) as Pawn;
                    if (pawn?.playerSettings == null)
                        return "none";
                    return Bool(key == "forage" ? pawn.playerSettings.animalForage : pawn.playerSettings.animalDig);
                }
                case "thing-cell":
                {
                    var thing = FindAnyThing(Int(subject));
                    return thing?.MapHeld == null ? "gone" : DevAction.CellText(thing.PositionHeld);
                }
                case "map-held":
                {
                    var map = FindAnyThing(Int(subject))?.MapHeld;
                    return map == null ? "none" : DevAction.Id(map.uniqueID);
                }
                case "window":
                {
                    var count = 0;
                    foreach (var window in Find.WindowStack.Windows)
                        if (window.GetType().Name == subject)
                            count++;
                    return DevAction.Id(count);
                }
                case "ransom-letters":
                {
                    var id = Int(subject);
                    var count = 0;
                    foreach (var letter in RansomLetters())
                        if (letter.kidnapped != null && letter.kidnapped.thingIDNumber == id)
                            count++;
                    return DevAction.Id(count);
                }
                case "ransom-target":
                {
                    var letters = RansomLetters();
                    var n = Int(subject);
                    if (n > letters.Count)
                        return "none";
                    var kidnapped = letters[n - 1].kidnapped;
                    return kidnapped == null ? "none" : DevAction.Id(kidnapped.thingIDNumber);
                }
                case "goodwill":
                {
                    var colon = subject.IndexOf(':');
                    var a = FactionById(Int(subject.Substring(0, colon)));
                    var b = FactionById(Int(subject.Substring(colon + 1)));
                    return a == null || b == null || a == b ? "none" : DevAction.Id(a.GoodwillWith(b));
                }
                case "world-ticks":
                    return DevAction.Id(Find.TickManager.TicksGame) + "/" + DevAction.Id(Mp.WorldTicks());
                case "growth-session":
                {
                    var pawn = FindAnyThing(Int(subject)) as Pawn;
                    return pawn != null && Mp.HasGrowthSession(pawn) ? "1" : "0";
                }
                case "growth-option":
                    return Mp.GrowthWindowOption(FindAnyThing(Int(subject)) as Pawn);
                case "fish-pause":
                {
                    var zone = FishingZone(Int(subject));
                    return zone == null
                        ? "none"
                        : Bool(zone.pausedDueToResourceCount) + "/" + DevAction.Id(zone.lastPauseCheckTicks);
                }
                case "quests":
                {
                    var count = 0;
                    foreach (var quest in Find.QuestManager.QuestsListForReading)
                        if (quest?.root != null && quest.root.defName == subject)
                            count++;
                    return DevAction.Id(count);
                }
                case "unsafe-actions":
                    return Mp.UnsafeActionsAllowed() ? "on" : "off";
                case "refusals":
                {
                    var watch = ErrorWatch.Instance;
                    return watch == null ? "none" : DevAction.Id(watch.RefusalCount(subject));
                }
                case "cancels":
                {
                    var watch = ErrorWatch.Instance;
                    return watch == null ? "none" : DevAction.Id(watch.MarkLineCount(DlcChecks.CancelLine(subject)));
                }
                case "job-count":
                {
                    var count = 0;
                    foreach (var map in Find.Maps)
                        foreach (var pawn in map.mapPawns.AllPawnsSpawned)
                            if (HasJob(pawn, subject))
                                count++;
                    return DevAction.Id(count);
                }
                case "pawn-job":
                {
                    // One pawn's current job and queued jobs of the def: 0 for a thing no map holds, none for a thing
                    // that is no pawn (a bad subject differs from a quiet pawn).
                    var (pawnId, jobDef) = DlcChecks.ParseIdDef(key, subject);
                    // The thing is found once and kept: a watcher reads this every frame, and the search walks every map.
                    // The kept pawn is dropped when it is Destroyed, when it is not this id or when the game was reloaded.
                    var game = Current.Game;
                    if (jobPawnGame != game || jobPawnId != pawnId || jobPawn == null || jobPawn.Destroyed)
                    {
                        var found = FindAnyThing(pawnId);
                        jobPawn = found as Pawn;
                        jobPawnId = pawnId;
                        jobPawnGame = game;
                        if (jobPawn == null)
                            return found == null ? "0" : "none";
                    }

                    return DevAction.Id(JobCount(jobPawn, jobDef));
                }
                case "queue":
                {
                    // spectator reads the spectator faction's queue on this PC; none outside a multifaction game
                    DlcChecks.ParseQueueSubject(subject, out var faction, out var def);
                    var factionId = faction ?? Mp.SpectatorFactionIdOrNull();
                    if (factionId == null)
                        return "none";
                    var entries = Mp.QueuedIncidents(factionId.Value);
                    return entries == null ? "none" : DlcChecks.QueueText(entries, def);
                }
                case "queue-fire":
                {
                    DlcChecks.ParseQueueSubject(subject, out var fireFaction, out var fireDef);
                    if (fireFaction == null || fireDef == null)
                        return "none";
                    var queued = Mp.QueuedIncidents(fireFaction.Value);
                    return queued == null ? "none" : DlcChecks.QueueFireText(queued, fireDef);
                }
                case "route-cursor":
                    return Mp.IncidentRouteCursorText();
                case "map-ticks":
                {
                    var ticks = Mp.TickableTicks(Int(subject));
                    return ticks < 0 ? "gone" : DevAction.Id(ticks);
                }
                case "history-letters":
                {
                    // The entries expect-news view reads, through the same enumeration.
                    var count = 0;
                    foreach (var item in Mp.HistoryView())
                        if (item != null && WorldNewsDigest.NewsFactsOf(item) is { Kind: ArchiveKind.Letter } facts &&
                            facts.LetterDef == subject)
                            count++;
                    return DevAction.Id(count);
                }
                case "pit-stage":
                {
                    // The collapse of the pit gate: gone (missing, or on no map), none (no pit gate), idle (not
                    // collapsing), else the stage. The stage is read on the gate's map clock: collapseTick was set on
                    // that clock, and PitGate.CollapseStage would read the world clock here, outside any map context.
                    var thing = FindAnyThing(Int(subject));
                    if (thing == null)
                        return "gone";
                    if (thing is not PitGate gate)
                        return "none";
                    if (!gate.IsCollapsing)
                        return "idle";
                    var ticks = gate.Map == null ? -1 : Mp.MapTicks(gate.Map);
                    if (ticks < 0)
                        return "gone";
                    return DevAction.Id(DlcChecks.PitStage(Mp.PitCollapseTick(gate), ticks));
                }
                case "archive-letters":
                {
                    // The letters of the def in the faction's archive as this PC holds it (the entries expect-archive
                    // counts), so a role can read another colony's letter that its own History view never lists.
                    var (factionId, letterDef) = DlcChecks.ParseIdDef(key, subject);
                    var archive = Mp.FactionArchive(factionId);
                    if (archive == null)
                        return "none";
                    var count = 0;
                    foreach (var item in archive.ArchivablesListForReading)
                        if (item != null && WorldNewsDigest.NewsFactsOf(item) is { Kind: ArchiveKind.Letter } facts &&
                            facts.LetterDef == letterDef)
                            count++;
                    return DevAction.Id(count);
                }
                case "thing-count":
                {
                    // The spawned things of the def on the map: none without the map or the def. R-MONO3 watches for
                    // the pit gate that the PitGate incident's spawner makes 5,000 to 20,000 ticks later.
                    var (mapId, defName) = DlcChecks.ParseIdDef(key, subject);
                    var def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    Map map = null;
                    foreach (var m in Find.Maps)
                        if (m.uniqueID == mapId)
                            map = m;
                    if (def == null || map == null)
                        return "none";
                    var count = 0;
                    foreach (var thing in map.listerThings.ThingsOfDef(def))
                        if (thing.Spawned)
                            count++;
                    return DevAction.Id(count);
                }
                case "caravans":
                    return Mp.CaravanCount();
                case "caravan-of":
                    return Mp.CaravanOfPawn(FindAnyThing(Int(subject)) as Pawn);
                case "transfer-count":
                    return Mp.TransferCountOf(Int(subject));
                case "has-quest":
                {
                    var pawn = FindAnyThing(Int(subject)) as Pawn;
                    return pawn == null || pawn.mindState == null ? "none" : Bool01(pawn.mindState.hasQuest);
                }
                case "name-state":
                    return NameStateOf(FindAnyThing(Int(subject)) as Pawn);
                case "newborns":
                    return DevAction.Id(AwaitingName(Int(subject)).Count);
                case "naming-near":
                {
                    var pawn = FindAnyThing(Int(subject)) as Pawn;
                    var map = pawn == null ? null : pawn.MapHeld;
                    return pawn == null ? "none" : DlcChecks.NamingNear(pawn.babyNamingDeadline,
                        map == null ? -1 : Mp.MapTicks(map));
                }
                case "trade-sessions":
                    return Mp.TradeSessionCount();
                case "traders":
                    return Mp.TraderCount(Int(subject));
                case "map-condition":
                {
                    // 1 when the game condition of the def is active on the map's own manager, 0 when it is not, none
                    // without the map or the def. R-DBGT3 reads where a debug "Add Game Condition" landed.
                    var (mapId, defName) = DlcChecks.ParseIdDef(key, subject);
                    var def = DefDatabase<GameConditionDef>.GetNamedSilentFail(defName);
                    Map map = null;
                    foreach (var m in Find.Maps)
                        if (m.uniqueID == mapId)
                            map = m;
                    if (def == null || map == null)
                        return "none";
                    return Bool01(map.gameConditionManager.ConditionIsActive(def));
                }
                case "once-fired":
                    return Mp.OnceFiredText(subject);
                case "home-age":
                    return Mp.HomeAgeText(subject);
                case "free-colonists":
                    return Mp.FreeColonistsText(subject);
                case "home-extreme":
                    return Mp.HomeExtremeText(subject);
                case "empire-hostile":
                    return Mp.EmpireHostileText(subject);
                case "empire-favor":
                    return Mp.EmpireFavorText();
                case "title-holders":
                    return Mp.TitleHoldersText(subject);
                case "quest-owner":
                    return Mp.QuestOwnerText(subject);
                case "quest-handed":
                    return Mp.QuestHandedText(subject);
                case "quest-offer-left":
                    return Mp.QuestOfferLeftText(subject);
                case "quest-state":
                    return Mp.QuestStateText(subject);
                case "quest-verdict":
                    return Mp.QuestVerdictText(subject);
                case "quest-cooldown":
                    return Mp.QuestCooldownText(subject);
                case "quest-weight":
                    return Mp.QuestWeightText(subject);
                case "epic-open":
                    return Mp.EpicOpenText(subject);
                case "epic-gate-last":
                    return Mp.EpicGateLastText(subject);
                case "colony-stamp":
                    return Mp.ColonyStampText(subject);
                case "claims":
                    return Mp.ClaimsText();
                case "claim-reason":
                    return Mp.ClaimReasonText(Int(subject));
                case "letter-text":
                case "letter-note":
                case "letter-from":
                    return Mp.GiftLetterText(Int(subject), key);
                case "viewers":
                    // The players this PC counts as looking at the map (what the PlayerCount command moves), none without the map.
                    return Mp.ViewerCount(Int(subject));
                case "current-map":
                    // The map the reloaded game points at (and whether the planet is shown), before any view step.
                    return Mp.CurrentMapText();
                case "own-faction":
                    // The faction id this PC's player holds as the server last set it (the session's), -1 outside a session.
                    return Mp.MyFactionId().ToString(System.Globalization.CultureInfo.InvariantCulture);
                // v0.1.3 rows A, held caravans (A5): pure reads, HeldReads.cs
                case "held-active":
                    return Mp.HeldActive();
                case "held-objects":
                    return Mp.HeldObjects();
                case "held-maps":
                    return Mp.HeldMapsText();
                case "caravan-pos":
                    return Mp.CaravanPos(Int(subject));
                case "caravan-food":
                    return Mp.CaravanFood(Int(subject));
                case "caravan-health":
                    return Mp.CaravanHealth(Int(subject));
                case "caravan-rot":
                    return Mp.CaravanRot(Int(subject));
                case "pods-progress":
                    return Mp.PodsProgress();
                case "pods-state":
                    return Mp.PodsState();
                case "caravan-path":
                    return Mp.CaravanPath(Int(subject));
                case "caravan-rest":
                    return Mp.CaravanRest(Int(subject));
                case "caravan-rotting":
                    return Mp.CaravanRotting(Int(subject));
                case "colonists":
                    return Mp.ColonistCount(Int(subject));
                case "storyteller-def":
                    return Mp.StorytellerDefText(subject);
                case "difficulty-def":
                    return Mp.DifficultyDefText(subject);
                case "dial":
                    return Mp.DialText(subject);
                case "dial-line":
                    return Mp.DialLineText(subject, hash: false);
                case "dial-hash":
                    return Mp.DialLineText(subject, hash: true);
                case "comps":
                    return Mp.CompsText(subject);
                case "cooldown-left":
                    return Mp.CooldownLeftText(subject);
                case "last-change":
                    return Mp.LastChangeText(subject);
                case "difficulty-mode":
                    return Mp.DifficultyModeText();
                case "same-difficulty":
                    return Mp.SameDifficultyText(subject);
                case "difficulty-aliases":
                    return Mp.DifficultyAliasesText();
                case "colonies":
                    return Mp.ColoniesText();
                case "threat-ratio":
                    return Mp.ThreatRatioText(subject);
                case "dont-sync":
                    return Mp.DontSyncText();
                case "threat-points":
                    return Mp.ThreatPointsText(subject, probe: false);
                case "threat-probe":
                    return Mp.ThreatPointsText(subject, probe: true);
                // v0.1.3 quests for the owning colony (R-QCTX1): the recorder's notes, QuestContextVerbs.cs
                case "quest-gen-faction":
                    return Mp.QuestGenFactionText(subject);
                case "quest-gen-mode":
                    return Mp.QuestGenModeText(subject);
                case "quest-gen-spectator":
                    return Mp.QuestGenSpectatorText();
                case "quest-gen-story":
                    return Mp.QuestGenStoryText();
                case "quest-gen-story-spectator":
                    return Mp.QuestGenStorySpectatorText();
                // v0.1.3 colony sitter rows (SitterVerbs.cs): pure reads
                case "sitters":
                    return Mp.SittersText();
                case "sitting":
                    return Mp.SittingText();
                case "pawn-alive":
                    return Mp.PawnAliveText(Int(subject));
                case "sitter-guards":
                    return Mp.SitterGuardsText();
                case "sitter-refusals":
                {
                    var watch = ErrorWatch.Instance;
                    return watch == null ? "none" : DevAction.Id(watch.SitterRefusalCount(subject));
                }
                case "map-size":
                {
                    foreach (var m in Find.Maps)
                        if (m.uniqueID == Int(subject))
                            return m.Size.x.ToString(System.Globalization.CultureInfo.InvariantCulture) + "x" +
                                   m.Size.z.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return "none";
                }
                case "log-warnings":
                {
                    var watch = ErrorWatch.Instance;
                    return watch == null ? "none" : DevAction.Id(watch.LogWarningCount(subject));
                }
                case "sitter-messages":
                    return Mp.SitterMessagesText();
                case "chat-lines":
                    return Mp.ChatLinesText(subject);
                case "patch":
                    return Mp.PatchText(subject);
                case "ritual-gaps":
                    return Mp.RitualGapsText(subject, count: false);
                case "ritual-gap-count":
                    return Mp.RitualGapsText(subject, count: true);
                case "colony-ticks":
                    return Mp.ColonyTicksText(subject);
                case "repair-phase":
                    return Mp.RepairPhaseText(Int(subject));
                case "ritual-age":
                    return Mp.RitualAgeText(subject, corpse: false);
                case "ritual-corpse-age":
                    return Mp.RitualAgeText(subject, corpse: true);
                case "clock-gap":
                    return Mp.ClockGapText(Int(subject));
                case "ritual-corpse-skew":
                    return RitualRows.SkewText(Mp.RitualAgeText(subject, corpse: true));
                case "scanner-signal":
                    return Mp.ScannerSignalText(Int(subject));
                case "orbit-launch":
                    return Mp.OrbitLaunchText(Int(subject));
                case "orbit-possible":
                    return OrbitRows.PossibleText(Mp.OrbitLaunchText(Int(subject)));
                case "launch-state":
                    return Mp.LaunchStateText(Int(subject));
                case "colony-pawns":
                    return Mp.ColonyPawnsText(subject);
                case "creation-refused":
                    return Mp.CreationRefusedText(subject);
                case "pocket-speed":
                    return Mp.PocketSpeedText();
                case "pocket-clock":
                    return Mp.PocketClockText();
                case "pocket-count":
                    return Mp.PocketCountText();
                case "next-map-id":
                    return Mp.NextMapIdText();
                case "portal-gap":
                    return Mp.PortalGapText(Int(subject));
                case "portal-move":
                    return Mp.PortalMoveText();
                case "portal-raw":
                    return Mp.PortalRawText();
                case "vat-state":
                    return Mp.VatStateText(Int(subject));
                case "vat-occupied":
                    return Mp.VatOccupiedText(Int(subject));
                default:
                    return "unknown key " + key;
            }
        }

        /// <summary>The name state of the pawn (DlcChecks.NameState): the placeholder is the translated game word, none
        /// for a missing pawn.</summary>
        public static string NameStateOf(Pawn pawn)
        {
            if (pawn == null)
                return "none";
            var triple = pawn.Name as NameTriple;
            return DlcChecks.NameState(pawn.Name != null, triple != null, triple == null ? "" : triple.First ?? "",
                DlcChecks.BabyNameKey.Translate().CapitalizeFirst().ToString(), pawn.Dead);
        }

        /// <summary>The spawned pawns of the map that still await a name: a naming deadline of 0 or more. The mod
        /// clears the deadline when the baby is named, so a baby leaves this list the moment it has its name.</summary>
        public static List<Pawn> AwaitingName(int mapId)
        {
            var list = new List<Pawn>();
            foreach (var map in Find.Maps)
                if (map.uniqueID == mapId)
                    foreach (var pawn in map.mapPawns.AllPawnsSpawned)
                        if (pawn.babyNamingDeadline >= 0)
                            list.Add(pawn);
            return list;
        }

        /// <summary>The thing with the id: on a map (spawned or held, ThingOwnerUtility.GetAllThingsRecursively), in a
        /// caravan, or a world pawn; null when none holds it.</summary>
        public static Thing FindAnyThing(int id)
        {
            var list = new List<Thing>();
            foreach (var map in Find.Maps)
            {
                list.Clear();
                ThingOwnerUtility.GetAllThingsRecursively(map, list);
                foreach (var thing in list)
                    if (thing.thingIDNumber == id)
                        return thing;
            }
            foreach (var caravan in Find.WorldObjects.Caravans)
            {
                list.Clear();
                ThingOwnerUtility.GetAllThingsRecursively(caravan, list);
                foreach (var thing in list)
                    if (thing.thingIDNumber == id)
                        return thing;
            }
            foreach (var pawn in Find.WorldPawns.AllPawnsAliveOrDead)
                if (pawn.thingIDNumber == id)
                    return pawn;
            return null;
        }

        /// <summary>The ransom demands of every faction archive, each once, oldest (lowest letter id) first.</summary>
        public static List<ChoiceLetter_RansomDemand> RansomLetters()
        {
            var byId = new SortedDictionary<int, ChoiceLetter_RansomDemand>();
            foreach (var entry in Mp.FactionArchives())
            {
                if (entry.Value == null)
                    continue;
                foreach (var item in entry.Value.ArchivablesListForReading)
                    if (item is ChoiceLetter_RansomDemand letter)
                        byId[letter.ID] = letter;
            }
            return new List<ChoiceLetter_RansomDemand>(byId.Values);
        }

        /// <summary>The fishing zone with the id on any map, in the map's zone manager or a faction's.</summary>
        public static Zone_Fishing FishingZone(int id)
        {
            foreach (var map in Find.Maps)
            {
                foreach (var zone in map.zoneManager.AllZones)
                    if (zone.ID == id && zone is Zone_Fishing fishing)
                        return fishing;
                foreach (var entry in Mp.FactionZones(map))
                    foreach (var zone in entry.Value.AllZones)
                        if (zone.ID == id && zone is Zone_Fishing fishing)
                            return fishing;
            }
            return null;
        }

        /// <summary>The pawn's current job or a queued one is of the job def.</summary>
        private static bool HasJob(Pawn pawn, string jobDef)
        {
            if (pawn.jobs == null)
                return false;
            if (pawn.CurJobDef?.defName == jobDef)
                return true;
            foreach (var queued in pawn.jobs.jobQueue)
                if (queued.job?.def?.defName == jobDef)
                    return true;
            return false;
        }

        /// <summary>How many of the pawn's current job and queued jobs are of the job def.</summary>
        private static Pawn jobPawn;
        private static int jobPawnId;
        private static Game jobPawnGame;

        private static int JobCount(Pawn pawn, string jobDef)
        {
            if (pawn.jobs == null)
                return 0;
            var count = pawn.CurJobDef?.defName == jobDef ? 1 : 0;
            foreach (var queued in pawn.jobs.jobQueue)
                if (queued.job?.def?.defName == jobDef)
                    count++;
            return count;
        }

        private static Faction FactionById(int id)
        {
            foreach (var faction in Find.FactionManager.AllFactions)
                if (faction.loadID == id)
                    return faction;
            return null;
        }

        private static int Int(string text) => VerbArgs.Int("subject", text);

        private static string Bool(bool value) => value ? "true" : "false";

        private static string Bool01(bool value) => value ? "1" : "0";
    }

    /// <summary>view-map mapId [x,z]: the player's own map switch. It jumps the camera to the cell (the map's center
    /// without one) through CameraJumper.TryJump, which leaves the world view, sets Current.Game.CurrentMap (the switch
    /// that sends the usual PlayerCount command) and centers the camera.</summary>
    internal sealed class ViewMapVerb : Verb
    {
        private readonly PlanRunner runner;

        public ViewMapVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("view-map needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckViewMap(args) is { } refusal)
                throw new ArgumentException(refusal);
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            var cell = map.Center;
            if (args.Count == 2)
            {
                var parts = args[1].Split(',');
                cell = new IntVec3(VerbArgs.Int("x", parts[0]), 0, VerbArgs.Int("z", parts[1]));
            }
            if (!cell.InBounds(map))
                throw new ArgumentException("view-map: the cell " + DevAction.CellText(cell) + " is outside map " +
                                            args[0]);
            CameraJumper.TryJump(new GlobalTargetInfo(cell, map));
            if (Find.CurrentMap != map)
                Current.Game.CurrentMap = map;
            runner.Events.Write("viewmap", ("map", args[0]), ("cell", DevAction.CellText(cell)));
        }
    }

    /// <summary>bind-thing name ThingDefName mapId [newest|oldest]: binds $name to the thing id of the newest (highest
    /// thingIDNumber, the default) or oldest spawned thing of the def on the map and writes bind. Throws when there is
    /// none. The seed recipe names the child, the animal and the monolith with it.</summary>
    internal sealed class BindThingVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindThingVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("bind-thing needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckBindThing(args) is { } refusal)
                throw new ArgumentException(refusal);
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(args[1]);
            if (def == null)
                throw new ArgumentException("bind-thing: no thing def is named '" + args[1] + "'");
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[2]));
            var ids = new List<int>();
            foreach (var thing in map.listerThings.ThingsOfDef(def))
                if (thing.Spawned)
                    ids.Add(thing.thingIDNumber);
            var picked = DlcChecks.PickThing(ids, args.Count < 4 || args[3] == "newest");
            if (picked == null && args.Count == 5)
            {
                runner.Events.Write("bindmiss", ("name", args[0]), ("def", args[1]), ("map", args[2]));
                runner.Bind(args[0], DlcChecks.MissId);
                return;
            }
            if (picked == null)
                throw new InvalidOperationException("bind-thing: no spawned " + args[1] + " on map " + args[2]);
            runner.Bind(args[0], DevAction.Id(picked.Value));
        }
    }

    // ---- Task 6: the drive verbs. Each needs a playing client and runs in the driver's Update, outside ticks and
    // commands, so the mod's interface patches see a player's click. ----

    internal static class Drive
    {
        public static void NeedPlaying(string verb, IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException(verb + " needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckDrive(verb, args) is { } refusal)
                throw new ArgumentException(refusal);
        }

        /// <summary>The spawned thing with the id on any map; throws when none.</summary>
        public static Thing SpawnedThing(string verb, string id)
        {
            var thing = PodArgs.FindThingOnAnyMap(VerbArgs.Int("thing id", id), out _);
            if (thing == null || !thing.Spawned)
                throw new InvalidOperationException(verb + ": no spawned thing " + id);
            return thing;
        }

        public static Pawn SpawnedPawn(string verb, string id) =>
            SpawnedThing(verb, id) as Pawn ?? throw new InvalidOperationException(verb + ": thing " + id + " is no pawn");

        /// <summary>Makes the thing's map the current map (the player's own switch), as stockpile does.</summary>
        public static void ViewMapOf(Thing thing)
        {
            if (Current.Game.CurrentMap != thing.Map)
                Current.Game.CurrentMap = thing.Map;
        }

        /// <summary>The commands among the thing's gizmos with the thing selected alone, as the player sees them.
        /// </summary>
        public static List<Command> Commands(Thing thing)
        {
            ViewMapOf(thing);
            Find.Selector.ClearSelection();
            Find.Selector.Select(thing, playSound: false, forceDesignatorDeselect: false);
            var list = new List<Command>();
            foreach (var gizmo in thing.GetGizmos())
                if (gizmo is Command command)
                    list.Add(command);
            return list;
        }

        /// <summary>The commands' labels as the player reads them. Command.LabelCap is a string, null for a command
        /// without a label (Command.cs:65-67), so a null reads as "".</summary>
        public static List<string> Labels(List<Command> commands)
        {
            var labels = new List<string>();
            foreach (var command in commands)
                labels.Add(command.LabelCap ?? "");
            return labels;
        }

        /// <summary>The index of the one command among the thing's commands that the gizmo word names (a label word,
        /// or DlcChecks.TargeterWord for the Command_Action whose icon is the thing's own targeting icon), or -1 with
        /// the refusal. The targeter word needs a thing that is an ITargetingSource with a loaded icon; any other
        /// thing fails the step (DlcChecks.TargeterFlags).</summary>
        public static int FindCommand(string verb, Thing thing, List<Command> commands, string word,
            out string refusal)
        {
            var targeter = new List<bool>();
            if (word == DlcChecks.TargeterWord)
            {
                if (!(thing is ITargetingSource source))
                    throw new InvalidOperationException(verb + ": thing " + thing.thingIDNumber +
                                                        " is no targeting source, so " + word + " names no command");
                // Unity's == tells a missing texture; the shared helper then compares references.
                Texture icon = source.UIIcon;
                var icons = new List<Texture>();
                foreach (var command in commands)
                    icons.Add(command.GetType() == typeof(Command_Action) && command.icon != null ? command.icon : null);
                targeter = DlcChecks.TargeterFlags(icon == null ? null : icon, icons, (x, y) => x == y);
            }
            return DlcChecks.FindGizmo(Labels(commands), targeter, word, out refusal);
        }
    }

    /// <summary>animal-column forage|dig pawnId on|off: opens the Animals tab, takes its pawn table and calls the
    /// column worker's SetValue for the pawn (PawnColumnWorker_AnimalForage or _AnimalDig), the call a checkbox click
    /// makes. On 5707 that writes the pawn's setting on this PC only; 5708's L4 syncs it. When the tab has no table in
    /// batch mode the verb builds one with the tab's own CreateTable. The tab is closed afterwards.</summary>
    internal sealed class AnimalColumnVerb : Verb
    {
        private readonly PlanRunner runner;

        public AnimalColumnVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("animal-column", args);
            var pawn = Drive.SpawnedPawn("animal-column", args[1]);
            Drive.ViewMapOf(pawn);
            var button = DefDatabase<MainButtonDef>.GetNamedSilentFail("Animals")
                         ?? throw new InvalidOperationException("animal-column: no main button Animals");
            Find.MainTabsRoot.SetCurrentTab(button, false);
            var window = Find.MainTabsRoot.OpenTab?.TabWindow as MainTabWindow_PawnTable
                         ?? throw new InvalidOperationException("animal-column: the Animals tab did not open");
            var table = window.table ?? (window.table = window.CreateTable());
            var workerClass = args[0] == "forage" ? typeof(PawnColumnWorker_AnimalForage) : typeof(PawnColumnWorker_AnimalDig);
            PawnColumnDef column = null;
            foreach (var def in PawnTableDefOf.Animals.columns)
                if (def.workerClass == workerClass)
                    column = def;
            if (column == null || !(column.Worker is PawnColumnWorker_Checkbox worker))
                throw new InvalidOperationException("animal-column: the Animals table has no " + workerClass.Name);
            var value = args[2] == "on";
            worker.SetValue(pawn, value, table);
            Find.MainTabsRoot.EscapeCurrentTab(false);
            runner.Events.Write("animalcolumn", ("column", args[0]), ("pawn", args[1]), ("value", args[2]));
        }
    }

    /// <summary>fish-zone mapId cells: designates a fishing zone of up to that many cells through
    /// Designator_ZoneAdd_Fishing.DesignateMultiCell (a synced designator), on cells the designator accepts, grown
    /// from the first accepted water cell in cell index order over its cardinal neighbours. When the zone exists it
    /// sets "Pause when satisfied" through the field watch (Mp.SetFishingPause), waits until the flag reads true, binds
    /// $fishZone to the zone id and finishes. Throws when the Fishing research is not done or no cell is accepted.
    /// </summary>
    internal sealed class FishZoneVerb : Verb
    {
        private readonly PlanRunner runner;
        private Map map;
        private IntVec3 first;
        private Zone_Fishing zone;

        public FishZoneVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 60f;

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("fish-zone", args);
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            var most = VerbArgs.Int("cells", args[1]);
            if (ResearchProjectDefOf.Fishing == null || !ResearchProjectDefOf.Fishing.IsFinished)
                throw new InvalidOperationException("fish-zone needs the Fishing research done");
            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_ZoneAdd_Fishing();
            bool Accepts(IntVec3 c) => c.InBounds(map) && c.GetTerrain(map).IsWater &&
                                       designator.CanDesignateCell(c).Accepted;
            first = IntVec3.Invalid;
            foreach (var c in map.AllCells)
                if (Accepts(c))
                {
                    first = c;
                    break;
                }
            if (!first.IsValid)
                throw new InvalidOperationException("fish-zone: no cell of map " + args[0] + " accepts a fishing zone");
            var cells = new List<IntVec3> { first };
            var seen = new HashSet<IntVec3> { first };
            for (var i = 0; i < cells.Count && cells.Count < most; i++)
                foreach (var next in GenAdj.CardinalDirections)
                {
                    var c = cells[i] + next;
                    if (cells.Count >= most || !seen.Add(c) || !Accepts(c))
                        continue;
                    cells.Add(c);
                }
            Mp.RequireInterface("fishing zone designation");
            designator.DesignateMultiCell(cells);
            runner.Events.Write("fishzonesent", ("map", args[0]), ("cells", DevAction.Id(cells.Count)),
                ("first", DevAction.CellText(first)));
        }

        public override bool Poll()
        {
            if (zone == null)
            {
                zone = map.zoneManager.ZoneAt(first) as Zone_Fishing;
                if (zone == null)
                    return false;
                Mp.SetFishingPause(zone, true);
                return false;
            }
            if (!zone.pauseWhenSatisfied)
                return false;
            runner.Bind("fishZone", DevAction.Id(zone.ID));
            return true;
        }
    }

    /// <summary>fish-tab zoneId seconds: finishes at once. A watcher stands for "this player keeps the fishing tab of
    /// the zone open": every frame for that many seconds of real time it does to the zone what ITab_Fishing.FillTab
    /// does outside the GUI, reading PausedDueToResourceCount and calling RecheckPausedDueToResourceCount. Batch mode
    /// draws no tab. On 5708 L4's interface prefixes make both no-ops; on 5707 they rewrite the zone's flags on this PC
    /// only. It writes fishtabend when the time is up.</summary>
    internal sealed class FishTabVerb : Verb
    {
        private readonly PlanRunner runner;

        public FishTabVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("fish-tab", args);
            var zone = DlcReads.FishingZone(VerbArgs.Int("zone id", args[0]))
                       ?? throw new InvalidOperationException("fish-tab: no fishing zone " + args[0]);
            runner.gameObject.AddComponent<FishTabWatcher>().Init(runner, zone, VerbArgs.Int("seconds", args[1]));
        }
    }

    internal sealed class FishTabWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private Zone_Fishing zone;
        private float until;
        private int frames;

        public void Init(PlanRunner runner, Zone_Fishing zone, int seconds)
        {
            this.runner = runner;
            this.zone = zone;
            until = Time.realtimeSinceStartup + seconds;
        }

        private void Update()
        {
            if (runner == null)
                return;
            if (Time.realtimeSinceStartup >= until || zone.Map == null)
            {
                runner.Events.Write("fishtabend", ("zone", DevAction.Id(zone.ID)), ("frames", DevAction.Id(frames)));
                Destroy(this);
                return;
            }
            if (!Mp.Playing() || Mp.TickingOrExecuting() || !Mp.CanAct())
                return;
            _ = zone.PausedDueToResourceCount;
            zone.RecheckPausedDueToResourceCount();
            frames++;
        }
    }

    /// <summary>save-menu name: the Escape menu's save with that name (Mp.SaveFromMenu: the SaveGameWindow's Accept,
    /// bound by name). It writes savemenu with whether the replays folder holds name.zip 10 s later.</summary>
    internal sealed class SaveMenuVerb : Verb
    {
        private readonly PlanRunner runner;
        private string name;
        private float at;

        public SaveMenuVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("save-menu", args);
            name = args[0];
            Mp.SaveFromMenu(name);
            at = Time.realtimeSinceStartup;
        }

        public override bool Poll()
        {
            if (Time.realtimeSinceStartup - at < 10f)
                return false;
            runner.Events.Write("savemenu", ("name", name), ("file", Mp.ReplayFileExists(name) ? "yes" : "no"));
            return true;
        }
    }

    /// <summary>order-job pawnId JobDefName targetThingId: the player's order, pawn.jobs.TryTakeOrderedJob with a new
    /// job of the def on the target, from the interface (the mod syncs TryTakeOrderedJob).</summary>
    internal sealed class OrderJobVerb : Verb
    {
        private readonly PlanRunner runner;

        public OrderJobVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("order-job", args);
            var pawn = Drive.SpawnedPawn("order-job", args[0]);
            var def = DefDatabase<JobDef>.GetNamedSilentFail(args[1])
                      ?? throw new ArgumentException("order-job: no job def is named '" + args[1] + "'");
            var target = Drive.SpawnedThing("order-job", args[2]);
            Drive.ViewMapOf(pawn);
            var taken = pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(def, target), Verse.AI.JobTag.Misc);
            runner.Events.Write("orderjob", ("pawn", args[0]), ("job", args[1]), ("target", args[2]),
                ("taken", taken ? "true" : "false"));
        }
    }

    /// <summary>gizmo-click thingId labelWord|@targeter: selects the thing alone, finds the one command among its
    /// gizmos whose label holds the word (any case), or with @targeter the one whose icon is the thing's own targeting
    /// icon (none or two fail the step), fails when it is disabled, and calls ProcessInput, the click. A confirm it
    /// opens opens on this PC only.</summary>
    internal sealed class GizmoClickVerb : Verb
    {
        private readonly PlanRunner runner;

        public GizmoClickVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("gizmo-click", args);
            var thing = Drive.SpawnedThing("gizmo-click", args[0]);
            var commands = Drive.Commands(thing);
            var at = Drive.FindCommand("gizmo-click", thing, commands, args[1], out var refusal);
            if (at < 0)
                throw new InvalidOperationException("gizmo-click: " + refusal);
            var command = commands[at];
            if (command.Disabled)
                throw new InvalidOperationException("gizmo-click: " + command.LabelCap + " is disabled: " +
                                                    command.disabledReason);
            command.ProcessInput(Event.current ?? new Event());
            runner.Events.Write("gizmoclick", ("thing", args[0]), (EventLine.TextKey, command.LabelCap ?? ""));
        }
    }

    /// <summary>dialog-option windowType index: on the topmost open window of that type name, a Dialog_NodeTree
    /// activates the option of its current node (DiaOption.Activate, which the fork's persistent dialogs sync), and a
    /// Dialog_MessageBox runs button A (0) or B (1) and closes, as its click does. Fails when no such window or option
    /// is open.</summary>
    internal sealed class DialogOptionVerb : Verb
    {
        private readonly PlanRunner runner;

        public DialogOptionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("dialog-option", args);
            var index = VerbArgs.Int("option", args[1]);
            Window top = null;
            foreach (var window in Find.WindowStack.Windows)
                if (window.GetType().Name == args[0])
                    top = window;
            switch (top)
            {
                case null:
                    throw new InvalidOperationException("dialog-option: no open window " + args[0]);
                case Dialog_NodeTree tree:
                    if (tree.curNode == null || index >= tree.curNode.options.Count)
                        throw new InvalidOperationException("dialog-option: " + args[0] + " has no option " + args[1]);
                    tree.curNode.options[index].Activate();
                    break;
                case Dialog_MessageBox box:
                    var action = index == 0 ? box.buttonAAction : index == 1 ? box.buttonBAction : null;
                    if (index > 1 || index == 1 && box.buttonBText.NullOrEmpty())
                        throw new InvalidOperationException("dialog-option: " + args[0] + " has no button " + args[1]);
                    action?.Invoke();
                    box.Close();
                    break;
                default:
                    throw new InvalidOperationException("dialog-option: " + args[0] +
                                                        " is no Dialog_NodeTree or Dialog_MessageBox");
            }
            runner.Events.Write("dialogoption", ("window", args[0]), ("option", args[1]));
        }
    }

    /// <summary>expect-gizmo thingId labelWord|@targeter enabled|disabled|guarded|absent: reads the one command among
    /// the thing's gizmos (thing selected alone) that the word names, as gizmo-click finds it, and writes one check:
    /// absent when none, guarded when it is disabled with the tooltip of the thing's own guard (MONO-AWAKEN's for
    /// the monolith, DlcChecks.GuardIdFor; another entry's tooltip reads disabled), disabled
    /// when it is disabled for another reason, else enabled. `disabled` accepts guarded too. The text carries the
    /// command's label and reason, or the labels the thing offered when none matched. Two matches fail the check.
    /// </summary>
    internal sealed class ExpectGizmoVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectGizmoVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("expect-gizmo", args);
            var thing = Drive.SpawnedThing("expect-gizmo", args[0]);
            var commands = Drive.Commands(thing);
            var at = Drive.FindCommand("expect-gizmo", thing, commands, args[1], out var refusal);
            string state, detail;
            if (at >= 0)
            {
                var command = commands[at];
                var reason = command.disabledReason;
                var guardTooltip = Mp.UnsafeActionTooltip(DlcChecks.GuardIdFor(thing.GetType().Name));
                var guarded = command.Disabled && DlcChecks.IsGuardReason(reason, guardTooltip);
                state = DlcChecks.GizmoState(true, command.Disabled, guarded);
                detail = " '" + (command.LabelCap ?? "") + "'" +
                         (command.Disabled ? " (" + (reason ?? "no reason") + ")" : "");
            }
            else if (refusal != null && refusal.StartsWith("two", StringComparison.Ordinal))
            {
                Checks.Write(runner, "expect-gizmo", false, "thing " + args[0] + ": " + refusal);
                return;
            }
            else
            {
                state = DlcChecks.GizmoState(false, false);
                detail = " (" + refusal + ")";
            }
            Checks.Write(runner, "expect-gizmo", DlcChecks.GizmoMeets(args[2], state),
                "thing " + args[0] + " gizmo " + args[1] + ": expected " + args[2] + ", found " + state + detail);
        }
    }

    /// <summary>expect-option thingId pawnId labelWord live|dead|absent: builds the float menu a right click on the
    /// thing's cell makes for the pawn alone (FloatMenuMakerMap.GetOptions, the thing's map current), finds the one
    /// option whose label holds the word and writes one check: live when it has an action and is not disabled, dead
    /// otherwise, absent when none holds the word.</summary>
    internal sealed class ExpectOptionVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectOptionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("expect-option", args);
            var thing = Drive.SpawnedThing("expect-option", args[0]);
            var pawn = Drive.SpawnedPawn("expect-option", args[1]);
            Drive.ViewMapOf(thing);
            var options = FloatMenuMakerMap.GetOptions(new List<Pawn> { pawn }, thing.Position.ToVector3Shifted(),
                out _);
            var labels = new List<string>();
            foreach (var option in options)
                labels.Add(option.Label ?? "");
            var at = DlcChecks.MatchOne(labels, args[2], out var refusal);
            if (at < 0 && refusal != null && refusal.StartsWith("two", StringComparison.Ordinal))
            {
                Checks.Write(runner, "expect-option", false, "thing " + args[0] + ": " + refusal);
                return;
            }
            var state = at < 0
                ? DlcChecks.OptionState(false, false, false)
                : DlcChecks.OptionState(true, options[at].action != null, options[at].Disabled);
            Checks.Write(runner, "expect-option", state == args[3],
                "thing " + args[0] + " for pawn " + args[1] + " option " + args[2] + ": expected " + args[3] +
                ", found " + state);
        }
    }

    /// <summary>psychic-ritual spotThingId PsychicRitualDefName: the fork's synced PsychicRitualSession.CreateSession
    /// at the spot (its map made current first), then, once the session exists on the spot's map, its synced Start
    /// with the session's default role assignment. Writes psychicritual when Start is sent.</summary>
    internal sealed class PsychicRitualVerb : Verb
    {
        private readonly PlanRunner runner;
        private Map map;
        private string ritual;

        public PsychicRitualVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 60f;

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("psychic-ritual", args);
            var spot = Drive.SpawnedThing("psychic-ritual", args[0]);
            var def = DefDatabase<PsychicRitualDef>.GetNamedSilentFail(args[1])
                      ?? throw new ArgumentException("psychic-ritual: no psychic ritual def is named '" + args[1] + "'");
            map = spot.Map;
            ritual = args[1];
            if (Mp.HasPsychicRitualSession(map))
                throw new InvalidOperationException("psychic-ritual: map " + DevAction.Id(map.uniqueID) +
                                                    " already holds a psychic ritual session");
            Drive.ViewMapOf(spot);
            Mp.CreatePsychicRitualSession(def, spot);
        }

        public override bool Poll()
        {
            if (!Mp.StartPsychicRitualSession(map))
                return false;
            runner.Events.Write("psychicritual", ("ritual", ritual), ("map", DevAction.Id(map.uniqueID)));
            return true;
        }
    }

    // ---- plan U Task 6: the forge verbs. Each sends what a modified client could send while the server forbids the
    // action: the ordered job, from the interface, where the guards that grey out the gizmo and the option never run.
    // The cancel points (Client/Guardrails/UnsafeActionCancels.cs) then skip it on every PC inside the command. ----

    internal static class Forge
    {
        /// <summary>Orders the job of the def on the target for the pawn through pawn.jobs.TryTakeOrderedJob, called
        /// from the driver's Update (outside ticks and commands). The mod syncs that method (SyncMethods.cs:41), so the
        /// call is sent as a command and runs on every PC. Building_VoidMonolith.OrderActivation is no sync method and
        /// is never called here: it would run on this PC only. Writes forged; the effect is judged by later checks.
        /// </summary>
        public static void Order(PlanRunner runner, string verb, IReadOnlyList<string> args, JobDef def,
            Func<Thing, bool> fits, string what)
        {
            Drive.NeedPlaying(verb, args);
            if (def == null)
                throw new InvalidOperationException(verb + ": this game has no job def for a " + what);
            var pawn = Drive.SpawnedPawn(verb, args[0]);
            var target = Drive.SpawnedThing(verb, args[1]);
            if (!fits(target))
                throw new InvalidOperationException(verb + ": thing " + args[1] + " is no " + what);
            if (target.Map != pawn.Map)
                throw new InvalidOperationException(verb + ": the pawn " + args[0] + " and the " + what + " " + args[1] +
                                                    " are on different maps");
            Drive.ViewMapOf(pawn);
            pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(def, target), JobTag.Misc);
            runner.Events.Write("forged", ("verb", verb), ("pawn", args[0]), ("job", def.defName), ("target", args[1]),
                ("timer", DevAction.Id(Mp.Timer())));
        }
    }

    /// <summary>forge-pilot pawnId consoleId: the pilot console's float menu order (CompPilotConsole.
    /// CompFloatMenuOptions, CompPilotConsole.cs:344-347) without the option: TryTakeOrderedJob with a
    /// JobDefOf.PilotConsole job on the console. Cancel point C1 (GRAV-PILOT) skips it while the server forbids it.
    /// </summary>
    internal sealed class ForgePilotVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgePilotVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args) =>
            Forge.Order(runner, "forge-pilot", args, JobDefOf.PilotConsole,
                t => t.TryGetComp<CompPilotConsole>() != null, "pilot console");
    }

    /// <summary>forge-activate pawnId monolithId: the job vanilla's OrderActivation orders (Building_VoidMonolith.cs:
    /// 571-579): JobDefOf.ActivateMonolith with the monolith as its only target. Neither vanilla caller of 1.6.4871 sets
    /// an activation item (target B of JobDriver_ActivateMonolith), so neither does the verb. It sends the order
    /// through the ordered job sync; the Activate option and OrderForceTarget stay unused. Cancel point C2(b)
    /// (MONO-AWAKEN) skips it while the server forbids it and the next level is VoidAwakened.</summary>
    internal sealed class ForgeActivateVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeActivateVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args) =>
            Forge.Order(runner, "forge-activate", args, JobDefOf.ActivateMonolith, t => t is Building_VoidMonolith,
                "void monolith");
    }

    /// <summary>The maps a quest's parts name through their MapParent fields.</summary>
    internal static class QuestMaps
    {
        public static bool Names(Quest quest, int mapId)
        {
            foreach (var part in quest.PartsListForReading)
            {
                if (part == null)
                    continue;
                foreach (var field in part.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public |
                                                               BindingFlags.NonPublic))
                {
                    if (!typeof(MapParent).IsAssignableFrom(field.FieldType))
                        continue;
                    if (field.GetValue(part) is MapParent parent && parent.HasMap && parent.Map.uniqueID == mapId)
                        return true;
                }
            }
            return false;
        }
    }

    /// <summary>quest-clock root mapId signal: finishes at once. A watcher takes the first quest of the root that
    /// appears after the step, writes questclockstart with its id, its acceptanceExpireTick and the map's ticks, and
    /// when the quest's state becomes EndedOfferExpired writes questclockend with the map's ticks and one check event:
    /// the offer expired between two samples: the last sample with the offer open reads a tick below
    /// acceptanceExpireTick, the sample that sees it ended reads acceptanceExpireTick or later on the map's clock
    /// (DlcChecks.ClockHolds). A quest that ends another way writes a failed check. Either way it raises and binds the
    /// signal.</summary>
    internal sealed class QuestClockVerb : Verb
    {
        private readonly PlanRunner runner;

        public QuestClockVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("quest-clock needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckQuestClock(args) is { } refusal)
                throw new ArgumentException(refusal);
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[1]));
            var before = new HashSet<int>();
            foreach (var quest in Find.QuestManager.QuestsListForReading)
                before.Add(quest.id);
            runner.gameObject.AddComponent<QuestClockWatcher>().Init(runner, args[0], map, before, args[2]);
        }
    }

    /// <summary>The watcher keeps the quest's id and the map's id and looks both up again each frame: a reconnect
    /// after a server restart loads a new game, and a Quest or Map object from before it no longer changes.</summary>
    internal sealed class QuestClockWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private string root;
        private int mapId;
        private HashSet<int> before;
        private string signal;
        private int questId = -1;
        private int expire;
        private int lastOpen = -1;

        public void Init(PlanRunner runner, string root, Map map, HashSet<int> before, string signal)
        {
            this.runner = runner;
            this.root = root;
            mapId = map.uniqueID;
            this.before = before;
            this.signal = signal;
        }

        private static Map MapById(int id)
        {
            foreach (var m in Find.Maps)
                if (m.uniqueID == id)
                    return m;
            return null;
        }

        private static Quest QuestById(int id)
        {
            foreach (var q in Find.QuestManager.QuestsListForReading)
                if (q != null && q.id == id)
                    return q;
            return null;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing() || Find.QuestManager == null || Find.Maps == null)
                return;
            // The map is missing while a reload runs; the watcher waits for it.
            var map = MapById(mapId);
            if (map == null)
                return;
            if (questId < 0)
            {
                foreach (var q in Find.QuestManager.QuestsListForReading)
                {
                    if (q?.root == null || q.root.defName != root || before.Contains(q.id))
                        continue;
                    questId = q.id;
                    expire = q.acceptanceExpireTick;
                    lastOpen = Mp.MapTicks(map);
                    runner.Events.Write("questclockstart", ("quest", DevAction.Id(q.id)), ("root", root),
                        ("expire", DevAction.Id(expire)), ("mapticks", DevAction.Id(Mp.MapTicks(map))));
                    break;
                }
                return;
            }
            var quest = QuestById(questId);
            if (quest == null)
                return;
            if (!quest.State.ToString().StartsWith("Ended", StringComparison.Ordinal))
            {
                // The state and the clock are read in the same call, so no tick comes between them.
                lastOpen = Mp.MapTicks(map);
                return;
            }
            var end = Mp.MapTicks(map);
            var expired = quest.State == QuestState.EndedOfferExpired;
            runner.Events.Write("questclockend", ("quest", DevAction.Id(quest.id)), ("state", quest.State.ToString()),
                ("lastopen", DevAction.Id(lastOpen)), ("mapticks", DevAction.Id(end)));
            Checks.Write(runner, "quest-clock", expired && DlcChecks.ClockHolds(expire, lastOpen, end),
                DlcChecks.ClockText(root, quest.id, expire, lastOpen,
                    end) + (expired ? "" : " (state " + quest.State + ")"));
            var timer = Mp.Timer().ToString(CultureInfo.InvariantCulture);
            runner.Signal(signal);
            runner.Bind(signal, timer);
            Destroy(this);
        }
    }
}
