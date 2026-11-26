using System;
using System.Linq;
using System.Reflection;
using Verse;

namespace Multiplayer.Client.Saving;

/// <summary>
/// Synchronous long events that begin a scene change and leave the scene load to an asynchronous long event queued
/// after them: the dispose that a reload path queues in front of the event that clears the game (ReloadDisposal) and the
/// conversion to singleplayer (ConvertToSp). They run on the main thread. OnMainThread.Update handles no packets and runs
/// nothing while one of them is current, as during the scene load that follows, so nothing from the network reaches
/// the session or the game between the moment such an event becomes current and the end of the scene change.
/// </summary>
public static class SceneChangeEvents
{
    private static readonly MethodInfo stepRun = typeof(Step).GetMethod(nameof(Step.Run));

    public static void Queue(Action action, string textKey, bool hidden)
    {
        LongEventHandler.QueueLongEvent(new Step(action).Run, textKey, false, null, !hidden, hidden);
    }

    public static bool IsCurrent =>
        LongEventHandler.currentEvent?.eventAction?.GetInvocationList().Any(d => d.Method == stepRun) ?? false;

    private sealed class Step(Action action)
    {
        public void Run() => action();
    }
}
