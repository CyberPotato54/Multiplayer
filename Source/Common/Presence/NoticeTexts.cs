namespace Multiplayer.Common.Presence;

/// <summary>The words of the restart banner and the chat tabs.</summary>
public static class NoticeTexts
{
    public const string BannerTail = "Save and stay, or leave safely.";

    // The server's own shutdown lines (ShutdownCountdown). The banner reads them; ServerNoticeContractTest runs the real
    // countdown and feeds what it announces to the parser, so a reworded server text fails there.
    public const string ServerDownIn = "The server goes down in ";
    public const string ServerReason = " Reason: ";
    public const string ServerCancelled = "The shutdown was cancelled";
    public const string ServerNow = "The server is going down now.";
    public const string ServerDue = "The server is about to be stopped from outside.";
    public const string ServerExpired = "The announced stop did not happen.";

    public const string GoingDown = ServerNow;

    public const string Due = "The server will be stopped any moment. Save and leave safely.";

    public const string TabChat = "Chat";

    public const string TabServer = "Server";

    /// <summary>"Server restarts in 4 minutes. Save and stay, or leave safely."</summary>
    public static string Restart(string time) => $"Server restarts in {time}. {BannerTail}";

    public static string Minutes(int n) => $"{n} {(n == 1 ? "minute" : "minutes")}";

    public static string Seconds(int n) => $"{n} {(n == 1 ? "second" : "seconds")}";

    public static string ServerTab(int unread) => unread > 0 ? $"{TabServer} ({unread})" : TabServer;
}
