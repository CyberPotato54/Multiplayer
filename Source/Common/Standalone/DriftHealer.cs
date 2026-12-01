using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// Heals a player whose game differs from the reference of the standalone desync check (Log mode): the server tells the
/// player and, once the reference has made a fresh join point, asks the player to reload. The reference is kept, so with
/// two players a drifted reference is not healed (see docs/hosting-unraid.md, "Healing a drifted player"). All calls
/// come from the server thread. Between the first difference and the reload the gate drops the player's orders
/// (<see cref="IsHeld"/>); a dropped order never reaches anyone, so the other players cannot be split.
/// </summary>
public sealed class DriftHealer(MultiplayerServer server)
{
    /// <summary>Seconds from the first difference to the decision. Other players' windows arrive in this time.</summary>
    public const int SettleSeconds = 10;

    /// <summary>Seconds from the first difference after which an unfinished heal is dropped.</summary>
    public const int GiveUpSeconds = 300;

    /// <summary>Seconds a reloading player may take to send its rejoin before the hold ends.</summary>
    public const int RejoinWaitSeconds = 60;

    /// <summary>The least seconds between the starts of two heal join points.</summary>
    public const int RunSpacingSeconds = 60;

    public const int MaxStartAttempts = 3;
    private const int HourSeconds = 3600;

    private enum Phase { Settling, Ready, Starting, Stored, Reloading }

    private sealed class Entry
    {
        public required ServerPlayer Player { get; init; }
        public required int ReferenceId { get; init; }
        public required int Tick { get; init; }
        public required long DetectedAt { get; init; }
        public Phase Phase;
        public long RequestedAt;
        public int Attempts;
    }

    private readonly List<Entry> entries = [];
    private readonly Dictionary<string, List<long>> healTimes = new();
    private long seconds;
    private long lastRunAt = -RunSpacingSeconds;
    private int? runBefore; // JoinPointsCompleted when the running heal join point started
    private int runIssuerId; // the reference that issued it
    private bool runForeign; // another join point was seen running after the heal's own ended
    private long suspectLoggedAt = -1; // the second of the last majority skip line
    private readonly HealStorm storm = new();
    private string stormText = "";   // the reason of the running trip, as the log line says it
    private readonly HashSet<int> stormTold = new(); // the players that got the [Server] line of the running trip

    private StormLimits Limits => StormLimits.Of(DesyncSettings.Of(server));

    /// <summary>True while the heal-storm breaker has stopped healing.</summary>
    public bool StormTripped => storm.IsTripped(seconds);

    /// <summary>Whole minutes of the running trip that are left, 0 when none runs.</summary>
    public int StormMinutesLeft => storm.MinutesLeft(seconds);

    /// <summary>The reason of the running trip, empty when none runs.</summary>
    public string StormReasonText => storm.IsTripped(seconds) ? stormText : "";

    /// <summary>The end of the running trip as UTC text, empty when none runs (status.json, desync.stormUntil).</summary>
    public string StormUntilText => storm.IsTripped(seconds)
        ? server.UtcNow().AddSeconds(storm.SecondsLeft(seconds)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)
        : "";

    /// <summary>Reload requests inside the window of the count.</summary>
    public int ReloadsInWindow => storm.ReloadsInWindow(seconds, Limits.WindowSeconds);

    /// <summary>Ends a trip at once. False when none runs. The counts stay.</summary>
    public bool ResumeStorm(string who)
    {
        server.CheckServerThread();
        if (!storm.Resume(seconds)) return false;
        ServerLog.Log(OwnerSafetyTexts.ResumedBy(who));
        return true;
    }

    /// <summary>Heal acts on a standalone server in Log mode with [desync] heal on.</summary>
    public bool Enabled =>
        server.IsStandaloneServer && server.settings.standaloneDesyncCheck == StandaloneDesyncCheck.Log &&
        DesyncSettings.Of(server).Heal;

    /// <summary>Reload requests sent since the server started.</summary>
    public int Healed { get; private set; }

    /// <summary>Whether the player is marked for a heal. The command gate drops its orders while it is.</summary>
    public bool IsHeld(ServerPlayer player)
    {
        // An entry past its own time limit is not held even when Step has not dropped it yet, so a hold cannot
        // outlive its limit.
        foreach (var e in entries)
            if (e.Player.id == player.id && !Expired(e)) return true;
        return false;
    }

