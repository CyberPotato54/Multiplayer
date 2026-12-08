#nullable enable
using System;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Presence;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Remembers the view the player had (the world or a map, the camera, one selected colonist) in the local memory file and
/// brings it back after a heal reload, a reconnect or a rejoin, when it still exists. It runs in the interface only. The
/// map is changed through the game's own setter (Game.CurrentMap, which sends what a click on another map sends) and the
/// speed is never touched: a return leaves the colony as the server left it.
/// </summary>
public static class ViewRecallClient
{
    private const float SampleSeconds = 1f;
    private const float FlushSeconds = 10f;
    private const float EscapeGraceSeconds = 3f;
    private const int FailedKey = 0x56520001;

    private const float PendingTimeoutSeconds = 60f;

    // A reconnect that took longer than this is not a reconnect any more; a much later join says nothing of seconds.
    private const float ReconnectWindowSeconds = 1800f;

    // What the last restore did, for the rig: a count that grows with each restore, then what came back.
    public static int Restores { get; private set; }
    public static string LastRestored { get; private set; } = "none";
    public static int LastMapId { get; private set; } = -1;
    public static string LastReason { get; private set; } = "";

    private static void Record(string restored, int mapId, string reason)
    {
        LastRestored = restored;
        LastMapId = mapId;
        LastReason = reason;
        Restores++;
    }

    /// <summary>
    /// Set when a join has finished. The restore runs once, when the game is idle, and clears it. Setting or clearing it
    /// starts the Escape grace again, and setting it lets the next session end save a view again.
    /// </summary>
    public static bool Pending
    {
        get => pending;
        set
        {
            pending = value; pendingSince = 0f; escapePressed = false;
            if (value)
            {
                capturedSession = null;
                retryGate.Cancel();
                retryDue = false;
                retryMemory = null;
            }
        }
    }

    // The one-shot retry of a join-time restore that ended NotMine (a returning player who picks the colony after the join).
    // It is its own flag, not Pending, so the away window is not delayed. While it is armed the loaded memory is kept and the
    // sampler and the leave save write nothing, so the default camera does not overwrite the remembered view.
    private static readonly ViewRetry retryGate = new();
    private static ViewMemory? retryMemory;
    private static bool retryDue;

    /// <summary>The own faction changed (a successful change in ClientPlayingState.HandleSetFaction): the armed retry may run.</summary>
    public static void NoteOwnFactionChanged()
    {
        if (retryGate.SuppressesWrites(Time.realtimeSinceStartup)) retryDue = true;
    }

    private static bool pending;
    private static float pendingSince;
    private static bool escapePressed;
    private static float droppedAt = -1f;
    private static bool reconnectingNow;

    // The session whose end already saved a view: a second capture of it (Stop after Disconnected) saves nothing.
    private static object? capturedSession;

    // The sampled view and the server and account it was read for. It is never used for another key.
    private static string? sampledKey;
    private static ViewMemory? sampled;
    private static ViewMemory? flushed;
    private static float lastSample = -100f;
    private static float lastFlush = -100f;

    /// <summary>The connection dropped now; the next restore says how long the reconnect took.</summary>
    public static void NoteDropped()
    {
        droppedAt = Time.realtimeSinceStartup;
        // A drop also ends a failed reconnect attempt: only the next attempt can say how long a reconnect took.
        reconnectingNow = false;
    }

    /// <summary>A reconnect attempt starts: the next restore may say how long the reconnect took.</summary>
    public static void NoteReconnect() => reconnectingNow = true;

    /// <summary>
    /// A top row drawer, once a frame: the restore when one is pending and the game is idle, otherwise the sampler of the
    /// current view. Returns no height.
    /// </summary>
    public static float Tick(float y)
    {
        if (Event.current == null || Event.current.type != EventType.Repaint) return 0f;
        if (Multiplayer.Client == null || Multiplayer.session == null) return 0f;

        try
        {
            if (Pending)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) escapePressed = true;
                if (pendingSince <= 0f) pendingSince = Time.realtimeSinceStartup;

                // No map ever came, or the game never went idle: give up instead of restoring much later.
                if (Time.realtimeSinceStartup - pendingSince > PendingTimeoutSeconds)
                {
                    Pending = false;
                    return 0f;
                }

                if (Multiplayer.InInterface && !TickPatch.Simulating &&
                    Find.WindowStack.WindowOfType<DisconnectedWindow>() == null && Find.Maps.Count > 0 &&
                    Find.CurrentMap != null)
                    Restore();

                return 0f;
            }

