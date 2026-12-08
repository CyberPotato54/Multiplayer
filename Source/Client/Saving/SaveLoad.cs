using Ionic.Zlib;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using RimWorld.Planet;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Xml;
using Multiplayer.Client.Saving;
using Multiplayer.Client.Util;
using UnityEngine;
using Verse;
using Verse.Profile;

namespace Multiplayer.Client
{
    public record TempGameData(XmlDocument SaveData, byte[] SessionData);

    public static class SaveLoad
    {
        /// <param name="carryViewerCounts">
        /// True for a reload inside a running game (the join point, the harness): the counts of who looks at which map are in
        /// no save, so the game carries them across. False when the game is about to be hosted (HostUtil): its counts are
        /// whatever a replay or an earlier session built, while the new server starts every record at none and a joiner
        /// starts at 0, so the host starts at 0 too and reports its view once the server runs.
        /// </param>
        public static TempGameData SaveAndReload(bool carryViewerCounts = true)
        {
            return SaveAndReload(ReloadOptimizationMode.None, carryViewerCounts);
        }

        public static TempGameData SaveAndReload(ReloadOptimizationMode optimizationMode, bool carryViewerCounts = true)
        {
            var data = SaveAndReloadCore(optimizationMode, new PhaseTimes(), carryViewerCounts);
            ReloadOptimization.Complete(optimizationMode);
            return data;
        }

        private static TempGameData SaveAndReloadCore(ReloadOptimizationMode optimizationMode, PhaseTimes times,
            bool carryViewerCounts)
        {
            times ??= new PhaseTimes();
            var phaseStart = TimingClock.Timestamp();

            Multiplayer.reloading = true;

            var tweenedPos = new Dictionary<int, Vector3>();
            var localFactionId = Multiplayer.RealPlayerFaction.loadID;
            var mapCmds = new Dictionary<int, Queue<ScheduledCommand>>();
            var planetRenderMode = Find.World.renderer.wantedMode;
            var chatWindow = ChatWindow.Opened;

            var viewerCounts = ViewerCountCarry.Capture(carryViewerCounts);

            var selectedData = new ByteWriter();
            SyncSerialization.WriteSync(selectedData, Find.Selector.selected.OfType<ISelectable>().ToList());

            foreach (Map map in Find.Maps)
            {
                foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
                    tweenedPos[p.thingIDNumber] = p.drawer.tweener.tweenedPos;

                mapCmds[map.uniqueID] = map.AsyncTime().cmds;
            }

            mapCmds[ScheduledCommand.Global] = Multiplayer.AsyncWorldTime.cmds;

            TempGameData gameData;
            using (DeepProfilerWrapper.Section("Multiplayer SaveAndReload: Save"))
            {
                // When reloading in multifaction always save as a fixed faction to ensure determinism
                // The faction is chosen to be the first player faction in the FactionManager as this is what
                // Faction.OfPlayer gets set to initially during loading (in FactionManager.ExposeData -> RecacheFactions)
                if (Multiplayer.GameComp.multifaction)
                    Multiplayer.game.ChangeRealPlayerFaction(Find.FactionManager.AllFactions.First(f => f.IsPlayer), false);
                gameData = SaveGameData();
            }

            phaseStart = times.Lap("save", phaseStart);

            MusicManagerPlay musicManager = null;
            if (Find.MusicManagerPlay.gameObjectCreated)
            {
                var musicTransform = Find.MusicManagerPlay.audioSource.transform;
                if (musicTransform.parent == Find.Root.soundRoot.sourcePool.sourcePoolCamera.cameraSourcesContainer.transform)
                    musicTransform.parent = musicTransform.parent.parent;

                musicManager = Find.MusicManagerPlay;
            }

            LoadInMainThread(gameData);

            if (musicManager != null)
                Current.Root_Play.musicManagerPlay = musicManager;

            phaseStart = times.Lap("load", phaseStart);

            var reloadPlan = ReloadOptimization.PlanFor(optimizationMode);
            Multiplayer.game.ChangeRealPlayerFaction(
                Find.FactionManager.GetById(localFactionId),
                reloadPlan.RegenerateMapDrawersWhenRestoringFaction
            );

            foreach (Map m in Find.Maps)
            {
                foreach (Pawn p in m.mapPawns.AllPawnsSpawned)
                {
                    if (tweenedPos.TryGetValue(p.thingIDNumber, out Vector3 v))
                    {
                        p.drawer.tweener.tweenedPos = v;
                        p.drawer.tweener.lastDrawFrame = Time.frameCount;
                    }
                }

                m.AsyncTime().cmds = mapCmds[m.uniqueID];
            }

            if (chatWindow != null)
                Find.WindowStack.Add_KeepRect(chatWindow);

            var selectedReader = new ByteReader(selectedData.ToArray()) { context = new MpContext() { map = Find.CurrentMap } };
            Find.Selector.selected = SyncSerialization.ReadSync<List<ISelectable>>(selectedReader).AllNotNull().Cast<object>().ToList();

            Find.World.renderer.wantedMode = planetRenderMode;
            Multiplayer.AsyncWorldTime.cmds = mapCmds[ScheduledCommand.Global];

            // After the load's own tick (registered by LoadPatch, before this), as a joiner's counts arrive after it.
            viewerCounts.RestoreAfterLoad();

            Multiplayer.reloading = false;

            times.Lap("restore", phaseStart);

            return gameData;
        }

