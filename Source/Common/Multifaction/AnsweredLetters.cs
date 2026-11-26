using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The answered letters (W5 safety, lead ruling 2a): the ids of the letters whose synced choice has answered them. The
/// set is saved world state, written only by a letter-choice command while it runs, so every PC holds the same set. It
/// has no cap: a dropped id would open an answered letter again, and a PC may already have culled that letter from its
/// archive. It grows by one int per answered letter. The save form lists the ids in ascending order.
/// </summary>
public sealed class AnsweredLetters
{
    private readonly SortedSet<int> ids = new();

    /// <summary>Marks a letter answered. An id already present changes nothing.</summary>
    public void Add(int letterId) => ids.Add(letterId);

    public bool Contains(int letterId) => ids.Contains(letterId);

    /// <summary>The ids in ascending order.</summary>
    public List<int> ToSaved() => new(ids);

    /// <summary>The set of a saved list. A save without the node reads null, which gives an empty set; a repeat is read once.</summary>
    public static AnsweredLetters FromSaved(IReadOnlyList<int>? saved)
    {
        var answered = new AnsweredLetters();
        if (saved == null) return answered;

        foreach (var id in saved)
            answered.Add(id);

        return answered;
    }
}
