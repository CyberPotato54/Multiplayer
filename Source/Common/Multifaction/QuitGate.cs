namespace Multiplayer.Common.Multifaction;

public enum QuitGateAction
{
    /// <summary>Let the quit through.</summary>
    Allow,
    /// <summary>Refuse this quit and start the leave path, which quits to the OS when it ends.</summary>
    Begin,
    /// <summary>
    /// A second close request while the quit save runs: end the flow with "Quit now" and let the quit through.
    /// </summary>
    QuitNow,
    /// <summary>
    /// A close request in the first second of the flow or of the leave list, such as a held Alt+F4's repeat: refuse it.
    /// </summary>
    Ignore,
    /// <summary>
    /// A close request while the leave list shows, a second after it opened: leave as the list's Leave anyway does, to
    /// the OS.
    /// </summary>
    LeaveAnyway
}

/// <summary>
/// What the game does when the window's close button or Alt+F4 asks to quit (Application.wantsToQuit), with or without
/// the leave list open (listOpenedAt). The decision holds no game type, so a table of cases tests it.
/// </summary>
public static class QuitGate
{
    public const double IgnoreSeconds = 1.0;

    public static QuitGateAction Decide(bool standalone, QuitSaveFlow? flow, bool leaving, double now,
        double? listOpenedAt = null)
    {
        if (leaving || !standalone)
            return QuitGateAction.Allow;

        if (flow == null)
        {
            if (listOpenedAt is not { } opened)
                return QuitGateAction.Begin;
            return now - opened >= IgnoreSeconds ? QuitGateAction.LeaveAnyway : QuitGateAction.Ignore;
        }

        if (flow.Finished)
            return QuitGateAction.Allow;

        return now - flow.BeganAt >= IgnoreSeconds ? QuitGateAction.QuitNow : QuitGateAction.Ignore;
    }
}
