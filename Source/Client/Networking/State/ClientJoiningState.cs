using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Networking;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Steam;

namespace Multiplayer.Client
{
    [PacketHandlerClass(inheritHandlers: false)]
    public class ClientJoiningState(ConnectionBase connection, string username) : ClientBaseState(connection)
    {
        // Server_Bootstrap comes right after Server_ProtocolOk, before the challenge, so it is kept aside here and read
        // only through ProvedBootstrap, once the server proved the password.
        private BootstrapServerState? pendingBootstrap;

        private BootstrapServerState? ProvedBootstrap => login.MayGoOn ? pendingBootstrap : null;

        // The login of this connection: the exchange, its step, and whether the server must prove the password before
        // the join goes on.
        private readonly ClientLoginSteps login = new();

        // Every packet passes the login's filter: until the server proved the password, any packet outside the
        // allow-list (ClientLoginSteps.ArrivesBeforeProof) makes the game leave instead of running its handler.
        public override PacketHandlerInfo GetPacketHandler(Packets id)
        {
            return login.Filter(id, base.GetPacketHandler(id), LeaveNotProved);
        }

        // The server's planned mod list, which it sends after the login and before its join decision. Null when the
        // server sent none.
        public ServerPlannedModListPacket? planned;

        // The clean join offers the planned list's downloads once per game, so a friend who chose Not now is not asked
        // again on each reconnect.
        private static bool offered;

        [TypedPacketHandler]
        public new void HandleDisconnected(ServerDisconnectPacket packet) => base.HandleDisconnected(packet);

        [TypedPacketHandler]
        public void HandleBootstrap(ServerBootstrapPacket packet)
        {
            pendingBootstrap = BootstrapServerState.FromPacket(packet);
        }

        public override void StartState()
        {
            connection.Send(ClientProtocolPacket.Current());
            ConnectionStatusListeners.TryNotifyAll_Connected();
        }

        [TypedPacketHandler]
        public void HandleProtocolOk(ServerProtocolOkPacket packet)
        {
            // One Server_ProtocolOk per connection: a second one would open a second login.
            if (!login.OnProtocolOk(packet.hasPassword))
            {
                LeaveNotProved();
                return;
            }

            Multiplayer.session.isStandaloneServer = packet.isStandaloneServer;
            Multiplayer.session.autosaveInterval = packet.autosaveInterval;
            Multiplayer.session.autosaveUnit = packet.autosaveUnit;
            // Kept for compatibility. The client reads the world's flag, which the UnsafeActions command sets.
            Multiplayer.session.allowUnsafeActions = packet.allowUnsafeActions;

            SavedLogins.PendingName = null;
            var start = SavedLogins.Policy.OnProtocolOk(
                Multiplayer.session.connector.GetConnectionString(), username, packet.hasPassword,
                packet.isStandaloneServer, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                packet.loginMode);

            switch (start.Send)
            {
                case LoginSend.Bare:
                    connection.Send(new ClientUsernamePacket(username));
                    break;
                case LoginSend.Saved:
                case LoginSend.Retry:
                    BeginLogin(username, LoginIntent.Login, packet.loginMode, start.Secrets!);
                    break;
                default:
                    if (packet.isStandaloneServer)
                    {
                        var mode = SavedLogins.Policy.WindowMode;
                        var fill = SavedLogins.Policy.ServerPasswordFill;

                        // Delay showing the window for better UX
                        OnMainThread.Schedule(() => Find.WindowStack.Add(
                            new LoginWindow(username, mode, fill, packet.loginMode)
                            {
                                returnToServerBrowser =
                                    Find.WindowStack.WindowOfType<BaseConnectingWindow>().returnToServerBrowser
                            }), 0.3f);
                    }
                    else
                    {
                        // Delay showing the window for better UX
                        OnMainThread.Schedule(() => Find.WindowStack.Add(new GamePasswordWindow(username)
                        {
                            returnToServerBrowser =
                                Find.WindowStack.WindowOfType<BaseConnectingWindow>().returnToServerBrowser
                        }), 0.3f);
                    }

                    break;
            }
        }

