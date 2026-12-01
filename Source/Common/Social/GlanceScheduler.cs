namespace Multiplayer.Common.Social;

/// <summary>
/// When the line under an address may start a probe. A probe starts only when the text has stood unchanged for a second
/// (so typing an address asks about the finished address, never about each prefix), when none is running, and when the
/// last answer for that address is 30 seconds old or missing. Pure; the clock is milliseconds. Each line on screen has its
/// own scheduler, because two lines that share one keep resetting each other.
/// </summary>
public sealed class GlanceScheduler
{
    public const long SettleMs = 1000, RepeatMs = 30000, GapMs = 2000;

    private string? target;
    private long changedMs;
    private long lastCallMs = long.MinValue / 2;

    public bool ShouldProbe(string text, long nowMs, long? lastCheckedMs, bool probing)
    {
        // One scheduler per line: a text that changed, or one that was not drawn for two seconds, starts the wait again,
        // so an address typed and then backspaced to an earlier text does not probe at once.
        if (target == null || target != text || nowMs - lastCallMs > GapMs)
        {
            target = text;
            changedMs = nowMs;
        }

        lastCallMs = nowMs;

        if (probing || nowMs - changedMs < SettleMs) return false;
        return lastCheckedMs == null || nowMs - lastCheckedMs.Value >= RepeatMs;
    }
}
