namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The wait between two new metalhorror biosignature implants of one colony (v0.1.3 DLC clocks), counted on the world clock.
/// Pure. The game's own rule is "30 days since the last implant, 1,800,000 ticks"; only the stamp it is judged against changes
/// (one per colony instead of one for the game).
/// </summary>
public static class MetalhorrorCooldown
{
    /// <summary>The game's MinTimeBetweenNewMetalhorrorBiosignatureImplants: 30 days.</summary>
    public const int Length = 1800000;

    /// <summary>The game's start value, which makes the very first implant possible at tick 0.</summary>
    public const int Unset = -1800000;

    /// <summary>A new implant may occur when at least <see cref="Length"/> ticks have passed since <paramref name="last"/>.</summary>
    public static bool Occurs(int now, int last) => (long)now - last >= Length;
}
