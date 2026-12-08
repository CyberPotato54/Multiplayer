using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// Limits the join points that players' Client_Autosaving requests start on a standalone server. It counts seconds
/// from EverySecond and learns of written join points from the joinpoint.written event. A request with the Quit reason
/// is the leaving player's quit save: the limiter answers it with exactly one packet at once (it never uses the save
/// window or the chat refusal) and later tells the player when the world is stored. With the leave hold (item 4 part 3)
/// the last player's quit marks their colonies as leaving, and the quit's join point, its NotNeeded and its Stored wait
/// until none of their leave pauses is pending, or LeaveCapSeconds.
/// </summary>
public sealed class JoinPointRequestLimiter
{
    // A Save request this soon after a written join point is dropped, whatever the settings say.
    private const int SaveAfterWriteSeconds = 30;

    private readonly MultiplayerServer server;
    private long? lastWriteAt;
    private long? lastAcceptedAt;
    private readonly HashSet<string> repliedSinceWrite = [];
    private readonly HashSet<string> repliedSinceAccept = [];
    // The players whose accepted quit waits for the join point to be stored, by connection.
    private readonly List<ServerPlayer> quitWaiting = [];
    // The colonies each waiting quit marked as leaving; a quit with none has no entry.
    private readonly Dictionary<ServerPlayer, IReadOnlyList<int>> quitColonies = [];
    // The quits that wait for the leave pauses of their colonies before their next step.
    private readonly List<LeaveWait> leaveWaits = [];

    private enum LeaveStep { StartJoinPoint, NotNeeded, Store }

    private sealed class LeaveWait(ServerPlayer player, IReadOnlyList<int> colonies, long since, LeaveStep step)
    {
        public ServerPlayer Player { get; } = player;
        public IReadOnlyList<int> Colonies { get; } = colonies;
        public long Since { get; } = since;
        public LeaveStep Step { get; } = step;
        public string Text { get; init; } = "";
        public int Tick { get; init; }
    }

    /// <summary>Texts of the quit answers; the client shows them in the quit window and its log.</summary>
    public const string QuitOtherPlayers = "The server keeps every order.";
    public const string QuitAlreadySaving = "already saving";
    public const string QuitNotPlaying = "your game is not playing, so it cannot save the world";
    public const string QuitNoJoinPoint = "the server cannot start a join point now";
    public const string QuitNotStored = "the server did not store the join point";

    /// <summary>
    /// How long after a player's own move into a new colony their Created request is accepted, in server seconds. A
    /// Created that could not start a join point is retried each second inside the same window. An account gets at
    /// most one accepted Created in CreatedCooldownSeconds, whatever the faction.
    /// </summary>
    public const int CreatedWindowSeconds = 120;

    /// <summary>
    /// The least time between two Created join points, from all accounts together, in server seconds. A Created that
    /// comes sooner waits inside its own window.
    /// </summary>
    public const int CreatedSpacingSeconds = 30;

    /// <summary>
    /// The least time between two accepted Created requests of one account, in server seconds, counted from the first
    /// acceptance. It is longer than CreatedWindowSeconds, because the server cannot tell a forged set-faction from a
    /// real creation (B2), and a join point stops every player while the issuer uploads.
    /// </summary>
    public const int CreatedCooldownSeconds = 300;

    // The most accounts the cooldown remembers. Over it, the oldest entry goes.
    private const int MaxCooldownEntries = 512;

    /// <summary>The answer to a Created request that stores nothing; the client shows it too when it cannot send.</summary>
    public const string CreatedNotStored = "The server has not saved your new colony yet. Use Save in the Escape menu.";

    // Created state, by account key, at most one entry each; OnSecond prunes what is older than the window.
    // The last move of the account into a new colony: its faction and when.
    private readonly Dictionary<string, (int factionId, long at)> newColonySetAt = new();
    // When the account's last Created was accepted. It is kept when the player leaves, so a reconnect does not
    // reset the limit, for CreatedCooldownSeconds.
    private readonly Dictionary<string, long> createdAcceptedAt = new();
    // The accepted Created requests that wait for a join point to start.
    private readonly List<PendingCreated> createdPending = [];
    // When the last Created join point started.
    private long? lastCreatedStartAt;

    private sealed record PendingCreated(ServerPlayer Player, string Key, long SetAt);

    /// <summary>The entries of the Created state; the tests check that it stays bounded.</summary>
    internal int CreatedStateCount => newColonySetAt.Count + createdAcceptedAt.Count + createdPending.Count;

