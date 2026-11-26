using System;
using System.IO;
using System.Linq;
using Multiplayer.Common;
using Multiplayer.Client.Util;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

public static class Autosaving
{
    public static void DoAutosave()
    {
        LongEventHandler.QueueLongEvent(() =>
        {
            var heapBefore = GC.GetTotalMemory(false);
            var times = new PhaseTimes();
            var phaseStart = TimingClock.Timestamp();

            var data = SaveLoad.SaveGameData();
            phaseStart = times.Lap("save", phaseStart);
            var snapshot = SaveLoad.CreateGameDataSnapshot(data, false);
            phaseStart = times.Lap("encode", phaseStart);

            if (!SaveGameToFile_Overwrite(GetNextAutosaveFileName(), snapshot))
            {
                times.Lap("file", phaseStart);
                ClientTiming.Log(ClientTimingText.Phases("autosave", TickPatch.Timer, null, times,
                    ClientTiming.RawBytes(snapshot), heapBefore, GC.GetTotalMemory(false)));
                return;
            }

            phaseStart = times.Lap("file", phaseStart);

            SendAutosavingRequest(JoinPointRequestReason.Save);
            phaseStart = times.Lap("request", phaseStart);

            // When connected to a standalone server, also upload fresh snapshots
            if (Multiplayer.session?.ConnectedToStandaloneServer == true)
            {
                SaveLoad.SendStandaloneMapSnapshots(snapshot);
                SaveLoad.SendStandaloneWorldSnapshot(snapshot);
                times.Lap("snapshots", phaseStart);
            }

            ClientTiming.Log(ClientTimingText.Phases("autosave", TickPatch.Timer, null, times,
                ClientTiming.RawBytes(snapshot), heapBefore, GC.GetTotalMemory(false)));
        }, "MpSaving", false, null);
    }

    // Without a client (a session that ended before a queued save ran) there is no server to ask.
    public static void SendAutosavingRequest(JoinPointRequestReason reason)
    {
        if (TickPatch.Simulating || Multiplayer.Client == null)
            return;

        Multiplayer.Client.Send(new ClientAutosavingPacket(reason));
    }

    // A new colony asks the server for its own join point (OD2-SAVE-1, design 4.12). A creator who is catching up
    // when their creation runs cannot send, so they are told once to save by hand.
    public static void SendCreatedRequest()
    {
        if (TickPatch.Simulating)
        {
            Messages.Message(JoinPointRequestLimiter.CreatedNotStored, MessageTypeDefOf.CautionInput, false);
            return;
        }

        Multiplayer.Client.Send(new ClientAutosavingPacket(JoinPointRequestReason.Created));
    }

    // The Escape menu's Save (OD2-SAVE-1, design 4.12). It writes the session's last snapshot, the last join point's
    // world plus the commands since, and never saves the live game: a save of the live game runs vanilla's saving
    // cleanups on this PC only (Flood.ExposeData rebuilds its cell weights), so a later tick would differ from the
    // other PCs. The snapshot is taken at the click. The harness calls this too, to do exactly what OK does.
    public static void SaveFromEscapeMenu(string fileName)
    {
        var snapshot = Multiplayer.session?.dataSnapshot;
        if (snapshot == null)
        {
            Messages.Message("MpGameSaveFailed".Translate(), MessageTypeDefOf.SilentInput, false);
            return;
        }

        LongEventHandler.QueueLongEvent(() =>
        {
            if (!SaveGameToFile_Overwrite(fileName, snapshot)) return;
            SendAutosavingRequest(JoinPointRequestReason.Save);
        }, "MpSaving", false, null);
    }

    private static string GetNextAutosaveFileName()
    {
        var autosavePrefix = "Autosave-";

        if (Multiplayer.settings.appendNameToAutosave)
            autosavePrefix += $"{GenFile.SanitizedFileName(Multiplayer.session.gameName)}-";

        return Enumerable
            .Range(1, Multiplayer.settings.autosaveSlots)
            .Select(i => $"{autosavePrefix}{i}")
            .OrderBy(s => new FileInfo(Path.Combine(Multiplayer.ReplaysDir, $"{s}.zip")).LastWriteTime)
            .First();
    }

    public static bool SaveGameToFile_Overwrite(string fileNameNoExtension, bool currentReplay)
        => SaveGameToFile_Overwrite(fileNameNoExtension,
            currentReplay ? Multiplayer.session.dataSnapshot : null);

    public static bool SaveGameToFile_Overwrite(string fileNameNoExtension, GameDataSnapshot snapshot)
    {
        Log.Message($"Multiplayer: saving to file {fileNameNoExtension}");

        try
        {
            var tmpPath = Path.Combine(Multiplayer.ReplaysDir, $"{fileNameNoExtension}.tmp.zip");
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);

            Replay.ForSaving(new FileInfo(tmpPath)).WriteData(
                snapshot ?? SaveLoad.CreateGameDataSnapshot(SaveLoad.SaveGameData(), false)
            );

            var dstPath = Path.Combine(Multiplayer.ReplaysDir, $"{fileNameNoExtension}.zip");
            if (File.Exists(dstPath))
                File.Replace(tmpPath, dstPath, destinationBackupFileName: null);
            else
                File.Move(tmpPath, dstPath);

            Messages.Message("MpGameSaved".Translate(fileNameNoExtension), MessageTypeDefOf.SilentInput, false);
            // The Escape menu's save writes in a long event; the session may have ended since the click.
            if (Multiplayer.session is { } session) session.lastSaveAt = Time.realtimeSinceStartup;
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"Exception saving multiplayer game as {fileNameNoExtension}: {e}");
            Messages.Message("MpGameSaveFailed".Translate(), MessageTypeDefOf.SilentInput, false);
            return false;
        }
    }
}
