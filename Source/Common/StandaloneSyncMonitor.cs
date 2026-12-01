using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// Compares the sync opinions of the clients of a standalone server against one reference client, which a standalone
/// server needs because it has no host. All calls come from the server thread.
/// Memory is bounded: at most <see cref="MaxReferenceOpinions"/> parsed opinions of the reference plus
/// <see cref="MaxPendingPerPlayer"/> parsed opinions for every other player. Anything beyond is dropped, oldest first.
/// </summary>
public class StandaloneSyncMonitor(MultiplayerServer server)
{
    public const int MaxReferenceOpinions = 10;
    public const int MaxPendingPerPlayer = 8;

    public const int MaxJoinPointTicks = 16;
    public const int MaxWindowCountsPerPlayer = 16;

    // A window is its start tick plus how many windows with that same start tick its sender sent before it. A client
    // of protocol 5706 sends at most one window per start tick. A window that begins on a 30-tick boundary stays open
    // to the next boundary, and a join point finishes the window in building before the reload, so the start ticks a
    // client sends rise strictly and the index is always 0. Clients of 5705 and earlier sent two windows with one
    // start tick at a join point on a multiple of 60 (the short after-load window and the visit link census window,
    // A197) and at a first command after an idle stretch on a census tick. The server refuses those clients by their
    // protocol. It still tolerates duplicates as a guard, so that a change of the client's window boundaries cannot
    // turn into false reports. Every client builds the same windows in the same order, so the n-th window with a start
    // tick on one client covers the same ticks as the n-th on another, whatever order they arrive in, as long as both
    // sent every window of that tick. A client that is catching up sends none of the windows it builds. So the windows
    // that start at a join point's tick are compared only once both sides have sent a window with a later start tick,
    // and only when both sent the same number of them. Clients of 5706 each send one window there, so the rule holds
    // that window until both sides have sent a later one.
    private record struct Stored(SyncOpinion Opinion, int Bytes, int Index)
    {
        public (int Tick, int Index) Key => (Opinion.startTick, Index);

        // The same count on both sides does not prove the same windows (one side sent only the first, the other only
        // the second), and away from a join point nothing holds the windows of a tick. The client's own mark decides
        // both cases. A client marks every window it adds to while catching up. It finishes a window and adds the
        // first entry of the next one with the same start tick inside one tick of its timer, and it leaves a catch-up
        // inside a tick only when it desyncs, after which it sends nothing. So a second window whose first went unsent
        // always carries the mark, and the first window a player sent with a start tick is the first one it built
        // unless it carries the mark. A marked first window is not compared, on either side. A window sent second
        // follows one that was sent.
        public bool MayFollowAnUnsentWindow => Index == 0 && Opinion.simulating;
    }

    private readonly HashSet<int> senders = new();
    private readonly Dictionary<(int Tick, int Index), Stored> referenceStore = new();
    private readonly Dictionary<int, List<Stored>> pending = new();

    // Per player since it was last forgotten, oldest first: the start ticks of its newest windows and how many windows
    // it sent with each. The last one is the start tick of its newest window.
    private readonly Dictionary<int, List<(int Tick, int Count)>> windowCounts = new();

    // The ticks of the newest join points the server started. Every client reloads at that tick.
    private readonly List<int> joinPointTicks = new();

    private readonly HashSet<int> diverged = new();
    private readonly HashSet<int> matched = new();
    private readonly HashSet<int> unreadable = new(); // players whose unreadable opinion was already logged
    private readonly HashSet<int> catchUpLogged = new(); // players whose window built while catching up was already logged
    private readonly HashSet<int> reported = new(); // players whose desync report was handled; kept across reference changes

    // Players marked as differing from a reference that left: the next election avoids them while it can.
    private readonly HashSet<int> divergedFromLastReference = new();

    // Players dropped as the reference for an unreadable opinion: not senders again until they rejoin or leave, so a
    // client cannot make the reference change back and forth.
    private readonly HashSet<int> droppedReferences = new();

    // Per player since the last summary: windows compared with the reference, and opinions dropped without a comparison
    // (the reference has no window for them, beyond the pending cap, pending when the reference changed, skipped at a
    // join point's tick, or built while catching up).
    private readonly Dictionary<int, (int Compared, int NeverCompared)> windows = new();

