#nullable enable
using System;
using System.Linq;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

public enum QuitTarget
{
    MainMenu,
    OS
}

/// <summary>
/// Drives <see cref="QuitSaveFlow"/> in the game: it sends a standalone server a quit request before the last player
/// quits, waits until the server says the world is stored, and then quits. The flow runs from OnMainThread.Update,
/// which also runs in batch mode. The window's close button and Alt+F4 go through the same flow:
/// <see cref="InstallGate"/> subscribes to Application.wantsToQuit.
/// </summary>
public static class QuitSave
{
    public static QuitSaveFlow? Flow { get; private set; }

    private static QuitTarget target;
    private static bool leaving;
    private static bool gateInstalled;

    /// <summary>How often the gate was asked and what it decided last; the harness reads them for its spike.</summary>
    public static int GateCalls { get; private set; }
    public static string LastGate { get; private set; } = "";

    public static bool TryBegin(QuitTarget quitTarget)
    {
        try
        {
            if (Flow != null)
                return true;

            var session = Multiplayer.session;
            if (session?.ConnectedToStandaloneServer != true)
                return false;

            var shouldSave = QuitSaveFlow.ShouldSave(
                Multiplayer.settings.saveOnQuit,
                true,
                Multiplayer.Client.State == ConnectionStateEnum.ClientPlaying,
                TickPatch.Simulating,
                TickPatch.Frozen,
                session.desynced,
                QuitSaveFlow.OtherPlayingPlayers(session.players.Select(p => (p.id, p.status, p.type)), session.playerId));

            if (!shouldSave)
            {
                Log.Message(QuitSaveFlow.EndLine(QuitSaveStep.Skipped, 0));
                return false;
            }

            var flow = new QuitSaveFlow();
            flow.Begin(true, Time.realtimeSinceStartup);
            Flow = flow;
            target = quitTarget;

            Autosaving.SendAutosavingRequest(JoinPointRequestReason.Quit);
            Log.Message(QuitSaveFlow.RequestedLine);

            Find.WindowStack.Add(new QuitSaveWindow());
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"Quit save failed: {e}");
            Flow = null;
            return false;
        }
    }

    /// <summary>The server's answer to the quit request, or its later Stored or Failed.</summary>
    public static void NotifyAnswer(ServerQuitSavePacket packet)
    {
        try
        {
            Log.Message(QuitSaveFlow.AnswerLine(packet.answer, packet.text));
            Flow?.OnAnswer(packet.answer, Time.realtimeSinceStartup);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Quit save failed: {e}", 0x4D460203);
        }
    }

    public static void NotifyJoinPointCommand(bool issuedBySelf)
    {
        try
        {
            Flow?.OnJoinPointCommand(issuedBySelf, Time.realtimeSinceStartup);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Quit save failed: {e}", 0x4D460201);
        }
    }

    public static void NotifyUploadHandedOff(int bytes)
    {
        try
        {
            Flow?.OnUploadHandedOff(bytes, Time.realtimeSinceStartup);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Quit save failed: {e}", 0x4D460202);
        }
    }

    public static void Update()
    {
        var flow = Flow;
        if (flow == null)
            return;

        try
        {
            var now = Time.realtimeSinceStartup;

            if (Multiplayer.Client == null)
            {
                flow.OnDisconnected();
            }
            else
            {
                flow.Update(now);
            }

            var busy = LongEventHandler.AnyEventNowOrWaiting;

            if (!flow.Finished)
            {
                if (!busy && Current.ProgramState == ProgramState.Playing && !Find.WindowStack.IsOpen<QuitSaveWindow>())
                    Find.WindowStack.Add(new QuitSaveWindow());
                return;
            }

            if (busy || !flow.ReadyToLeave(now))
                return;

            Log.Message(QuitSaveFlow.EndLine(flow.Step, now - flow.BeganAt));
            Finish();
        }
        catch (Exception e)
        {
            Log.Error($"Quit save failed: {e}");

            // The quit itself may have thrown. A second throw must not leave OnMainThread.Update.
            try
            {
                Finish();
            }
            catch (Exception again)
            {
                Log.Error($"Quit save failed: {again}");
            }
        }
    }

    private static void Finish()
    {
        var quitTarget = target;
        Flow = null;
        Find.WindowStack?.WindowOfType<QuitSaveWindow>()?.Close(false);

        if (quitTarget == QuitTarget.OS)
        {
            // Root.Shutdown ends in Application.Quit, which asks the gate once more. The flow is gone by then.
            leaving = true;
            Root.Shutdown();
        }
        else if (Current.ProgramState != ProgramState.Entry)
            GenScene.GoToMainMenu();
    }

    public static void QuitNow() => Flow?.QuitNow();

    /// <summary>
    /// Quits to the OS with no quit save. The leave is marked first, so the gate lets the quit through and does not
    /// start the leave path again.
    /// </summary>
    public static void QuitToOs()
    {
        leaving = true;
        Root.Shutdown();
    }

    /// <summary>
    /// Subscribes the gate to Application.wantsToQuit, once. A game where the event does not fire quits as before.
    /// </summary>
    public static void InstallGate()
    {
        if (gateInstalled)
            return;

        gateInstalled = true;
        Application.wantsToQuit += OnWantsToQuit;
    }

    /// <summary>
    /// The window's close button, Alt+F4 and Application.Quit ask here. On a standalone server with no quit save under
    /// way the answer is no and the leave path starts (the leave list, or the quit save), which quits to the OS when it
    /// ends. A second request while the list shows is its Leave anyway, to the OS. A second request while the quit save
    /// runs ends the flow and quits. Both count only once a second has passed since the list or the flow began: a held
    /// Alt+F4 repeats the request. Every other case and every exception lets the quit through.
    /// </summary>
    public static bool OnWantsToQuit()
    {
        try
        {
            var standalone = Multiplayer.session?.ConnectedToStandaloneServer == true && !Multiplayer.arbiterInstance;
            var action = QuitGate.Decide(standalone, Flow, leaving, Time.realtimeSinceStartup, LeavePath.ListOpenedAt);
            Log.Message($"Quit save: the game asked to quit (standalone {standalone}, " +
                        $"flow {Flow?.Step.ToString() ?? "none"}): {action}.");
            LastGate = action.ToString();
            GateCalls++;

            switch (action)
            {
                case QuitGateAction.Begin:
                    return !LeavePath.Begin(QuitTarget.OS, LeaveEntry.CloseRequest);
                case QuitGateAction.LeaveAnyway:
                    LeavePath.Stay();
                    return !TryBegin(QuitTarget.OS);
                case QuitGateAction.Ignore:
                    return false;
                case QuitGateAction.QuitNow:
                    QuitNow();
                    return true;
                default:
                    return true;
            }
        }
        catch (Exception e)
        {
            Log.Error($"Quit save failed: {e}");
            return true;
        }
    }
}

