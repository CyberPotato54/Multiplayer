using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The offline colony rules of a standalone server: which colonies are present, attended and held, and which maps wait
/// for a pause. Every answer comes from the ownership table, the players and the settings at the call. Built by the lag
/// module; a hosted game never has one.
/// </summary>
public sealed class OfflinePolicy
{
    public const int PassOverTicks = 300;
    public const int MaxPending = 64, ReminderSeconds = 60, RequestsPerMinute = 20, FeedbackSeconds = 10;

    /// <summary>
    /// The seconds after which a leave mark ends without a disconnect. The client's quit save limits add up to 250 s, so
    /// this is only a guard.
    /// </summary>
    public const int LeaveGuardSeconds = 300;

    private readonly MultiplayerServer server;
    private readonly CommandGate gate;

    // Colonies seen with a present member, attended colonies, and the lifts of the hold with the admin who made them.
    private readonly HashSet<int> seenPresent = [];
    private readonly HashSet<int> attended = [];
    private readonly Dictionary<int, string> released = [];
    private readonly Dictionary<int, long> releasedAt = [];

    // Colonies whose last player asked to quit (item 4 part 3): held while they are still connected. The player's id and
    // name and the second of the mark.
    private readonly Dictionary<int, (int PlayerId, string Name, long Since)> leaving = [];

    // The state of the last Reconcile: the maps held, the colonies that held them and the second each hold began.
    private readonly HashSet<int> heldMaps = [];
    private readonly HashSet<int> heldColonies = [];
    private readonly Dictionary<int, long> heldSince = [];

    private readonly List<int> pending = [];
    private readonly Dictionary<int, string> pendingReasons = [];
    private readonly Dictionary<int, int> passedOverAt = [];

    private readonly Dictionary<int, long> playingSince = [];
    private readonly HashSet<int> reminded = [];

    private readonly Dictionary<string, Queue<long>> requests = [];
    private readonly Dictionary<int, long> lastTimeFeedback = [];

    private object? lastMapCmds;
    private int lastSeenJoinPointTick = -1;

    public OfflinePolicy(MultiplayerServer server, MapOwnership owners, CommandGate gate, bool? worldIsAsync)
    {
        this.server = server;
        this.gate = gate;
        Owners = owners;
        WorldIsAsync = worldIsAsync;
    }

    public MapOwnership Owners { get; }
    public bool? WorldIsAsync { get; }

    public bool Active => WorldIsAsync == true && server.factionMemory != null;

    public string? InactiveReason =>
        WorldIsAsync == null ? OfflineTexts.ReasonNoInfo :
        WorldIsAsync == false ? OfflineTexts.ReasonNoAsync :
        server.factionMemory == null ? OfflineTexts.ReasonNoFactionMemory : null;

    /// <summary>EverySecond calls so far.</summary>
    public long Seconds { get; private set; }

    public IReadOnlyList<int> PendingMaps => pending;

    private LagSettings Settings => LagSettings.Of(server);

    /// <summary>Saved/info.xml through ReplayInfo.Read; null when it is missing or unreadable.</summary>
    public static bool? ReadWorldIsAsync(string savedDir)
    {
        try
        {
            var path = Path.Combine(savedDir, "info.xml");
            if (!File.Exists(path)) return null;
            return ReplayInfo.Read(File.ReadAllBytes(path)).asyncTime;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                                  e is InvalidOperationException || e is System.Xml.XmlException)
        {
            return null;
        }
    }

    // ---- Presence ----

    private IEnumerable<ServerPlayer> JoinedPlayers => server.playerManager.Players.Where(p => p.hasJoined);

    /// <summary>
    /// The one seam presence, attendance, the leave takeover and the reminders read. A player who is sitting a colony (a
    /// grant that runs, and his faction is the one it names) counts as a member of that colony only; every other player
    /// counts by the faction memory as before, and with no grant nothing differs.
    /// </summary>
    private bool IsMemberOf(ServerPlayer p, int factionId)
    {
        if (p.Identity == null || server.factionMemory == null) return false;
        if (server.sitters is { } sitters && sitters.SittingFaction(p) is { } sat) return sat == factionId;
        return server.factionMemory.IsMember(p.Identity.Key, factionId);
    }