    private readonly SyncStatsBook book =
        new(name => server.playerManager.Players.Any(p => p.Username == name));

    /// <summary>Window of the newest reference opinion stored so far, or -1 before the first one.</summary>
    public int LastReferenceOpinionTick { get; private set; } = -1;

    /// <summary>How many times the reference changed, including the first election and a reference leaving.</summary>
    public int ReferenceChanges { get; private set; }

    /// <summary>Desync check counters per player name, sorted ordinally; they survive rejoins and reference changes.</summary>
    public IReadOnlyList<SyncStats> Stats() => book.Stats(ReferenceId is null ? null : NameOf(ReferenceId));

    /// <summary>Opinions waiting for their reference window, over all players.</summary>
    internal int PendingCount => pending.Values.Sum(l => l.Count);

    /// <summary>Reference opinions held.</summary>
    internal int ReferenceStoreCount => referenceStore.Count;

    public int? ReferenceId { get; private set; }
    public ServerPlayer? Reference => ReferenceId is { } id ? server.GetPlayer(id) : null;

    // Playing state, status Playing, keep-alive not simulating, not the arbiter, id in senders.
    public static bool IsEligible(ServerPlayer player, ICollection<int> senders) =>
        player.IsPlaying && player.status == PlayerStatus.Playing && !player.simulating && !player.IsArbiter &&
        senders.Contains(player.id) && player.Server.lagPolicy?.IsWaitedFor(player) != false;

    // currentId if that player is in players and eligible; else the lowest eligible id that is not in avoid; else the
    // lowest eligible id; else null.
    public static int? ChooseReference(int? currentId, IEnumerable<ServerPlayer> players, ICollection<int> senders,
        ICollection<int>? avoid = null)
    {
        var list = players.ToList();

        if (currentId is { } current && list.Any(p => p.id == current && IsEligible(p, senders)))
            return current;

        var eligible = list.Where(p => IsEligible(p, senders)).Select(p => p.id).ToList();
        if (eligible.Count == 0) return null;

        var preferred = eligible.Where(id => avoid == null || !avoid.Contains(id)).ToList();
        return (preferred.Count > 0 ? preferred : eligible).Min();
    }

    public void HandleOpinion(ServerPlayer from, byte[] rawOpinion)
    {
        if (server.settings.standaloneDesyncCheck == StandaloneDesyncCheck.Off) return;

        // Every window a player sends is counted, also one that is not read below, so that the index of its next
        // window still matches the reference's after the marks start over.
        var index = NextIndex(from.id, rawOpinion);

        // A player already marked as differing was a sender before. It is not parsed again unless it is, after the
        // re-election below, no longer diverged or has become the reference.
        var known = diverged.Contains(from.id) && ReferenceId != from.id;

        SyncOpinion opinion = default;
        if (!known && !TryParseOrDropReference(from, rawOpinion, out opinion)) return;

        if (!droppedReferences.Contains(from.id))
            senders.Add(from.id);

        var chosen = ChooseReference(ReferenceId, server.PlayingPlayers, senders,
            diverged.Concat(divergedFromLastReference).ToHashSet());
        if (chosen != ReferenceId)
            ChangeReference(chosen);

        if (known)
        {
            if (diverged.Contains(from.id) && ReferenceId != from.id) return;
            if (!TryParseOrDropReference(from, rawOpinion, out opinion)) return;
        }

        // This window may show that its sender sent every window of a join point's tick.
        CompareJoinPointWindows();

        var entry = new Stored(opinion, rawOpinion?.Length ?? 0, index);
        var key = entry.Key;
        var tick = key.Tick;

        if (ReferenceId == from.id)
        {
            var isNew = !referenceStore.ContainsKey(key);
            referenceStore[key] = entry;
            if (isNew)
            {
                LastReferenceOpinionTick = tick;
                foreach (var p in server.PlayingPlayers)
                    if (p.id != from.id && IsEligible(p, senders) && !diverged.Contains(p.id))
                        book.Expected(p.Username, from.Username, tick);
            }
            while (referenceStore.Count > MaxReferenceOpinions)
                referenceStore.Remove(referenceStore.Keys.Min());

            if (server.settings.standaloneDesyncCheck == StandaloneDesyncCheck.Report)
                Relay(from, rawOpinion);

            // A join point's windows wait in CompareJoinPointWindows until both sides moved past their tick.
            if (!IsJoinPointTick(tick))
            {
                foreach (var (playerId, list) in pending.ToList())
                {
                    var other = server.GetPlayer(playerId);
                    foreach (var stored in list.Where(s => s.Key == key).ToList())
                    {
                        list.Remove(stored);
                        if (other != null && !diverged.Contains(playerId))
                            Compare(other, stored, entry, from);
                    }
                    if (list.Count == 0) pending.Remove(playerId);
                }
            }
        }
        else if (!diverged.Contains(from.id))
        {
            if (!IsJoinPointTick(tick) && referenceStore.TryGetValue(key, out var reference) &&
                Reference is { } refPlayer)
                Compare(from, entry, reference, refPlayer);
            else if (referenceStore.Count >= MaxReferenceOpinions && key.CompareTo(referenceStore.Keys.Min()) < 0)
            {
                // Older than every stored reference window: it can never be compared, so do not hold it.
                CountNeverCompared(from.id, from.Username, 1);
            }
            else
            {
                if (!pending.TryGetValue(from.id, out var list))
                    pending[from.id] = list = new List<Stored>();
                list.Add(entry);
                while (list.Count > MaxPendingPerPlayer)
                {
                    list.RemoveAt(0);
                    CountNeverCompared(from.id, from.Username, 1);
                }
            }
        }

        DropWindowsTheReferenceMovedPast();
    }