    /// <summary>
    /// How long a marked quit waits for its leave pauses, in server seconds from the request (or from the write, for
    /// Stored). It sits inside the client's 10 s Requested limit with room for the join point command to arrive.
    /// </summary>
    public const int LeaveCapSeconds = 5;

    public static string LeaveCapLine(IEnumerable<int> factionIds) =>
        $"Quit save: the leave pauses of faction {string.Join(", ", factionIds)} were still pending after " +
        $"{LeaveCapSeconds} seconds, so the server goes on.";

    // The log line for a dropped world-map request comes at most once this often.
    private const int WorldTravelLogSeconds = 60;

    private long? lastWorldTravelLogAt;

    public JoinPointRequestLimiter(MultiplayerServer server)
    {
        this.server = server;
        MapStreamingOn = player => server.CanUseStandaloneMapStreaming(player.currentMapId);
    }

    /// <summary>
    /// Tells whether map streaming is on for the requesting player. It is the server's own answer, and a test replaces it.
    /// </summary>
    public Func<ServerPlayer, bool> MapStreamingOn { get; set; }

    /// <summary>Seconds counted by OnSecond.</summary>
    public long Seconds { get; private set; }

    public void OnSecond()
    {
        Seconds++;
        RunLeaveWaits();
        RunCreatedRetries();
        if (excluded.Count == 0) return;
        foreach (var key in excluded.Keys.ToList())
        {
            if (--excluded[key] <= 0) excluded.Remove(key);
        }
    }

    private readonly Dictionary<string, int> excluded = new();

    private static string KeyOf(ServerPlayer player) => player.Identity?.Key ?? player.Username.ToLowerInvariant();

    /// <summary>Keeps an account from being chosen as the issuer of a server-chosen join point for the given seconds.</summary>
    public void ExcludeIssuer(string key, int seconds = HistoryLimits.ExcludedIssuerSeconds) => excluded[key] = seconds;

    public bool IsExcludedIssuer(ServerPlayer player) => excluded.ContainsKey(KeyOf(player));

    /// <summary>The keys of the excluded accounts; plan 4 reads it.</summary>
    public IReadOnlyCollection<string> ExcludedIssuers => excluded.Keys.ToList();

    /// <summary>The limiter's key for a player, the one ExcludeIssuer takes.</summary>
    public static string IssuerKey(ServerPlayer player) => KeyOf(player);

    public void OnEvent(ServerEvent e)
    {
        switch (e.Kind)
        {
            case "joinpoint.written":
                lastWriteAt = Seconds;
                repliedSinceWrite.Clear();
                StoreQuits(server.worldData.lastJoinPointAtTick);
                break;
            case "joinpoint.failed":
            case "joinpoint.aborted":
                ResolveQuits(QuitSaveAnswer.Failed, 0, QuitNotStored);
                break;
        }
    }

    /// <summary>Forgets a player's waiting quit and their leave waits when their connection ends.</summary>
    public void Forget(ServerPlayer player)
    {
        quitWaiting.Remove(player);
        quitColonies.Remove(player);
        leaveWaits.RemoveAll(w => w.Player == player);
        createdPending.RemoveAll(c => c.Player == player);
    }

    /// <summary>
    /// Whether a faction is one the server does not know, so a player's own move into it is the move into a colony they
    /// have just created. Known are the host and spectator factions, every player's current faction, the colonies of
    /// the faction memory and the factions that own maps. A negative id is never a colony. ServerPlayingState asks
    /// before the move, while the mover is still in their old faction.
    /// </summary>
    public bool IsUnknownFaction(ServerPlayer mover, int factionId) =>
        factionId >= 0 && !FactionIdRules.IsKnown(server, mover, factionId) &&
        !(server.worldData.factionList is { } list && list.IsPlayerById.TryGetValue(factionId, out var isPlayer) && isPlayer);

    /// <summary>
    /// Records a player's own move into a new colony (ServerPlayingState.HandleSetFaction, after IsUnknownFaction).
    /// It opens the window in which their Created request for that faction is accepted. An account keeps one record,
    /// its last.
    /// </summary>
    public void NoteNewColony(ServerPlayer player, int factionId) =>
        newColonySetAt[KeyOf(player)] = (factionId, Seconds);