        public static GameDataSnapshot SaveReloadAndCreateSnapshot(bool removeCurrentMapId,
            ReloadOptimizationMode optimizationMode, PhaseTimes times = null)
        {
            times ??= new PhaseTimes();
            var data = SaveAndReloadCore(optimizationMode, times, true);
            var phaseStart = TimingClock.Timestamp();
            var snapshot = CreateGameDataSnapshot(data, removeCurrentMapId);
            phaseStart = times.Lap("snapshot", phaseStart);
            ReloadOptimization.Complete(optimizationMode);
            times.Lap("drawers", phaseStart);
            return snapshot;
        }

        public static void LoadInMainThread(TempGameData gameData)
        {
            DeepProfiler.Start("Multiplayer LoadInMainThread");

            ClearState();
            // As vanilla does before it clears maps and world: ClearAllMapsAndWorld only drops references, and the
            // native buffers of the path finders and grids, the map meshes and the planet layers are freed only by
            // Game.Dispose. This runs on the main thread (a synchronous long event). At a join point every client runs
            // it at the same tick. Outside the old game it only resets the static of SteadyEnvironmentEffects, to the
            // value that a player who joins from the saved game starts with.
            ReloadDisposal.DisposeCurrentGame(nameof(LoadInMainThread));
            MemoryUtility.ClearAllMapsAndWorld();

            LoadPatch.gameToLoad = gameData;

            CancelRootPlayStartLongEvents.cancel = true;
            Find.Root.Start();
            CancelRootPlayStartLongEvents.cancel = false;

            // SaveCompression enabled in the patch
            SavedGameLoaderNow.LoadGameFromSaveFileNow(null);

            DeepProfiler.End();
        }

        private static void ClearState()
        {
            if (Find.MusicManagerPlay != null)
            {
                var pool = Find.SoundRoot.sourcePool;

                foreach (var sustainer in Find.SoundRoot.sustainerManager.AllSustainers.ToList())
                    sustainer.Cleanup();

                // todo destroy other game objects?
                Object.Destroy(pool.sourcePoolCamera.cameraSourcesContainer);
                Object.Destroy(pool.sourcePoolWorld.sourcesWorld[0].gameObject);
            }
        }

        public static TempGameData SaveGameData()
        {
            var gameDoc = SaveGameToDoc();
            var sessionData = SessionData.WriteSessionData();
            return new TempGameData(gameDoc, sessionData);
        }

        public static XmlDocument SaveGameToDoc()
        {
            SaveCompression.doSaveCompression = true;

            try
            {
                ScribeUtil.StartWritingToDoc();

                Scribe.EnterNode("savegame");
                ScribeMetaHeaderUtility.WriteMetaHeader();
                Scribe.EnterNode("game");
                int currentMapIndex = Current.Game.currentMapIndex;
                Scribe_Values.Look(ref currentMapIndex, "currentMapIndex", -1);
                Current.Game.ExposeSmallComponents();
                World world = Current.Game.World;
                Scribe_Deep.Look(ref world, "world");
                List<Map> maps = Find.Maps;
                Scribe_Collections.Look(ref maps, "maps", LookMode.Deep);
                Find.CameraDriver.Expose();
                Scribe.ExitNode();
            }
            finally
            {
                SaveCompression.doSaveCompression = false;
            }

            return ScribeUtil.FinishWritingToDoc();
        }

        public static GameDataSnapshot CreateGameDataSnapshot(TempGameData data, bool removeCurrentMapId)
        {
            XmlNode gameNode = data.SaveData.DocumentElement["game"];
            XmlNode mapsNode = gameNode["maps"];

            var mapCmdsDict = new Dictionary<int, List<ScheduledCommand>>();
            var mapDataDict = new Dictionary<int, byte[]>();

            foreach (XmlNode mapNode in mapsNode)
            {
                int id = int.Parse(mapNode["uniqueID"].InnerText);
                byte[] mapData = ScribeUtil.XmlToByteArray(mapNode);
                mapDataDict[id] = mapData;
                mapCmdsDict[id] = new List<ScheduledCommand>(Find.Maps.First(m => m.uniqueID == id).AsyncTime().cmds);
            }

            if (removeCurrentMapId)
                gameNode["currentMapIndex"].RemoveFromParent();

            mapsNode.RemoveAll();

            byte[] gameData = ScribeUtil.XmlToByteArray(data.SaveData);
            mapCmdsDict[ScheduledCommand.Global] = new List<ScheduledCommand>(Multiplayer.AsyncWorldTime.cmds);

            var factions = TryReadFactionList(out var nextFactionId);

            return new GameDataSnapshot(
                TickPatch.Timer,
                gameData,
                data.SessionData,
                mapDataDict,
                mapCmdsDict,
                factions,
                nextFactionId
            );
        }

