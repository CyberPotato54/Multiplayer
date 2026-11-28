using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;

namespace Multiplayer.Common;

public class ServerJoiningState : AsyncConnectionState
{
    public ServerJoiningState(ConnectionBase connection) : base(connection)
    {
    }

    // The setup's refusal of a listed player who proved their own password. The planned list goes out before it.
    private string? setupRefusal;

    protected override async Task RunState()
    {
        HandleProtocol(await TypedPacket<ClientProtocolPacket>());
        if (Server.settings.hasPassword || Server.accounts != null)
            await HandleLogin(await TypedPacket<ClientLoginStartPacket>());
        else
            HandleUsername(await TypedPacket<ClientUsernamePacket>());
        await EndIfDead();

        // The login has no game name, so it takes no slot and the login deadline still applies to it
        // (PlayerManager.Overdue). It reaches no other join step.
        if (setupRefusal != null)
        {
            if (await ExchangePlannedList())
                Player.Disconnect(setupRefusal);
            return;
        }

        if (!Server.playerManager.AdmitLogin(Player))
            return;

        // Before any refusal: LiteNetLib drops what is queued before a close, so the list goes out and its answer is
        // in before the mod pin decides.
        if (!await ExchangePlannedList())
            return;

        var decision = Server.modPin?.Decide(Player) ?? JoinDecision.Proceed;
        if (decision == JoinDecision.Refuse)
        {
            Player.Disconnect(Server.modPin!.RefusalText);
            return;
        }

        // On a standalone server every joiner waiting for the init data resumes on the server thread, which sets it.
        while (await Server.InitDataTask().ResumeInline(Server.IsStandaloneServer) is null && await EndIfDead())
            if (Server.InitDataState == InitDataState.Waiting)
                await RequestInitData();

        if (decision == JoinDecision.Replace && !await ReplaceInitData())
            return;

        connection.Send(Packets.Server_UsernameOk);

        if (!HandleClientJoinData(await TypedPacket<ClientJoinDataPacket>()))
            return;

        if (Server.settings.pauseOnJoin)
            Server.commands.PauseAll();

        if (!Server.IsStandaloneServer && Server.settings.autoJoinPoint.HasFlag(AutoJoinPointFlags.Join))
            Server.worldData.TryStartJoinPointCreation(sourcePlayer: Player);

        Server.playerManager.OnJoin(Player);
        Server.playerManager.SendInitDataCommand(Player);

        await Packet(Packets.Client_WorldRequest);
        // The client passed its build check against this server's build, so a list kept after a build change is
        // pinned now.
        Server.modPin?.OnWorldRequest(Player);

        connection.ChangeState(ConnectionStateEnum.ServerLoading);
    }

    private void HandleProtocol(ClientProtocolPacket packet)
    {
        if (packet.protocolVersion != MpVersion.Protocol)
            RefuseProtocol(Player, packet.protocolVersion, Server.standaloneSettings.Ops.BuildHint);
        else
        {
            Player.protocolAccepted = true;
            Player.SendPacket(new ServerProtocolOkPacket(Server.settings.hasPassword || Server.accounts != null, Server.IsStandaloneServer)
            {
                autosaveInterval = Server.settings.autosaveInterval,
                autosaveUnit = Server.settings.autosaveUnit,
                loginMode = LoginModeOf(),
                allowUnsafeActions = Server.settings.allowUnsafeActions
            });

            if (Server.BootstrapMode)
                connection.Send(ServerBootstrapState.StatePacket(Server));
        }
    }

    /// <summary>
    /// What this server asks of a joiner, for the login window. A hosted game says Unspecified, which keeps its
    /// Server_ProtocolOk bytes as they were.
    /// </summary>
    private LoginMode LoginModeOf()
    {
        if (!Server.IsStandaloneServer) return LoginMode.Unspecified;
        if (Server.accounts != null) return LoginMode.Accounts;
        return Server.settings.hasPassword ? LoginMode.SharedPassword : LoginMode.None;
    }

