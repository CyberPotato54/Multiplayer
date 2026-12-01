namespace Multiplayer.Common;

public enum MergedChoice : byte { DownloadAndFreeze, FreezeOnly, NotNow }

public readonly record struct MergedOutcome(bool Download, bool Freeze);

/// <summary>What each button of the merged clean-join box does (P3).</summary>
public static class CleanJoinChoice
{
    public static MergedOutcome OutcomeOf(MergedChoice choice) => choice switch
    {
        MergedChoice.DownloadAndFreeze => new MergedOutcome(true, true),
        MergedChoice.FreezeOnly => new MergedOutcome(false, true),
        _ => new MergedOutcome(false, false)
    };
}
