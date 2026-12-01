using System;

namespace Multiplayer.Common;

/// <summary>The package ids and names of this fork and of the upstream mod it replaces.</summary>
public static class ForkIds
{
    public const string PackageId = "LordRevan.Multiplayer";
    public const string PackageIdLower = "lordrevan.multiplayer";
    public const string UpstreamPackageId = "rwmt.Multiplayer";
    public const string UpstreamPackageIdLower = "rwmt.multiplayer";
    public const string OldFolderName = "Multiplayer";
    public const string BuildFileName = "BUILD.txt";

    /// <summary>The fork's Steam Workshop item. About/PublishedFileId.txt holds the same number (AboutFolderTest).</summary>
    public const ulong WorkshopItemId = 3845506957;

    // RimHUD finds Multiplayer by this display name, so About.xml keeps it; the Workshop title is separate.
    public const string ModName = "Multiplayer";
    public const string WorkshopTitle = "Multiplayer (LordRevan)";

    public static bool IsFork(string packageId) =>
        string.Equals(packageId, PackageId, StringComparison.OrdinalIgnoreCase);

    public static bool IsUpstream(string packageId) =>
        string.Equals(packageId, UpstreamPackageId, StringComparison.OrdinalIgnoreCase);

    // The fork stands in for upstream, so a mod that depends on the upstream id finds its dependency met.
    public static bool SatisfiesDependency(string? packageId) =>
        packageId != null && IsUpstream(packageId.Trim());

    // A friends' zip always holds BUILD.txt, upstream's own copies do not.
    public static bool IsOldForkCopy(string packageIdNonUnique, bool inModsFolder, bool hasBuildFile) =>
        inModsFolder && hasBuildFile && IsUpstream(packageIdNonUnique);
}
