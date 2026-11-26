using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// The values a bracket saves on entry and gives back on exit, as a stack, because brackets nest on one object (a
/// command runs inside a tick's bracket) and a single field lets the inner bracket overwrite the outer one's value.
/// AsyncWorldTimeComp uses it for the time speed the game had installed before its PreContext set the world's speed.
/// </summary>
public sealed class ContextValueStack<T>
{
    private readonly Stack<T> saved = new();

    public int Depth => saved.Count;

    public void Save(T value) => saved.Push(value);

    /// <summary>False when nothing was saved, which is an unbalanced exit; <paramref name="value"/> is then the
    /// default and the caller leaves the installed value alone.</summary>
    public bool TryRestore(out T value)
    {
        if (saved.Count == 0)
        {
            value = default!;
            return false;
        }

        value = saved.Pop();
        return true;
    }
}
