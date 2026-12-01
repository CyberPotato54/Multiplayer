using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Tomlyn.Model;

namespace Multiplayer.Server.Social;

/// <summary>
/// The weekly world chronicle. The server counts what it sees: seconds played per colony (the second handler), the players
/// seen, joins, play dates held, board lines, rollbacks (from the events), and the threats and fallen colonists that the
/// colonies' machines reported (ReportGate). Once a week, at the configured day and hour UTC, it writes the week as
/// [Chronicle] lines to the players online, raises chronicle.weekly and starts the next week. The counters, the time of
/// the last chronicle and the last four chronicles sit in the [chronicle] section of social.toml, so a restart loses
/// nothing but the last minute. A server that was down at the hour writes the chronicle at its next start in the same
/// week, once. The counters are numbers: no pawn name, mail or player text can reach a chronicle.
/// </summary>
public sealed class ChronicleService
{
    public const int KeepChronicles = 4, MaxColonies = 64, MaxPlayersSeen = 256, SaveEverySeconds = 60, DrainEverySeconds = 30,
        ThreatKinds = 6;

    private readonly MultiplayerServer server;
    private readonly SocialService service;
    private readonly SocialFile file;
    private readonly Dictionary<int, long> seconds = new();
    private readonly HashSet<string> players = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int[]> threats = new();
    private readonly Dictionary<int, int> fallen = new();
    private readonly List<string> last = [];
    private int joins, planDates, boardLines, rollbacks;
    private DateTime fired = default;
    private int sinceSave, sinceDrain;

    public ChronicleService(MultiplayerServer server, SocialService service, SocialFile file)
    {
        this.server = server;
        this.service = service;
        this.file = file;
        file.Register("chronicle", Build, Apply, ResetAll, ShrinkOne);
    }

    /// <summary>The chronicles that were written, the oldest first. Each is its lines joined by a line break.</summary>
    public IReadOnlyList<string> Chronicles => last;

    public DateTime LastFiredUtc => fired;

    /// <summary>True once the week has counted anything or a chronicle was written: there is something to save.</summary>
    public bool HasData => fired != default || last.Count > 0 || seconds.Count > 0 || players.Count > 0 || threats.Count > 0 ||
                           fallen.Count > 0 || joins > 0 || planDates > 0 || boardLines > 0 || rollbacks > 0;

    public static string LabelOf(MultiplayerServer server, int factionId) => ColonyLabel.Of(server, factionId).Colony;

    // ---- counting ----

    /// <summary>The events that the week counts. Called by the module for every server event.</summary>
    public void OnEvent(ServerEvent e)
    {
        switch (e.Kind)
        {
            case "player.joined": joins++; break;
            case "board.posted": boardLines++; break;
            case "rollback.applied": rollbacks++; break;
            case "plan.reminder" when e.Data.TryGetValue("kind", out var kind) && kind == "start": planDates++; break;
            default: return;
        }
    }

    public void OnSecond()
    {
        foreach (var player in server.PlayingIngamePlayers)
        {
            if (player.IsArbiter) continue;
            if (seconds.ContainsKey(player.FactionId) || seconds.Count < MaxColonies)
                seconds[player.FactionId] = seconds.GetValueOrDefault(player.FactionId) + 1;
            if (players.Count < MaxPlayersSeen) players.Add(Notes.MailboxService.KeyOf(player));
        }

        if (++sinceDrain >= DrainEverySeconds)
        {
            sinceDrain = 0;
            Drain();
        }

        if (++sinceSave >= SaveEverySeconds)
        {
            sinceSave = 0;
            file.MarkDirty();
        }

        var settings = SocialSettings.Of(server);
        var due = ChronicleRules.LatestDue(server.UtcNow(), settings.ChronicleDay, settings.ChronicleHourUtc);
        if (fired == default)
        {
            // The first start on this data: the week that is running is not a chronicle that is overdue.
            fired = due;
            file.MarkDirty();
        }
        else if (due > fired)
            Fire(due);
    }

    /// <summary>Takes what the gate counted of threats and deaths into the week.</summary>
    public void Drain()
    {
        var taken = service.Gate.TakeWeek();
        foreach (var pair in taken.Colonies)
        {
            if (!threats.ContainsKey(pair.Key) && threats.Count + fallen.Count >= MaxColonies * 2) continue;
            if (pair.Value.Threats > 0)
            {
                if (!threats.TryGetValue(pair.Key, out var counts)) threats[pair.Key] = counts = new int[ThreatKinds];
                for (var i = 0; i < ThreatKinds; i++) counts[i] += pair.Value.ByKind[i];
            }

            if (pair.Value.Fallen > 0) fallen[pair.Key] = fallen.GetValueOrDefault(pair.Key) + pair.Value.Fallen;
        }
    }

