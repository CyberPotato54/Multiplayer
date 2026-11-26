using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>A sync window as the client's desync check lists it.</summary>
public interface ISyncWindow
{
    /// <summary>The timer value the window began at. It is all that names a window.</summary>
    int StartTick { get; }

    /// <summary>True for a window this client built, false for one the server sent.</summary>
    bool IsLocal { get; }

    /// <summary>Called when the window leaves the list without a comparison.</summary>
    void Clear();
}

public enum KnownOpinionStep
{
    /// <summary>Nothing to compare with yet. The opinion waits in the list, unless the list was full.</summary>
    Held,

    /// <summary>The oldest opinion of the other side begins at another tick. The new opinion is not kept.</summary>
    NotAligned,

    /// <summary>The oldest opinion of the other side begins at the same tick. It left the list to be compared.</summary>
    Compare,
}

/// <summary>
/// The list of sync opinions a client holds until the other side's opinion of the same window arrives
/// (SyncCoordinator.knownClientOpinions). It holds opinions of one side at a time: the client's own while it is ahead
/// of the reference, the reference's while the client is behind (a player who is catching up after a join).
/// </summary>
public static class KnownOpinions
{
    /// <summary>
    /// Takes a new opinion. An opinion of the side the list holds waits in it. An opinion of the other side first
    /// removes every listed opinion that begins before it, and is then compared with the oldest one left when both
    /// begin at the same tick.
    ///
    /// The list is in start tick order, whatever order opinions arrive in. A player who joins adds the reference's
    /// initial opinions after the load, behind the ones the reference sent while the game loaded. Appended, they sat
    /// behind a newer opinion: every window of the catch-up was skipped as not lined up until the joiner reached that
    /// newer one, and the initial opinions were then removed as older without a comparison.
    ///
    /// Beyond the backlog the client's own list drops its oldest opinion, and the reference's list drops its newest.
    /// A client with a full list of the reference's opinions is that many windows behind. It reaches the oldest ones
    /// first, and each comparison makes room for a new one. Dropping the oldest instead left a joiner whose load or
    /// catch-up outlasted the backlog with nothing to compare until it was nearly level.
    /// </summary>
    public static KnownOpinionStep Add<T>(List<T> known, T opinion, int maxBacklog, out T? counterpart)
        where T : class, ISyncWindow
    {
        counterpart = null;

        if (known.Count == 0 || known[0].IsLocal == opinion.IsLocal)
        {
            // Behind every opinion that begins at the same tick or earlier, so two with one start tick keep the
            // order they were sent in.
            var index = known.Count;
            while (index > 0 && known[index - 1].StartTick > opinion.StartTick)
                index--;
            known.Insert(index, opinion);

            if (known.Count > maxBacklog)
                DropAt(known, opinion.IsLocal ? 0 : known.Count - 1);
            return KnownOpinionStep.Held;
        }

        // Remove all opinions that started before this one, as it's the most up-to-date one
        while (known.Count > 0 && known[0].StartTick < opinion.StartTick)
            DropAt(known, 0);

        // If there are none left, we don't need to compare this new one
        if (known.Count == 0)
        {
            known.Add(opinion);
            return KnownOpinionStep.Held;
        }

        if (known[0].StartTick != opinion.StartTick)
            return KnownOpinionStep.NotAligned;

        counterpart = known[0];
        known.RemoveAt(0);
        return KnownOpinionStep.Compare;
    }

    private static void DropAt<T>(List<T> known, int index) where T : class, ISyncWindow
    {
        var opinion = known[index];
        known.RemoveAt(index);
        opinion.Clear();
    }
}