        /// <summary>
        /// Sends the exchange's start. One login per connection: a second start is not sent, because the server closes
        /// the connection on it.
        /// </summary>
        public void BeginLogin(ClientLoginExchange exchange)
        {
            if (login.Begin(exchange) is { } start)
                connection.Send(start);
        }

        /// <summary>Builds the exchange and sends its start. Secrets the exchange refuses make the game leave.</summary>
        public void BeginLogin(string name, LoginIntent intent, LoginMode mode, LoginSecrets secrets)
        {
            var exchange = ClientLoginSteps.NewExchange(name, intent, mode, secrets);
            if (exchange == null)
            {
                LeaveNotProved();
                return;
            }

            BeginLogin(exchange);
        }

        // The proof runs PBKDF2 (about 0.7 s per derivation on RimWorld's Mono), so it is computed on a worker and
        // sent from the main thread. A challenge without a start, a second challenge, a bad challenge and any exception
        // make the game leave.
        [TypedPacketHandler]
        public void HandleLoginChallenge(ServerLoginChallengePacket packet)
        {
            var exchange = login.TakeChallenge();
            if (exchange == null)
            {
                LeaveNotProved();
                return;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                var proof = ClientLoginSteps.Answer(exchange, packet);
                OnMainThread.Enqueue(() => OnProofReady(exchange, proof));
            });
        }

        private void OnProofReady(ClientLoginExchange exchange, ClientLoginProofPacket? proof)
        {
            // The answer of a connection that ended or of an exchange this state no longer holds is dropped.
            if (!alive || connection.StateObj != this || Multiplayer.Client != connection) return;
            if (!login.OnAnswered(exchange)) return;

            if (proof == null)
            {
                LeaveNotProved();
                return;
            }

            connection.Send(proof.Value);
        }

        [TypedPacketHandler]
        public void HandleLoginResult(ServerLoginResultPacket packet)
        {
            if (!login.OnResult(packet))
                LeaveNotProved();
        }

        // Leaves with the "did not prove" line and saves nothing. No secret goes to the log.
        private void LeaveNotProved()
        {
            if (login.Abandoned) return;
            // Drops the exchange and its secrets and closes the login for good; every later join packet leaves too.
            login.Abandon();
            pendingBootstrap = null;
            SavedLogins.PendingName = null;
            SavedLogins.Policy.OnNotProved();
            ConnectionStatusListeners.TryNotifyAll_Disconnected(new SessionDisconnectInfo
            {
                titleTranslated = ClientLoginPolicy.ServerNotProvedLine
            });
            Multiplayer.StopMultiplayer();
        }

        [TypedPacketHandler]
        public void HandleInitDataRequest(ServerInitDataRequestPacket packet)
        {
            if (!login.MayGoOn)
            {
                LeaveNotProved();
                return;
            }

            OnLoginAccepted();
            connection.SendFragmented(CreateInitDataPacket(packet.includeConfigs).Serialize());
        }

        // The server waits for this answer before it decides the join, so every list gets one. The server decides who
        // is asked (PlannedModList.AsksIds): a verified admin, and every login while it is in bootstrap mode with
        // accounts off. A client that is not asked answers with no copies.
        [TypedPacketHandler]
        public void HandlePlannedModList(ServerPlannedModListPacket packet)
        {
            if (!login.MayGoOn)
            {
                LeaveNotProved();
                return;
            }

            planned = packet;
            connection.SendFragmented(new ClientPlannedModIdsPacket { copies = packet.askIds ? PlannedModReport.Copies(packet.mods, InstalledCopies()) : [] }.Serialize());
        }

        // Every installed copy, active or not, from the Mods and Steam folders.
        internal static IEnumerable<InstalledModCopy> InstalledCopies()
        {
            foreach (var mod in ModLister.AllInstalledMods)
            {
                // A mod with no Workshop id, such as a local one, gives PublishedFileId_t.Invalid. The report reads 0
                // as no id.
                var id = mod.GetPublishedFileId();
                yield return new InstalledModCopy(mod.PackageIdNonUnique, mod.Name,
                    id == PublishedFileId_t.Invalid ? 0 : id.m_PublishedFileId, mod.Active);
            }
        }

