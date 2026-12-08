namespace Multiplayer.Harness.Shared;

/// <summary>When the driver may begin or poll a plan step. A step that writes through a synced path (a designator, a
/// SyncMethod, a SyncField) must run while the mod's interface is current: with a long event current (a join point's
/// or an autosave's) or while a reload runs, the mod's patches run the vanilla method locally and the write exists on
/// this PC only (rig-1207 B-offline-hold: 24 blueprints written on A alone, a desync the harness made). So the cursor
/// holds every step, begin and poll, until the client can act. Tick steps run in their own long event and never ask.</summary>
public static class CanActRule
{
    /// <summary>The most seconds, per step and times the phase scale, that a step may wait for the client to be able to act.
    /// Time waited does not count against the verb's own LimitSeconds. A join point or an autosave blocks for 5 to 7 s.</summary>
    public const float WaitLimitSeconds = 300f;

    // Verbs that write nothing a player's interface would sync, or must end a stuck run: not held for a long event.
    private static readonly HashSet<string> NotHeldToBegin = ["quit", "quit-window", "mark"];

    // Verbs whose poll waits for the client to leave the game (the main menu has no interface).
    private static readonly HashSet<string> NotHeldToPoll = ["quit-save", "replay"];

    /// <summary>A client that is not in its playing state (a menu, a join) has no interface to wait for. A playing client
    /// can act when the mod's InInterface holds (no tick, no command, no reload, ProgramState Playing, no current long
    /// event) and no long event is waiting.</summary>
    public static bool Allowed(bool clientPlaying, bool inInterface, bool longEvent) =>
        !clientPlaying || (inInterface && !longEvent);

    public static bool GatesBegin(string verb) => !NotHeldToBegin.Contains(verb);

    public static bool GatesPoll(string verb) => GatesBegin(verb) && !NotHeldToPoll.Contains(verb);

    public static bool WaitExpired(float waitedSeconds, double phaseScale) =>
        waitedSeconds > PhaseScale.Limit(WaitLimitSeconds, phaseScale);

    /// <summary>Whether a verb that writes through a synced path must throw: a client exists and the mod's interface is not
    /// current (the mod would run the write on this PC only). No client (single player, a replay) writes locally by design.</summary>
    public static bool RequireThrows(bool clientExists, bool inInterface) => clientExists && !inInterface;
}

/// <summary>What a poll frame decided: held (not polled), the verb's start time moved forward by the held time, and whether
/// the wait passed its bound.</summary>
public readonly record struct PollHold(bool Held, float PollStart, bool Expired);

/// <summary>The hold accounting of one plan step: the seconds the step waited for the client to be able to act. A held frame
/// of a begun verb moves its start time forward, so held time never counts against the verb's LimitSeconds; the wait has its own
/// bound (CanActRule.WaitExpired). The runner keeps one per run and resets it when a step finishes.</summary>
public sealed class HoldAccount
{
    public float Waited { get; private set; }

    public void Reset() => Waited = 0f;

    /// <summary>A step that did not begin this frame. `dueIgnoringClient` says its condition would hold with a client that
    /// can act. Only a gated, due step held for the client waits on the account. True when the bound passed.</summary>
    public bool NoteBegin(bool gated, bool canAct, bool dueIgnoringClient, float delta, double phaseScale)
    {
        if (!gated || canAct || !dueIgnoringClient)
            return false;
        Waited += delta;
        return CanActRule.WaitExpired(Waited, phaseScale);
    }

    /// <summary>A poll frame of the begun verb.</summary>
    public PollHold NotePoll(bool gatesPoll, bool canAct, float delta, double phaseScale, float pollStart)
    {
        if (canAct || !gatesPoll)
            return new PollHold(false, pollStart, false);
        Waited += delta;
        return new PollHold(true, pollStart + delta, CanActRule.WaitExpired(Waited, phaseScale));
    }
}
