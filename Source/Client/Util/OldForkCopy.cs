using System;
using System.IO;
using Multiplayer.Common;
using Verse;

namespace Multiplayer.Client.Util;

/// <summary>Offers to remove an old zip copy of the fork that sits in the Mods folder beside the Workshop copy.</summary>
public static class OldForkCopy
{
    public static void OfferRemoval()
    {
        foreach (var m in ModLister.AllInstalledMods)
        {
            try
            {
                var root = m.RootDir.FullName;
                var hasBuildFile = File.Exists(Path.Combine(root, ForkIds.BuildFileName));
                if (!ForkIds.IsOldForkCopy(m.PackageIdNonUnique, m.Source == ContentSource.ModsFolder, hasBuildFile))
                    continue;

                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    WorkshopTexts.OldCopy(root), () => Remove(root), destructive: true));
            }
            catch (Exception e)
            {
                Log.Warning($"Multiplayer: could not check a mod for an old copy of the fork: {e.Message}");
            }
        }
    }

    private static void Remove(string root)
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (Exception e)
        {
            Log.Warning($"Multiplayer: could not remove the old copy in {root}: {e.Message}");
        }
    }
}
