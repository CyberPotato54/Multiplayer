using RimWorld;

namespace Multiplayer.Client
{
    public static class SyncAnomaly
    {
        public static void Init()
        {
            // Investigate (level 0): sets CompProximityLetter.letterSent, which TryTakeOrderedJob's sync does not cover.
            // Ordinal 1 in 1.6.4871 (<GetFloatMenuOptions>b__1); ordinal 0 is Activate (OrderActivation), registered in
            // SyncDelegates.
            SyncDelegate.Lambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions), 1);
        }
    }
}