        private static readonly FieldInfo NextFactionIdField = AccessTools.Field(typeof(UniqueIDsManager), "nextFactionID");

        /// <summary>
        /// The ids of the world's factions and its faction id counter, read on the main thread at the snapshot, for the
        /// tail of the join point upload. Null (no tail) when the counter field is missing, so a game version that renames
        /// it still uploads the world.
        /// </summary>
        private static List<(int Id, bool IsPlayer)> TryReadFactionList(out int nextFactionId)
        {
            nextFactionId = -1;
            try
            {
                if (NextFactionIdField == null || Find.UniqueIDsManager == null || Find.FactionManager == null)
                    return null;

                nextFactionId = (int)NextFactionIdField.GetValue(Find.UniqueIDsManager);
                return Find.FactionManager.AllFactionsListForReading.Select(f => (f.loadID, f.IsPlayer)).ToList();
            }
            catch (System.Exception e)
            {
                MpLog.Warn($"Could not read the faction list for the join point upload: {e.Message}");
                nextFactionId = -1;
                return null;
            }
        }

        public static void SendGameData(GameDataSnapshot snapshot, bool async, int timingTimer = -1)
        {
            long timingRaw = timingTimer >= 0 ? ClientTiming.RawBytes(snapshot) : 0;

            var mapsData = new Dictionary<int, byte[]>(snapshot.MapData);
            var gameData = snapshot.GameData;
            var sessionData = snapshot.SessionData;
            var factions = snapshot.Factions;
            var nextFactionId = snapshot.NextFactionId;

            void Send()
            {
                var timingStart = TimingClock.Timestamp();
                var writer = new ByteWriter();

                writer.WriteInt32(mapsData.Count);
                foreach (var mapData in mapsData)
                {
                    writer.WriteInt32(mapData.Key);
                    writer.WritePrefixedBytes(GZipStream.CompressBuffer(mapData.Value));
                }

                writer.WritePrefixedBytes(GZipStream.CompressBuffer(gameData));
                writer.WritePrefixedBytes(GZipStream.CompressBuffer(sessionData));

                // The faction list of the world (v0.1.3), after the session data. The server reads it only when bytes
                // are left, and a body without it keeps the older faction id bound.
                if (factions != null)
                    FactionList.Write(writer, nextFactionId, factions);

                byte[] data = writer.ToArray();
                var timingMs = TimingClock.Ms(timingStart, TimingClock.Timestamp());

                OnMainThread.Enqueue(() =>
                {
                    if (timingTimer >= 0)
                        MpLog.Log(ClientTimingText.Upload(timingTimer, timingRaw, data.Length, timingMs));
                    Multiplayer.Client?.SendFragmented(Packets.Client_WorldDataUpload, data);
                    QuitSave.NotifyUploadHandedOff(data.Length);
                });
            };

            if (async)
                ThreadPool.QueueUserWorkItem(c => Send());
            else
                Send();
        }

        /// <summary>
        /// Send per-map standalone snapshots to the server for all maps in the given snapshot.
        /// Called after autosave when connected to a standalone server.
        /// </summary>
        public static void SendStandaloneMapSnapshots(GameDataSnapshot snapshot)
        {
            var tick = snapshot.CachedAtTime;

            foreach (var (mapId, mapBytes) in snapshot.MapData)
            {
                var compressed = GZipStream.CompressBuffer(mapBytes);

                byte[] hash;
                using (var sha = SHA256.Create())
                    hash = sha.ComputeHash(compressed);

                var packet = new ClientStandaloneMapSnapshotPacket
                {
                    mapId = mapId,
                    tick = tick,
                    mapData = compressed,
                    sha256Hash = hash,
                };

                OnMainThread.Enqueue(() => Multiplayer.Client?.SendFragmented(packet.Serialize()));
            }
        }

        /// <summary>
        /// Send the world + session standalone snapshot to the server.
        /// Called after autosave when connected to a standalone server.
        /// </summary>
        public static void SendStandaloneWorldSnapshot(GameDataSnapshot snapshot)
        {
            var tick = snapshot.CachedAtTime;
            var worldCompressed = GZipStream.CompressBuffer(snapshot.GameData);
            var sessionCompressed = GZipStream.CompressBuffer(snapshot.SessionData);

            using var hasher = SHA256.Create();
            hasher.TransformBlock(worldCompressed, 0, worldCompressed.Length, null, 0);
            hasher.TransformFinalBlock(sessionCompressed, 0, sessionCompressed.Length);
            var hash = hasher.Hash ?? System.Array.Empty<byte>();

            var packet = new ClientStandaloneWorldSnapshotPacket
            {
                tick = tick,
                worldData = worldCompressed,
                sessionData = sessionCompressed,
                sha256Hash = hash,
            };

            OnMainThread.Enqueue(() => Multiplayer.Client?.SendFragmented(packet.Serialize()));
        }
    }

}
