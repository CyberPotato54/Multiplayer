using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Client;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    /// <summary>quest-handoff root toFactionId and forge-quest-handoff root toFactionId (G5). The first calls the
    /// synced give method that the Quests tab's button calls, for the first open quest of the root that the local
    /// colony owns. The second sends the same synced method for the first open quest of the root that the local
    /// colony does not own, past the interface: every PC must refuse it (the issuer check of the method). Both write
    /// a quest-handoff event with the quest's id; neither fails on a refusal, which happens in the command on every
    /// PC. A root with no matching quest fails the step.</summary>
    internal sealed class QuestHandOffVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly bool forge;

        public QuestHandOffVerb(PlanRunner runner, bool forge)
        {
            this.runner = runner;
            this.forge = forge;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var verb = forge ? "forge-quest-handoff" : "quest-handoff";
            if (!Mp.Playing())
                throw new InvalidOperationException(verb + " needs a playing client, state is " + Mp.ClientState());
            var to = VerbArgs.Int("faction id", args[1]);
            var questId = Mp.GiveQuest(args[0], to, forge);
            runner.Events.Write("quest-handoff", ("verb", verb), ("root", args[0]), ("quest", questId),
                ("to", args[1]));
        }
    }

    /// <summary>forge-quest-accept root: sends the synced Quest.Accept for the first open quest of the root as the local
    /// colony, past the interface, whoever owns the quest (the button of a colony that was not handed an offer is
    /// disabled). A quest that needs an accepter takes the first colonist of the local colony that can accept it. A
    /// root with no open quest fails the step.</summary>
    internal sealed class ForgeQuestAcceptVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeQuestAcceptVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-quest-accept needs a playing client, state is " + Mp.ClientState());
            var questId = Mp.ForgeAcceptQuest(args[0]);
            runner.Events.Write("quest-handoff", ("verb", "forge-quest-accept"), ("root", args[0]), ("quest", questId));
        }
    }

    /// <summary>forge-quest-accept-soft root: forge-quest-accept for a root whose quest may not exist. With an open quest of the root
    /// (NotYetAccepted, not ended) it sends the same forged accept and writes the same quest-handoff event. With none it sends
    /// nothing and writes a `precondition` event (name `quest-open`, scope leg, ok false): the leg did not come about (the debug
    /// generator skipped the root, or its CanRun was false), so the run ends `inconclusive` when no check failed instead of an
    /// `error` for a step that threw. The same pattern as forge-set-faction.</summary>
    internal sealed class ForgeQuestAcceptSoftVerb : Verb
    {
        private readonly PlanRunner runner;

        public ForgeQuestAcceptSoftVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-quest-accept-soft needs a playing client, state is " + Mp.ClientState());
            if (!Mp.HasOpenQuest(args[0]))
            {
                Checks.WritePrecondition(runner, "quest-open", false, DlcChecks.LegScope,
                    "quest-open: no open quest of " + args[0] + ": nothing was forged");
                return;
            }

            var questId = Mp.ForgeAcceptQuest(args[0]);
            runner.Events.Write("quest-handoff", ("verb", "forge-quest-accept-soft"), ("root", args[0]), ("quest", questId));
        }
    }

    /// <summary>quest-generate root points: `devaction generatequest... root points` on A's own map that skips only a root the debug tree lacks. A root that the
    /// game's debug tree lacks is written as a quest-generate-skip event with the reason and the plan
    /// goes on, so the sweep row reaches every root; any other error, a missing points child included, fails the step. A quest that
    /// cannot run ("[not now]") is sent and makes no quest: the read of its verdict then says none.</summary>
    internal sealed class QuestGenerateVerb : Verb
    {
        private readonly PlanRunner runner;
        private DevActionVerb inner;
        private bool skipped;

        public QuestGenerateVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("quest-generate needs a playing client, state is " + Mp.ClientState());

            // The shapes of the debug node ("500 points", then "*Don't set" for a root that is affected by population too, or the
            // population list alone, or none): the first that resolves to an action is sent. A root that no shape resolves for,
            // or that the tree marks "[not now]" (CanRun is false there, so the debug action would make no quest), is skipped with
            // a line that says why, and so is a root whose resolved path no longer resolves when the inner devaction rebuilds the
            // tree; any other error, a missing playing client included, fails the step.
            // The resolve and the send are one attempt that runs again once when the inner devaction finds its path gone: the
            // inner Begin resolves the path first (Mp.DebugNodePathMatching, then Mp.DebugNodeActionType rebuilds the graph,
            // DebugSync.RecreateGraphAndGetNode) and throws before it sends or sets `sent`, so a refusal sent nothing. A root
            // whose path is gone on both tries is skipped, counted apart (TreeChangeSkips) and failed by expect-generated when
            // there are more than QuestGenerateArgs.MaxTreeChangeSkips of them, so a root that never resolves is not hidden.
            var root = args[0];
            var handled = false;
            var path = QuestGenerateArgs.SendWithRetry(() =>
            {
                var children = Mp.ResolveQuestChildren("generatequest...", QuestGenerateArgs.Candidates(root, args[1]),
                    out var labels, out var refusal);
                if (children == null)
                {
                    Skip(root, QuestGenerateArgs.SkipNoShape(root, refusal));
                    handled = true;
                    return;
                }

                if (QuestGenerateArgs.NotNow(labels))
                {
                    Skip(root, QuestGenerateArgs.SkipNotNow(root, string.Join(" > ", labels)));
                    handled = true;
                    return;
                }

                var send = new List<string> { "generatequest..." };
                send.AddRange(children);
                inner = new DevActionVerb(runner);
                inner.Begin(send);
            });
            if (path != null)
            {
                TreeChangeSkips++;
                Skip(root, QuestGenerateArgs.SkipTreeChanged(root, path));
                return;
            }
            if (!handled)
                Generated++;
        }

        private void Skip(string root, string reason)
        {
            skipped = true;
            runner.Events.Write("quest-generate-skip", ("root", root), ("reason", reason));
        }

        /// <summary>How many roots this process sent a generation for.</summary>
        public static int Generated;

        /// <summary>How many roots this process skipped because the debug tree changed on both tries.</summary>
        public static int TreeChangeSkips;

        public override bool Poll() => skipped || inner.Poll();
    }

    /// <summary>expect-generated min: one check event that holds when at least min quest-generate steps sent their
    /// generation (the sweep's end check: a sweep that skipped every root proves nothing).</summary>
    internal sealed class ExpectGeneratedVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectGeneratedVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var min = VerbArgs.Int("minimum", args[0]);
            var generated = QuestGenerateVerb.Generated;
            var treeSkips = QuestGenerateVerb.TreeChangeSkips;
            Checks.Write(runner, "expect-generated", QuestGenerateArgs.GeneratedHolds(generated, min, treeSkips),
                QuestGenerateArgs.GeneratedText(generated, min, treeSkips));
        }
    }

    /// <summary>allow-violent-quests: sets allowViolentQuests of the storyteller's difficulty on every PC, for the sweep that
    /// needs the violent roots (quest-sweep-violent). It sends the debug action "harnessallowviolentquests" that the driver
    /// adds (Mp.HarnessAllowViolentQuests), the way devaction sends a vanilla one: the server relays a debug command by its dev
    /// mode check and every PC runs the action. The storyteller difficulty field is host only, and a
    /// standalone server has no host and no admin account in the rig, so it dropped that command. Harness only: it fails
    /// without a playing client or the server's debug mode, and it changes nothing else of the difficulty.</summary>
    internal sealed class AllowViolentQuestsVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;

        public AllowViolentQuestsVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("allow-violent-quests needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("allow-violent-quests needs the server's debug mode");
            inner.Begin(new List<string> { Mp.AllowViolentQuestsLabel });
            runner.Events.Write("allow-violent-quests", ("value", "1"));
        }

        public override bool Poll() => inner.Poll();
    }

    /// <summary>The driver's door to the quest hand-off. Mod types appear in these method bodies only (the rule of
    /// Mp.cs). The class is partial so the stream's methods sit with their verbs.</summary>
    internal static partial class Mp
    {
        // The newest quest of the root that has not ended (the highest id), the one every read below takes: the quest the
        // step before generated, not an older one of the same root that another colony already holds (run
        // 20261130-030927: B's own MechanoidSignal came first in manager order).
        private static Quest FirstQuestOfRoot(string root)
        {
            var open = new List<Quest>();
            foreach (var quest in Find.QuestManager.QuestsListForReading)
                if (quest?.root != null && quest.root.defName == root && !quest.ended)
                    open.Add(quest);
            var newest = QuestGenerateArgs.NewestId(open.Select(x => x.id).ToList());
            return open.FirstOrDefault(x => x.id == newest);
        }

        private static string Id(int n) => n.ToString(CultureInfo.InvariantCulture);

        /// <summary>Gives the first open quest of the root that the local colony owns (forge false) or does not own
        /// (forge true) to the faction, through the synced method. Returns the quest's id.</summary>
        public static string GiveQuest(string root, int toFactionId, bool forge)
        {
            var to = Find.FactionManager.GetById(toFactionId);
            if (to == null)
                throw new ArgumentException("no faction has the id " + toFactionId);
            var local = MP.RealPlayerFaction.loadID;
            foreach (var quest in Find.QuestManager.QuestsListForReading)
            {
                if (quest?.root == null || quest.root.defName != root || quest.ended ||
                    quest.State != QuestState.NotYetAccepted)
                    continue;
                if ((QuestOwners.OwnerOf(quest) == local) == forge)
                    continue;
                QuestHandOff.Give(quest, to);
                return Id(quest.id);
            }

            throw new InvalidOperationException("no open quest of " + root + " that the local colony " +
                                                (forge ? "does not own" : "owns"));
        }

        /// <summary>The label of the debug action below, as the debug tree shows it.</summary>
        public const string AllowViolentQuestsLabel = "harnessallowviolentquests";

        /// <summary>The debug action that allow-violent-quests sends. It runs inside the debug command on every PC, so the
        /// field changes on all of them at the same tick.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessallowviolentquests", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessAllowViolentQuests()
        {
            Find.Storyteller.difficulty.allowViolentQuests = true;
        }

        /// <summary>Whether a quest of the root is open (not yet accepted, not ended): the quest ForgeAcceptQuest would take.</summary>
        public static bool HasOpenQuest(string root)
        {
            foreach (var quest in Find.QuestManager.QuestsListForReading)
                if (quest?.root != null && quest.root.defName == root && !quest.ended && quest.State == QuestState.NotYetAccepted)
                    return true;
            return false;
        }

        /// <summary>Sends Quest.Accept for the first open quest of the root as the local colony. Returns its id.</summary>
        public static string ForgeAcceptQuest(string root)
        {
            foreach (var quest in Find.QuestManager.QuestsListForReading)
            {
                if (quest?.root == null || quest.root.defName != root || quest.ended ||
                    quest.State != QuestState.NotYetAccepted)
                    continue;
                Pawn accepter = null;
                if (quest.RequiresAccepter)
                    accepter = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists_NoSuspended
                        .FirstOrDefault(p => QuestUtility.CanPawnAcceptQuest(p, quest));
                // The quest tab's accept button for a quest with a reward choice runs Choose, then Accept (the buttons next to
                // each choice); without the choice vanilla's PreQuestAccept logs "still has a choice unresolved" and picks the
                // first. Only the owner chooses: a forged accept of another colony's quest sends no choice.
                if (QuestOwners.OwnerOf(quest) == MP.RealPlayerFaction?.loadID)
                    foreach (var choice in quest.PartsListForReading.OfType<QuestPart_Choice>())
                        if (choice.choices.Count >= 2)
                            PatchQuestChoices.Choose(choice, 0);
                quest.Accept(accepter);
                return Id(quest.id);
            }

            throw new InvalidOperationException("no open quest of " + root);
        }

        /// <summary>The owner record of the root's first quest: a faction id, or none.</summary>
        public static string QuestOwnerText(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest == null || QuestOwners.OwnerOf(quest) is not { } owner ? "none" : Id(owner);
        }

        /// <summary>The colony that handed the root's first quest over: a faction id, or none.</summary>
        public static string QuestHandedText(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest == null || QuestHandOff.TableOrNull()?.GiverOf(quest.id) is not { } giver ? "none" : Id(giver);
        }

        /// <summary>The ticks left of the root's first quest on the clock it ticks on (Quest.TicksUntilExpiry, which the
        /// mod reads from the quest's map); -1 for an offer with no expiry, none without a quest.</summary>
        public static string QuestOfferLeftText(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest == null ? "none" : Id(quest.TicksUntilExpiry);
        }

        /// <summary>The state of the root's first quest (QuestState name), or none.</summary>
        public static string QuestStateText(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest == null ? "none" : quest.State.ToString();
        }

        /// <summary>The raw part type names of the root's first quest (empty without a quest); DlcChecks.QuestPartsEvent turns
        /// them into the quest-parts event fields.</summary>
        public static List<string> QuestPartTypeNames(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest == null ? new List<string>() : quest.parts.Select(part => part.GetType().Name).ToList();
        }

        /// <summary>What the hand-off rule says for the root's first quest to the first other real colony on this PC:
        /// `allowed` or the refusal text. none without a quest or another colony.</summary>
        public static string QuestVerdictText(string root)
        {
            var quest = FirstQuestOfRoot(root);
            var table = QuestHandOff.TableOrNull();
            if (quest == null || table == null)
                return "none";
            var local = MP.RealPlayerFaction;
            var other = PlayerFactions.AllReal().FirstOrDefault(f => f != local);
            if (other == null)
                return "none";
            var verdict = QuestHandOffRule.Check(QuestHandOffFactsReader.Read(quest, local, other, table));
            return verdict.Allowed ? "allowed" : verdict.Reason;
        }
    }
}
