namespace Multiplayer.Common;

/// <summary>When the join window re-reads what it knows of the installed mods (P1).</summary>
public static class InstalledChange
{
    /// <summary>
    /// True when the installed mods changed since the window last read them (seen differs from current) and no window that
    /// works on them is open over it.
    /// </summary>
    public static bool ReloadDue(int seen, int current, bool coveringWindowOpen) =>
        seen != current && !coveringWindowOpen;
}