    // Away from a join point's tick a window is compared when it or its reference window arrives. So a window that
    // still waits has no reference window, and it never gets one once the reference's newest window starts later.
    // It is dropped and counted then, so it does not wait for the next reference change.
    private void DropWindowsTheReferenceMovedPast()
    {
        if (ReferenceId is not { } referenceId) return;
        if (!windowCounts.TryGetValue(referenceId, out var counts) || counts.Count == 0) return;
        var newest = counts[^1].Tick;

        foreach (var (playerId, list) in pending.ToList())
        {
            var dropped = list.RemoveAll(s => s.Key.Tick < newest && !IsJoinPointTick(s.Key.Tick));
            CountNeverCompared(playerId, NameOf(playerId), dropped);
            if (list.Count == 0) pending.Remove(playerId);
        }
    }

    /// <summary>
    /// Notes the tick of a join point the server started. Every client saves and reloads there, so the windows that
    /// start at that tick are compared only once both sides have sent all of theirs. The tick is noted also while
    /// the check is off: the setting can change while the server runs, and the windows of a join point from just
    /// before that change still have to be held.
    /// </summary>
    public void NoteJoinPoint(int tick)
    {
        if (joinPointTicks.Contains(tick)) return;
        joinPointTicks.Add(tick);
        if (joinPointTicks.Count > MaxJoinPointTicks)
            joinPointTicks.RemoveAt(0);
    }

    private bool IsJoinPointTick(int tick) => joinPointTicks.Contains(tick);

    // The index of this window among the player's windows with the same start tick: 0 for the first, 1 for the second.
    // The start tick is the opinion's first field, read here without parsing the rest. Start ticks only go up while a
    // client plays, and a rejoin reloads the game and forgets the player.
    private int NextIndex(int playerId, byte[]? rawOpinion)
    {
        if (rawOpinion is not { Length: >= sizeof(int) }) return 0;

        var tick = BitConverter.ToInt32(rawOpinion, 0);
        if (!windowCounts.TryGetValue(playerId, out var counts))
            windowCounts[playerId] = counts = new List<(int Tick, int Count)>();

        if (counts.Count > 0 && counts[^1].Tick == tick)
        {
            var index = counts[^1].Count;
            counts[^1] = (tick, index + 1);
            return index;
        }

        counts.Add((tick, 1));
        if (counts.Count > MaxWindowCountsPerPlayer)
            counts.RemoveAt(0);
        return 0;
    }

