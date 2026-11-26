using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Multifaction;

public enum SaveOnQuit
{
    WhenLast,
    Always,
    Never
}

public enum QuitSaveStep
{
    Idle,
    Requested,
    Saving,
    Uploading,
    Done,
    Skipped,
    Refused,
    TimedOut,
    Cancelled,
    OtherIssuer,
    Disconnected,
    NotNeeded,
    Failed
}

/// <summary>
/// The steps a client goes through to make a join point before it quits a standalone server. The flow holds no game
/// type and no clock: the caller passes the time of every event, so the rules run in tests without the game.
/// </summary>
public sealed class QuitSaveFlow
{
    public const double IssueLimitSeconds = 10;
    public const double SavingLimitSeconds = 120;
    public const double UploadingLimitSeconds = 120;
    /// <summary>How long "Stored. Leaving." shows before the quit goes on.</summary>
    public const double StoredShownSeconds = 1;
    public const string RefusalPrefix = "Save request ignored:";
    public const string RequestedLine = "Quit save: asked the server for a join point.";

    public QuitSaveStep Step { get; private set; } = QuitSaveStep.Idle;
    public double BeganAt { get; private set; }
    public double StepStartedAt { get; private set; }

    /// <summary>When the server said the world is stored, else null.</summary>
    public double? StoredAt { get; private set; }

    /// <summary>True for <see cref="QuitSaveStep.Done"/> and for every end.</summary>
    public bool Finished => Step >= QuitSaveStep.Done;

    private bool Running => Step is QuitSaveStep.Requested or QuitSaveStep.Saving or QuitSaveStep.Uploading;

    public static bool ShouldSave(SaveOnQuit setting, bool standalone, bool playing, bool simulating, bool frozen,
        bool desynced, int otherPlayingPlayers) =>
        setting != SaveOnQuit.Never && standalone && playing && !simulating && !frozen && !desynced
        && (setting == SaveOnQuit.Always || otherPlayingPlayers == 0);

    public static int OtherPlayingPlayers(IEnumerable<(int Id, PlayerStatus Status, PlayerType Type)> players, int selfId)
    {
        var count = 0;
        foreach (var p in players)
            if (p.Id != selfId && p.Status == PlayerStatus.Playing && p.Type != PlayerType.Arbiter)
                count++;
        return count;
    }

    /// <summary>The log line for an answer of the server, with its reason when it gave one.</summary>
    public static string AnswerLine(QuitSaveAnswer answer, string text) =>
        text.Length == 0
            ? $"Quit save: the server answered {answer}."
            : $"Quit save: the server answered {answer} ({text}).";

    public static string EndLine(QuitSaveStep step, double seconds) =>
        $"Quit save: ended as {step} after {seconds.ToString("0.0", CultureInfo.InvariantCulture)} seconds.";

    public void Begin(bool shouldSave, double now)
    {
        if (Step != QuitSaveStep.Idle)
            return;

        BeganAt = now;
        StepStartedAt = now;
        Step = shouldSave ? QuitSaveStep.Requested : QuitSaveStep.Skipped;
    }

    public void OnJoinPointCommand(bool issuedBySelf, double now)
    {
        if (Step != QuitSaveStep.Requested)
            return;

        Enter(issuedBySelf ? QuitSaveStep.Saving : QuitSaveStep.OtherIssuer, now);
    }

    public void OnUploadHandedOff(long bytes, double now)
    {
        if (Step != QuitSaveStep.Saving)
            return;

        Enter(QuitSaveStep.Uploading, now);
    }

    /// <summary>
    /// The server's answers. Started keeps the flow waiting for the join point command. Joined means a join point is
    /// being made already, so the flow waits for Stored in <see cref="QuitSaveStep.Saving"/>. Stored ends the flow as
    /// <see cref="QuitSaveStep.Done"/>, and each of NotNeeded, Refused and Failed ends it at once.
    /// </summary>
    public void OnAnswer(QuitSaveAnswer answer, double now)
    {
        if (!Running)
            return;

        switch (answer)
        {
            case QuitSaveAnswer.Joined:
                if (Step == QuitSaveStep.Requested)
                    Enter(QuitSaveStep.Saving, now);
                break;
            case QuitSaveAnswer.Stored:
                StoredAt = now;
                Step = QuitSaveStep.Done;
                break;
            case QuitSaveAnswer.NotNeeded:
                Step = QuitSaveStep.NotNeeded;
                break;
            case QuitSaveAnswer.Refused:
                Step = QuitSaveStep.Refused;
                break;
            case QuitSaveAnswer.Failed:
                Step = QuitSaveStep.Failed;
                break;
        }
    }

    /// <summary>
    /// True when the flow has ended and the quit may go on: at once for every end except Stored, which shows "Stored.
    /// Leaving." for <see cref="StoredShownSeconds"/> first.
    /// </summary>
    public bool ReadyToLeave(double now) =>
        Finished && (StoredAt is not { } stored || now - stored >= StoredShownSeconds);

    public void OnDisconnected()
    {
        if (Running)
            Step = QuitSaveStep.Disconnected;
    }

    public void QuitNow()
    {
        if (Running)
            Step = QuitSaveStep.Cancelled;
    }

    /// <summary>
    /// Checks the step's time limit. Only the server's Stored ends the flow as Done. When none comes within the
    /// Uploading limit the flow ends as TimedOut and the quit goes on, because the command log still holds every order.
    /// </summary>
    public void Update(double now)
    {
        if (!Running)
            return;

        var limit = Step switch
        {
            QuitSaveStep.Requested => IssueLimitSeconds,
            QuitSaveStep.Saving => SavingLimitSeconds,
            _ => UploadingLimitSeconds
        };

        if (now - StepStartedAt >= limit)
            Step = QuitSaveStep.TimedOut;
    }

    private void Enter(QuitSaveStep step, double now)
    {
        Step = step;
        StepStartedAt = now;
    }
}