        // Called after OnLoginRefused. When the refusal set no button, Steam is running and the verified planned list
        // names mods with a Workshop id that are not installed, adds a line and the Get the server's mods button, which
        // only downloads.
        public void OfferGetMods(ref SessionDisconnectInfo info)
        {
            if (info.specialButtonTranslated != null || planned is not { } list) return;

            // A mod downloaded earlier this session is in no list the game has read yet, so a mod that reads as missing is
            // checked once more after the installed mods are read again. Nothing missing costs no rebuild (P2).
            var items = GetModsOffer.MissingRechecked(GetModsOffer.ItemsOf(list.mods), JoinData.IsModInstalledCached,
                () => SteamManager.Initialized && list.verified && JoinData.RefreshInstalledMods());
            if (GetModsOffer.ForRefusal(SteamManager.Initialized, list.verified, GetModsOffer.WithWorkshopId(items)) != GetModsMode.DownloadOnly) return;

            AppendLine(ref info, GetModsTexts.RefusalLine);
            info.specialButtonTranslated = GetModsTexts.Button;
            info.specialButtonAction = () => Find.WindowStack.Add(new GetModsWindow(items, syncAfter: false, remote: null, connector: null));
        }

        // Called after OfferGetMods. A standalone server that proved the password (or asked for none) and refused with
        // one of the two texts of a server that waits for an admin makes the join eligible for Keep trying, when the
        // next connect logs in by itself. PinWaitRetrier reads the flag in MultiplayerSession.Disconnected.
        public void OfferKeepTrying(ref SessionDisconnectInfo info)
        {
            if (!login.MayGoOn) return;
            if (Multiplayer.session is not { isStandaloneServer: true } session) return;
            if (!PinWaitSequence.IsPinWait(info.reason, info.keyedText)) return;

            info.pinWaitEligible = SavedLogins.Policy.LogsInUnattended(session.connector.GetConnectionString(),
                Multiplayer.username, login.NeedsProof);
        }

        // Saves the proved exchange's key and drops the exchange, so the typed password leaves memory at the first
        // accepted login. A second call (Server_InitDataRequest, then Server_UsernameOk) saves nothing.
        private void OnLoginAccepted()
        {
            SavedLogins.Policy.OnAccepted(login.TakeKeyToSave());
            SavedLogins.ApplyPendingName();
        }

        // bytes is the server's disconnect data and may be null. Fills a line and a button of info and does nothing else.
        public void OnLoginRefused(byte[] bytes, ref SessionDisconnectInfo info)
        {
            var renamedTo = SavedLogins.PendingName;
            SavedLogins.PendingName = null;
            if (Multiplayer.session is not { isStandaloneServer: true } session) return;

            var refusal = ClientLoginPolicy.ReadRefusal(bytes);
            if (refusal == null) return;

            var connector = session.connector;
            var policy = SavedLogins.Policy;
            // The key of a proved login goes along: a refusal by a server that waits for an admin saves it with Remember
            // on, so Keep trying logs in with it. The exchange and its secrets are dropped here either way.
            var proved = login.MayGoOn && login.NeedsProof;
            var outcome = policy.OnRefused(refusal.Value.Reason, refusal.Value.Text, login.TakeKeyToSave());

            // A proved login that waits for an admin was accepted, so a name changed in the login window is the
            // player's name now, and Keep trying sends it.
            if (proved && PinWaitSequence.IsPinWait(refusal.Value.Reason, refusal.Value.Text))
                SavedLogins.ApplyName(renamedTo);

            // A T12 that arrives after OnAccepted and before this state ends gets the in-game Set up path.
            if (outcome == RefusalOutcome.ShowAsUsual && refusal.Value.Reason == MpDisconnectReason.GenericKeyed &&
                refusal.Value.Text == AccountTexts.LoginReset)
            {
                OnLoginResetInGame(bytes, ref info);
                return;
            }

            // The policy holds its request or retry under the new name, so a button that reconnects must send that
            // name: the reconnect reads Multiplayer.username.
            if (outcome != RefusalOutcome.ShowAsUsual) SavedLogins.ApplyName(renamedTo);
            var badPassword = refusal.Value.Reason == MpDisconnectReason.BadGamePassword;

            // With one shared password the fork's line replaces the game's "Wrong game password".
            if (badPassword && outcome != RefusalOutcome.ShowAsUsual && policy.ServerMode == LoginMode.SharedPassword)
                info.descTranslated = null;

            void Reconnect() => ClientUtil.TryConnectWithWindow(connector, false);

            void EnterPasswordButton(ref SessionDisconnectInfo target)
            {
                target.specialButtonTranslated = ClientLoginPolicy.EnterPasswordButton;
                target.specialButtonAction = () =>
                {
                    policy.RequestWindow(LoginWindowMode.LogIn);
                    Reconnect();
                };
            }

            switch (outcome)
            {
                case RefusalOutcome.OfferSetUp:
                    info.specialButtonTranslated = ClientLoginPolicy.SetUpButton;
                    info.specialButtonAction = Reconnect;
                    break;
                case RefusalOutcome.SavedForgotten:
                    AppendLine(ref info, ClientLoginPolicy.RejectedSavedLine);
                    EnterPasswordButton(ref info);
                    break;
                case RefusalOutcome.OfferEnterPassword:
                    if (badPassword) AppendLine(ref info, ClientLoginPolicy.WrongPasswordLine(policy.ServerMode));
                    EnterPasswordButton(ref info);
                    break;
                case RefusalOutcome.OfferLogIn:
                    // The policy already holds the retry, so the button only reconnects.
                    info.specialButtonTranslated = ClientLoginPolicy.LogInButton;
                    info.specialButtonAction = Reconnect;
                    break;
            }
        }

