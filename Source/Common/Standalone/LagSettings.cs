namespace Multiplayer.Common;

public enum MapSpeedRule { Everyone, Owners }

/// <summary>The limits the clock applies. The caps are factors, the settings are percents.</summary>
public readonly record struct LagLimits(int PauseBehindTicks, float MaxSlowdown, float MaxFrameTimeFactor)
{
    public static readonly LagLimits Default = new(90, 2f, 4f);
}

/// <summary>The [lag] and [offline] tables of settings.toml.</summary>
public sealed class LagSettings
{
    public static readonly LagSettings Default = new();

    public int PauseBehindTicks { get; init; } = 90;
    public int MaxSlowdownPercent { get; init; } = 200;
    public int MaxFrameTimePercent { get; init; } = 400;
    public int WaitSeconds { get; init; }
    public int CatchUpTicks { get; init; } = 30;
    public bool HoldMaps { get; init; }

    /// <summary>True when holdMaps is in the file, or a preset supplied it. Only the start hint reads it.</summary>
    public bool HoldMapsWritten { get; init; }
    public int ReassertSeconds { get; init; } = 300;
    public int MaxMapsPerFaction { get; init; } = 8;
    public MapSpeedRule MapSpeed { get; init; } = MapSpeedRule.Everyone;

    /// <summary>The longest a colony sitter may run an absent colony, in hours; 0 turns sitters off.</summary>
    public int SitterMaxHours { get; init; } = 48;

    public LagLimits Limits => new(PauseBehindTicks, MaxSlowdownPercent / 100f, MaxFrameTimePercent / 100f);

    public static LagSettings Of(MultiplayerServer server) => server.standaloneSettings.Lag;

    public static LagSettings Read(TomlTables t)
    {
        if (!t.HasTable("lag") && !t.HasTable("offline")) return Default;

        var lag = t.Table("lag");
        var offline = t.Table("offline");

        var pauseBehind = lag.Int("pauseBehindTicks", 90, 30, 3600);
        var maxSlowdown = lag.Int("maxSlowdownPercent", 200, 0, 200);
        var maxFrame = lag.Int("maxFrameTimePercent", 400, 100, 400);
        var wait = lag.Int("waitSeconds", 0, 0, 3600);
        var catchUp = lag.Int("catchUpTicks", 30, 5, 600);

        var holdWritten = offline.Has("holdMaps");
        var hold = offline.Bool("holdMaps", false);
        var reassert = offline.Int("reassertSeconds", 300, 0, 3600);
        var maxMaps = offline.Int("maxMapsPerFaction", 8, 1, 32);
        var speed = offline.Enum("mapSpeed", MapSpeedRule.Everyone);
        var sitterHours = offline.Int("sitterMaxHours", 48, 0, 336);

        // A value out of range falls back to its default and records a problem, so the cross check runs only
        // while no problem exists.
        if (t.Problem == null && catchUp >= pauseBehind)
            lag.Problem("catchUpTicks", SettingsProblemKind.OutOfRange);

        return new LagSettings
        {
            PauseBehindTicks = pauseBehind,
            MaxSlowdownPercent = maxSlowdown,
            MaxFrameTimePercent = maxFrame,
            WaitSeconds = wait,
            CatchUpTicks = catchUp,
            HoldMaps = hold,
            HoldMapsWritten = holdWritten,
            ReassertSeconds = reassert,
            MaxMapsPerFaction = maxMaps,
            MapSpeed = speed,
            SitterMaxHours = sitterHours
        };
    }
}
