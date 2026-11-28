namespace Multiplayer.Common;

/// <summary>When the join window offers Connect anyway, and the texts that go with the mod sync step.</summary>
public static class ModSyncGate
{
    public const string ConnectAnywayOffText =
        "This server holds the mod list, and Connect anyway can start a desync. Press Sync with server to match the " +
        "list, or fix the mods yourself and join again. If Sync cannot fix a mod, ask the server owner.";

    public const string SyncOffText =
        "Only a standalone server of this build holds a mod list that Sync with server can match. Use Fix and " +
        "restart for the order and settings, or ask the host for the mods.";

    /// <summary>
    /// True on a standalone server that runs this fork's build. There the server holds the mod list, so a list, order,
    /// file or config difference is fixed with Sync with server and never played through.
    /// </summary>
    public static bool ServerHoldsTheList(bool standalone, BuildVerdict verdict) =>
        standalone && verdict == BuildVerdict.Same;
}