        // T12 reaches a player who is already in the game, or one at the end of the join whose login was accepted just
        // before, so no login attempt is in progress. The disconnect handler in NetworkingLiteNet calls this for
        // both. Fills the button of info and does nothing else. The disconnect goes on.
        public static void OnLoginResetInGame(byte[] bytes, ref SessionDisconnectInfo info)
        {
            if (Multiplayer.session is not { isStandaloneServer: true } session) return;

            var refusal = ClientLoginPolicy.ReadRefusal(bytes);
            if (refusal is not { Reason: MpDisconnectReason.GenericKeyed } || refusal.Value.Text != AccountTexts.LoginReset)
                return;

            var connector = session.connector;
            SavedLogins.Policy.OnResetWhileJoined(connector.GetConnectionString(), Multiplayer.username);

            info.specialButtonTranslated = ClientLoginPolicy.SetUpButton;
            info.specialButtonAction = () => ReconnectFromGame(connector);
        }

        // Called by the Set up button of OnLoginResetInGame, so from the game and from the end of the join alike.
        // The disconnected game is still loaded, and a connection made over it would tick it without a session game.
        // This follows the bootstrap window's order: return to the entry scene, wait until it is reached with no game
        // loaded, then connect. At the entry scene (a T12 during loading) it connects at once.
        internal static void ReconnectFromGame(IConnector connector)
        {
            ViewRecallClient.NoteReconnect();
            if (Current.ProgramState == ProgramState.Entry && Current.Game == null)
            {
                ClientUtil.TryConnectWithWindow(connector, false);
                return;
            }

            Rejoiner.ReturnToEntry(() => ConnectWhenAtEntry(connector));
        }

        private static void ConnectWhenAtEntry(IConnector connector)
        {
            if (Current.ProgramState != ProgramState.Entry || Current.Game != null)
            {
                LongEventHandler.ExecuteWhenFinished(() => ConnectWhenAtEntry(connector));
                return;
            }

            ClientUtil.TryConnectWithWindow(connector, false);
        }

        private static void AppendLine(ref SessionDisconnectInfo info, string line) =>
            info.descTranslated = string.IsNullOrEmpty(info.descTranslated) ? line : info.descTranslated + "\n" + line;

