namespace Multiplayer.Common;

public enum ResyncStop : byte { None, QuickRepeat, Cap }

/// <summary>Cap on automatic resyncs for one run of the game (spec 3.9). A refusal is final.</summary>
public sealed class ResyncBudget(int max = 3, double quickRepeatSeconds = 600)
{
    private ResyncStop stop;
    private double lastUse;

    public int Used { get; private set; }

    /// <summary>None when an automatic resync is allowed now. A refusal is kept and returned by every later call.</summary>
    public ResyncStop Check(double nowSeconds)
    {
        if (stop != ResyncStop.None) return stop;

        if (Used >= max)
            stop = ResyncStop.Cap;
        else if (Used > 0 && nowSeconds - lastUse < quickRepeatSeconds)
            stop = ResyncStop.QuickRepeat;

        return stop;
    }

    /// <summary>Check, then count one use.</summary>
    public bool TryConsume(double nowSeconds)
    {
        if (Check(nowSeconds) != ResyncStop.None) return false;

        Used++;
        lastUse = nowSeconds;
        return true;
    }
}
