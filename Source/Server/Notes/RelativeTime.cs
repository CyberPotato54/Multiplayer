namespace Multiplayer.Server.Notes;

/// <summary>
/// Relative times for chat lines. The friends' time zones are unknown, and a relative time needs none.
/// </summary>
public static class RelativeTime
{
    public static string Ago(DateTime now, DateTime then)
    {
        var span = now - then;
        if (span < TimeSpan.FromMinutes(1)) return "under a minute ago";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min ago";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours} h ago";
        var days = (int)span.TotalDays;
        return days == 1 ? "1 day ago" : $"{days} days ago";
    }
}
