using Multiplayer.Common;
using Verse;

namespace MultiplayerLoader
{
    // Stops the fork when the upstream mod is active beside it. RimWorld creates the Multiplayer mod class once, from
    // the first mod that holds it, so with the fork first the fork has to stand down.
    //
    // This runs before LoadAssembliesCustom, when MultiplayerCommon.dll is not loaded yet. The compiler copies a const
    // value into this assembly, so the const members used here need no MultiplayerCommon.dll at run time. Any other
    // member of Common (a method or a static field) needs MultiplayerCommon.dll at run time. That dll lives in
    // AssembliesCustom/ and is not loaded yet, so the call would fail.
    internal static class ForkGuard
    {
        public static bool UpstreamActive() =>
            ModsConfig.IsActive(ForkIds.UpstreamPackageIdLower) ||
            ModsConfig.IsActive(ForkIds.UpstreamPackageIdLower + ModMetaData.SteamModPostfix);

        public static void ShowBothActive()
        {
            Log.Error("Multiplayer: " + WorkshopTexts.BothActive);
            LongEventHandler.ExecuteWhenFinished(() => Find.WindowStack.Add(new Dialog_MessageBox(WorkshopTexts.BothActive)));
        }
    }
}