    // Created: the new colony reaches the server's world only through a join point (design 4.12). The request is
    // accepted within CreatedWindowSeconds of that player's own move into a new colony, and at most once per account
    // in CreatedCooldownSeconds, whatever the faction id. It ignores both Save rules (SaveAfterWriteSeconds and
    // SaveRequestMinSeconds). Its join point is forced, so a join point written just before the creation does not
    // refuse it for 30 ticks.
    private void HandleCreated(ServerPlayer player)
    {
        var key = KeyOf(player);
        var accepted = createdAcceptedAt.TryGetValue(key, out var acceptedAt) &&
                       Seconds - acceptedAt <= CreatedCooldownSeconds;

        if (accepted && newColonySetAt.ContainsKey(key) == false)
        {
            // The same colony again, a stale or repeated request: silent.
            DropCreated(player, "this colony already asked");
            return;
        }

        if (!newColonySetAt.TryGetValue(key, out var set) || set.factionId != player.FactionId ||
            Seconds - set.at > CreatedWindowSeconds)
        {
            DropCreated(player, $"no new colony of this player in the last {CreatedWindowSeconds} seconds");
            player.SendMsg(CreatedNotStored);
            return;
        }

        if (accepted)
        {
            DropCreated(player, $"this account already asked {Seconds - acceptedAt} seconds ago (at most one colony join " +
                                $"point every {CreatedCooldownSeconds} seconds)");
            player.SendMsg(CreatedNotStored);
            return;
        }

        newColonySetAt.Remove(key);
        if (!createdAcceptedAt.ContainsKey(key) && createdAcceptedAt.Count >= MaxCooldownEntries)
        {
            var oldest = createdAcceptedAt.OrderBy(e => e.Value).First().Key;
            createdAcceptedAt.Remove(oldest);
        }
        createdAcceptedAt[key] = Seconds;
        var pending = new PendingCreated(player, key, set.at);
        if (!TryStartCreated())
            createdPending.Add(pending);
    }

    // The server cannot tell a forged set-faction from a real creation (the faction id is not validated), so the
    // Created join points of all accounts together are spaced by CreatedSpacingSeconds.
    private bool TryStartCreated()
    {
        if (lastCreatedStartAt is { } last && Seconds - last < CreatedSpacingSeconds) return false;
        if (!server.worldData.TryStartJoinPointCreation(force: true, sourcePlayer: null, cause: JoinPointCauses.Created))
            return false;

        lastCreatedStartAt = Seconds;
        lastAcceptedAt = Seconds;
        repliedSinceAccept.Clear();
        return true;
    }

    // Each second: a waiting Created starts once no join point runs and a player may issue one. One that has not
    // started by the end of its window is given up, and its player is told once. Then the state older than the window
    // goes.
    private void RunCreatedRetries()
    {
        foreach (var created in createdPending.ToList())
        {
            if (Seconds - created.SetAt > CreatedWindowSeconds)
            {
                createdPending.Remove(created);
                DropCreated(created.Player, $"no join point could start within {CreatedWindowSeconds} seconds");
                created.Player.SendMsg(CreatedNotStored);
                continue;
            }

            if (server.worldData.CreatingJoinPoint) continue;
            if (TryStartCreated())
                createdPending.Remove(created);
        }

        foreach (var key in newColonySetAt.Where(e => Seconds - e.Value.at > CreatedWindowSeconds).Select(e => e.Key)
                     .ToList())
            newColonySetAt.Remove(key);
        foreach (var key in createdAcceptedAt.Where(e => Seconds - e.Value > CreatedCooldownSeconds).Select(e => e.Key)
                     .ToList())
            createdAcceptedAt.Remove(key);
    }

    // A Created comes once per colony, so its drop is a plain log line.
    private static void DropCreated(ServerPlayer player, string reason) =>
        ServerLog.Log($"New colony join point request from {player.Username} ignored: {reason}.");

    private void ResolveQuits(QuitSaveAnswer answer, int tick, string text)
    {
        if (quitWaiting.Count == 0) return;
        var waiting = quitWaiting.ToList();
        quitWaiting.Clear();
        foreach (var player in waiting)
        {
            quitColonies.Remove(player);
            Answer(player, answer, tick, text);
        }
    }

