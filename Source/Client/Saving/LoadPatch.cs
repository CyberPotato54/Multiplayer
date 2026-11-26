using HarmonyLib;
using Multiplayer.Client.Saving;
using Multiplayer.Common;
using Verse;
using Verse.Profile;

namespace Multiplayer.Client
{
    [HarmonyPatch(typeof(SavedGameLoaderNow))]
    [HarmonyPatch(nameof(SavedGameLoaderNow.LoadGameFromSaveFileNow))]
    [HarmonyPatch(new[] { typeof(string) })]
    public static class LoadPatch
    {
        public static TempGameData gameToLoad;

        static bool Prefix()
        {
            if (gameToLoad == null) return true;

            SaveCompression.doSaveCompression = true;

            try
            {
                ScribeUtil.InitFromXmlDoc(gameToLoad.SaveData);
                ScribeMetaHeaderUtility.LoadGameDataHeader(ScribeMetaHeaderUtility.ScribeHeaderMode.Map, false);
                Scribe.EnterNode("game");
                Current.Game = new Game();
                Current.Game.LoadGame(); // calls Scribe.loader.FinalizeLoading()

                // Prevent errors when the client is disconnected during loading
                // todo revisit disconnection during loading
                // todo loading can be async, concurrency issues
                if (Multiplayer.Client != null)
                    SessionData.ReadSessionData(gameToLoad.SessionData);
            }
            finally
            {
                SaveCompression.doSaveCompression = false;
                gameToLoad = null;
            }

            Log.Message("Game loaded");

            if (Multiplayer.Client != null)
            {
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    TickAfterLoad();

                    if (!Current.Game.Maps.Any())
                    {
                        MemoryUtility.UnloadUnusedUnityAssets();
                        Find.World.renderer.RegenerateAllLayersNow();
                    }
                });
            }

            return false;
        }

        // Inits all caches. The tick is part of the simulation (every client and every joiner takes it), so it follows
        // the rule TickPatch.DoTick applies: a tickable that would not tick at the next timer tick (paused by a letter,
        // held by the server or under a pausing session) takes none, and a paused map gets its caches without one.
        public static void TickAfterLoad()
        {
            foreach (ITickable tickable in TickPatch.AllTickables)
            {
                if (LoadTickPolicy.TicksAfterLoad(tickable.ActualRateMultiplier(tickable.DesiredTimeSpeed)))
                    tickable.Tick();
                else if (tickable is AsyncTimeComp mapTime)
                    mapTime.InitAfterLoad();
            }
        }
    }
}
