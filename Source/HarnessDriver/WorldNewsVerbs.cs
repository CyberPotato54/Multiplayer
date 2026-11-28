using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. This file reads RimWorld and Verse types and calls
    // Mp for the faction archives. The verbs and the digest field of the world news lane (design 8.2).

    /// <summary>expect-archive factionId kind target min [max] [since:tick]: counts the entries of the faction's archive
    /// of that kind (message, letter, dialog or any) whose look targets name the target (caravan:&lt;world object id&gt;,
    /// map:&lt;map uniqueID&gt;, thing:&lt;thingIDNumber&gt; or any), and with since only those whose
    /// IArchivable.CreatedTicksGame is at or after the tick, and writes one check event. It holds when the count lies in
    /// min to max. A missing archive counts 0 entries. A bad argument fails the step in Begin; a count never does.
    /// </summary>
    internal sealed class ExpectArchiveVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectArchiveVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-archive needs a playing client, state is " + Mp.ClientState());
            var check = ArchiveCheck.Parse(args);
            var archive = Mp.FactionArchive(check.FactionId);
            var count = 0;
            if (archive != null)
            {
                foreach (var item in archive.ArchivablesListForReading)
                {
                    if (item != null && ArchiveCheck.Matches(check, WorldNewsDigest.FactsOf(item)))
                        count++;
                }
            }
            var text = ArchiveCheck.Text(check, count) + (archive == null ? " (the faction has no archive)" : "");
            Checks.Write(runner, "expect-archive", ArchiveCheck.Holds(count, check.Min, check.Max), text);
        }
    }

    /// <summary>expect-news source kind match min [max]: counts the entries of this PC's History view (view: what the
    /// build's History tab lists, Mp.HistoryView) or of this PC's letter stack (stack) of that kind that fit the match
    /// (any, def:&lt;letter def&gt;, text:&lt;word&gt; or id:&lt;n&gt;) and writes one check event. It holds when the count
    /// lies in min to max. A bad argument fails the step in Begin; a count never does.</summary>
    internal sealed class ExpectNewsVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectNewsVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-news needs a playing client, state is " + Mp.ClientState());
            var check = ArchiveCheck.ParseNews(args);
            var count = 0;
            string note;
            if (check.Source == NewsSource.View)
            {
                foreach (var item in Mp.HistoryView())
                {
                    if (item != null && ArchiveCheck.MatchesNews(check, WorldNewsDigest.NewsFactsOf(item)))
                        count++;
                }
                note = Mp.HasHistoryView() ? " (WorldNewsView)" : " (Find.Archive: the build has no WorldNewsView)";
            }
            else
            {
                foreach (var letter in Find.LetterStack.LettersListForReading)
                {
                    if (letter != null && ArchiveCheck.MatchesNews(check, WorldNewsDigest.NewsFactsOf(letter)))
                        count++;
                }
                note = "";
            }
            Checks.Write(runner, "expect-news", ArchiveCheck.Holds(count, check.Min, check.Max),
                ArchiveCheck.NewsText(check, count) + note);
        }
    }

    /// <summary>world-condition conditionDef ticks: adds the game condition to the world for that many ticks through the
    /// Map tab's "Add Game Condition..." node (DebugActionsMapManagement.AddGameCondition: child = the def's LabelCap,
    /// grandchild = the duration's ToStringTicksToPeriod), as one synced debug tree command with no map. Its action
    /// registers the condition on Find.CurrentMap's GameConditionManager, or on Find.World's when there is no current
    /// map, on each PC that runs the command. So the verb refuses while this PC has a current map, and every other PC
    /// must view no map (world-view nomap) when the command runs there, else that PC puts the condition on its viewed
    /// map and the PCs diverge. The world selection is cleared first, so the command carries no selected world object.
    ///
    /// Why not the incident: in multiplayer GameConditionIncidentTargetPatch (Source/Client/Patches/Patches.cs) lets an
    /// incident whose worker is IncidentWorker_MakeGameCondition or IncidentWorker_Aurora take only a target with the
    /// Map_PlayerHome tag, and those are the workers of all three world incidents of 1.6 (Core
    /// Storyteller/Incidents_World_Conditions.xml: Eclipse, SolarFlare, Aurora), so IncidentDef.TargetAllowed(Find.World)
    /// is false for each and "Do incident" fires none on the world.
    ///
    /// The command runs in the world's command context under the sender's faction and sends no letter. The world's
    /// manager then ticks in the world tick under the spectator faction (AsyncWorldTimeComp.PreContext, World.WorldTick,
    /// GameConditionManager.GameConditionManagerTick), where GameCondition.End raises the def's endMessage on every PC.
    /// The step finishes when the condition is active on the world and writes a worldcondition event with its start
    /// tick, duration and end tick.</summary>
    internal sealed class WorldConditionVerb : Verb
    {
        private readonly PlanRunner runner;
        private GameConditionDef def;

        public WorldConditionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("world-condition needs a playing client, state is " + Mp.ClientState());
            def = DefDatabase<GameConditionDef>.GetNamedSilentFail(args[0]);
            if (def == null)
                throw new ArgumentException("world-condition: no game condition def is named '" + args[0] + "'");
            var ticks = VerbArgs.Int("ticks", args[1]);
            if (!DebugLabels.IsConditionDuration(ticks))
                throw new ArgumentException("world-condition: the ticks must be a multiple of 2500 from 2500 to 60000, got '" +
                                            args[1] + "'");
            if (def.endMessage == null)
                throw new ArgumentException("world-condition: the condition " + args[0] + " has no end message");
            if (Find.CurrentMap != null)
                throw new InvalidOperationException(
                    "world-condition needs no current map (world-view nomap): the debug action adds the condition to the viewed map otherwise");
            if (Find.World.gameConditionManager.ConditionIsActive(def))
                throw new InvalidOperationException(
                    "world-condition: the condition " + def.defName + " is already active on the world");
            string label = def.LabelCap;
            var path = Mp.DebugNodePath(DebugLabels.AddGameCondition, label, ticks.ToStringTicksToPeriod());
            if (path == null)
                throw new InvalidOperationException("the debug tree has no Add Game Condition node " + label + " / " +
                                                    ticks.ToStringTicksToPeriod());
            Find.WorldSelector.ClearSelection();
            runner.Events.Write("worldconditionsent", ("def", def.defName),
                ("ticks", ticks.ToString(CultureInfo.InvariantCulture)), (EventLine.TextKey, "node=" + path));
            Mp.SendDebugTree(path);
        }

        public override bool Poll()
        {
            var condition = Find.World.gameConditionManager.GetActiveCondition(def);
            if (condition == null)
                return false;
            runner.Events.Write("worldcondition", ("def", condition.def.defName),
                ("start", condition.startTick.ToString(CultureInfo.InvariantCulture)),
                ("duration", condition.Duration.ToString(CultureInfo.InvariantCulture)),
                ("ends", (condition.startTick + condition.Duration).ToString(CultureInfo.InvariantCulture)),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
            return true;
        }
    }

    /// <summary>wait-condition conditionDef signal: finishes at once. A watcher raises the signal locally, binds it to
    /// the timer and writes a conditionend event once the world's game condition of that def has been active and is
    /// active no longer.</summary>
    internal sealed class WaitConditionVerb : Verb
    {
        private readonly PlanRunner runner;

        public WaitConditionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var def = DefDatabase<GameConditionDef>.GetNamedSilentFail(args[0]);
            if (def == null)
                throw new ArgumentException("wait-condition: no game condition def is named '" + args[0] + "'");
            var signal = PodArgs.Signal(args[1]);
            runner.gameObject.AddComponent<ConditionWatcher>().Init(runner, def, signal);
        }
    }

    /// <summary>Raises its signal once, when the world's condition has been seen active and is now inactive, then
    /// removes itself.</summary>
    internal sealed class ConditionWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private GameConditionDef def;
        private string signal;
        private bool seen;

        public void Init(PlanRunner runner, GameConditionDef def, string signal)
        {
            this.runner = runner;
            this.def = def;
            this.signal = signal;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing() || Find.World == null)
                return;
            if (Find.World.gameConditionManager.ConditionIsActive(def))
            {
                seen = true;
                return;
            }
            if (!seen)
                return;
            var timer = Mp.Timer().ToString(CultureInfo.InvariantCulture);
            runner.Signal(signal);
            runner.Bind(signal, timer);
            runner.Events.Write("conditionend", ("def", def.defName), ("signal", signal), ("timer", timer));
            Destroy(this);
        }
    }

    /// <summary>The level 1 digest field f&lt;id&gt;.letters and the facts of one archive entry. Each reads state behind
    /// a value and draws nothing (rule 3).</summary>
    internal static class WorldNewsDigest
    {
        /// <summary>f&lt;id&gt;.letters per entry of the world comp's faction data, by ascending faction id: a SetHash of
        /// ArchiveCheck.LetterItem(letter.ID, letter.def.shortHash) over the letters of that faction's archive. Messages
        /// are left out: a catch-up makes the message archives of two PCs differ (A84 item 4). A faction without an
        /// archive gets the empty set. One limit: the archive culls by Letter.CanCullArchivedNow, which reads each
        /// PC's own letter stack, so once a faction's archive holds more than 200 cullable entries two PCs can cull
        /// different letters and the field can differ between in-sync PCs (the limit of SaveElements.DropLocalFields).
        /// In a multifaction game an unanswered choice letter of a held type is never culled (LetterAnswers), so the
        /// difference can come only from other letters.</summary>
        public static void LetterSets(DigestFields fields)
        {
            foreach (var entry in Mp.FactionArchives())
            {
                var set = new SetHash();
                if (entry.Value != null)
                {
                    foreach (var item in entry.Value.ArchivablesListForReading)
                    {
                        if (item is Letter letter)
                            set.Add(ArchiveCheck.LetterItem(letter.ID, letter.def == null ? -1 : letter.def.shortHash));
                    }
                }

                fields.AddSet("f" + entry.Key.ToString(CultureInfo.InvariantCulture) + ".letters", set);
            }
        }

        /// <summary>The kind of the entry, the ids its look targets name (each world object's ID, each thing's
        /// thingIDNumber, and the uniqueID of the map a target lies on: the map of a cell, the map holding a thing, or
        /// the map of a map parent) and its CreatedTicksGame (a message's startingTick, a letter's arrivalTick, a
        /// dialog's createdTick: the clock of the context that raised it), the letter def's name (letters only) and the
        /// archived label.</summary>
        public static ArchiveEntryFacts FactsOf(IArchivable item)
        {
            var kind = item is Message ? ArchiveKind.Message
                : item is Letter ? ArchiveKind.Letter
                : item is ArchivedDialog ? ArchiveKind.Dialog
                : ArchiveKind.Any;
            var worldObjects = new List<int>();
            var things = new List<int>();
            var maps = new List<int>();
            var look = item.LookTargets;
            if (look != null && look.targets != null)
            {
                foreach (var target in look.targets)
                {
                    if (target.HasWorldObject)
                    {
                        worldObjects.Add(target.WorldObject.ID);
                        if (target.WorldObject is MapParent parent && parent.HasMap)
                            maps.Add(parent.Map.uniqueID);
                    }
                    if (target.HasThing)
                        things.Add(target.Thing.thingIDNumber);
                    var map = target.Map;
                    if (map != null)
                        maps.Add(map.uniqueID);
                }
            }
            var news = NewsFactsOf(item);
            return new ArchiveEntryFacts(kind, worldObjects, things, maps, item.CreatedTicksGame, news.LetterDef,
                news.Label);
        }

        /// <summary>The kind, the id, the letter def's name (letters only) and the archived label of one entry. The id
        /// of a message is private, so it is read back from its load id "Message_&lt;id&gt;"; an entry of no known kind
        /// has the id -1.</summary>
        public static NewsEntryFacts NewsFactsOf(IArchivable item)
        {
            ArchiveKind kind;
            int id;
            string letterDef = null;
            switch (item)
            {
                case Letter letter:
                    kind = ArchiveKind.Letter;
                    id = letter.ID;
                    letterDef = letter.def == null ? null : letter.def.defName;
                    break;
                case Message message:
                    kind = ArchiveKind.Message;
                    id = IdAfterUnderscore(message.GetUniqueLoadID());
                    break;
                case ArchivedDialog dialog:
                    kind = ArchiveKind.Dialog;
                    id = dialog.ID;
                    break;
                default:
                    kind = ArchiveKind.Any;
                    id = -1;
                    break;
            }
            return new NewsEntryFacts(kind, id, letterDef, item.ArchivedLabel ?? "");
        }

        private static int IdAfterUnderscore(string loadId)
        {
            var at = loadId == null ? -1 : loadId.LastIndexOf('_');
            return at >= 0 && int.TryParse(loadId.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var id)
                ? id
                : -1;
        }
    }
}