    /// <summary>
    /// MpVersion.Version, or "MpVersion.Version; buildHint" on a standalone server with a non-empty hint.
    /// </summary>
    internal static string ProtocolRefusalVersion(bool standalone, string buildHint) =>
        standalone && buildHint.Length > 0 ? $"{MpVersion.Version}; {buildHint}" : MpVersion.Version;

    /// <summary>Logs the refusal on a standalone server, then closes with the Protocol reason.</summary>
    internal static void RefuseProtocol(ServerPlayer player, int clientProtocol, string buildHint)
    {
        var standalone = player.Server.IsStandaloneServer;
        if (standalone)
            ServerLog.Log($"Refused {player.conn}: client protocol {clientProtocol}, this server uses {MpVersion.Protocol}.");

        player.Disconnect(MpDisconnectReason.Protocol,
            ByteWriter.GetBytes(GameLines.RefusalVersion(clientProtocol, ProtocolRefusalVersion(standalone, buildHint)),
                MpVersion.Protocol));
    }

    /// <summary>
    /// The login of a server with a password or accounts: Client_LoginStart, the challenge, Client_LoginProof and the
    /// decision. The connection has no name until the login is decided, so the login deadline applies throughout
    /// (PlayerManager.Overdue). Every check of the server password reads Server.serverVerifier. A server with a
    /// password, no verifier and accounts off refuses every login; with accounts on it has no server password.
    /// </summary>
    private async Task HandleLogin(ClientLoginStartPacket start)
    {
        if (start.clientNonce is not { Length: Scram.NonceBytes })
        {
            Player.Disconnect(MpDisconnectReason.Generic);
            return;
        }

        var hasPassword = Server.settings.hasPassword;
        var serverVerifier = hasPassword ? Server.serverVerifier : null;
        // With accounts on, hasPassword without a verifier means no server password, as in v0.1.0: the challenge
        // carries no server set, so an own password logs in through the account proof and a set-up is refused. With
        // accounts off it fails closed (P16), with a text of its own that is not a wrong password, so the game keeps
        // its saved logins.
        if (hasPassword && serverVerifier == null && Server.accounts == null)
        {
            Player.Disconnect(ServerPasswordSetting.NoPasswordSetRefusal);
            return;
        }

        if (Server.accounts is { } accounts)
        {
            await HandleAccountLogin(accounts, start, serverVerifier);
            return;
        }

        var standalone = Server.IsStandaloneServer;
        if (start.intent != LoginIntent.Login)
        {
            // A personal password, which this server has none of. The answer depends on the intent and never on a
            // proof, so it tells nothing about the server password, and the limits on guesses leave it alone. A hosted
            // game answers as to a wrong password.
            if (standalone) Player.Disconnect(AccountTexts.NoPersonalPasswords);
            else Player.Disconnect(MpDisconnectReason.BadGamePassword);
            return;
        }

        // The checks that depend on the typed name alone come before the challenge, so a refused name gets no
        // challenge and no result. Whether the name is online is answered only after a correct proof: before it, a
        // wrong password for an online name gets the same answer as for an offline one.
        if (ShapeRefusal(start.username) is { } nameRefusal)
        {
            Player.Disconnect(nameRefusal);
            return;
        }

        var round = LoginRound.Begin(start.username, start.intent, start.clientNonce, null, serverVerifier);
        connection.Send(round.Challenge);
        if (await TypedPacketOrNull<ClientLoginProofPacket>() is not { } proof) return;

        var correct = round.CheckServerProof(proof, out var clientKey);
        // The limits on guesses (final sweep L-12) answer before the password does, so a spent budget tells nothing
        // about it. A device that a correct proof names earns the reserve. A hosted game has no limits.
        if (standalone &&
            Server.playerManager.SharedPassword.Decide(start.username, connection.RemoteAddress, correct,
                correct ? round.OpenDevice(proof, clientKey) : null) is { } refusal)
        {
            Player.Disconnect(refusal);
            return;
        }

        if (!correct)
        {
            Player.Disconnect(MpDisconnectReason.BadGamePassword);
            return;
        }

        // Only a correct proof learns whether the name is online. The result goes out only for a login that is
        // accepted.
        if (Server.GetPlayer(start.username) != null)
        {
            Player.Disconnect(MpDisconnectReason.UsernameAlreadyOnline);
            return;
        }

        connection.Send(new ServerLoginResultPacket(round.Signature(serverVerifier!, proof)));
        SetName(start.username);
    }

