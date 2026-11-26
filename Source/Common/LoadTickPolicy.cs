namespace Multiplayer.Common;

/// <summary>
/// Whether a tickable takes the one tick that follows a load. The client ticks every tickable once after a load to
/// initialise its caches. A tickable that would not tick at the next timer tick (rate 0: a map paused by a letter or a
/// server hold, a map under a pausing session, or the world while every map is paused) must not simulate that tick,
/// or a held colony moves at every join point while its owner is away. TickPatch.DoTick skips a tickable when
/// <c>TimePerTick</c> is 0, which is the case exactly when <c>ActualRateMultiplier</c> is 0, so this rule takes that
/// same rate.
/// </summary>
public static class LoadTickPolicy
{
    public static bool TicksAfterLoad(float rate) => rate > 0f;
}