    /// <summary>A connected player with hasJoined is a member.</summary>
    public bool IsPresent(int factionId) => JoinedPlayers.Any(p => IsMemberOf(p, factionId));

    public bool IsAttended(int factionId) => attended.Contains(factionId);

    /// <summary>A leaving colony counts as away while its member is still connected.</summary>
    public bool IsColonyHeld(int factionId) =>
        Active && Settings.HoldMaps && Owners.MapsOf(factionId).Count > 0 &&
        (!IsAttended(factionId) || IsLeaving(factionId)) && !released.ContainsKey(factionId);

    /// <summary>True while the colony's last player has asked to quit and has not left yet.</summary>
    public bool IsLeaving(int factionId) => leaving.ContainsKey(factionId);

    public bool AnyLeaving => leaving.Count > 0;

    /// <summary>
    /// The last player's quit request (item 4 part 3): marks each colony they are a member of, that has a claimed map and
    /// no release, as leaving, so it is held at once and its maps get pauses with the reason leave. R30 and L417 go out
    /// now. Returns the marked colonies; none when the hold or the colony rules are off.
    /// </summary>
    public IReadOnlyList<int> BeginLeave(ServerPlayer p)
    {
        if (!Active || !Settings.HoldMaps || server.factionMemory is not { } memory) return [];

        var marked = new List<int>();
        foreach (var f in memory.FactionIds)
        {
            if (!IsMemberOf(p, f) || Owners.MapsOf(f).Count == 0 || released.ContainsKey(f)) continue;
            leaving[f] = (p.id, p.Username, Seconds);
            marked.Add(f);
        }

        if (marked.Count > 0)
            Reconcile("quit", p.Username);
        return marked;
    }

    /// <summary>
    /// True while a live map of one of the colonies waits for its pause. Any reason counts: a colony held before the
    /// quit (a start or hold pause still pending) must be paused before the world is stored as well. A map that is not
    /// live never gets its pause, so it does not count.
    /// </summary>
    public bool LeavePausesPending(IReadOnlyCollection<int> factionIds) =>
        pending.Any(m => Owners.OwnerOf(m) is { } f && factionIds.Contains(f) && gate.IsLiveMap(m));

    private void EndLeave(Func<int, (int PlayerId, string Name, long Since), bool> ends, Action<int, string>? log)
    {
        foreach (var kv in leaving.Where(kv => ends(kv.Key, kv.Value)).ToList())
        {
            leaving.Remove(kv.Key);
            log?.Invoke(kv.Key, kv.Value.Name);
        }
    }

    public bool IsHeld(int mapId) => Owners.OwnerOf(mapId) is { } f && IsColonyHeld(f);

    public string? ReleasedBy(int factionId) => released.TryGetValue(factionId, out var by) ? by : null;

    /// <summary>
    /// True when an admin released the colony and none of its members plays now. An admin's speed key may run such a
    /// colony's maps: the release is the deliberate step, and the key is the play button after it.
    /// </summary>
    public bool IsReleasedAway(int factionId) => released.ContainsKey(factionId) && !IsAttended(factionId);

    /// <summary>The reason a map entered the pending set (hold, leave, start or reassert); null when it is not pending.</summary>
    public string? PendingReason(int mapId) => pendingReasons.TryGetValue(mapId, out var r) ? r : null;

    /// <summary>
    /// True when the account may make a table-changing request: at most RequestsPerMinute in a sliding 60 s by
    /// Seconds. An allowed request is counted; a refused one is not.
    /// </summary>
    public bool AllowTableRequest(ServerPlayer p)
    {
        var key = JoinPointRequestLimiter.IssuerKey(p);
        if (!requests.TryGetValue(key, out var times))
            requests[key] = times = new Queue<long>();
        while (times.Count > 0 && Seconds - times.Peek() >= 60)
            times.Dequeue();
        if (times.Count >= RequestsPerMinute) return false;

        times.Enqueue(Seconds);
        return true;
    }