    // ---- the week ----

    /// <summary>The week as counted so far. It reads; it does not take anything from the gate (<see cref="Drain"/> does).</summary>
    public ChronicleWeek Week(DateTime endUtc)
    {
        var week = new ChronicleWeek
        {
            EndUtc = endUtc, Players = players.Count, Joins = joins, SecondsPlayed = seconds.Values.Sum(),
            PlayDates = planDates, BoardLines = boardLines, Rollbacks = rollbacks
        };
        foreach (var pair in threats) week.Threats[pair.Key] = (int[])pair.Value.Clone();
        foreach (var pair in fallen) week.Fallen[pair.Key] = pair.Value;
        return week;
    }

    public List<string> WeekSoFar() =>
        ChronicleRules.Render(Week(server.UtcNow()), id => LabelOf(server, id));

    private void Fire(DateTime due)
    {
        Drain();
        var lines = ChronicleRules.Fit(ChronicleRules.Render(Week(due), id => LabelOf(server, id)));
        last.Add(string.Join("\n", lines));
        while (last.Count > KeepChronicles) last.RemoveAt(0);
        ResetWeek();
        fired = due;
        file.MarkDirty();

        foreach (var player in server.PlayingIngamePlayers.ToList())
            foreach (var line in lines)
                SendGuarded(player, line);
        server.events.Raise("chronicle.weekly", EventText.Clean(ChronicleTexts.WeeklyEvent(lines), 500));

        // Written at once: a crash in the next ten seconds must not write the same chronicle again.
        file.Store.Flush();
    }

    private void ResetWeek()
    {
        seconds.Clear();
        players.Clear();
        threats.Clear();
        fallen.Clear();
        joins = planDates = boardLines = rollbacks = 0;
    }

    private static void SendGuarded(ServerPlayer player, string line)
    {
        try
        {
            player.SendRawMsg(line);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Social: could not send to {player.Username}: {e.GetType().Name}.");
        }
    }

    // ---- the page and the command ----

    /// <summary>
    /// The page rows: the last chronicle, then the week so far, as short lines. While none was written, one row marked
    /// "empty" that carries the day and hour of the first, so the window can say when it comes.
    /// </summary>
    public IReadOnlyList<PageRow> Rows(ServerPlayer viewer)
    {
        if (last.Count == 0)
        {
            var settings = SocialSettings.Of(server);
            return [new PageRow("", "empty", ChronicleTexts.DayName(settings.ChronicleDay),
                settings.ChronicleHourUtc.ToString(CultureInfo.InvariantCulture))];
        }

        var rows = new List<PageRow>();
        foreach (var line in last[^1].Split('\n'))
            foreach (var part in ChronicleRules.Wrap(ChronicleTexts.StripPrefix(line)))
                rows.Add(new PageRow(part));
        rows.Add(new PageRow(ChronicleTexts.WeekSoFar));
        foreach (var line in WeekSoFar())
            foreach (var part in ChronicleRules.Wrap(ChronicleTexts.StripPrefix(line)))
                rows.Add(new PageRow(part));
        return rows;
    }

    public void Show(ChatCommandContext context)
    {
        if (last.Count == 0)
        {
            var s = SocialSettings.Of(server);
            context.Source.SendMsg(ChronicleTexts.Empty(s.ChronicleDay, s.ChronicleHourUtc));
        }
        else
            foreach (var line in last[^1].Split('\n'))
                context.Source.SendRawMsg(line);

        context.Source.SendMsg(ChronicleTexts.WeekSoFar);
        foreach (var line in WeekSoFar()) context.Source.SendRawMsg(line);
    }

    // ---- the file ----

    private object? Build()
    {
        var table = new TomlTable();
        if (fired != default) table["fired"] = EventText.Utc(fired);
        table["joins"] = (long)joins;
        table["plans"] = (long)planDates;
        table["board"] = (long)boardLines;
        table["rollbacks"] = (long)rollbacks;
        var secondsTable = new TomlTable();
        foreach (var pair in seconds) secondsTable[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
        table["seconds"] = secondsTable;
        var threatTable = new TomlTable();
        foreach (var pair in threats)
        {
            var array = new TomlArray();
            foreach (var n in pair.Value) array.Add((long)n);
            threatTable[pair.Key.ToString(CultureInfo.InvariantCulture)] = array;
        }

        table["threats"] = threatTable;
        var fallenTable = new TomlTable();
        foreach (var pair in fallen) fallenTable[pair.Key.ToString(CultureInfo.InvariantCulture)] = (long)pair.Value;
        table["fallen"] = fallenTable;
        var seen = new TomlArray();
        foreach (var key in players) seen.Add(key);
        table["players"] = seen;
        var lastArray = new TomlArray();
        foreach (var text in last) lastArray.Add(text);
        table["last"] = lastArray;
        return table;
    }