    private async Task HandleAccountLogin(AccountRegistry accounts, ClientLoginStartPacket start,
        ScramVerifier? serverVerifier)
    {
        var round = accounts.Logins.Start(start.username, start.intent, start.clientNonce, serverVerifier,
            out var refusal);
        if (round == null)
        {
            Player.Disconnect(refusal!.Reason!.Value);
            return;
        }

        connection.Send(round.Challenge);
        if (await TypedPacketOrNull<ClientLoginProofPacket>() is not { } proof) return;

        var decision = accounts.Logins.Decide(round, proof, Server.BootstrapMode, connection.RemoteAddress);
        if (decision.Reason is { } reason)
        {
            Player.Disconnect(reason);
            return;
        }

        if (decision.Text is { } text)
        {
            // A listed player who proved their own password during the setup (plan M deviation 2). The result goes
            // out first, then the planned list, then this refusal. The identity names them for the planned list's
            // log lines and is never an admin; without connection.username the login is not admitted.
            if (decision.ProvedInSetup is { } proved)
            {
                connection.Send(new ServerLoginResultPacket(decision.ServerSignature!));
                setupRefusal = text;
                Player.Identity = new PlayerIdentity(proved.Name, verified: true, admin: false);
                return;
            }

            Player.Disconnect(text);
            return;
        }

        var account = decision.Account!;
        connection.Send(new ServerLoginResultPacket(decision.ServerSignature!));
        // Open decision P1-7: a second login of one account closes the older connection.
        foreach (var older in Server.playerManager.Players.Where(p => p != Player && p.Identity?.Key == account.Key).ToList())
        {
            older.Disconnect(AccountTexts.LoggedInElsewhere);
            ServerLog.Log($"{account.Name} logged in again. The older connection was closed.");
        }

        Player.Identity = new PlayerIdentity(account.Name, verified: true, admin: account.Admin);
        connection.username = account.Name;
    }

    // A server without a password or accounts takes the name alone. The packet's password member is not read. A reload
    // may have added a password or turned accounts on after Server_ProtocolOk said there were none; the bare name is
    // then refused as a wrong password, so no login passes without a proof.
    private void HandleUsername(ClientUsernamePacket packet)
    {
        if (Server.settings.hasPassword || Server.accounts != null)
        {
            Player.Disconnect(MpDisconnectReason.BadGamePassword);
            return;
        }

        if (NameRefusal(packet.username) is { } refusal)
        {
            Player.Disconnect(refusal);
            return;
        }

        SetName(packet.username);
    }

    // Today's name checks: the name's length and characters, then a name already online. Null when the name passes.
    // A server without a password has no secret, so this path may tell that a name is online.
    private MpDisconnectReason? NameRefusal(string username)
    {
        if (ShapeRefusal(username) is { } shape) return shape;
        if (Server.GetPlayer(username) != null)
            return MpDisconnectReason.UsernameAlreadyOnline;
        return null;
    }

    // The checks that depend on the typed name alone: length and characters. Null when the name passes.
    private MpDisconnectReason? ShapeRefusal(string username)
    {
        if (username.Length < MultiplayerServer.MinUsernameLength || username.Length > MultiplayerServer.MaxUsernameLength)
            return MpDisconnectReason.UsernameLength;
        if (!Player.IsArbiter && !MultiplayerServer.UsernamePattern.IsMatch(username))
            return MpDisconnectReason.UsernameChars;
        return null;
    }