    private bool Has(ServerPlayer player) => entries.Any(e => e.Player.id == player.id);

    // The limit of an entry: the rejoin wait once the reload is asked, else the give-up time from the first difference.
    private bool Expired(Entry e) => e.Phase == Phase.Reloading
        ? seconds - e.RequestedAt >= RejoinWaitSeconds
        : seconds - e.DetectedAt >= GiveUpSeconds;

    /// <summary>Called by the monitor at the first difference of a player (and again only after a new mark).</summary>
    public void OnDiverged(ServerPlayer player, ServerPlayer reference, int tick, string mismatch)
    {
        server.CheckServerThread();
        if (!Enabled || Has(player)) return;

        var entry = new Entry { Player = player, ReferenceId = reference.id, Tick = tick, DetectedAt = seconds };
        // A reloaded game that differs again soon after its reload is the sign that the reference may be the one that drifted.
        if (storm.NoteDiverged(seconds, KeyOf(player), Limits)) TripStorm(StormReason.Returned);
        if (storm.IsTripped(seconds))
        {
            SkipStorm(entry);
            return;
        }

        entries.Add(entry);
        ServerLog.Log(DriftHealTexts.Checking(player.Username, reference.Username, tick, SettleSeconds));
    }

    /// <summary>Called by the monitor when a player leaves or rejoins. A rejoin is the end of a heal.</summary>
    public void OnForgotten(ServerPlayer player)
    {
        server.CheckServerThread();
        entries.RemoveAll(e => e.Player.id == player.id);
    }

    public void OnSecond()
    {
        server.CheckServerThread();
        seconds++;
        if (storm.TryEnd(seconds)) ServerLog.Log(OwnerSafetyTexts.HealResumed);
        if (entries.Count == 0 && runBefore == null) return;

        if (!Enabled)
        {
            foreach (var e in entries.ToList()) Drop(e, "healing was turned off");
            return;
        }

        foreach (var e in entries.ToList()) Guard(e, Step);
        CheckRun();
        TryStartRun();
    }

    // One entry that fails must not stop the others or stay held: the entry is dropped and the failure is logged once.
    private void Guard(Entry e, Action<Entry> work)
    {
        try
        {
            work(e);
        }
        catch (Exception ex)
        {
            if (entries.Contains(e)) Drop(e, $"the heal failed with {ex.GetType().Name}");
        }
    }

    private void Step(Entry e)
    {
        var monitor = server.syncMonitor;

        if (e.Phase == Phase.Reloading)
        {
            if (seconds - e.RequestedAt >= RejoinWaitSeconds)
            {
                e.Player.SendMsg(DriftHealTexts.GaveUp);
                Drop(e, $"it did not rejoin within {RejoinWaitSeconds} seconds");
            }
            return;
        }

        if (seconds - e.DetectedAt >= GiveUpSeconds)
        {
            e.Player.SendMsg(DriftHealTexts.GaveUp);
            Drop(e, $"the reload did not finish within {GiveUpSeconds} seconds");
            return;
        }

        if (monitor.ReferenceId != e.ReferenceId || !monitor.IsDiverged(e.Player.id))
        {
            Drop(e, "the reference changed or the player no longer differs");
            return;
        }

        if (!e.Player.IsPlaying || e.Player.status != PlayerStatus.Playing)
        {
            Drop(e, "the player is not playing");
            return;
        }

        if (e.Phase == Phase.Ready && storm.IsTripped(seconds))
        {
            SkipStorm(e);
            return;
        }

        if (e.Phase == Phase.Settling && seconds - e.DetectedAt >= SettleSeconds)
        {
            var (others, diverged) = monitor.Census();
            if (others >= 2 && diverged * 2 > others)
            {
                // One log line per decision: the players that were decided in the same second share it.
                Skip(e, "reference_suspect", DriftHealTexts.Suspect(diverged, others, NameOf(e.ReferenceId)), null,
                    logIt: suspectLoggedAt != seconds);
                suspectLoggedAt = seconds;
                if (storm.NoteSuspect(seconds, Limits)) TripStorm(StormReason.Suspect, e.Player);
                return;
            }

            if (storm.IsTripped(seconds))
            {
                SkipStorm(e);
                return;
            }

            var used = HealsInLastHour(KeyOf(e.Player));
            var limit = DesyncSettings.Of(server).HealsPerHour;
            if (used >= limit)
            {
                Skip(e, "limit", DriftHealTexts.Left(e.Player.Username,
                        $"it was reloaded {used} time{(used == 1 ? "" : "s")} in the last hour"),
                    DriftHealTexts.Limit(e.Tick, used));
                return;
            }

            // The generation from before the first difference is the known good one. A failed keep never stops a heal.
            server.history?.KeepAuto("auto-heal", e.Tick, "heal");
            e.Phase = Phase.Ready;
        }

        if (e.Phase == Phase.Stored)
            TrySendReload(e);
    }

