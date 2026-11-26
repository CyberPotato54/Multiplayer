namespace Multiplayer.Common;

/// <summary>
/// The values the fork gives to game statics that vanilla draws once per process (design-sync 14b). A static drawn in
/// a class constructor depends on when that process first used the class, so two PCs can hold different values.
/// </summary>
public static class StartStatics
{
    /// <summary>QuestNode_Root_AncientSignalActivation.RaidDelayTicks: vanilla draws 60 * Rand.Range(5, 10), 300 to
    /// 540 ticks. The fork sets the middle of that range at every multiplayer load. Quests already made keep the delay
    /// they saved.</summary>
    public const int RaidDelayTicks = 420;
}
