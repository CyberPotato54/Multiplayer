using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // N3: inside this namespace the name Verb is this class, not Verse.Verb. A driver file that wants the game's
    // type writes Verse.Verb.
    internal abstract class Verb
    {
        /// <summary>Starts the step. Throws to fail it.</summary>
        public abstract void Begin(IReadOnlyList<string> args);

        /// <summary>Called each frame after Begin until it returns true. Throws to fail the step.</summary>
        public virtual bool Poll() => true;

        /// <summary>How long the step may take before it fails (G48).</summary>
        public virtual float LimitSeconds => 120f;
    }

    internal static class VerbTable
    {
        public static readonly Dictionary<string, Func<PlanRunner, Verb>> Factories =
            new Dictionary<string, Func<PlanRunner, Verb>>
            {
                ["mark"] = runner => new MarkVerb(runner),
                ["quit"] = runner => new QuitVerb(runner),
                ["quit-window"] = runner => new QuitWindowVerb(runner),
                ["speed"] = runner => new SpeedVerb(runner),
                ["connect"] = runner => new ConnectVerb(),
                ["seed"] = runner => new SeedVerb(),
                ["join-faction"] = runner => new JoinFactionVerb(),
                ["rejoin"] = runner => new RejoinVerb(),
                ["joinpoint"] = runner => new JoinPointVerb(),
                ["fault-trace"] = runner => new FaultTraceVerb(runner),
                ["fault-count"] = runner => new FaultCountVerb(runner),
                ["stock-read"] = runner => new StockReadVerb(runner),
                ["stock-open"] = runner => new StockOpenVerb(runner),
                ["stall"] = runner => new StallVerb(runner),
                ["fault-state"] = runner => new FaultStateVerb(runner),
                ["replay"] = runner => new ReplayVerb(runner),
                ["select-tile"] = runner => new SelectTileVerb(runner),
                ["create-faction"] = runner => new CreateFactionVerb(runner),
                ["forge-create-faction"] = runner => new ForgeCreateFactionVerb(runner),
                ["savehash"] = runner => new SaveHashVerb(runner),
                ["reload"] = runner => new ReloadVerb(runner),
                ["roundtrip"] = runner => new RoundTripVerb(runner),
                ["host"] = runner => new HostVerb(runner),
                ["save-replay"] = runner => new SaveReplayVerb(runner),
                ["devmode"] = runner => new DevModeVerb(runner),
                ["chat"] = runner => new ChatVerb(),
                ["quit-save"] = runner => new QuitSaveVerb(runner),
                ["world-view"] = runner => new WorldViewVerb(runner),
                ["throttle"] = runner => new ThrottleVerb(runner),
                ["econ-seed-a"] = runner => new EconSeedAVerb(runner),
                ["god-mode"] = runner => new GodModeVerb(),
                ["build"] = runner => new BuildVerb(),
                ["yard-build"] = runner => new YardBuildVerb(runner),
                ["bind-spectators"] = runner => new BindSpectatorsVerb(runner),
                ["launch-pods"] = runner => new LaunchPodsVerb(),
                ["caravan-goto"] = runner => new CaravanGotoVerb(),
                ["caravan-teleport"] = runner => new CaravanTeleportVerb(),
                ["wait-caravan"] = runner => new WaitCaravanVerb(runner),
                ["resume-paused"] = runner => new ResumePausedVerb(runner),
                ["wait-thing"] = runner => new WaitThingVerb(runner),
                ["unforbid"] = runner => new UnforbidVerb(runner),
                ["bind-colony"] = runner => new BindColonyVerb(runner),
                ["bind-settle-tile"] = runner => new BindSettleTileVerb(runner),
                ["expect-allowed"] = runner => new ExpectAllowedVerb(runner),
                ["visit"] = runner => new VisitVerb(runner),
                ["visit-leave"] = runner => new VisitLeaveVerb(runner),
                ["link-read"] = runner => new LinkReadVerb(runner),
                ["double"] = runner => new DoubleVerb(runner),
                ["vote"] = runner => new VoteVerb(),
                ["end-link"] = runner => new LinkActionVerb("end-link"),
                ["keep-link"] = runner => new LinkActionVerb("keep-link"),
                ["link-again"] = runner => new LinkActionVerb("link-again"),
                ["force-normal"] = runner => new ForceNormalVerb(runner),
                ["hostile-clear"] = runner => new HostileClearVerb(runner),
                ["set-relation"] = runner => new SetRelationVerb(),
                ["remove-map"] = runner => new RemoveMapVerb(runner),
                ["found-home"] = runner => new FoundHomeVerb(runner),
                ["visit-limit"] = runner => new VisitLimitVerb(),
                ["visit-pods"] = runner => new VisitPodsVerb(),
                ["probe"] = runner => new ProbeVerb(runner),
                ["scenario-read"] = runner => new ScenarioReadVerb(runner),
                ["ideo-read"] = runner => new IdeoReadVerb(runner),
                ["ritual-read"] = runner => new RitualReadVerb(runner),
                ["static-read"] = runner => new StaticReadVerb(runner),
                ["cctor"] = runner => new ClassConstructorVerb(runner),
                ["build-free"] = runner => new BuildFreeVerb(runner),
                ["stockpile"] = runner => new StockpileVerb(),
                ["deconstruct"] = runner => new DeconstructVerb(),
                ["expect-stock"] = runner => new ExpectStockVerb(runner),
                ["leavecheck"] = runner => new LeaveCheckVerb(runner),
                ["split-open"] = runner => new SplitOpenVerb(),
                ["expect-archive"] = runner => new ExpectArchiveVerb(runner),
                ["expect-news"] = runner => new ExpectNewsVerb(runner),
                ["world-condition"] = runner => new WorldConditionVerb(runner),
                ["wait-condition"] = runner => new WaitConditionVerb(runner),
                ["devaction"] = runner => new DevActionVerb(runner),
                ["expect-quest"] = runner => new ExpectQuestVerb(runner),
                ["quest-clock"] = runner => new QuestClockVerb(runner),
                ["expect-no-error"] = runner => new ExpectNoErrorVerb(runner),
                ["expect-read"] = runner => new ExpectReadVerb(runner),
                ["wait-read"] = runner => new WaitReadVerb(runner),
                ["cancel-read"] = runner => new CancelReadVerb(runner),
                ["signal-after"] = runner => new SignalAfterVerb(runner),
                ["view-map"] = runner => new ViewMapVerb(runner),
                ["bind-thing"] = runner => new BindThingVerb(runner),
                ["animal-column"] = runner => new AnimalColumnVerb(runner),
                ["fish-zone"] = runner => new FishZoneVerb(runner),
                ["fish-tab"] = runner => new FishTabVerb(runner),
                ["save-menu"] = runner => new SaveMenuVerb(runner),
                ["order-job"] = runner => new OrderJobVerb(runner),
                ["gizmo-click"] = runner => new GizmoClickVerb(runner),
                ["gizmo-click-soft"] = runner => new GizmoClickSoftVerb(runner),
                ["vat-enter"] = runner => new VatEnterVerb(runner),
                ["dialog-option"] = runner => new DialogOptionVerb(runner),
                ["expect-gizmo"] = runner => new ExpectGizmoVerb(runner),
                ["expect-option"] = runner => new ExpectOptionVerb(runner),
                ["psychic-ritual"] = runner => new PsychicRitualVerb(runner),
                ["forge-pilot"] = runner => new ForgePilotVerb(runner),
                ["forge-activate"] = runner => new ForgeActivateVerb(runner),
                ["queue-incident"] = runner => new QueueIncidentVerb(runner),
                ["pit-collapse"] = runner => new PitCollapseVerb(runner),
                ["harbinger-check"] = runner => new HarbingerCheckVerb(runner),
                ["bind-caravan-pawn"] = runner => new BindCaravanPawnVerb(runner),
                ["transfer-count"] = runner => new TransferCountVerb(),
                ["split-accept"] = runner => new SplitAcceptVerb(),
                ["form-open"] = runner => new FormOpenVerb(),
                ["form-instant"] = runner => new FormInstantVerb(),
                ["caravan-enter"] = runner => new CaravanEnterVerb(),
                ["set-has-quest"] = runner => new SetHasQuestVerb(runner),
                ["bind-trader"] = runner => new BindTraderVerb(runner),
                ["trade-cancel"] = runner => new TradeCancelVerb(),
                ["pawn-read"] = runner => new PawnReadVerb(runner),
                ["bind-newborn"] = runner => new BindNewbornVerb(runner),
                // v0.1.2 game state stream: the quest hand-off (G5)
                ["quest-handoff"] = runner => new QuestHandOffVerb(runner, forge: false),
                ["forge-quest-handoff"] = runner => new QuestHandOffVerb(runner, forge: true),
                ["forge-quest-accept"] = runner => new ForgeQuestAcceptVerb(runner),
                ["forge-quest-accept-soft"] = runner => new ForgeQuestAcceptSoftVerb(runner),
                ["quest-subquest"] = runner => new QuestSubquestVerb(runner),
                ["set-map-ticks"] = runner => new SetMapTicksVerb(runner),
                ["add-colonist"] = runner => new AddColonistVerb(runner),
                ["quest-generate"] = runner => new QuestGenerateVerb(runner),
                ["expect-generated"] = runner => new ExpectGeneratedVerb(runner),
                ["allow-violent-quests"] = runner => new AllowViolentQuestsVerb(runner),
                // v0.1.2 game state stream: gift pods and my pawns (S9, F3)
                ["forge-launch-pods"] = runner => new LaunchPodsVerb(forgeSender: true),
                ["forge-launch-other"] = runner => new LaunchPodsVerb(),
                ["forge-launch-orbit"] = runner => new ForgeLaunchOrbitVerb(runner),
                ["claim"] = runner => new ClaimVerb("claim"),
                ["release"] = runner => new ClaimVerb("release"),
                ["take-over"] = runner => new ClaimVerb("take-over"),
                ["forge-claim"] = runner => new ForgeClaimVerb(),
                ["forge-order"] = runner => new OrderPawnVerb(runner, forge: true),
                ["order-pawn"] = runner => new OrderPawnVerb(runner, forge: false),
                ["presence-read"] = runner => new PresenceReadVerb(runner),
                ["view-recall"] = runner => new ViewRecallVerb(runner),
                ["wait-stock"] = runner => new WaitStockVerb(runner),
                ["fault-count-later"] = runner => new FaultCountLaterVerb(runner),
                // v0.1.3 rows A: a forged move into a faction id (F4), a harness build only
                ["forge-set-faction"] = runner => new ForgeSetFactionVerb(runner),
                // a read whose failure makes the run inconclusive, never fail
                ["precondition"] = runner => new PreconditionVerb(runner),
                // selects one thing alone, as a click on it does (a colonist for the presence rows' remembered view)
                ["select-thing"] = runner => new SelectThingVerb(runner),
                // v0.1.3 colony difficulty rows
                ["difficulty-set"] = runner => new DifficultySetVerb(runner, forge: false),
                ["forge-difficulty-set"] = runner => new DifficultySetVerb(runner, forge: true),
                ["storyteller-set"] = runner => new StorytellerSetVerb(runner),
                ["forge-admin-apply"] = runner => new ForgeAdminApplyVerb(runner),
                ["forge-difficulty-mode"] = runner => new ForgeDifficultyModeVerb(runner),
                ["difficulty-draft"] = runner => new DifficultyDraftVerb(runner),
                ["set-classic-mortars"] = runner => new SetClassicMortarsVerb(runner),
                ["set-world-classic-mortars"] = runner => new SetWorldClassicMortarsVerb(runner),
                // v0.1.3 colony sitter rows
                ["sitter-try"] = runner => new SitterTryVerb(runner),
            };
    }

    internal sealed class MarkVerb : Verb
    {
        private readonly PlanRunner runner;

        public MarkVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            // At a tick step the timer is N, the tick just done (G47); TickPatch.Timer already shows N + 1 there.
            var timer = runner.TickStepTimer >= 0 ? runner.TickStepTimer : Mp.Timer();
            runner.Events.Write("mark", ("name", args[0]), ("timer", timer.ToString()));
            ErrorMarks.Note(runner);
        }
    }

    /// <summary>Writes errors and done and kills the process. A quit step leaves no step event, done is its record.</summary>
    internal sealed class QuitVerb : Verb
    {
        private readonly PlanRunner runner;

        public QuitVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            runner.Quit();
        }
    }

    /// <summary>
    /// quit-window: asks the game to quit with Application.Quit(), the call the window's close button and Alt+F4 end
    /// in, so the client's wantsToQuit gate decides (item 4 part 1). It writes a quit-window event with the client
    /// state and the quit save flow's step first, then waits up to 5 s for the gate's call and writes wants-to-quit
    /// with the gate's decision. A gate that does not ask fails the step: that is the spike's answer for a role. A quit
    /// the gate lets through ends the process before the wait, and the Player.log line "Quit save: the game asked to
    /// quit" says the gate ran. A second quit-window during the flow ends it as Cancelled and the process exits.
    /// </summary>
    internal sealed class QuitWindowVerb : Verb
    {
        private readonly PlanRunner runner;
        private int callsBefore;
        private float askedAt;

        public QuitWindowVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 10f;

        public override void Begin(IReadOnlyList<string> args)
        {
            callsBefore = Mp.QuitGateCalls();
            askedAt = Time.realtimeSinceStartup;
            runner.Events.Write("quit-window", ("state", Mp.ClientState()), ("flow", Mp.QuitFlowStep()),
                ("batch", Application.isBatchMode ? "true" : "false"));
            runner.Events.Flush();
            Application.Quit();
        }

        public override bool Poll()
        {
            if (Mp.QuitGateCalls() > callsBefore)
            {
                runner.Events.Write("wants-to-quit", ("decision", Mp.QuitGateLast()), ("flow", Mp.QuitFlowStep()));
                runner.Events.Flush();
                return true;
            }
            if (Time.realtimeSinceStartup - askedAt > 5f)
                throw new InvalidOperationException("quit-window: Application.wantsToQuit did not fire within 5 s");
            return false;
        }
    }

    /// <summary>speed v [map]: the map argument is a map id, or colony for the map create-faction made.</summary>
    internal sealed class SpeedVerb : Verb
    {
        private readonly PlanRunner runner;

        public SpeedVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("speed needs a playing client, state is " + Mp.ClientState());
            if (!int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var speed) ||
                speed < 0 || speed > 4)
                throw new ArgumentException("speed '" + args[0] + "' is not 0 to 4");
            int? mapId = null;
            if (args.Count > 1 && args[1] == "colony")
            {
                if (runner.ColonyMapId < 0)
                    throw new InvalidOperationException("speed colony needs a colony made by create-faction");
                mapId = runner.ColonyMapId;
            }
            else if (args.Count > 1)
            {
                if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    throw new ArgumentException("map id '" + args[1] + "' is not a number");
                mapId = id;
            }
            Mp.SendSpeed(speed, mapId);
            // A resume-paused watcher must not undo a hold the plan sets: a map set to 0 is the plan's doing. A speed
            // without a map is the world's, which is the target of the world watcher.
            foreach (var watcher in runner.GetComponents<ResumeWatcher>())
            {
                if (watcher.MapId == mapId)
                    watcher.NotePlanSpeed(speed);
            }
        }
    }

    /// <summary>Goes to the main menu first when not at Entry, waits for the menu condition, connects once and
    /// finishes when the client object exists.</summary>
    internal sealed class ConnectVerb : Verb
    {
        private string address;
        private bool connectCalled;

        public override void Begin(IReadOnlyList<string> args)
        {
            address = args[0];
            if (Current.ProgramState != ProgramState.Entry)
                GenScene.GoToMainMenu();
        }

        public override bool Poll()
        {
            if (!connectCalled)
            {
                if (!PlanRunner.AtMenu())
                    return false;
                connectCalled = true;
                if (!Mp.Connect(address))
                    throw new InvalidOperationException("no connector parses '" + address + "'");
            }
            return Mp.HasClient();
        }
    }
}