    // Starts one join point for every player that is Ready, issued by the reference.
    private void TryStartRun()
    {
        if (runBefore != null) return;
        var ready = entries.Where(e => e.Phase == Phase.Ready).ToList();
        if (ready.Count == 0) return;

        var world = server.worldData;
        if (world.CreatingJoinPoint)
        {
            // A join point that a drifted player issues would store the drifted world.
            if (world.JoinPointIssuerId is { } issuer && ready.Any(e => e.Player.id == issuer))
            {
                world.AbortJoinPointCreation();
                var name = ready.First(e => e.Player.id == issuer).Player.Username;
                ServerLog.Log(DriftHealTexts.AbortedOwn(name));
                server.events.Raise("joinpoint.aborted", DriftHealTexts.AbortedOwn(name), name,
                    new Dictionary<string, string> { ["reason"] = "issuer_drifted" });
            }
            else
                return;
        }

        if (seconds - lastRunAt < RunSpacingSeconds) return;

        var reference = server.syncMonitor.Reference;
        // A held player is never the issuer. A held player that becomes the reference (only when every eligible player
        // differs) stays held until the next OnSecond drops its entry, which takes less than a second.
        if (reference == null || IsHeld(reference) || !CanIssue(reference)) return;

        var before = world.JoinPointsCompleted;
        if (!world.TryStartJoinPointCreation(true, reference, JoinPointCauses.Desync)) return;

        // The spacing holds also when the join point has to be aborted, so this cannot repeat every second.
        lastRunAt = seconds;
        if (world.JoinPointIssuerId != reference.id)
        {
            world.AbortJoinPointCreation();
            return;
        }

        runBefore = before;
        runIssuerId = reference.id;
        runForeign = false;
        foreach (var e in ready)
        {
            e.Phase = Phase.Starting;
            e.Attempts++;
        }
    }

    // The running heal join point ended (stored or aborted).
    private void CheckRun()
    {
        if (runBefore is not { } before) return;

        if (server.worldData.CreatingJoinPoint)
        {
            // The heal's own join point ended and another one runs now: the counter would credit that one to the heal.
            // The heal's join point is told by its issuer and its cause.
            if (server.worldData.JoinPointIssuerId != runIssuerId || server.worldData.JoinPointCause != JoinPointCauses.Desync)
                runForeign = true;
            return;
        }

        runBefore = null;
        var completed = !runForeign && server.worldData.JoinPointsCompleted != before;
        runForeign = false;
        var starting = entries.Where(e => e.Phase == Phase.Starting).ToList();

        if (!completed)
        {
            // The issuer left or timed out. The next run tries again, up to MaxStartAttempts.
            foreach (var e in starting)
                Guard(e, x =>
                {
                    if (x.Attempts >= MaxStartAttempts)
                    {
                        x.Player.SendMsg(DriftHealTexts.GaveUp);
                        Drop(x, "the join point could not be made");
                    }
                    else
                        x.Phase = Phase.Ready;
                });
            return;
        }

        foreach (var e in starting)
            Guard(e, x =>
            {
                x.Phase = Phase.Stored;
                TrySendReload(x);
            });
    }

