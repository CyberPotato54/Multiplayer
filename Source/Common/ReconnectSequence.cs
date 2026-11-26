using System;

namespace Multiplayer.Common;

public enum DropStage : byte { Joining, Loading, Playing }

public struct DropInfo
{
    public MpDisconnectReason Reason;
    public DropStage Stage;
    public bool Standalone, OwnAttempt, AutoEnabled;
    public int BudgetMinutes;
}

public struct ReconnectOffer
{
    public ReconnectAdvice Advice;
    public double DelaySeconds;
    public int Attempt;
    public bool GaveUp;
}

/// <summary>Bookkeeping of one reconnect sequence: its start, attempts, backoff step and end (spec 3.8).</summary>
public sealed class ReconnectSequence
{
    public const double ContinueSeconds = 300;

    private readonly Func<double> nowSeconds;
    private readonly Func<double> jitter01;
    private int step;
    private double firstDropAt;
    private double lastAttemptAt;
    private bool autoAllowed;
    private bool gaveUp;

    public ReconnectSequence(Func<double> nowSeconds, Func<double> jitter01)
    {
        this.nowSeconds = nowSeconds;
        this.jitter01 = jitter01;
    }

    public bool Active { get; private set; }
    public int Attempts { get; private set; }

    public ReconnectOffer OnDrop(in DropInfo drop)
    {
        var now = nowSeconds();
        var inside = Active && drop.OwnAttempt && (drop.Stage != DropStage.Playing || now - lastAttemptAt < ContinueSeconds);
        if (!inside)
        {
            if (drop.Stage == DropStage.Joining) End();
            else StartNew(now);
        }

        var advice = ReconnectPolicy.Advise(drop.Reason, drop.Standalone || inside, inside, drop.Stage != DropStage.Joining,
            drop.AutoEnabled);
        if (advice == ReconnectAdvice.None)
        {
            End();
            return default;
        }

        if (advice == ReconnectAdvice.Manual) return new ReconnectOffer { Advice = ReconnectAdvice.Manual };
        if (!autoAllowed) return new ReconnectOffer { Advice = ReconnectAdvice.Manual, GaveUp = gaveUp };
        if (ReconnectPolicy.GivesUp(Attempts, now - firstDropAt, drop.BudgetMinutes))
        {
            autoAllowed = false;
            gaveUp = true;
            return new ReconnectOffer { Advice = ReconnectAdvice.Manual, GaveUp = true };
        }

        var delay = ReconnectPolicy.DelaySeconds(step, drop.Reason, jitter01());
        if (ReconnectPolicy.AdvancesBackoff(drop.Reason)) step++;
        return new ReconnectOffer { Advice = ReconnectAdvice.Auto, DelaySeconds = delay, Attempt = Attempts + 1 };
    }

    /// <summary>The timer ran out or the player pressed Reconnect. False with no sequence.</summary>
    public bool OnAttemptStarted()
    {
        if (!Active) return false;
        Attempts++;
        lastAttemptAt = nowSeconds();
        return true;
    }

    /// <summary>The player pressed Cancel.</summary>
    public void CancelAuto()
    {
        autoAllowed = false;
        gaveUp = false;
    }

    /// <summary>The player left by "Quit to main menu" or "Close".</summary>
    public void End() => Active = false;

    private void StartNew(double now)
    {
        Active = true;
        Attempts = 0;
        step = 0;
        firstDropAt = now;
        lastAttemptAt = now;
        autoAllowed = true;
        gaveUp = false;
    }
}
