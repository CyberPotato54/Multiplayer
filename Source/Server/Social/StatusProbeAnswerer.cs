using System.Net;
using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Multiplayer.Server.Social;

/// <summary>
/// Answers the pre-login status probe of a stranger. The listener calls <see cref="Answer"/> from whichever thread polls
/// the network; the answer is built from an immutable <see cref="ProbeSnapshot"/> that the server thread refreshes once a
/// second, so no lock on game state and no list walk happens here. A request that is not well formed, or that is over
/// a limit, gets no answer and no log line of its own; the drops are counted and logged once a minute as a number, never
/// with an address. With reveal off, while the server starts to stop, or before the first snapshot, nothing is answered.
/// </summary>
public sealed class StatusProbeAnswerer
{
    public const int LogEverySeconds = 60;

    private readonly StatusProbeLimiter limiter;
    private readonly object limiterGate = new();
    private volatile ProbeSnapshot? snapshot;
    private long dropped;
    private int secondsSinceLog;

    public StatusProbeAnswerer(Func<long> nowMs) => limiter = new StatusProbeLimiter(nowMs);

    /// <summary>The server's state as a stranger may see it. Null means no answer.</summary>
    public sealed record ProbeSnapshot(ProbeState State, ProbeReveal Reveal, int Players, int Protocol, string Version);

    public ProbeSnapshot? Current => snapshot;

    /// <summary>Called on the server thread, once a second. Replaces the snapshot as a whole.</summary>
    public void Refresh(MultiplayerServer server) => snapshot = Build(server);

    public void Stop() => snapshot = null;

    public static ProbeSnapshot? Build(MultiplayerServer server)
    {
        if (!server.IsStandaloneServer || server.Stopping || !server.running) return null;
        var reveal = SocialSettings.Of(server).Reveal;
        if (reveal == StatusReveal.Off) return null;

        // A server that is in bootstrap mode or has no world yet reads as starting, so a stranger cannot tell an
        // unconfigured server from one that is loading.
        var state = server.BootstrapMode || !server.FullyStarted ? ProbeState.Starting : ProbeState.Up;
        var players = server.playerManager.Players.Count(p => p.IsPlaying && !p.IsArbiter);
        return new ProbeSnapshot(state, reveal == StatusReveal.Counts ? ProbeReveal.Counts : ProbeReveal.State, players,
            MpVersion.Protocol, MpVersion.Version);
    }

    public byte[]? Answer(IPEndPoint from, byte[] data, int offset, int length)
    {
        var current = snapshot;
        if (current == null) return null;

        var nonce = StatusProbe.DecodeRequest(data, offset, length);
        if (nonce == null)
        {
            Interlocked.Increment(ref dropped);
            return null;
        }

        bool allowed;
        lock (limiterGate) allowed = limiter.Allow(from.Address);
        if (!allowed)
        {
            Interlocked.Increment(ref dropped);
            return null;
        }

        return StatusProbe.EncodeAnswer(nonce, current.State, current.Reveal, current.Players, current.Protocol,
            current.Version);
    }

    /// <summary>Once a minute: one log line with the number of requests dropped, when there were any.</summary>
    public void OnSecond()
    {
        if (++secondsSinceLog < LogEverySeconds) return;
        secondsSinceLog = 0;
        var count = Interlocked.Exchange(ref dropped, 0);
        if (count > 0) ServerLog.Log($"Status probe: {count} requests were dropped in the last minute.");
    }
}