    // A written join point stores every waiting quit. A quit that marked colonies gets Stored only once none of their
    // leave pauses is pending: the pauses are then in the command log, which the server saves at the disconnect.
    private void StoreQuits(int tick)
    {
        if (quitWaiting.Count == 0) return;
        var waiting = quitWaiting.ToList();
        quitWaiting.Clear();
        foreach (var player in waiting)
        {
            var colonies = quitColonies.TryGetValue(player, out var c) ? c : [];
            quitColonies.Remove(player);
            if (colonies.Count > 0 && LeavePausesPending(colonies))
                leaveWaits.Add(new LeaveWait(player, colonies, Seconds, LeaveStep.Store) { Tick = tick });
            else
                Answer(player, QuitSaveAnswer.Stored, tick);
        }
    }

    private bool OtherPlayerPlays(ServerPlayer player) =>
        server.PlayingPlayers.Any(p => p != player && p.status == PlayerStatus.Playing && !p.IsArbiter);

    private bool LeavePausesPending(IReadOnlyList<int> colonies) =>
        server.offlinePolicy?.LeavePausesPending(colonies) == true;

    // Each second: a wait is due once none of its leave pauses is pending, or LeaveCapSeconds after it began.
    private void RunLeaveWaits()
    {
        if (leaveWaits.Count == 0) return;
        foreach (var wait in leaveWaits.ToList())
        {
            var pausesPending = LeavePausesPending(wait.Colonies);
            if (pausesPending && Seconds - wait.Since < LeaveCapSeconds) continue;
            if (pausesPending)
                ServerLog.Log(LeaveCapLine(wait.Colonies));

            leaveWaits.Remove(wait);
            switch (wait.Step)
            {
                case LeaveStep.StartJoinPoint:
                    StartQuitJoinPoint(wait.Player, wait.Colonies);
                    break;
                case LeaveStep.NotNeeded:
                    Answer(wait.Player, QuitSaveAnswer.NotNeeded, text: wait.Text);
                    break;
                case LeaveStep.Store:
                    Answer(wait.Player, QuitSaveAnswer.Stored, wait.Tick);
                    break;
            }
        }
    }

    // The deferred join point of a Started quit. A join point that another cause started meanwhile serves the quit. A
    // player who began to play during the wait must not be frozen for the upload: the quit is then not needed, as at
    // the request.
    private void StartQuitJoinPoint(ServerPlayer player, IReadOnlyList<int> colonies)
    {
        if (OtherPlayerPlays(player))
        {
            Answer(player, QuitSaveAnswer.NotNeeded, text: QuitOtherPlayers);
            return;
        }

        if (!server.worldData.CreatingJoinPoint)
        {
            if (!server.worldData.TryStartJoinPointCreation(sourcePlayer: null, cause: JoinPointCauses.QuitSave))
            {
                Answer(player, QuitSaveAnswer.Refused, text: QuitNoJoinPoint);
                return;
            }

            lastAcceptedAt = Seconds;
            repliedSinceAccept.Clear();
        }

        quitWaiting.Add(player);
        quitColonies[player] = colonies;
    }

    private static void Answer(ServerPlayer player, QuitSaveAnswer answer, int tick = 0, string text = "")
    {
        ServerLog.Detail($"Quit save answer to {player.Username}: {answer}{(text.Length > 0 ? $" ({text})" : "")}.");
        player.SendPacket(new ServerQuitSavePacket(answer, tick, text));
    }