    // What the server knows about the windows a player sent with this start tick. MovedPast is false while the player
    // may still send one (its newest window starts at that tick or before it), and Count is null then. After that
    // Count is how many it sent, or null when that can never be known: the tick left the player's history, or the
    // history starts after it.
    private (bool MovedPast, int? Count) WindowsSent(int playerId, int tick)
    {
        if (!windowCounts.TryGetValue(playerId, out var counts) || counts.Count == 0) return (false, null);
        if (counts[^1].Tick <= tick) return (false, null);
        foreach (var (t, count) in counts)
            if (t == tick) return (true, count);
        return (true, counts[0].Tick < tick ? 0 : null);
    }

    // Compares the pending windows of each join point tick that the player and the reference have both moved past:
    // the n-th with the reference's n-th when both sent the same number, else none of them.
    private void CompareJoinPointWindows()
    {
        if (Reference is not { } refPlayer || joinPointTicks.Count == 0) return;

        foreach (var (playerId, list) in pending.ToList())
        {
            foreach (var tick in list.Select(s => s.Key.Tick).Where(IsJoinPointTick).Distinct().ToList())
            {
                var sent = WindowsSent(playerId, tick);
                var sentByReference = WindowsSent(refPlayer.id, tick);

                // A count that can never be known leaves these windows without a proven pair, whatever either side
                // still sends. They are dropped now, so they do not wait for the next reference change.
                var lost = sent is (true, null) || sentByReference is (true, null);
                if (!lost && !(sent.MovedPast && sentByReference.MovedPast)) continue;

                var ofTick = list.Where(s => s.Key.Tick == tick).OrderBy(s => s.Index).ToList();
                list.RemoveAll(s => s.Key.Tick == tick);
                // Unreachable while a player that leaves is forgotten at once: Forget counts its waiting windows.
                if (server.GetPlayer(playerId) is not { } other) continue;

                if (lost)
                {
                    CountNeverCompared(playerId, other.Username, ofTick.Count);
                    continue;
                }

                var (mine, theirs) = (sent.Count!.Value, sentByReference.Count!.Value);
                if (mine != theirs)
                {
                    ServerLog.Log($"Standalone desync check: {other.Username} sent {mine} window{(mine == 1 ? "" : "s")} " +
                                  $"starting at tick {tick} and reference {refPlayer.Username} sent {theirs}, so they " +
                                  "are not compared.");
                    CountNeverCompared(playerId, other.Username, ofTick.Count);
                    continue;
                }

                foreach (var stored in ofTick)
                {
                    if (diverged.Contains(playerId)) break;
                    if (referenceStore.TryGetValue(stored.Key, out var reference))
                        Compare(other, stored, reference, refPlayer);
                    else
                        CountNeverCompared(playerId, other.Username, 1);
                }
            }

            if (list.Count == 0) pending.Remove(playerId);
        }
    }

    // A reference whose opinion cannot be read would stay the reference and leave nothing to compare against, so it
    // stops being a sender until it rejoins, and the next opinion elects another reference.
    private bool TryParseOrDropReference(ServerPlayer from, byte[] rawOpinion, out SyncOpinion opinion)
    {
        if (TryParse(from, rawOpinion, out opinion)) return true;

        if (ReferenceId == from.id)
        {
            senders.Remove(from.id);
            droppedReferences.Add(from.id);
            ChangeReference(null, from.Username);
        }

        return false;
    }

    private bool TryParse(ServerPlayer from, byte[] rawOpinion, out SyncOpinion opinion)
    {
        try
        {
            opinion = new ClientSyncInfoPacket { rawSyncOpinion = rawOpinion }.SyncOpinion;
            return true;
        }
        catch (Exception e)
        {
            if (unreadable.Add(from.id))
                ServerLog.Error($"Standalone desync check: could not read an opinion from {from.Username}: {e.Message}");
            opinion = default;
            return false;
        }
    }

