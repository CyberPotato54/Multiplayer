namespace Multiplayer.Common.Multifaction;

/// <summary>
/// When a hypnosis ends (v0.1.3 DLC clocks). A hypnosis is stamped with the clock of the victim's map, because the attacker's job
/// runs in the victim's map tick, and it is judged on the clock of the map the victim is on. Pure.
/// </summary>
public static class HypnosisRule
{
    /// <summary>
    /// A hypnosis has ended when the victim's map clock is above its stamp (the game's own "greater than", so a stamp of
    /// <c>clock + ticks</c> lasts through <c>ticks</c> ticks and ends on the next). A victim on no map, or on a map with no clock,
    /// is released at once: a stamp from a map the pawn left cannot be read on another map's clock.
    /// </summary>
    public static bool Expired(int stamp, int? victimClock) => victimClock == null || victimClock > stamp;
}