            RetryTick();
            Sample();
        }
        catch (Exception e)
        {
            Pending = false;
            Log.ErrorOnce($"Remembering the view failed: {e}", FailedKey);
        }

        return 0f;
    }

    // Once a second the view is read; when it changed it is written at most every 10 seconds.
    private static void Sample()
    {
        var now = Time.realtimeSinceStartup;
        if (now - lastSample < SampleSeconds) return;
        lastSample = now;

        // Not while a retry of the restore is armed: the camera is still the default one and would overwrite the memory.
        if (retryGate.SuppressesWrites(now)) return;

        // Not while the join catches up: the camera is still the default one then.
        if (!Multiplayer.InInterface || TickPatch.Simulating) return;
        var key = MemoryStore.CurrentKey();
        if (key == null) return;
        if (sampledKey != key)
        {
            sampledKey = key;
            sampled = null;
            flushed = null;
            lastFlush = -100f;
        }

        var view = ReadView();
        if (view == null) return;

        sampled = view;
        if (now - lastFlush >= FlushSeconds && Changed(view, flushed))
            Flush(view, leaving: false);
    }

    /// <summary>The view now, or null when no map is in view yet.</summary>
    private static ViewMemory? ReadView()
    {
        if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || Find.CameraDriver == null) return null;

        // The world view is not remembered: a return to it asks the server for a join point. The last map view stays.
        if (WorldRendererUtility.WorldSelected) return null;

        var thingId = 0;
        if (Find.Selector.SingleSelectedThing is Pawn pawn && pawn.IsColonist) thingId = pawn.thingIDNumber;

        var pos = Find.CameraDriver.rootPos;
        return new ViewMemory("map", Find.CurrentMap.uniqueID, pos.x, pos.z, Find.CameraDriver.RootSize, thingId, Now());
    }

    /// <summary>
    /// Saves the view and the time of the leave. Called where a session ends: a heal reload, a drop and a stop. While a
    /// restore is still pending the camera is still the default one, so no view is saved (the leave time is) and the pending flag
    /// is dropped.
    /// </summary>
    public static void Capture()
    {
        try
        {
            if (ReferenceEquals(capturedSession, Multiplayer.session)) return;
            capturedSession = Multiplayer.session;

            if (Pending)
            {
                // The camera is still the default one, so no view is saved. The leave time is: a heal reload in the first
                // seconds of a join would otherwise measure "away" from an older leave and could open the window again.
                Pending = false;
                MemoryStore.Update(memory => memory.LastLeaveUnix = Now());
                return;
            }

            // The snapshots are saved even when no view can be read; the recorder has its own try.
            AwayRecorder.SaveSnapshots();

            // A leave while the retry is armed has the default camera: only the leave time is saved.
            if (retryGate.SuppressesWrites(Time.realtimeSinceStartup))
            {
                MemoryStore.Update(memory => memory.LastLeaveUnix = Now());
                return;
            }

            var key = MemoryStore.CurrentKey();
            var view = ReadView() ?? (sampledKey == key ? sampled : null);
            if (view == null) return;
            Flush(view with { SavedUnix = Now() }, leaving: true);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Saving the view failed: {e}", FailedKey + 1);
        }
    }

    private static void Flush(ViewMemory view, bool leaving)
    {
        lastFlush = Time.realtimeSinceStartup;
        flushed = view;
        MemoryStore.Update(memory =>
        {
            memory.View = view;
            if (leaving) memory.LastLeaveUnix = Now();
        });
    }

    private static bool Changed(ViewMemory a, ViewMemory? b) =>
        b == null || a.Kind != b.Kind || a.MapId != b.MapId || a.SelectedThingId != b.SelectedThingId ||
        Mathf.Abs(a.X - b.X) > 0.5f || Mathf.Abs(a.Z - b.Z) > 0.5f || Mathf.Abs(a.Size - b.Size) > 0.2f;

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static bool Idle() =>
        Multiplayer.InInterface && !TickPatch.Simulating && Find.WindowStack.WindowOfType<DisconnectedWindow>() == null &&
        Find.Maps.Count > 0 && Find.CurrentMap != null;

    private static bool OwnHasMap() =>
        Find.WorldObjects.Settlements.Any(s => s.Faction == Multiplayer.RealPlayerFaction && s.HasMap);

    // Runs the armed retry once, when the own faction has a map and the game is idle; gives up at the timeout.
    private static void RetryTick()
    {
        if (!retryDue) return;
        var now = Time.realtimeSinceStartup;
        if (!retryGate.SuppressesWrites(now))
        {
            retryDue = false;
            retryGate.TryRun(now, false);
            return;
        }

        if (Idle() && retryGate.TryRun(now, OwnHasMap()))
        {
            retryDue = false;
            Restore(retry: true);
        }
    }

    private static void Restore(bool retry = false)
    {
        var dropped = retry ? -1f : droppedAt;
        var reconnecting = !retry && reconnectingNow;
        droppedAt = -1f;
        reconnectingNow = false;
        var skipped = !retry && escapePressed && Time.realtimeSinceStartup - pendingSince <= EscapeGraceSeconds;

        // Cleared first: a throw below must not run the restore again on the next frame.
        Pending = false;
        lastFlush = Time.realtimeSinceStartup;
        if (skipped)
        {
            Record("none", -1, "escape");
            return;
        }

        var view = retry && retryMemory != null ? retryMemory : MemoryStore.Load(MemoryStore.CurrentKey()).View;
        if (view == null)
        {
            Record("none", -1, "nofile");
            return;
        }

        var ownHasMap = OwnHasMap();
        var thingMap = -1;
        if (view.SelectedThingId != 0 && Multiplayer.ThingsById.TryGetValue(view.SelectedThingId, out var remembered) &&
            remembered is Pawn { Spawned: true } spawned)
            thingMap = spawned.Map.uniqueID;

        var range = Find.CameraDriver.config.sizeRange;
        var facts = new ViewFacts(Find.Maps.Select(m => m.uniqueID).ToList(), ownHasMap, thingMap, range.min, range.max);
        var decision = ViewRecall.Decide(view, Now(), facts);

        // Only a map view comes back. A world view (an older file) is left alone: the join already shows a map.
        if (decision.Action != ViewAction.Map)
        {
            // NotMine: a returning player may pick the colony after the join. Keep the memory and wait for that, once.
            if (!retry && decision.Reason == ViewSkip.NotMine)
            {
                retryMemory = view;
                retryGate.Restored(ViewSkip.NotMine, Time.realtimeSinceStartup);
            }

            Record("none", -1, decision.Action == ViewAction.World ? "world" : decision.Reason.ToString());
            return;
        }

        string back;
        {
            var map = Find.Maps.First(m => m.uniqueID == decision.MapId);
            if (WorldRendererUtility.WorldSelected) CameraJumper.TryHideWorld();
#if HARNESS_CONTROL_RECALL_DIRECT
            // Control build of the rig only: the map field written straight, which skips the setter and the viewed-map update.
            Current.Game.currentMapIndex = (sbyte)map.Index;
#else
            if (Find.CurrentMap != map) Current.Game.CurrentMap = map;
#endif

            Find.CameraDriver.SetRootPosAndSize(new Vector3(decision.X, Find.CameraDriver.rootPos.y, decision.Z), decision.Size);

            var name = map.Parent?.Label ?? map.ToString();
            back = ViewTexts.BackOnMap(name);
            if (decision.Select && Multiplayer.ThingsById.TryGetValue(decision.ThingId, out var thing) && thing is Pawn pawn)
            {
                Find.Selector.ClearSelection();
                Find.Selector.Select(pawn, false);
                back = ViewTexts.BackWithSelected(name, pawn.LabelShort);
            }
        }

        Record("map", decision.MapId, "");
        var seconds = dropped >= 0f && reconnecting && Time.realtimeSinceStartup - dropped <= ReconnectWindowSeconds ? Mathf.Max(0, Mathf.RoundToInt(Time.realtimeSinceStartup - dropped)) : -1;
        Messages.Message(seconds >= 0 ? ViewTexts.JoinedBack(seconds, back) : back, MessageTypeDefOf.SilentInput, false);

        var current = Find.CurrentMap;
        if (current != null && HeldMaps.IsHeld(current))
            Messages.Message(ViewTexts.ColonyHeld, MessageTypeDefOf.SilentInput, false);
        else if (current != null && current.AsyncTime().Paused)
            Messages.Message(ViewTexts.ColonyPaused, MessageTypeDefOf.SilentInput, false);
    }
}