    /// <summary>
    /// True when the player may get a time-control refusal text now: at most one per player per FeedbackSeconds. A true
    /// answer is counted.
    /// </summary>
    public bool ShouldSendTimeFeedback(ServerPlayer p)
    {
        if (lastTimeFeedback.TryGetValue(p.id, out var last) && Seconds - last < FeedbackSeconds) return false;

        lastTimeFeedback[p.id] = Seconds;
        return true;
    }

    // ---- Start ----

    public void Start()
    {
        var settings = Settings;
        if ((settings.HoldMaps || settings.MapSpeed == MapSpeedRule.Owners) && !Active)
            ServerLog.Log(OfflineTexts.L420(InactiveReason!));

        if (Active && !settings.HoldMaps && !settings.HoldMapsWritten)
            ServerLog.Log(OfflineTexts.HoldMapsMissing);

        lastMapCmds = server.worldData.mapCmds;

        if (!Active) return;

        UpdatePresence();
        if (!settings.HoldMaps) return;

        foreach (var f in Owners.Factions)
            if (IsColonyHeld(f))
            {
                heldColonies.Add(f);
                heldSince[f] = Seconds;
                foreach (var m in Owners.MapsOf(f))
                {
                    heldMaps.Add(m);
                    AddPending(m, "start");
                }
            }

        if (heldColonies.Count > 0)
            ServerLog.Log(OfflineTexts.L417Start(heldColonies.Count, heldMaps.Count));
    }

    // ---- Reconcile ----

    public void OnPlayerLeft(ServerPlayer p)
    {
        // A sitter who left keeps his grant; the service sends the table without him before the policy looks again.
        server.sitters?.OnPlayerLeft(p);
        // The colonies of the player count as seen present, so a quick join and leave still ends a release.
        if (server.factionMemory is { } memory)
            foreach (var f in memory.FactionIds)
                if (IsMemberOf(p, f))
                    seenPresent.Add(f);
        // The leave hold ends at the disconnect and the ordinary hold goes on; the colony is already held, so no second
        // R30 goes out.
        EndLeave((_, mark) => mark.PlayerId == p.id, null);
        Reconcile("leave", p.Username);
    }

    /// <summary>Idempotent. Also called by the offline command after a table change.</summary>
    public void Reconcile(string trigger, string? leftName = null)
    {
        if (!Active)
        {
            seenPresent.Clear();
            attended.Clear();
            released.Clear();
            releasedAt.Clear();
            heldMaps.Clear();
            heldColonies.Clear();
            heldSince.Clear();
            pending.Clear();
            pendingReasons.Clear();
            passedOverAt.Clear();
            leaving.Clear();
            return;
        }

        var lostPresence = UpdatePresence();

        // One rule for every way a map becomes held.
        var nowHeldMaps = new List<int>();
        var nowHeldColonies = new List<int>();
        if (Settings.HoldMaps)
            foreach (var f in Owners.Factions)
                if (IsColonyHeld(f))
                {
                    nowHeldColonies.Add(f);
                    nowHeldMaps.AddRange(Owners.MapsOf(f));
                }

        foreach (var m in nowHeldMaps)
            if (!heldMaps.Contains(m))
                AddPending(m, Owners.OwnerOf(m) is { } owner && IsLeaving(owner) ? "leave" : "hold");

        foreach (var f in nowHeldColonies)
        {
            if (heldColonies.Contains(f)) continue;
            heldSince[f] = Seconds;
            if (server.Stopping) continue;

            var ids = string.Join(", ", Owners.MapsOf(f));
            var members = string.Join(", ", server.factionMemory!.MembersOf(f));
            var named = leftName != null && (lostPresence.Contains(f) || IsLeaving(f));
            server.SendChat(OfflineTexts.R30(ColonyLabel.Of(server, f)));
            var line = named ? OfflineTexts.L417(f, leftName!, ids) : OfflineTexts.L417NoName(f, ids);
            ServerLog.Log(line);
            server.events.Raise("faction.offline", line, named ? leftName : null,
                new Dictionary<string, string> { ["faction"] = f.ToString(), ["maps"] = ids, ["members"] = members });
        }

        foreach (var f in heldSince.Keys.Where(f => !nowHeldColonies.Contains(f)).ToList())
            heldSince.Remove(f);

        heldMaps.Clear();
        heldMaps.UnionWith(nowHeldMaps);
        heldColonies.Clear();
        heldColonies.UnionWith(nowHeldColonies);

        // Pending entries whose map is no longer held are dropped.
        foreach (var m in pending.Where(m => !heldMaps.Contains(m)).ToList())
            RemovePending(m);
    }

