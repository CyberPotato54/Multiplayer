using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// A value that a scope sets and the outermost scope restores (design-sync 2a step 1). The client wraps
/// Current.Game.Scenario in it, so the scenario a player picks on the Create Faction tab lives only while one of the
/// creation pages' calls runs. A call that runs inside another (one page's Next opens the next page, whose PreOpen runs
/// within) nests: every scope sets the value, and only the end of the outermost scope puts back the value that scope
/// found. A second end of the same scope does nothing.
/// </summary>
public sealed class ScopedValue<T>
{
    private readonly Func<T> get;
    private readonly Action<T> set;
    private T saved = default!;

    public ScopedValue(Func<T> get, Action<T> set)
    {
        this.get = get;
        this.set = set;
    }

    /// <summary>How many scopes are open.</summary>
    public int Depth { get; private set; }

    public IDisposable Enter(T value)
    {
        if (Depth == 0)
            saved = get();
        Depth++;
        set(value);
        return new End(this);
    }

    private void Leave()
    {
        Depth--;
        if (Depth != 0) return;
        var value = saved;
        saved = default!;
        set(value);
    }

    private sealed class End(ScopedValue<T> owner) : IDisposable
    {
        private bool ended;

        public void Dispose()
        {
            if (ended) return;
            ended = true;
            owner.Leave();
        }
    }
}