    private void SetName(string username)
    {
        Player.Identity = new PlayerIdentity(username, verified: false, admin: false);
        connection.username = username;
    }
    /// <summary>
    /// A standalone server with a planned mod list sends it to the joiner and waits for the Workshop ids its game
    /// reports, which the planned list records or ignores. True at once when there is nothing to send. False when the
    /// player left while the server waited. After AdmitLogin the wait counts toward PlayerManager.JoiningTimeoutSeconds;
    /// for a setup refusal, which has no game name, toward PlayerManager.UnauthenticatedTimeoutSeconds.
    /// </summary>
    private async Task<bool> ExchangePlannedList()
    {
        if (Server.plannedMods is not { } planned || planned.PacketFor(Player) is not { } packet) return true;
        connection.SendFragmented(packet.Serialize());
        if (await TypedPacketOrNull<ClientPlannedModIdsPacket>() is not { } reply) return false;
        planned.OnReply(Player, packet.askIds, reply.copies);
        return true;
    }

    private const string ModListRefusedKey =
        "The server could not accept your mod list as the server's mod list. It is larger than the server allows or " +
        "cannot be read. Ask the server's operator to check the server log.";

    private async Task RequestInitData()
    {
        ServerInitData? result = null;
        ClientInitDataPacket? packet = null;
        var completionSource = Server.StartInitData();
        try
        {
            Player.SendPacket(new ServerInitDataRequestPacket(Server.settings.syncConfigs));

            ServerLog.Verbose("Sent initial data request");
            if (await TypedPacketOrNull<ClientInitDataPacket>() is { } initData)
            {
                packet = initData;
                // Every later joiner's defs are checked against these by name.
                if (initData.defInfos.Select(info => info.name).Distinct().Count() != initData.defInfos.Length)
                    throw new PacketReadException("Client_InitData names a def type more than once");

                if (Server.IsStandaloneServer && GameLineTexts.JoinerOfAnotherLine(initData.rwVersion) is { } refusal)
                    RefuseAnotherLine(initData.rwVersion, refusal,
                        "The server keeps running and asks the next joiner for its init data.");
                else
                    // Decodes the mod list, so one that cannot be read is refused here and never stored.
                    result = Server.IsStandaloneServer ? ModPin.InitDataOf(initData) : ServerInitData.FromNet(initData);
            }
        }
        catch (Exception e) when (e is ReaderException or System.IO.InvalidDataException or ArgumentException)
        {
            result = null;
            ServerLog.Error($"Refused the init data of {connection}: the mod list was not accepted ({e.Message}). " +
                            $"Limits: the compressed list {ClientInitDataPacket.MaxRawDataLength / (1024 * 1024)} MiB, " +
                            $"inflated {BinderExtensions.DefaultMaxInflatedLength / (1024 * 1024)} MiB. " +
                            "The server keeps running and asks the next joiner for its init data.");
            // This player leaves first; the finally block then completes the init data request, so a waiting joiner resumes
            // only after the refused player is gone.
            Player.Disconnect(ModListRefusedKey);
        }
        finally
        {
            // Invoking StartInitData and abandoning the completion source in case of an exception would mean a server
            // restart is necessary to try and set init data again. The result is built inside the try, so the source
            // is always completed here: with null when the joiner left or sent init data that could not be used, which
            // lets the next joiner be asked.
            completionSource.SetResult(result);
        }

        if (result != null && packet != null)
            Server.modPin?.OnSupplied(Player, packet.Value);
    }

    /// An armed, verified login replaces the pinned reference with its own.
    private async Task<bool> ReplaceInitData()
    {
        Player.SendPacket(new ServerInitDataRequestPacket(Server.settings.syncConfigs));
        if (await TypedPacketOrNull<ClientInitDataPacket>() is not { } packet)
            return false;

        if (GameLineTexts.JoinerOfAnotherLine(packet.rwVersion) is { } refusal)
        {
            RefuseAnotherLine(packet.rwVersion, refusal, "The mod reference stays as it is.");
            return false;
        }

        if (!Server.modPin!.Replace(Player, packet))
        {
            Player.Disconnect("The server could not store the new mod reference. Tell the server owner.");
            return false;
        }

        return true;
    }

