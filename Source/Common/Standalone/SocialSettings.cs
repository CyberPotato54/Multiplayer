using System;

namespace Multiplayer.Common;

public enum StatusReveal : byte { Counts, State, Off }

/// <summary>The [social] table of settings.toml.</summary>
public sealed class SocialSettings
{
    public const string DefaultDay = "sun";
    public const int DefaultHourUtc = 18;

    private static readonly string[] Days = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };

    public static readonly SocialSettings Default = new();

    /// <summary>What a stranger at the port learns before logging in.</summary>
    public StatusReveal Reveal { get; init; } = StatusReveal.Counts;

    /// <summary>Whether the server keeps one Discord status message up to date.</summary>
    public bool StatusMessage { get; init; }

    public DayOfWeek ChronicleDay { get; init; } = DayOfWeek.Sunday;
    public int ChronicleHourUtc { get; init; } = DefaultHourUtc;

    public static SocialSettings Of(MultiplayerServer server) => server.standaloneSettings.Social;

    public static bool TryParseDay(string text, out DayOfWeek day)
    {
        day = DayOfWeek.Sunday;
        var index = text == null ? -1 : Array.IndexOf(Days, text.ToLowerInvariant());
        if (index < 0) return false;
        day = (DayOfWeek)((index + 1) % 7);
        return true;
    }

    public static SocialSettings Read(TomlTables t)
    {
        if (!t.HasTable("social")) return Default;

        var social = t.Table("social");
        var reveal = social.Enum("statusReveal", StatusReveal.Counts);
        var message = social.Bool("statusMessage", false);
        var dayText = social.String("chronicleDay", DefaultDay);
        var hour = social.Int("chronicleHourUtc", DefaultHourUtc, 0, 23);

        var day = DayOfWeek.Sunday;
        if (!TryParseDay(dayText, out day))
        {
            social.Problem("chronicleDay", SettingsProblemKind.ValueNotAllowed);
            day = DayOfWeek.Sunday;
        }

        return new SocialSettings
        {
            Reveal = reveal,
            StatusMessage = message,
            ChronicleDay = day,
            ChronicleHourUtc = hour
        };
    }
}
