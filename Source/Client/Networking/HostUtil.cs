using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Networking;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Multiplayer.Client.Patches;
using Verse;

namespace Multiplayer.Client
{
    public static class HostUtil
    {
        // Host entry points:
        // - singleplayer save, server browser
        // - singleplayer save, ingame
        // - replay, server browser
        // - replay, ingame
        public static async ClientTask HostServer(ServerSettings settings, bool fromReplay)
        {
            Log.Message("Starting the server");

            CreateSession(settings);

            if (!fromReplay)
                SetupGameFromSingleplayer();

            // Server already pre-inited in HostWindow
            var serverVerifier = PrepareLocalServer(settings, fromReplay);

            var serverConn = CreateLocalClient(settings);
            PrepareGame();
            SetGameState(settings, fromReplay);

            Multiplayer.session.dataSnapshot = await CreateGameData();

            MakeHostOnServer(serverConn);

            // todo handle sending cmds for hosting from loaded replay?
            SaveLoad.SendGameData(Multiplayer.session.dataSnapshot, false);

            // The derivation ran on a worker while the game data was saved, which takes longer, so this rarely waits.
            // Friends can log in only once the server thread runs, and the verifier is in place before it starts.
            Multiplayer.LocalServer.serverVerifier = serverVerifier.GetAwaiter().GetResult();

            StartLocalServer();

            // The new server's records are all "no view" and a joiner starts its counts at 0 (the reload above carried none),
            // so the host is counted on the map it shows only by reporting it now.
            VTRSync.ReportViewAfterJoin();
        }

        private static void CreateSession(ServerSettings settings) =>
            Multiplayer.session = new MultiplayerSession
            {
                myFactionId = Faction.OfPlayer.loadID,
                gameName = settings.gameName,
                dataSnapshot = Multiplayer.session?.dataSnapshot // This is the case when hosting from a replay
            };

        // Gives the verifier of the host's password, derived on a worker (one derivation takes about 0.7 s on
        // RimWorld's Mono), or null for a game without a password.
        private static Task<ScramVerifier> PrepareLocalServer(ServerSettings settings, bool fromReplay)
        {
            var localServer = Multiplayer.LocalServer;
            MultiplayerServer.instance = Multiplayer.LocalServer;

            // A new login secret for this session: the salt of the host's password comes from it.
            var serverVerifier = ServerPasswordSetting.ResolveForHostedGame(localServer, Pbkdf2Hasher.Instance);

            localServer.hostUsername = Multiplayer.username;
            localServer.worldData.hostFactionId = Faction.OfPlayer.loadID;
            localServer.worldData.spectatorFactionId = Multiplayer.WorldComp.spectatorFaction.loadID;

            if (fromReplay)
            {
                localServer.gameTimer = TickPatch.Timer;
                localServer.startingTimer = TickPatch.Timer;
            }

            var initData = ClientJoiningState.CreateInitDataPacket(settings.syncConfigs);
            localServer.StartInitData().SetResult(ServerInitData.FromNet(initData));
            return serverVerifier;
        }

        private static void PrepareGame()
        {
            foreach (var tickable in TickPatch.AllTickables)
                tickable.Cmds.Clear();

            Multiplayer.game.ChangeRealPlayerFaction(Faction.OfPlayer);
            Multiplayer.session.ReapplyPrefs();

            Find.MainTabsRoot.EscapeCurrentTab(false);

            Multiplayer.session.AddMsg(Multiplayer.ReportProblemsText, false);
        }

        private static void SetGameState(ServerSettings settings, bool fromReplay)
        {
            Multiplayer.AsyncWorldTime.DesiredTimeSpeed = TimeSpeed.Paused;
            foreach (var map in Find.Maps)
                map.AsyncTime().DesiredTimeSpeed = TimeSpeed.Paused;

            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;

            Multiplayer.GameComp.asyncTime = settings.asyncTime;
            Multiplayer.GameComp.multifaction = settings.multifaction;
            Multiplayer.GameComp.debugMode = settings.debugMode;
            Multiplayer.GameComp.logDesyncTraces = settings.desyncTraces;
            Multiplayer.GameComp.pauseOnLetter = settings.pauseOnLetter;
            Multiplayer.GameComp.timeControl = settings.timeControl;
            // The mode a new world starts with; from here the world owns it and an admin may switch it. A world hosted from a
            // replay already has its saved mode (an admin may have locked it), which the setting must not overwrite. A value that
            // is no mode (it cannot arrive from a settings file, which refuses it) leaves the working default.
            if (!fromReplay)
                Multiplayer.GameComp.colonyDifficultyMode =
                    (byte)(ColonyDifficultyModes.FromByte((byte)settings.colonyDifficulty) ?? ColonyDifficultyPolicy.DefaultMode);
        }

        private static async Task<GameDataSnapshot> CreateGameData()
        {
            await LongEventTask.ContinueInLongEvent("MpSaving", false);
            return SaveLoad.CreateGameDataSnapshot(SaveLoad.SaveAndReload(carryViewerCounts: false),
                Multiplayer.GameComp.multifaction);
        }

