using System.Collections.Generic;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The vote path of the visit link (addendum 3.4 step 3, Task 22). Votes are read as a union and never copied: a vote
/// stays under the tickable id it was sent for, and the rules take the lowest vote stored under any id of a group. A
/// vote for a map writes every map of its group through VisitLinkRules.ApplyVote, and under LowestWins a map whose
/// group the census changed takes the votes of its group after.
/// </summary>
public static class VisitLinkVotes
{
    /// <summary>
    /// Every player's stored votes as (tickable id, vote). The rules take a minimum, so the order of the players and of
    /// their votes does not matter.
    /// </summary>
    public static List<KeyValuePair<int, byte>> Flatten()
    {
        var votes = new List<KeyValuePair<int, byte>>();
        foreach (var player in Multiplayer.GameComp.playerData.Values)
            foreach (var vote in player.AllTimeVotes)
                votes.Add(new KeyValuePair<int, byte>(vote.Key, (byte)vote.Value));
        return votes;
    }

    /// <summary>
    /// A TimeSpeedVote for a map tickable under async time, after HandleTimeVote stored it. The rule takes the union of
    /// the group's stored votes and the MapTimeSpeed requests of the command's Timer value, marks the group with that
    /// union (ruling A132) and lifts the hold mark for a player's vote of 1 to 4. Each listed live map takes its speed
    /// alone. ApplyVote suspends no edge today; the log keeps a later rule that does in step with ExecuteCmd's.
    /// </summary>
    public static void OnVote(AsyncTimeComp tickable, ScheduledCommand cmd, TimeVote vote)
    {
        var suspended = VisitLinkRules.SuspendedKeys(Multiplayer.WorldComp.visitLinks.State);
        var writes = VisitLinkRules.ApplyVote(Multiplayer.WorldComp.visitLinks.State, tickable.TickableId, cmd.ticks,
            (byte)vote, cmd.playerId == ScheduledCommand.NoPlayer, Flatten());
        foreach (var write in writes)
            Find.Maps.GetById(write.Key)?.AsyncTime()?.SetSpeedNoPropagation((TimeSpeed)write.Value);

        VisitLinkCensus.LogNewSuspensions(suspended,
            VisitLinkRules.SuspendedKeys(Multiplayer.WorldComp.visitLinks.State));
    }

    /// <summary>
    /// Step 8 of the census, under LowestWins only: each map whose group set the census changed takes the lowest vote
    /// over its group after. Each live map takes its speed alone. The result holds the speeds written, by map id, so
    /// the census's log lines and digest read them.
    /// </summary>
    public static SortedDictionary<int, byte> AfterCensus(IReadOnlyList<int[]> before, IReadOnlyList<int[]> after)
    {
        var written = new SortedDictionary<int, byte>();
        foreach (var split in VisitLinkRules.SplitSpeedsFromVotes(before, after, Flatten()))
        {
            if (Find.Maps.GetById(split.Key)?.AsyncTime() is not { } time) continue;
            time.SetSpeedNoPropagation((TimeSpeed)split.Value);
            written[split.Key] = split.Value;
        }

        return written;
    }
}
