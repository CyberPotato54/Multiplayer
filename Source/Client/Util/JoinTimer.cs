#nullable enable
using Multiplayer.Common.Presence;
using UnityEngine;

namespace Multiplayer.Client;

/// <summary>
/// Times a join for the joining screen: from the start of the world download to the first tick of the new game. It
/// remembers the last join's seconds in the local memory file and tells the window the join's catch-up progress.
/// Real time only; it reads and writes nothing of the game.
/// </summary>
public static class JoinTimer
{
    private static float startedAt = -1f;

    // The last join's seconds for one server and account, read from the memory file the first time the window asks.
    private static string? lastJoinKey;

    // The key is a hash of the server and account; it is made once for each session, not on every frame.
    private static object? keySession;
    private static string? sessionKey;
    private static int lastJoinSeconds;
    private static int catchUpStart = -1;

    /// <summary>True from the join's world data until the new game's first tick; the catch-up text is the join's.</summary>
    public static bool CatchingUp { get; private set; }

    public static void Start()
    {
        startedAt = Time.realtimeSinceStartup;
        CatchingUp = false;
        catchUpStart = -1;
    }

    public static void BeginCatchUp()
    {
        CatchingUp = true;
        catchUpStart = -1;
    }

    public static void Finished()
    {
        CatchingUp = false;
        if (startedAt < 0f) return;

        var seconds = Mathf.Max(0, Mathf.RoundToInt(Time.realtimeSinceStartup - startedAt));
        startedAt = -1f;

        var key = MemoryStore.CurrentKey();
        var memory = MemoryStore.Load(key);
        memory.LastJoinSeconds = seconds;
        MemoryStore.Save(key, memory);
        lastJoinKey = null;
    }

    /// <summary>The "your last join took" line, or null when no earlier join is remembered.</summary>
    public static string? LastJoinLine()
    {
        if (!ReferenceEquals(keySession, Multiplayer.session))
        {
            keySession = Multiplayer.session;
            sessionKey = MemoryStore.CurrentKey();
        }

        var key = sessionKey;
        if (key == null)
        {
            // The connection may not be named yet: ask again next frame.
            keySession = null;
            return null;
        }

        if (key != lastJoinKey)
        {
            lastJoinKey = key;
            lastJoinSeconds = MemoryStore.Load(key).LastJoinSeconds;
        }

        return lastJoinSeconds > 0 ? JoinTexts.LastJoin(lastJoinSeconds) : null;
    }

    /// <summary>Ticks run since the catch-up began. The start is the clock the first time it is asked.</summary>
    public static int CatchUpDone(int timer)
    {
        if (catchUpStart < 0) catchUpStart = timer;
        return timer - catchUpStart;
    }

    public static int CatchUpTotal(int tickUntil) => catchUpStart < 0 ? tickUntil : tickUntil - catchUpStart;
}