    // Presence first. Returns the colonies that went from present to not present in this call.
    private HashSet<int> UpdatePresence()
    {
        var lost = new HashSet<int>();
        var factions = new SortedSet<int>(Owners.Factions);
        factions.UnionWith(seenPresent);

        foreach (var f in factions)
        {
            if (!IsPresent(f))
            {
                if (seenPresent.Remove(f))
                {
                    lost.Add(f);
                    released.Remove(f);
                    releasedAt.Remove(f);
                    attended.Remove(f);
                }

                continue;
            }

            seenPresent.Add(f);

            // Another member who plays takes a leaving colony over: its leave hold ends.
            if (leaving.TryGetValue(f, out var mark) &&
                JoinedPlayers.FirstOrDefault(p => p.id != mark.PlayerId && p.status == PlayerStatus.Playing &&
                                                  IsMemberOf(p, f)) is { } other)
            {
                leaving.Remove(f);
                ServerLog.Log(OfflineTexts.LeaveTakenOver(f, other.Username));
            }

            if (attended.Contains(f)) continue;

            var playing = JoinedPlayers.Where(p => p.status == PlayerStatus.Playing && IsMemberOf(p, f)).ToList();
            if (playing.Count == 0) continue;
            if (pending.Any(m => Owners.OwnerOf(m) == f && gate.IsLiveMap(m))) continue;

            attended.Add(f);
            if (server.Stopping) continue;
            if (!heldColonies.Contains(f))
            {
                // A released colony ran while its members were away: the first of them back reads who released it.
                if (released.TryGetValue(f, out var by))
                {
                    var ago = Seconds - (releasedAt.TryGetValue(f, out var at) ? at : Seconds);
                    foreach (var p in playing)
                        p.SendMsg(OfflineTexts.R32b(by, ago));
                }

                continue;
            }

            var ids = string.Join(", ", Owners.MapsOf(f));
            var line = OfflineTexts.L418(f, playing[0].Username, ids);
            ServerLog.Log(line);
            var seconds = Seconds - (heldSince.TryGetValue(f, out var since) ? since : Seconds);
            server.events.Raise("faction.online", line, playing[0].Username, new Dictionary<string, string>
            {
                ["faction"] = f.ToString(),
                ["heldSeconds"] = seconds.ToString()
            });
            // A sitter was not away: the welcome back is for the colony's own players.
            foreach (var p in playing)
                if (server.sitters?.IsSitting(p) != true)
                    p.SendMsg(OfflineTexts.R32);
        }

        return lost;
    }

    private void AddPending(int mapId, string reason)
    {
        if (pendingReasons.ContainsKey(mapId)) return;
        pending.Add(mapId);
        pendingReasons[mapId] = reason;
        while (pending.Count > MaxPending)
            RemovePending(pending[0]);
    }

    private void RemovePending(int mapId)
    {
        pending.Remove(mapId);
        pendingReasons.Remove(mapId);
        passedOverAt.Remove(mapId);
    }

    /// <summary>False when the colony is not held. L419.</summary>
    public bool Release(int factionId, string by)
    {
        if (!IsColonyHeld(factionId)) return false;

        released[factionId] = by;
        releasedAt[factionId] = Seconds;
        ServerLog.Log(OfflineTexts.L419(factionId, by));
        Reconcile("release");
        return true;
    }

    // ---- Delivery ----

