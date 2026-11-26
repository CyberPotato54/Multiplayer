using System;

namespace Multiplayer.Common;

public enum AutoResyncStep : byte { Inactive, WaitingForFiles, Counting, Fire, Done }

/// <summary>Trigger rule of the automatic resync, one instance per desync window (spec 3.9).</summary>
public sealed class AutoResyncTimer
{
    public const double MaxWaitForFiles = 15, CountdownSeconds = 10;

    private readonly ResyncBudget budget;
    private readonly double openedAt;
    private AutoResyncStep step;
    private double countStart;
    private double lastNow;

    public AutoResyncTimer(bool standalone, bool desynced, bool enabled, ResyncBudget budget, double openedAt)
    {
        this.budget = budget;
        this.openedAt = openedAt;
        lastNow = openedAt;
        step = standalone && desynced && enabled ? AutoResyncStep.WaitingForFiles : AutoResyncStep.Inactive;
    }

    public ResyncStop StopReason { get; private set; }

    public int SecondsLeft =>
        step == AutoResyncStep.Counting
            ? Math.Max(1, (int)Math.Ceiling(CountdownSeconds - (lastNow - countStart)))
            : 0;

    public AutoResyncStep Update(double now, bool filesWritten)
    {
        lastNow = now;

        if (step == AutoResyncStep.Fire)
            step = AutoResyncStep.Done;
        if (step != AutoResyncStep.WaitingForFiles && step != AutoResyncStep.Counting)
            return step;

        if (step == AutoResyncStep.WaitingForFiles)
        {
            if (!filesWritten && now - openedAt < MaxWaitForFiles)
                return step;

            var stop = budget.Check(now);
            if (stop != ResyncStop.None)
            {
                StopReason = stop;
                return step = AutoResyncStep.Done;
            }

            step = AutoResyncStep.Counting;
            countStart = now;
            return step;
        }

        if (now - countStart < CountdownSeconds)
            return step;

        if (budget.TryConsume(now))
            return step = AutoResyncStep.Fire;

        StopReason = budget.Check(now);
        return step = AutoResyncStep.Done;
    }

    /// <summary>Any button of the window, Try resync included. Takes nothing from the budget.</summary>
    public void Cancel()
    {
        if (step != AutoResyncStep.Inactive)
            step = AutoResyncStep.Done;
    }
}