        public static ClientInitDataPacket CreateInitDataPacket(bool includeConfigs) => new()
        {
            rwVersion = VersionControl.CurrentVersionString,
            debugOnlySyncCmds = Sync.handlers.Where(h => h.debugOnly).Select(h => h.syncId).ToHashSet().ToArray(),
            hostOnlySyncCmds = Sync.handlers.Where(h => h.hostOnly).Select(h => h.syncId).ToHashSet().ToArray(),
            modCtorRoundMode = MultiplayerData.modCtorRoundMode,
            staticCtorRoundMode = MultiplayerData.staticCtorRoundMode,
            defInfos = MultiplayerData.localDefInfos
                .Select(kv => new KeyedDefInfo { name = kv.Key, count = kv.Value.count, hash = kv.Value.hash })
                .ToArray(),
            includeConfigs = includeConfigs,
            Mods = JoinData.WriteServerData(includeConfigs)
        };

        [PacketHandler(Packets.Server_UsernameOk)]
        public void HandleUsernameOk(ByteReader data)
        {
            if (!login.MayGoOn)
            {
                LeaveNotProved();
                return;
            }

            OnLoginAccepted();
            connection.SendFragmented(new ClientJoinDataPacket
            {
                modCtorRoundMode = MultiplayerData.modCtorRoundMode,
                staticCtorRoundMode = MultiplayerData.staticCtorRoundMode,
                defInfos = MultiplayerData.localDefInfos
                    .Select(kv => new KeyedDefInfo { name = kv.Key, count = kv.Value.count, hash = kv.Value.hash })
                    .ToArray()
            }.Serialize());
        }

