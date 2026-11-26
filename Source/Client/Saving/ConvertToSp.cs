using Verse;
using Verse.Profile;

namespace Multiplayer.Client.Saving;

public class ConvertToSp
{
    public static void DoConvert()
    {
        // The conversion runs in one synchronous long event, on the main thread, where the old game can be disposed
        // between its save and ClearAllMapsAndWorld (PrepareLoading). It is one of the SceneChangeEvents, so
        // OnMainThread.Update handles no packet and runs nothing while it is current: no rejoin, disconnect or command
        // reaches the session or the game during the conversion.
        SceneChangeEvents.Queue(() =>
        {
            SaveReplay();
            PrepareSingleplayer();
            PrepareLoading();

            // The Play scene loads in an asynchronous long event, as before the conversion was synchronous. A scene that
            // a synchronous event loads starts with ProgramState still Playing and no long event current or queued. In
            // that state the CameraDriver that Prepatcher recreates in the new scene throws in Awake before it places
            // the camera: CameraShaker.ShakeOffset asks TickManager.Paused, which without a long event goes on to
            // Find.TilePicker, and the new game has no world yet. StopMultiplayer in PrepareLoading cleared the queued
            // long events, so this is queued after it.
            LongEventHandler.QueueLongEvent(null, "Play", "MpConvertingToSp", true, null);
        }, "MpConvertingToSp", hidden: false);
    }

    private static void SaveReplay()
    {
        const string suffix = "-preconvert";
        var saveName = $"{GenFile.SanitizedFileName(Multiplayer.session.gameName)}{suffix}";
        Autosaving.SaveGameToFile_Overwrite(saveName, false);
    }

    private static void PrepareSingleplayer()
    {
        Find.GameInfo.permadeathMode = false;

        // Remove spectator faction
        var spectator = Multiplayer.WorldComp.spectatorFaction;
        if (spectator != null)
        {
            spectator.RemoveAllRelations();
            Find.FactionManager.allFactions.Remove(spectator);
        }
    }

    private static void PrepareLoading()
    {
        Multiplayer.StopMultiplayer();

        var doc = SaveLoad.SaveGameToDoc();
        // ClearAllMapsAndWorld only drops references; the native buffers of the old maps and world are freed only by
        // Game.Dispose. The converted game is loaded from doc.
        ReloadDisposal.DisposeCurrentGame(nameof(ConvertToSp));
        MemoryUtility.ClearAllMapsAndWorld();

        Current.Game = new Game
        {
            InitData = new GameInitData
            {
                gameToLoad = "play"
            }
        };

        LoadPatch.gameToLoad = new TempGameData(doc, new byte[0]);
    }
}