    /// <summary>
    /// How a join point's issuer stands in the desync check: "unchecked" when the check is off or the player was never
    /// compared, "ok" for the reference and for a player that matched, "diverged" for a player that differs from the
    /// reference, now or from the one before.
    /// </summary>
    public string StandingOf(int? playerId)
    {
        if (server.settings.standaloneDesyncCheck == StandaloneDesyncCheck.Off || playerId is not { } id)
            return "unchecked";
        if (diverged.Contains(id) || divergedFromLastReference.Contains(id)) return "diverged";
        if (ReferenceId == id || matched.Contains(id)) return "ok";
        return "unchecked";
    }

    /// <summary>
    /// Marks a desync report from this player. False when one was already marked since the player last joined or
    /// rejoined, so the caller ignores the report.
    /// </summary>
    public bool MarkReported(ServerPlayer player) => reported.Add(player.id);

    /// <summary>Whether a desync report from this player was handled since it last joined or rejoined.</summary>
    public bool IsReported(ServerPlayer player) => reported.Contains(player.id);

    /// <summary>Whether this player was marked as differing from the current reference and has not rejoined.</summary>
    public bool IsDiverged(int playerId) => diverged.Contains(playerId);

    /// <summary>
    /// The other players that have sent opinions (the reference and arbiters not counted), and how many of them differ
    /// from the reference. The drift healer reads it to see whether most players differ, which points at the reference.
    /// </summary>
    public (int Others, int Diverged) Census()
    {
        var others = server.PlayingPlayers
            .Where(p => p.id != ReferenceId && !p.IsArbiter && senders.Contains(p.id))
            .Select(p => p.id)
            .ToList();
        return (others.Count, others.Count(diverged.Contains));
    }

    private readonly Dictionary<string, DateTime> hookFailureLoggedAt = new();

    // The healer must never break detection or Forget's clean-up. A failure is logged with its type, at most once a
    // minute for each call site.
    private void HealerHook(string site, Action call)
    {
        try
        {
            call();
        }
        catch (Exception e)
        {
            var now = server.UtcNow();
            if (hookFailureLoggedAt.TryGetValue(site, out var last) && now - last < TimeSpan.FromMinutes(1)) return;
            hookFailureLoggedAt[site] = now;
            ServerLog.Error($"Desync heal: {site} failed with {e.GetType().Name}; the desync check goes on.");
        }
    }

    public void Forget(ServerPlayer player)
    {
        HealerHook("OnForgotten", () => server.driftHealer.OnForgotten(player));
        reported.Remove(player.id);
        senders.Remove(player.id);
        if (pending.TryGetValue(player.id, out var waiting))
            CountNeverCompared(player.id, player.Username, waiting.Count);
        pending.Remove(player.id);
        windowCounts.Remove(player.id);
        diverged.Remove(player.id);
        divergedFromLastReference.Remove(player.id);
        droppedReferences.Remove(player.id);
        matched.Remove(player.id);
        unreadable.Remove(player.id);
        catchUpLogged.Remove(player.id);
        book.Close(player.Username, "forget");

        if (windows.Remove(player.id, out var counts) && counts.Compared + counts.NeverCompared > 0)
            ServerLog.Log($"Standalone desync check: {player.Username}, windows compared with the reference: " +
                          $"{counts.Compared}, never compared: {counts.NeverCompared}.");

        if (ReferenceId == player.id)
            ChangeReference(null, player.Username);
    }

    /// <summary>
    /// Logs, in one line, how many windows each player had compared with the reference and how many were never
    /// compared since the last such line, then starts the counts over. Called on a reference change and at stop.
    /// </summary>
    public void LogWindowSummary() => LogWindowSummary(NameOf(ReferenceId));

    private void LogWindowSummary(string referenceName)
    {
        var lines = windows
            .Where(kv => kv.Value.Compared + kv.Value.NeverCompared > 0)
            .OrderBy(kv => kv.Key)
            .Select(kv => $"{NameOf(kv.Key)} {kv.Value.Compared}/{kv.Value.NeverCompared}")
            .ToList();
        windows.Clear();

        if (lines.Count > 0)
            ServerLog.Log($"Standalone desync check: windows against reference {referenceName} " +
                          $"(compared/never compared): {string.Join(", ", lines)}.");
    }

    private void CountNeverCompared(int playerId, string name, int count)
    {
        if (count <= 0) return;
        book.Dropped(name, count);
        var counts = windows.GetValueOrDefault(playerId);
        windows[playerId] = (counts.Compared, counts.NeverCompared + count);
    }

