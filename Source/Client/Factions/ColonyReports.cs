#nullable enable
using System;
using System.Collections.Generic;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Tells a standalone server about a big threat on this colony's map and about a fallen colonist, so that the friends
/// and the weekly chronicle can hear of it. The hooks only read game state and queue one chat line; they change no
/// simulated state and send nothing themselves. A threat letter or an incident runs on every machine of the colony, so
/// every machine queues the same line and the server keeps one (its dedupe key is the colony, the kind and the map's own
/// tick, which is the same number on each machine). The lines go out in <see cref="OnFrame"/>, once per frame outside any
/// tick, from a client that is playing and not catching up.
/// </summary>
public static class ColonyReports
{
    public const int MaxPending = 8, MaxPerFrame = 2;
    public const float DistressGapSeconds = 30f;

    private static readonly List<(string Line, bool Distress)> pending = new();
    private static float lastDistressAt = float.NegativeInfinity;

    /// <summary>
    /// True when this machine may report: a session on a standalone server, the connection playing, not a replay, not
    /// catching up, and a colony of its own (not the spectators).
    /// </summary>
    private static bool Reporting()
    {
        var session = Multiplayer.session;
        if (session == null || Multiplayer.Client is not { State: ConnectionStateEnum.ClientPlaying }) return false;
        if (!session.ConnectedToStandaloneServer || Multiplayer.IsReplay || TickPatch.Simulating || session.desynced)
            return false;

        var faction = Multiplayer.RealPlayerFaction;
        return faction != null && faction != Multiplayer.WorldComp.spectatorFaction;
    }

    /// <summary>Called by the hook of IncidentWorker.TryExecute with the result of the incident.</summary>
    public static void OnIncident(IncidentWorker worker, IncidentParms parms, bool succeeded)
    {
        try
        {
            if (!succeeded || worker.def.category != IncidentCategoryDefOf.ThreatBig) return;
            if (parms.target is not Map map) return;
            if (!Reporting() || MapRouting.OwnerOf(map) != Multiplayer.RealPlayerFaction) return;

            var kind = ReportLines.KindOf(worker.def.defName, parms.raidStrategy?.defName);
            Enqueue(ReportLines.Distress(kind, map.AsyncTime().mapTicks), true);
        }
        catch (Exception e)
        {
            Log.Warning(e.GetType().Name);
        }
    }

    /// <summary>Called by the hook of the letter stack with each new letter.</summary>
    public static void OnDeathLetter(Letter letter)
    {
        try
        {
            if (letter.def != LetterDefOf.Death) return;
            var targets = letter.lookTargets;
            if (targets == null) return;
            var thing = targets.PrimaryTarget.Thing;
            var pawn = thing as Pawn ?? (thing as Corpse)?.InnerPawn;
            if (pawn == null || !pawn.IsColonist) return;
            if (!Reporting() || pawn.Faction != Multiplayer.RealPlayerFaction) return;

            // The key is the pawn's id, the same number on every machine, so two deaths in one tick count twice.
            Enqueue(ReportLines.Death(pawn.thingIDNumber), false);
        }
        catch (Exception e)
        {
            Log.Warning(e.GetType().Name);
        }
    }

    private static void Enqueue(string line, bool distress)
    {
        if (pending.Count >= MaxPending) return;
        pending.Add((line, distress));
    }

    /// <summary>
    /// Sends what the hooks queued: at most two lines a frame and at most one distress line every 30 real seconds. A line
    /// that cannot go out because the client is not playing is dropped, so an old line never goes out at a later join.
    /// </summary>
    public static void OnFrame()
    {
        if (pending.Count == 0) return;

        try
        {
            if (!Reporting())
            {
                pending.Clear();
                return;
            }

            var now = Time.realtimeSinceStartup;
            var sent = 0;
            while (pending.Count > 0 && sent < MaxPerFrame)
            {
                var (line, distress) = pending[0];
                pending.RemoveAt(0);
                if (distress)
                {
                    if (now - lastDistressAt < DistressGapSeconds) continue;
                    lastDistressAt = now;
                }

                Multiplayer.Client.Send(ClientChatPacket.Create(line));
                sent++;
            }
        }
        catch (Exception e)
        {
            pending.Clear();
            Log.Warning(e.GetType().Name);
        }
    }
}

[HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute))]
static class ColonyReportsIncidentHook
{
    static void Postfix(IncidentWorker __instance, IncidentParms parms, bool __result) =>
        ColonyReports.OnIncident(__instance, parms, __result);
}

// Runs after the tick loop of TickPatch, which is this method's prefix, so no packet is written inside a tick.
[HarmonyPatch(typeof(TickManager), nameof(TickManager.TickManagerUpdate))]
static class ColonyReportsFlushHook
{
    static void Postfix() => ColonyReports.OnFrame();
}