        private static void SetupGameFromSingleplayer()
        {
            var worldComp = new MultiplayerWorldComp(Find.World);

            Multiplayer.game = new MultiplayerGame
            {
                // The marker of the old world repair starts at 0, not at the latest version a new game starts on: a single player
                // save has never been through the repair, so the postfix of Game.LoadGame that SaveAndReload triggers runs every
                // step once, on this host's own bytes. The snapshot the other clients load is made from the bytes saved BEFORE that
                // reload (marker 0), so each of them runs every step on those same bytes when it loads them and gets the same result
                // as the host; none of them loads already repaired bytes.
                // A brand-new world takes the same path and every step is a no-op on it: the copy steps copy defaults (an unset stamp
                // or an empty vanilla table copies nothing) and the clamps clamp stamps that are not ahead.
                gameComp = new MultiplayerGameComp { colonyClockRules = 0 },
                asyncWorldTimeComp = new AsyncWorldTimeComp(Find.World) { worldTicks = Find.TickManager.TicksGame },
                worldComp = worldComp
            };

            Faction.OfPlayer.Name = $"{Multiplayer.username}'s faction";

            var spectator = AddNewFaction("Spectator", FactionDefOf.PlayerColony);
            spectator.hidden = true;
            spectator.SetRelation(new FactionRelation(Faction.OfPlayer, FactionRelationKind.Neutral));
            worldComp.spectatorFaction = spectator;

            var playerFactionData = FactionWorldData.FromCurrent(Faction.OfPlayer.loadID);
            worldComp.factionData[Faction.OfPlayer.loadID] = playerFactionData;

            foreach (var faction in Find.FactionManager.AllFactions.Where(f => f.IsPlayer))
                if (faction != Faction.OfPlayer)
                {
                    var factionData = FactionWorldData.New(spectator.loadID);
                    worldComp.factionData[faction.loadID] = factionData;

                    factionData.researchManager.progress = new(playerFactionData.researchManager.progress);
                    factionData.researchManager.techprints = new(playerFactionData.researchManager.techprints);
                    factionData.researchManager.anomalyKnowledge = new(playerFactionData.researchManager.anomalyKnowledge);
                    factionData.researchManager.currentAnomalyKnowledgeProjects = new(playerFactionData.researchManager.currentAnomalyKnowledgeProjects ?? Enumerable.Empty<ResearchManager.KnowledgeCategoryProject>());
                    factionData.researchManager.tabInfoVisibility = new();
                    if (playerFactionData.researchManager.tabInfoVisibility != null)
                    {
                        foreach (var (def, value) in playerFactionData.researchManager.tabInfoVisibility)
                            factionData.researchManager.tabInfoVisibility[def] = value;
                    }
                }

            foreach (FactionWorldData data in worldComp.factionData.Values)
                data.ReassignIds();

            foreach (Map map in Find.Maps)
            {
                MapSetup.SetupMap(map, true);
            }
        }

        public static Faction AddNewFaction(string name, FactionDef def)
        {
            Faction faction = new Faction { loadID = Find.UniqueIDsManager.GetNextFactionID(), def = def };

            faction.ideos = new FactionIdeosTracker(faction);
            faction.ideos.ChooseOrGenerateIdeo(new IdeoGenerationParms());

            foreach (Faction other in Find.FactionManager.AllFactionsListForReading)
                faction.TryMakeInitialRelationsWith(other);

            faction.Name = name;
            faction.def = def;

            Find.FactionManager.Add(faction);

            return faction;
        }

        private static LocalConnection CreateLocalClient(ServerSettings settings)
        {
            if (settings.arbiter)
                StartArbiter();

            var (client, server) = LocalConnection.Paired(Multiplayer.username);
            client.ChangeState(ConnectionStateEnum.ClientPlaying);
            Multiplayer.session.client = client;
            return server;
        }

        private static void MakeHostOnServer(LocalConnection serverConnection)
        {
            var server = Multiplayer.LocalServer;
            var player = server.playerManager.OnConnected(serverConnection);
            // A save made on a standalone server during a sit carries its table; a hosted game clears it (see MakeHost)
            server.playerManager.MakeHost(player, Multiplayer.game?.gameComp?.sitters is { Count: > 0 });
            // Normally set during ClientJoiningState, but when hosting we skip straight through to the playing state.
            Multiplayer.session.playerId = player.id;
        }

        private static void StartLocalServer()
        {
            Multiplayer.LocalServer.running = true;

            Multiplayer.localServerThread = Multiplayer.LocalServer.StartServer("Local server thread");

            const string text = "Server started.";
            Messages.Message(text, MessageTypeDefOf.SilentInput, false);
            Log.Message(text);
        }

        private static void StartArbiter()
        {
            Multiplayer.session.AddMsg("The Arbiter instance is starting...", false);

            var arbiterNet = LiteNetArbiterManager.Create(Multiplayer.LocalServer);
            if (arbiterNet == null) throw new Exception("Failed to setup Arbiter network.");
            Multiplayer.LocalServer.netManagers.Add(arbiterNet);

            string args = $"-batchmode -nographics -arbiter -logfile arbiter_log.txt -connect=127.0.0.1:{arbiterNet.Port}";

            if (GenCommandLine.TryGetCommandLineArg("savedatafolder", out string saveDataFolder))
                args += $" \"-savedatafolder={saveDataFolder}\"";

            string arbiterInstancePath;
            if (Application.platform == RuntimePlatform.OSXPlayer)
            {
                arbiterInstancePath = Application.dataPath + "/MacOS/" + Process.GetCurrentProcess().MainModule!.ModuleName;
            }
            else
            {
                arbiterInstancePath = Process.GetCurrentProcess().MainModule!.FileName;
            }

            try
            {
                Multiplayer.session.arbiter = Process.Start(
                    arbiterInstancePath,
                    args
                );
            }
            catch (Exception ex)
            {
                Multiplayer.session.AddMsg("Arbiter failed to start.", false);
                Log.Error("Arbiter failed to start.");
                Log.Error(ex.ToString());
                if (ex.InnerException is Win32Exception)
                {
                    Log.Error("Win32 Error Code: " + ((Win32Exception)ex).NativeErrorCode);
                }
            }
        }
    }
}