    // A standalone server has no game of its own, so its RimWorld version is the one its reference names. A joiner
    // whose game runs another RimWorld line (a RimWorld 1.7 game that loaded this 1.6 build, which speaks the same
    // protocol) never supplies or replaces that reference. Its version would make the tripwire stop every player of
    // this build's line with the remedy of the other line. The player leaves before the caller completes the request.
    private void RefuseAnotherLine(string rwVersion, string refusal, string after)
    {
        ServerLog.Log($"Refused the init data of {connection}: its game runs RimWorld {HistoryText.Clean(rwVersion)}, " +
                      $"and this server is for RimWorld {GameLine.Name}. {after}");
        Player.Disconnect(refusal);
    }

    private bool HandleClientJoinData(ClientJoinDataPacket packet)
    {
        var serverInitData = Server.InitData ??
                             throw new Exception("Server init data is null during handling of client join data");
        if ((packet.modCtorRoundMode, packet.staticCtorRoundMode) != serverInitData.RoundModes)
        {
            Player.Disconnect($"FP round modes don't match: {(packet.modCtorRoundMode, packet.staticCtorRoundMode)} != {serverInitData.RoundModes}");
            return false;
        }

        var defStatus = new DefCheckStatus[packet.defInfos.Length];
        var defsMatch = true;

        for (var i = 0; i < packet.defInfos.Length; i++)
        {
            var status = DefCheckStatus.Ok;

            var defInfo = packet.defInfos[i];
            if (!serverInitData.DefInfos.TryGetValue(defInfo.name, out DefInfo info))
                status = DefCheckStatus.Not_Found;
            else if (info.count != defInfo.count)
                status = DefCheckStatus.Count_Diff;
            else if (info.hash != defInfo.hash)
                status = DefCheckStatus.Hash_Diff;

            if (status != DefCheckStatus.Ok)
                defsMatch = false;

            defStatus[i] = status;
        }

        if (!defsMatch && Server.IsStandaloneServer && Server.modPin is { } pin && pin.ShouldReportMismatch(Player))
            ReportMismatch(packet, serverInitData, defStatus);

        connection.SendFragmented(new ServerJoinDataPacket
        {
            gameName = Server.settings.gameName,
            playerId = Player.id,
            rwVersion = serverInitData.RwVersion,
            mpVersion = MpVersion.Version,
            defStatus = defStatus,
            configsIncluded = serverInitData.IncludeConfigs,
            rawServerInitData = serverInitData.RawData,
            listVerified = Server.modPin?.Pinned == true,
        }.Serialize());

        if (Server.BootstrapMode)
        {
            connection.ChangeState(ConnectionStateEnum.ServerBootstrap);
        }

        return defsMatch;
    }

    private void ReportMismatch(ClientJoinDataPacket packet, ServerInitData reference, DefCheckStatus[] defStatus)
    {
        var listed = packet.defInfos.Select(info => info.name).ToHashSet();
        var missing = reference.DefInfos.Keys.Where(name => !listed.Contains(name)).ToList();
        var differing = defStatus.Count(status => status != DefCheckStatus.Ok);

        string first;
        var firstIndex = Array.FindIndex(defStatus, status => status != DefCheckStatus.Ok);
        if (firstIndex >= 0)
            first = $"{HistoryText.Clean(packet.defInfos[firstIndex].name)} {defStatus[firstIndex]}";
        else
            first = $"{HistoryText.Clean(missing[0])} Missing";

        var count = differing + missing.Count;
        var name = HistoryText.Clean(Player.Username);
        ServerLog.Log($"Mods: {name} differs from the mod reference in {count} of {reference.DefInfos.Count} def types " +
                      $"(first: {first}). Not joined.");
        Server.events.Raise("mods.mismatch", $"Mods: {name} differs from the mod reference.",
            data: new System.Collections.Generic.Dictionary<string, string>
            {
                ["count"] = count.ToString(),
                ["first"] = first
            });
    }
}

public enum DefCheckStatus : byte
{
    Ok,
    Not_Found,
    Count_Diff,
    Hash_Diff,
}
