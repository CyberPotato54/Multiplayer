namespace Multiplayer.Common;

/// <summary>The words of the mods diff command that are not part of the pure report.</summary>
public static class ModDiffTexts
{
    public const string NoPlanned =
        "Planned list: none. Copy the exported mod list to /data/modlist-planned.xml, then run mods plan reload.";

    public const string NoReference = "Mod reference: none yet.";
    public const string Working = "Mods diff: working. The lines follow when it is done; they are also in audit/modsdiff.txt.";
    public const string Running = "A mods diff is already running.";
    public const string Failed = "Mods diff: it could not be made. The server log says why.";
    public const string Usage = "Usage: mods diff";
}
