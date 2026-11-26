namespace Multiplayer.Common;

public static class JoinPointPolicy
{
    /// <summary>
    /// Whether a client that has just saved and reloaded its game for a join point uploads the result to the server.
    /// Every client saves and reloads when it executes CreateJoinPoint, because the reload is part of the simulation:
    /// queueing its long event draws one value from the world's random state and the load ends with one tick of every
    /// tickable. Only one client uploads. On a standalone server that is the issuer the server named in the command
    /// (issuedBySelf, which is false while the client was simulating when it executed the command). In a hosted game it
    /// is the host or the arbiter. Nobody uploads while simulating (catching up) or while watching a replay.
    /// </summary>
    public static bool ShouldUpload(bool simulating, bool replay, bool connectedToStandalone, bool issuedBySelf,
        bool hosting, bool arbiter) =>
        !simulating && !replay && (connectedToStandalone ? issuedBySelf : hosting || arbiter);
}