    /// <summary>
    /// Called by ClockStep only, directly before AdvanceGameTimer. Sends at most one pause, and only in a tick that
    /// carries no other command, so that a server-made map command is the only command of its tick.
    /// </summary>
    public void BeforeAdvance()
    {
        if (pending.Count == 0) return;

        foreach (var m in pending.Where(m => !IsHeld(m)).ToList())
            RemovePending(m);

        var live = pending.Where(m => gate.IsLiveMap(m)).ToList();
        if (live.Count == 0) return;

        var tick = server.gameTimer;
        if (server.commands.SentCmds == server.sentCmdsSnapshot && tick > server.startingTimer)
        {
            SendPause(live[0], tick);
            return;
        }

        // The loaded tick is not a busy tick: it passes without starting the count.
        if (tick <= server.startingTimer) return;

        // Every live pending map starts its own count in the first busy tick it meets, so each pause is bounded by
        // PassOverTicks and not by the pauses ahead of it.
        foreach (var m in live)
            if (!passedOverAt.ContainsKey(m))
                passedOverAt[m] = tick;

        foreach (var m in live)
        {
            var since = passedOverAt[m];
            if (tick - since < PassOverTicks) continue;

            ServerLog.Log(OfflineTexts.L422(m, tick - since, tick));
            SendPause(m, tick);
            return;
        }
    }

    private void SendPause(int mapId, int tick)
    {
        var reason = pendingReasons.TryGetValue(mapId, out var r) ? r : "hold";
        var faction = Owners.OwnerOf(mapId) ?? -1;
        server.commands.Send(CommandType.MapTimeSpeed, ScheduledCommand.NoFaction, mapId, new byte[] { 0 });
        RemovePending(mapId);

        var line = OfflineTexts.L425(mapId, faction, tick, reason);
        if (reason == "reassert") ServerLog.Detail(line);
        else ServerLog.Log(line);
    }

    // Every ReassertSeconds seconds each held map that is not pending gets another pause.
    private void Reassert()
    {
        var every = Settings.ReassertSeconds;
        if (every <= 0 || Seconds % every != 0) return;

        foreach (var m in heldMaps.OrderBy(m => m))
            AddPending(m, "reassert");
    }

    // ---- Every second ----

    public void EverySecond()
    {
        Seconds++;
        foreach (var key in requests.Where(r => r.Value.Count == 0 || Seconds - r.Value.Peek() >= 60)
                     .Select(r => r.Key).ToList())
            requests.Remove(key);
        foreach (var id in lastTimeFeedback.Where(f => Seconds - f.Value >= FeedbackSeconds).Select(f => f.Key).ToList())
            lastTimeFeedback.Remove(id);
        EndLeave((_, mark) => Seconds - mark.Since >= LeaveGuardSeconds,
            (f, name) => ServerLog.Log(OfflineTexts.LeaveEnded(f, name, LeaveGuardSeconds)));
        Reconcile("second");
        Reassert();
        Remind();
        PruneOwners();
    }

    private void Remind()
    {
        var settings = Settings;
        var live = new HashSet<int>();
        foreach (var p in server.playerManager.Players)
        {
            if (p.status != PlayerStatus.Playing)
            {
                playingSince.Remove(p.id);
                continue;
            }

            live.Add(p.id);
            // First seen in this second, so it has played for up to one second already.
            if (!playingSince.TryGetValue(p.id, out var since))
                playingSince[p.id] = since = Seconds - 1;

            if (!Active || !settings.HoldMaps || reminded.Contains(p.id)) continue;
            if (Seconds - since < ReminderSeconds) continue;
            if (p.FactionId == server.worldData.spectatorFactionId) continue;
            if (!IsMemberOf(p, p.FactionId) || Owners.MapsOf(p.FactionId).Count > 0) continue;

            reminded.Add(p.id);
            p.SendMsg(OfflineTexts.R31);
        }

        foreach (var id in playingSince.Keys.Where(id => !live.Contains(id)).ToList())
            playingSince.Remove(id);
    }

    private void PruneOwners()
    {
        var world = server.worldData;
        if (ReferenceEquals(world.mapCmds, lastMapCmds)) return;

        lastMapCmds = world.mapCmds;
        var previous = lastSeenJoinPointTick;
        lastSeenJoinPointTick = world.lastJoinPointAtTick;
        Owners.Prune(world.mapData.Keys.ToList(), previous);
    }
}