    private void Apply(object? value)
    {
        if (value == null) return;
        if (value is not TomlTable t) throw new FormatException("chronicle");

        var newFired = default(DateTime);
        if (t.TryGetValue("fired", out var f))
        {
            if (f is not string text || !DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out newFired))
                throw new FormatException("fired");
        }

        var newSeconds = new Dictionary<int, long>();
        foreach (var pair in Table(t, "seconds"))
        {
            if (newSeconds.Count >= MaxColonies || !int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                pair.Value is not long n || n < 0)
                throw new FormatException("seconds");
            newSeconds[id] = n;
        }

        var newThreats = new Dictionary<int, int[]>();
        foreach (var pair in Table(t, "threats"))
        {
            if (newThreats.Count >= MaxColonies || !int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                pair.Value is not TomlArray array || array.Count != ThreatKinds)
                throw new FormatException("threats");
            var counts = new int[ThreatKinds];
            for (var i = 0; i < ThreatKinds; i++)
                counts[i] = array[i] is long n && n >= 0 && n <= int.MaxValue ? (int)n : throw new FormatException("threats");
            newThreats[id] = counts;
        }

        var newFallen = new Dictionary<int, int>();
        foreach (var pair in Table(t, "fallen"))
        {
            if (newFallen.Count >= MaxColonies || !int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                pair.Value is not long n || n < 0 || n > int.MaxValue)
                throw new FormatException("fallen");
            newFallen[id] = (int)n;
        }

        var newPlayers = new HashSet<string>(StringComparer.Ordinal);
        if (t.TryGetValue("players", out var p))
        {
            if (p is not TomlArray seen || seen.Count > MaxPlayersSeen) throw new FormatException("players");
            foreach (var item in seen)
                newPlayers.Add(item is string s && s.Length is > 0 and <= 64 ? s : throw new FormatException("players"));
        }

        var newLast = new List<string>();
        if (t.TryGetValue("last", out var l))
        {
            if (l is not TomlArray array || array.Count > KeepChronicles) throw new FormatException("last");
            foreach (var item in array)
                newLast.Add(item is string s && System.Text.Encoding.UTF8.GetByteCount(s) <= ChronicleRules.MaxChronicleBytes
                    ? CleanLines(s)
                    : throw new FormatException("last"));
        }

        var newJoins = Count(t, "joins");
        var newPlans = Count(t, "plans");
        var newBoard = Count(t, "board");
        var newRollbacks = Count(t, "rollbacks");

        ResetAll();
        fired = newFired;
        foreach (var pair in newSeconds) seconds[pair.Key] = pair.Value;
        foreach (var pair in newThreats) threats[pair.Key] = pair.Value;
        foreach (var pair in newFallen) fallen[pair.Key] = pair.Value;
        foreach (var key in newPlayers) players.Add(key);
        last.AddRange(newLast);
        joins = newJoins;
        planDates = newPlans;
        boardLines = newBoard;
        rollbacks = newRollbacks;
    }

    /// <summary>A stored chronicle read from a file that someone may have edited: each line cleaned, the line breaks kept.</summary>
    private static string CleanLines(string text) =>
        string.Join("\n", text.Split('\n').Select(line => PlayerText.Show(line)));

    private static TomlTable Table(TomlTable t, string key) =>
        !t.TryGetValue(key, out var v) ? new TomlTable() : v as TomlTable ?? throw new FormatException(key);

    private static int Count(TomlTable t, string key) =>
        !t.TryGetValue(key, out var v) ? 0 : v is long n && n >= 0 && n <= int.MaxValue ? (int)n : throw new FormatException(key);

    private void ResetAll()
    {
        ResetWeek();
        last.Clear();
        fired = default;
    }

    /// <summary>The oldest chronicle goes first when the file is over its cap.</summary>
    private bool ShrinkOne()
    {
        if (last.Count == 0) return false;
        last.RemoveAt(0);
        return true;
    }
}

/// <summary><c>/chronicle</c>: the last weekly chronicle and the week so far. Everyone may use it.</summary>
public sealed class ChronicleCommand(ChronicleService chronicle) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;
    public override void Execute(ChatCommandContext context) => chronicle.Show(context);
}