    // The old reference's opinions and the comparisons against it end here. Players that differed from a reference
    // that left are avoided by the next election, so a drifted client does not become the reference by default.
    private void ChangeReference(int? id, string? oldReferenceName = null)
    {
        foreach (var (playerId, list) in pending)
            CountNeverCompared(playerId, NameOf(playerId), list.Count);
        pending.Clear();
        book.CloseAll("reference");
        ReferenceChanges++;
        LogWindowSummary(oldReferenceName ?? NameOf(ReferenceId));

        if (id == null)
            divergedFromLastReference.UnionWith(diverged);
        else
            divergedFromLastReference.Clear();

        ReferenceId = id;
        ClearStores();
        ServerLog.Log($"Standalone desync check: reference is now {NameOf(id)}.");
    }

    // Report mode: the reference's opinions are what the other clients compare themselves against.
    private void Relay(ServerPlayer reference, byte[] rawOpinion)
    {
        server.worldData.syncInfos.Add(rawOpinion);
        if (server.worldData.syncInfos.Count > MaxReferenceOpinions)
            server.worldData.syncInfos.RemoveAt(0);

        var packet = new ServerSyncInfoPacket { rawSyncOpinion = rawOpinion }.Serialize();
        foreach (var p in server.PlayingPlayers.Where(p => p != reference && !p.IsArbiter))
            p.conn.SendFragmented(packet);
    }

    private void Compare(ServerPlayer player, Stored entry, Stored reference, ServerPlayer referencePlayer)
    {
        var tick = entry.Opinion.startTick;

        if (entry.MayFollowAnUnsentWindow || reference.MayFollowAnUnsentWindow)
        {
            CountNeverCompared(player.id, player.Username, 1);
            if (catchUpLogged.Add(player.id))
                ServerLog.Log(
                    $"Standalone desync check: {player.Username}'s window starting at tick {tick} is not compared with " +
                    $"reference {referencePlayer.Username}: " +
                    $"{(entry.MayFollowAnUnsentWindow ? player.Username : referencePlayer.Username)} was catching up " +
                    "while building it.");
            return;
        }

        var mismatch = SyncOpinionComparer.FindMismatch(reference.Opinion, entry.Opinion);
        book.Compared(player.Username, referencePlayer.Username, tick, mismatch);

        var counts = windows.GetValueOrDefault(player.id);
        windows[player.id] = (counts.Compared + 1, counts.NeverCompared);

        if (mismatch != null)
        {
            diverged.Add(player.id);
            ServerLog.Log(
                $"Standalone desync check: {player.Username} differs from reference {referencePlayer.Username} in the window starting at tick {tick}: {mismatch}.");
            var admission = server.evidence?.Admit(player, referencePlayer, tick, mismatch, reference.Opinion,
                reference.Bytes, entry.Opinion, entry.Bytes);
            server.events.Raise("desync.detected",
                $"{player.Username} differs from reference {referencePlayer.Username} in the window starting at tick {tick}.",
                player.Username,
                new Dictionary<string, string>
                {
                    ["reference"] = referencePlayer.Username,
                    ["tick"] = tick.ToString(),
                    ["incident"] = admission?.Incident ?? "",
                    ["evidence"] = admission?.Data ?? "skipped: evidence is turned off"
                },
                attachment: admission?.Evidence);
            HealerHook("OnDiverged", () => server.driftHealer.OnDiverged(player, referencePlayer, tick, mismatch));
        }
        else if (matched.Add(player.id))
        {
            ServerLog.Log(
                $"Standalone desync check: {player.Username} matches reference {referencePlayer.Username} at tick {tick} ({entry.Bytes} bytes).");
        }
    }

    private void ClearStores()
    {
        referenceStore.Clear();
        pending.Clear();
        // Marks belong to the comparisons against one reference, so a new reference starts them over.
        diverged.Clear();
        matched.Clear();
        server.worldData.syncInfos.Clear();
    }

    private string NameOf(int? id) => (id is { } i ? server.GetPlayer(i)?.Username : null) ?? "none";
}
