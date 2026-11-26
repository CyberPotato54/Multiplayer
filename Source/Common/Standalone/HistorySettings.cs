using System.Globalization;

namespace Multiplayer.Common;

public sealed record HistoryOptions
{
    public bool Enabled { get; init; } = true;
    public int KeepRecent { get; init; } = 10;
    public int KeepHourly { get; init; } = 6;
    public int KeepDaily { get; init; } = 14;
    public int MaxTotalMiB { get; init; } = 2048;
    public int MinFreeMiB { get; init; } = 512;
    public int SaveRequestMinSeconds { get; init; } = MultiplayerServer.RequestedJoinPointIntervalSeconds;
    public int TravelSaveMinSeconds { get; init; } = 300;
    public bool RollbackFromChat { get; init; } = true;
    public int JoinPointTimeoutSeconds { get; init; } = MultiplayerServer.JoinPointTimeoutSeconds;

    /// The server's autosave (item 8a): a join point every this many minutes of the shared clock. 0 turns it off.
    public int AutosaveMinutes { get; init; }
}

public enum PinMode { Off, On }

public sealed record ModsOptions
{
    public PinMode Pin { get; init; } = PinMode.Off;
    public int ArmMinutes { get; init; } = 10;
}

public sealed record EvidenceOptions
{
    public bool Enabled { get; init; } = true;
    public int MaxIncidents { get; init; } = 20;
    public int MaxTotalMiB { get; init; } = 128;
    public int MaxPerHour { get; init; } = 6;
}

/// <summary>The [history], [mods] and [evidence] tables of settings.toml.</summary>
public sealed record HistorySettings
{
    public HistoryOptions History { get; init; } = new();
    public ModsOptions Mods { get; init; } = new();
    public EvidenceOptions Evidence { get; init; } = new();

    public static readonly HistorySettings Default = new();

    /// <summary>Returns Default itself when none of the three tables exists.</summary>
    public static HistorySettings Read(TomlTables t)
    {
        if (!t.HasTable("history") && !t.HasTable("mods") && !t.HasTable("evidence")) return Default;

        var d = Default;
        var h = t.Table("history");
        var history = new HistoryOptions
        {
            Enabled = h.Bool("enabled", d.History.Enabled),
            KeepRecent = h.Int("keepRecent", d.History.KeepRecent, 2, 100),
            KeepHourly = h.Int("keepHourly", d.History.KeepHourly, 0, 168),
            KeepDaily = h.Int("keepDaily", d.History.KeepDaily, 0, 365),
            MaxTotalMiB = h.Int("maxTotalMiB", d.History.MaxTotalMiB, 128, 1048576),
            MinFreeMiB = h.Int("minFreeMiB", d.History.MinFreeMiB, 0, 1048576),
            SaveRequestMinSeconds = h.Int("saveRequestMinSeconds", d.History.SaveRequestMinSeconds, 0, 3600),
            TravelSaveMinSeconds = h.Int("travelSaveMinSeconds", d.History.TravelSaveMinSeconds, 0, 3600),
            RollbackFromChat = h.Bool("rollbackFromChat", d.History.RollbackFromChat),
            JoinPointTimeoutSeconds = h.Int("joinPointTimeoutSeconds", d.History.JoinPointTimeoutSeconds, 60, 3600),
            AutosaveMinutes = h.Int("autosaveMinutes", d.History.AutosaveMinutes, 0, ServerAutosave.MaxMinutes)
        };

        var m = t.Table("mods");
        var mods = new ModsOptions
        {
            Pin = m.Enum("pin", d.Mods.Pin),
            ArmMinutes = m.Int("armMinutes", d.Mods.ArmMinutes, 1, 60)
        };

        var e = t.Table("evidence");
        var evidence = new EvidenceOptions
        {
            Enabled = e.Bool("enabled", d.Evidence.Enabled),
            MaxIncidents = e.Int("maxIncidents", d.Evidence.MaxIncidents, 1, 200),
            MaxTotalMiB = e.Int("maxTotalMiB", d.Evidence.MaxTotalMiB, 1, 4096),
            MaxPerHour = e.Int("maxPerHour", d.Evidence.MaxPerHour, 1, 60)
        };

        return new HistorySettings { History = history, Mods = mods, Evidence = evidence };
    }

    /// <summary>The server's current settings: the one read point.</summary>
    public static HistorySettings Of(MultiplayerServer server) => server.standaloneSettings.History;

    /// <summary>H24, or null when the budget holds the daily tier and the restore points at the largest size.</summary>
    public string? BudgetWarning()
    {
        var needed = (History.KeepDaily + 4) * 64;
        if (History.MaxTotalMiB >= needed) return null;
        return $"History: maxTotalMiB = {History.MaxTotalMiB} is under (keepDaily + 4) x 64 = {needed} MiB. " +
               "At the largest generation size the daily generations and restore points alone could fill it, " +
               "and new generations would not be kept.";
    }

    /// <summary>
    /// The line a start and a reload log when the server autosaves and the clients still make their own autosave, so
    /// two cadences run at once; null otherwise. autosaveInterval is the value the clients receive at their join.
    /// </summary>
    public string? AutosaveWarning(float autosaveInterval)
    {
        if (History.AutosaveMinutes <= 0 || autosaveInterval <= 0) return null;
        var minutes = History.AutosaveMinutes.ToString(CultureInfo.InvariantCulture);
        var interval = autosaveInterval.ToString("0.0##", CultureInfo.InvariantCulture);
        return $"Two autosaves are on: [history] autosaveMinutes = {minutes} makes the server's autosave, and " +
               $"autosaveInterval = {interval} keeps every client's own autosave. Set autosaveInterval = 0 in " +
               "settings.toml and restart the server.";
    }
}
