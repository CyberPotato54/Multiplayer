using System;

namespace Multiplayer.Common;

/// <summary>
/// Whether a reload path disposes the current game before it drops the game's maps and world.
/// MemoryUtility.ClearAllMapsAndWorld only sets fields to null. The native buffers of the path finders and grids, the
/// map meshes and the planet layers' arrays are freed only by Game.Dispose, so every path that replaces the game must
/// dispose it first, as vanilla's GenScene.GoToMainMenu and GameDataSaveLoader.LoadGame do. Game.Dispose calls Unity
/// APIs that only work on the main thread (Object.Destroy, Resources.UnloadUnusedAssets), so it never runs elsewhere:
/// off the main thread it would throw inside Map.Dispose and abort the reload. It runs once per game: a second call on
/// a game that was already disposed is skipped.
/// </summary>
public static class ReloadDisposePolicy
{
    public enum Decision
    {
        Dispose,
        NoGame,
        AlreadyDisposed,
        NotOnMainThread,
    }

    public static Decision Decide(bool gameExists, bool alreadyDisposed, bool onMainThread) =>
        !gameExists ? Decision.NoGame
        : alreadyDisposed ? Decision.AlreadyDisposed
        : !onMainThread ? Decision.NotOnMainThread
        : Decision.Dispose;
}

/// <summary>
/// Applies ReloadDisposePolicy to the current game and remembers the game it last allowed to dispose, so that a second
/// reload path on the same game skips it. It holds the game through a weak reference only, so a disposed game can
/// still be collected.
/// </summary>
public sealed class ReloadDisposeGuard<T> where T : class
{
    private readonly WeakReference<T?> lastDisposed = new(null);

    public ReloadDisposePolicy.Decision Decide(T? game, bool onMainThread)
    {
        var alreadyDisposed = game != null && lastDisposed.TryGetTarget(out var last) && ReferenceEquals(last, game);
        var decision = ReloadDisposePolicy.Decide(game != null, alreadyDisposed, onMainThread);
        if (decision == ReloadDisposePolicy.Decision.Dispose)
            lastDisposed.SetTarget(game);
        return decision;
    }
}
