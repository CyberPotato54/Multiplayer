#nullable enable
namespace Multiplayer.Common.Multifaction;

/// <summary>
/// What a draft of the colony difficulty window was made from: the three objects of the live storyteller at that moment. The
/// storyteller object keeps its identity when its colony changes, but a change assigns a new difficulty object, so a draft is
/// stale when any of the three is no longer the same object.
/// </summary>
public readonly struct DraftBasis
{
    private readonly object? def;
    private readonly object? difficultyDef;
    private readonly object? values;

    public DraftBasis(object? def, object? difficultyDef, object? values)
    {
        this.def = def;
        this.difficultyDef = difficultyDef;
        this.values = values;
    }

    public bool IsStale(object? nowDef, object? nowDifficultyDef, object? nowValues) =>
        !ReferenceEquals(def, nowDef) || !ReferenceEquals(difficultyDef, nowDifficultyDef) || !ReferenceEquals(values, nowValues);
}