    // The quit request of the player who leaves. Exactly one answer, whatever the case.
    private void HandleQuit(ServerPlayer player)
    {
        if (player.status != PlayerStatus.Playing)
        {
            Answer(player, QuitSaveAnswer.Refused, text: QuitNotPlaying);
            return;
        }

        // A quit save would stop the others for the upload, and the server keeps every order they give.
        if (OtherPlayerPlays(player))
        {
            Answer(player, QuitSaveAnswer.NotNeeded, text: QuitOtherPlayers);
            return;
        }

        if (quitWaiting.Contains(player) || leaveWaits.Any(w => w.Player == player))
        {
            Answer(player, QuitSaveAnswer.Refused, text: QuitAlreadySaving);
            return;
        }

        // The leave hold: the player is the only one playing, so their colonies are held now and their pauses go out
        // before the server stores the world.
        var colonies = server.offlinePolicy?.BeginLeave(player) ?? [];
        var wait = colonies.Count > 0 && LeavePausesPending(colonies);

        if (server.worldData.CreatingJoinPoint)
        {
            quitWaiting.Add(player);
            if (colonies.Count > 0) quitColonies[player] = colonies;
            Answer(player, QuitSaveAnswer.Joined);
            return;
        }

        if (lastWriteAt is { } wrote && Seconds - wrote < SaveAfterWriteSeconds)
        {
            var text = $"The server stored the world {Seconds - wrote} seconds ago.";
            if (wait)
                leaveWaits.Add(new LeaveWait(player, colonies, Seconds, LeaveStep.NotNeeded) { Text = text });
            else
                Answer(player, QuitSaveAnswer.NotNeeded, text: text);
            return;
        }

        if (wait)
        {
            // Started at once, as part 1 answers; the join point itself follows the pauses (RunLeaveWaits).
            leaveWaits.Add(new LeaveWait(player, colonies, Seconds, LeaveStep.StartJoinPoint));
            Answer(player, QuitSaveAnswer.Started);
            return;
        }

        if (!server.worldData.TryStartJoinPointCreation(sourcePlayer: null, cause: JoinPointCauses.QuitSave))
        {
            Answer(player, QuitSaveAnswer.Refused, text: QuitNoJoinPoint);
            return;
        }

        // The quit's join point is an accepted request for the Save window, which the quit itself ignores.
        lastAcceptedAt = Seconds;
        repliedSinceAccept.Clear();
        quitWaiting.Add(player);
        if (colonies.Count > 0) quitColonies[player] = colonies;
        Answer(player, QuitSaveAnswer.Started);
    }

    public void Handle(ServerPlayer player, JoinPointRequestReason reason)
    {
        if (reason == JoinPointRequestReason.Quit)
        {
            HandleQuit(player);
            return;
        }

        if (reason == JoinPointRequestReason.Created)
        {
            HandleCreated(player);
            return;
        }

        var options = HistorySettings.Of(server).History;

        if (reason == JoinPointRequestReason.Save && lastWriteAt is { } wrote &&
            Seconds - wrote < SaveAfterWriteSeconds)
        {
            var ago = Seconds - wrote;
            Drop(player, $"a join point was written {ago} seconds ago");
            Reply(player, repliedSinceWrite, options.SaveRequestMinSeconds, SaveAfterWriteSeconds - ago);
            return;
        }

        // A world-map join point lets one player save on their own while the others keep playing. That needs map
        // streaming. With it off, the server's command log is saved every minute and a restart replays from it, so the
        // join point protects nothing and only freezes every client while it is made.
        if (reason == JoinPointRequestReason.WorldTravel && !MapStreamingOn(player))
        {
            if (lastWorldTravelLogAt is not { } logged || Seconds - logged >= WorldTravelLogSeconds)
            {
                lastWorldTravelLogAt = Seconds;
                ServerLog.Log("Join point requests for world-map views are ignored while map streaming is off.");
            }
            return;
        }

        if (reason == JoinPointRequestReason.WorldTravel && options.TravelSaveMinSeconds > 0 &&
            lastWriteAt is { } travelWrote && Seconds - travelWrote < options.TravelSaveMinSeconds)
        {
            Drop(player, $"world-map requests wait {options.TravelSaveMinSeconds} seconds after a join point");
            return;
        }

        if (options.SaveRequestMinSeconds > 0 && lastAcceptedAt is { } accepted &&
            Seconds - accepted < options.SaveRequestMinSeconds)
        {
            var ago = Seconds - accepted;
            Drop(player, $"the last accepted request was {ago} seconds ago (window {options.SaveRequestMinSeconds} seconds)");
            if (reason == JoinPointRequestReason.Save)
                Reply(player, repliedSinceAccept, options.SaveRequestMinSeconds, options.SaveRequestMinSeconds - ago);
            return;
        }

        if (server.worldData.TryStartJoinPointCreation(sourcePlayer: null,
                cause: JoinPointCauses.Of(reason)))
        {
            lastAcceptedAt = Seconds;
            repliedSinceAccept.Clear();
        }
    }

    private static void Drop(ServerPlayer player, string reason) =>
        ServerLog.Detail($"Join point request from {player.Username} ignored: {reason}.");

    // G29: once per account per window. n is the seconds left, at least 1.
    private static void Reply(ServerPlayer player, HashSet<string> replied, int windowSeconds, long secondsLeft)
    {
        var key = KeyOf(player);
        if (!replied.Add(key)) return;
        player.SendMsg($"{QuitSaveFlow.RefusalPrefix} the server makes at most one join point every {windowSeconds} " +
                       $"seconds on request. Wait {Math.Max(1, secondsLeft)} seconds.");
    }
}
