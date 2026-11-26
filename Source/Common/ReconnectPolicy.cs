using System;

namespace Multiplayer.Common;

public enum ReconnectAdvice : byte { None, Manual, Auto }

/// <summary>Pure rules for the client's reconnect offer after a disconnect (spec 3.8).</summary>
public static class ReconnectPolicy
{
    public const int MaxAttempts = 40;

    private static readonly double[] StepSeconds = { 5, 10, 20, 40, 60 };

    public static ReconnectAdvice Advise(MpDisconnectReason reason, bool standalone, bool inSequence, bool wasInSession,
        bool autoEnabled)
    {
        if (!standalone) return ReconnectAdvice.None;

        ReconnectAdvice advice;
        switch (reason)
        {
            case MpDisconnectReason.NetFailed:
            case MpDisconnectReason.ConnectingFailed:
            case MpDisconnectReason.ServerClosed:
            case MpDisconnectReason.ServerStarting:
            case MpDisconnectReason.Throttled:
            case MpDisconnectReason.ServerFull:
                advice = ReconnectAdvice.Auto;
                break;
            case MpDisconnectReason.UsernameAlreadyOnline:
                advice = inSequence ? ReconnectAdvice.Auto : ReconnectAdvice.None;
                break;
            case MpDisconnectReason.Generic:
            case MpDisconnectReason.ServerPacketRead:
            case MpDisconnectReason.StateException:
                advice = ReconnectAdvice.Manual;
                break;
            default:
                advice = ReconnectAdvice.None;
                break;
        }

        if (advice == ReconnectAdvice.Auto && (!(wasInSession || inSequence) || !autoEnabled))
            advice = ReconnectAdvice.Manual;
        return advice;
    }

    public static bool AdvancesBackoff(MpDisconnectReason reason) =>
        reason != MpDisconnectReason.Throttled && reason != MpDisconnectReason.UsernameAlreadyOnline;

    public static double DelaySeconds(int step, MpDisconnectReason reason, double jitter01)
    {
        if (!AdvancesBackoff(reason)) return 3 + 2 * jitter01;
        if (step < 0) step = 0;
        return StepSeconds[Math.Min(step, StepSeconds.Length - 1)] * (0.8 + 0.4 * jitter01);
    }

    public static bool GivesUp(int attempts, double elapsedSeconds, int budgetMinutes) =>
        attempts >= MaxAttempts || elapsedSeconds >= budgetMinutes * 60.0;
}
