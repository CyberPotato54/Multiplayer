namespace Multiplayer.Common.Presence;

/// <summary>
/// The one-shot retry of the view restore. A join-time restore that ends NotMine (the player came back as a spectator and
/// has not picked a colony yet) arms it; the retry runs once, when the own faction changes and owns a map, within the window.
/// While it is armed the loaded memory is kept and the sampler writes nothing, so the default camera cannot overwrite the
/// remembered view. It is interface-only state: it never touches the game and sends nothing.
/// </summary>
public sealed class ViewRetry
{
    public const float WindowSeconds = 60f;

    private bool armed;
    private float armedAt;

    /// <summary>The pure rule: only NotMine, with a map owned now, within the window, retries.</summary>
    public static bool ShouldRetry(ViewSkip reason, double ageSeconds, bool ownsMapNow) =>
        reason == ViewSkip.NotMine && ownsMapNow && ageSeconds >= 0 && ageSeconds <= WindowSeconds;

    /// <summary>The result of a restore; only NotMine arms. A later result replaces an earlier arming.</summary>
    public void Restored(ViewSkip reason, float now)
    {
        armed = reason == ViewSkip.NotMine;
        armedAt = now;
    }

    public void Cancel() => armed = false;

    /// <summary>True while armed and inside the window: the sampler and the leave save write nothing.</summary>
    public bool SuppressesWrites(float now) => armed && now - armedAt <= WindowSeconds;

    /// <summary>
    /// True once when the retry should run now. It disarms then (a second retry never runs) and at the timeout. When the
    /// own faction owns no map yet it stays armed until the window ends.
    /// </summary>
    public bool TryRun(float now, bool ownsMapNow)
    {
        if (!armed) return false;
        var age = now - armedAt;
        if (age > WindowSeconds)
        {
            armed = false;
            return false;
        }

        if (!ShouldRetry(ViewSkip.NotMine, age, ownsMapNow)) return false;
        armed = false;
        return true;
    }
}