public class QuitSaveWindow : Window
{
    public override Vector2 InitialSize => new(420f, 190f);

    public QuitSaveWindow()
    {
        layer = WindowLayer.Super;
        absorbInputAroundWindow = true;
        closeOnCancel = false;
        closeOnAccept = false;
        closeOnClickedOutside = false;
        doCloseX = false;
        forcePause = false;
    }

    public override void DoWindowContents(Rect inRect)
    {
        var flow = QuitSave.Flow;
        if (flow == null)
            return;

        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 34f), "Saving the world for the server");
        Text.Font = GameFont.Small;

        var text = flow.Step switch
        {
            QuitSaveStep.Requested => "Waiting for the server to start a join point.",
            QuitSaveStep.Saving => "Saving and reloading the world.",
            QuitSaveStep.Uploading => "Sending the world to the server.",
            QuitSaveStep.Done when flow.StoredAt != null => "Stored. Leaving.",
            _ => ""
        };

        var seconds = Time.realtimeSinceStartup - flow.StepStartedAt;
        Widgets.Label(new Rect(0f, 44f, inRect.width, 60f), flow.Finished ? text : $"{text} {seconds:0} s");

        if (Widgets.ButtonText(new Rect(inRect.width / 2f - 70f, inRect.height - 40f, 140f, 35f), "Quit now"))
            QuitSave.QuitNow();
    }
}