        [TypedPacketHandler]
        public void HandleJoinData(ServerJoinDataPacket packet)
        {
            if (!login.MayGoOn)
            {
                LeaveNotProved();
                return;
            }

            Multiplayer.session.gameName = packet.gameName;
            Multiplayer.session.playerId = packet.playerId;

            var defDiff = false;
            var defStatusMap = new Dictionary<DefInfo, DefCheckStatus>();
            var i = 0;
            foreach (var local in MultiplayerData.localDefInfos)
            {
                var status = packet.defStatus[i++];
                defStatusMap.Add(local.Value, status);

                if (status != DefCheckStatus.Ok)
                    defDiff = true;
            }

            var remoteInfo = RemoteData.FromNet(packet);
            // Captured before Complete runs: StopMultiplayerAndClearAllWindows nulls the session
            var connector = Multiplayer.session.connector;
            var verdict = BuildCheck.Compare(Multiplayer.session.isStandaloneServer, remoteInfo.remoteMpVersion,
                MpVersion.Version, Multiplayer.settings.sameBuildOnly);
            // The server controls its build text, so the windows and the pending join file get it cleaned. The
            // compare above keeps the raw text.
            var serverBuild = BuildCheck.Clean(remoteInfo.remoteMpVersion);
            // The order and the set of builds Steam lacks (found at this session's start) decide both the Blocked
            // text and Update now, through one rule in WorkshopUpdate.
            var order = WorkshopUpdate.OrderOf(serverBuild, MpVersion.Version);
            var steamLacks = UpdateNow.SteamLacks.Contains(serverBuild);
            // Built here, while the session still holds the connector. Null when the window offers no update.
            var updateNow = WorkshopUpdate.OffersUpdate(WorkshopInstall.IsWorkshop, verdict, order, steamLacks)
                ? UpdateNow.ActionFor(connector?.GetConnectionString(), serverBuild)
                : null;
            // A standalone server of this build holds the mod list: the compare ignores the content source and
            // Connect anyway stays off (item 3).
            remoteInfo.serverHoldsList = ModSyncGate.ServerHoldsTheList(Multiplayer.session.isStandaloneServer, verdict);
            // The connecting window shows both builds from now on. VersionTexts cleans the server's text.
            Multiplayer.session.buildsLine = VersionTexts.ServerAndYou(remoteInfo.remoteMpVersion, MpVersion.Version);
            Multiplayer.session.serverBuild = serverBuild;

            // Delay showing the window for better UX
            OnMainThread.Schedule(Complete, 0.3f);

            void Complete()
            {
                // The RimWorld line comes first: games of two lines cannot play together, whatever else differs.
                var tripwire = GameLineTexts.Tripwire(remoteInfo.remoteRwVersion, VersionControl.CurrentVersionString);
                if (tripwire != null)
                {
                    Multiplayer.StopMultiplayerAndClearAllWindows();
                    Find.WindowStack.Add(new Dialog_MessageBox(tripwire, title: GameLineTexts.TripwireTitle));
                    return;
                }

                if (JoinData.CompareToLocal(remoteInfo) && !defDiff && verdict == BuildVerdict.Same)
                {
                    // The verified planned list's missing mods download in the background while the join goes on.
                    // Both buttons continue the join, so a bootstrap server still reaches its configurator window.
                    var plannedItems = GetModsOffer.Missing(GetModsOffer.ItemsOf(planned?.mods ?? Array.Empty<PlannedModData>()), JoinData.IsModInstalledCached);
                    var plannedWithId = GetModsOffer.WithWorkshopId(plannedItems);
                    if (GetModsOffer.ForCleanJoin(SteamManager.Initialized, planned?.verified == true, plannedWithId, offered))
                    {
                        offered = true;
                        // Both offers apply: one box holds them. Otherwise the single download box stays.
                        if (!CleanJoinOffer.ShowMerged(remoteInfo, connector, plannedItems, plannedWithId,
                                ProvedBootstrap is { Enabled: true }, StartDownloading))
                            Find.WindowStack.Add(new Dialog_MessageBox(
                                GetModsTexts.CleanJoinOffer(plannedWithId),
                                GetModsTexts.CleanJoinDownload,
                                () =>
                                {
                                    GetModsWindow.RequestDownloads(plannedItems);
                                    Messages.Message(GetModsTexts.CleanJoinStarted(plannedWithId), MessageTypeDefOf.PositiveEvent, false);
                                    OfferFreezeOrJoin();
                                },
                                GetModsTexts.CleanJoinNotNow,
                                OfferFreezeOrJoin,
                                GetModsTexts.Title));
                    }
                    else
                        OfferFreezeOrJoin();
                    return;
                }

                if (defDiff || verdict == BuildVerdict.Blocked)
                    Multiplayer.StopMultiplayerAndClearAllWindows();

                var defDiffStr = "\n\n" + MultiplayerData.localDefInfos
                    .Select(kv => (name: kv.Key, def: kv.Value, status: defStatusMap[kv.Value]))
                    .Where(kv => kv.status != DefCheckStatus.Ok)
                    .Take(10)
                    .Join(kv => $"{kv.name}: {kv.status}", "\n");

                Find.WindowStack.Add(new JoinDataWindow(remoteInfo, connector)
                {
                    connectAnywayDisabled = verdict == BuildVerdict.Blocked
                        ? WorkshopUpdate.DifferenceText(WorkshopInstall.IsWorkshop, order, steamLacks,
                            remoteInfo.remoteMpVersion, MpVersion.Version)
                        : defDiff ? "MpMismatchDefsDiff".Translate() + defDiffStr
                        : remoteInfo.serverHoldsList ? ModSyncGate.ConnectAnywayOffText : null,
                    connectAnywayCallback = StartDownloading,
                    updateNow = updateNow,
                    planned = planned
                });

                void OfferFreezeOrJoin()
                {
                    if (ModSyncOffer.ShouldOffer(remoteInfo, ProvedBootstrap is { Enabled: true }))
                        ModSyncOffer.Show(remoteInfo, connector, StartDownloading);
                    else
                        StartDownloading();
                }

                void StartDownloading()
                {
                    // Checked again: the windows call this later, and it sends Client_WorldRequest or changes the state.
                    if (!login.MayGoOn)
                    {
                        LeaveNotProved();
                        return;
                    }

                    if (ProvedBootstrap is { Enabled: true } state)
                    {
                        var connectingWindows = Find.WindowStack.Windows
                            .OfType<BaseConnectingWindow>()
                            .ToList();

                        foreach (var connectingWindow in connectingWindows)
                        {
                            connectingWindow.suppressPostCloseActions = true;
                            Find.WindowStack.TryRemove(connectingWindow);
                        }

                        connection.ChangeState(ConnectionStateEnum.ClientBootstrap);
                        Find.WindowStack.Add(new BootstrapConfiguratorWindow(connection, state));
                        return;
                    }

                    connection.Send(Packets.Client_WorldRequest);
                    connection.ChangeState(ConnectionStateEnum.ClientLoading);
                }
            }
        }
    }

}