    // The rejoin is refused (and the player disconnected) inside PlayerTraffic.RejoinMinSeconds of the last one and
    // while a world is still queued to the player; the entry waits for the next second in that case.
    private void TrySendReload(Entry e)
    {
        if (storm.IsTripped(seconds))
        {
            SkipStorm(e);
            return;
        }

        var player = e.Player;
        if (player.traffic.LastRejoinAt is { } last &&
            server.playerManager.Seconds - last < PlayerTraffic.RejoinMinSeconds) return;
        if (player.conn.QueuedReliablePackets > PlayerTraffic.WorldQueuedPackets) return;

        var joinPointTick = server.worldData.lastJoinPointAtTick;
        player.SendMsg(DriftHealTexts.Reload(e.Tick));
        player.SendPacket(new ServerRequestRejoinPacket());
        e.Phase = Phase.Reloading;
        e.RequestedAt = seconds;
        Healed++;

        var key = KeyOf(player);
        if (!healTimes.TryGetValue(key, out var times)) healTimes[key] = times = [];
        times.Add(seconds);

        var text = DriftHealTexts.Asked(player.Username, joinPointTick);
        ServerLog.Log(text);
        server.events.Raise("desync.heal", text, player.Username, new Dictionary<string, string>
        {
            ["reference"] = NameOf(e.ReferenceId),
            ["tick"] = e.Tick.ToString(),
            ["joinPointTick"] = joinPointTick.ToString()
        });

        if (storm.NoteReload(seconds, key, Limits)) TripStorm(StormReason.Reloads);
    }

    private static string StormKind(StormReason reason) => reason.ToString().ToLowerInvariant();

    // The breaker tripped: the owner reads a log line and an event, and each player that is held now is told once.
    private void TripStorm(StormReason reason, ServerPlayer? alsoTell = null)
    {
        var limits = Limits;
        var reference = server.syncMonitor.Reference?.Username ?? "none";
        stormText = OwnerSafetyTexts.StormReasonText(reason, storm.ReloadsAtTrip, limits.WindowMinutes, reference);
        var text = OwnerSafetyTexts.StormStopped(limits.PauseMinutes, stormText);
        ServerLog.Log(text);

        var held = entries.Where(x => x.Phase != Phase.Reloading).Select(x => x.Player).ToList();
        if (alsoTell != null) held.Add(alsoTell);
        stormTold.Clear();
        foreach (var p in held)
            if (stormTold.Add(p.id)) p.SendMsg(OwnerSafetyTexts.StormHeld);

        server.events.Raise("desync.storm", text, null, new Dictionary<string, string>
        {
            ["reason"] = StormKind(reason),
            ["reloads"] = storm.ReloadsAtTrip.ToString(),
            ["windowMinutes"] = limits.WindowMinutes.ToString(),
            ["pauseMinutes"] = limits.PauseMinutes.ToString(),
            ["reference"] = reference
        });
    }

    // A decision that the running trip holds back: the player is left as it is and its orders are taken again at once.
    private void SkipStorm(Entry e)
    {
        // A player that drifts while the breaker is tripped is told once per trip, as the players held at the trip were.
        if (stormTold.Add(e.Player.id)) e.Player.SendMsg(OwnerSafetyTexts.StormHeld);
        SkipStormEntry(e);
    }

    private void SkipStormEntry(Entry e) =>
        Skip(e, "storm", DriftHealTexts.Left(e.Player.Username, DriftHealTexts.Skipped(Math.Max(1, storm.MinutesLeft(seconds)))), null);

    private void Skip(Entry e, string reason, string logText, string? playerText, bool logIt = true)
    {
        entries.Remove(e);
        if (logIt) ServerLog.Log(logText);
        if (playerText != null) e.Player.SendMsg(playerText);
        server.events.Raise("desync.heal.skipped", logText, e.Player.Username, new Dictionary<string, string>
        {
            ["reason"] = reason,
            ["reference"] = NameOf(e.ReferenceId),
            ["tick"] = e.Tick.ToString()
        });
    }

    private void Drop(Entry e, string why)
    {
        entries.Remove(e);
        ServerLog.Log(DriftHealTexts.Left(e.Player.Username, why));
    }

    private int HealsInLastHour(string key)
    {
        if (!healTimes.TryGetValue(key, out var times)) return 0;
        times.RemoveAll(t => seconds - t >= HourSeconds);
        return times.Count;
    }

    // The same test WorldData uses to pick an issuer.
    private bool CanIssue(ServerPlayer p) =>
        p.IsPlaying && p.status == PlayerStatus.Playing && !p.simulating && !p.IsArbiter &&
        !(server.joinPointLimiter?.IsExcludedIssuer(p) ?? false) &&
        server.lagPolicy?.MayIssueJoinPoint(p) != false;

    private static string KeyOf(ServerPlayer p) => p.Identity?.Key ?? p.Username.ToLowerInvariant();

    private string NameOf(int id) => server.GetPlayer(id)?.Username ?? "none";
}
