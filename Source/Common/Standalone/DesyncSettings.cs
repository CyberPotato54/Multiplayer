namespace Multiplayer.Common;

/// <summary>The [desync] table of settings.toml.</summary>
public sealed class DesyncSettings
{
    public const int DefaultHealsPerHour = 3, MaxHealsPerHour = 20,
        DefaultStormMinutes = 30, MinStormMinutes = 5, MaxStormMinutes = 240,
        DefaultStormHeals = 4, MaxStormHeals = 20,
        DefaultStormPauseMinutes = 60, MinStormPauseMinutes = 5, MaxStormPauseMinutes = 720;

    public static readonly DesyncSettings Default = new();

    /// <summary>
    /// Whether a player whose game differs from the reference is told and reloaded. It acts only while
    /// standaloneDesyncCheck is Log; Report has its own desync window and Off compares nothing.
    /// </summary>
    public bool Heal { get; init; } = true;

    /// <summary>The most reloads one account gets in any hour. After that the player is told and left as it is.</summary>
    public int HealsPerHour { get; init; } = DefaultHealsPerHour;

    /// <summary>Reload requests, all accounts together, inside StormMinutes that stop healing. 0 turns the breaker off.</summary>
    public int StormHeals { get; init; } = DefaultStormHeals;

    /// <summary>How long healing stays stopped after the breaker trips.</summary>
    public int StormPauseMinutes { get; init; } = DefaultStormPauseMinutes;

    /// <summary>The window of the heal-storm count, and how long an auto-heal keep stays where it is.</summary>
    public int StormMinutes { get; init; } = DefaultStormMinutes;

    public static DesyncSettings Of(MultiplayerServer server) => server.standaloneSettings.Desync;

    public static DesyncSettings Read(TomlTables t)
    {
        if (!t.HasTable("desync")) return Default;

        var desync = t.Table("desync");
        return new DesyncSettings
        {
            Heal = desync.Bool("heal", true),
            HealsPerHour = desync.Int("healsPerHour", DefaultHealsPerHour, 1, MaxHealsPerHour),
            StormHeals = desync.Int("stormHeals", DefaultStormHeals, 0, MaxStormHeals),
            StormMinutes = desync.Int("stormMinutes", DefaultStormMinutes, MinStormMinutes, MaxStormMinutes),
            StormPauseMinutes = desync.Int("stormPauseMinutes", DefaultStormPauseMinutes, MinStormPauseMinutes, MaxStormPauseMinutes)
        };
    }
}
