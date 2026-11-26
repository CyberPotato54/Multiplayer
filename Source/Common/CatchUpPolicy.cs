namespace Multiplayer.Common;

/// <summary>
/// The client's catch-up decisions on a standalone server as pure rules. The glue in the client calls these and holds
/// no rule of its own.
/// </summary>
public static class CatchUpPolicy
{
    public const int StartBehindTicks = 300;
    public const float RetryAfterCancelSeconds = 60f;

    /// <summary>
    /// Start a catch-up: standalone, no replay, not simulating, more than StartBehindTicks behind, and no Escape in
    /// the last RetryAfterCancelSeconds.
    /// </summary>
    public static bool ShouldStart(bool connectedToStandalone, bool replay, bool simulating, int ticksBehind,
        float now, float? canceledAt)
    {
        if (!connectedToStandalone || replay || simulating) return false;
        if (ticksBehind <= StartBehindTicks) return false;
        if (canceledAt.HasValue && now - canceledAt.Value < RetryAfterCancelSeconds) return false;
        return true;
    }

    /// <summary>
    /// Leave the catch-up before a CreateJoinPoint issued to this client: standalone, no replay, issued to self, in a
    /// catch-up.
    /// </summary>
    public static bool LeaveForJoinPoint(bool connectedToStandalone, bool replay, bool issuedToSelf, bool inCatchUp) =>
        connectedToStandalone && !replay && issuedToSelf && inCatchUp;
}
