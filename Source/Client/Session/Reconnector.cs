using System;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

// Window and scene calls of the reconnect sequence (spec 3.8). The rules live in Common.ReconnectSequence. This class
// holds the sequence, the connector and the name of the attempts, and the session of the last attempt.
public static class Reconnector
{
    private static readonly System.Random Jitter = new();

    private static readonly ReconnectSequence Sequence =
        new(() => Time.realtimeSinceStartupAsDouble, () => Jitter.NextDouble());

    private static IConnector connector;
    private static string keptUsername;
    private static MultiplayerSession lastAttemptSession;

    // After an attempt from a loaded game the connect call runs later, once the entry scene is reached, so the new
    // session does not exist yet. It is then the first session with the kept connector that is not the dropped one.
    private static MultiplayerSession droppedSession;
    private static bool awaitingSession;

    public static ReconnectOffer Offer(ref SessionDisconnectInfo info, MultiplayerSession session)
    {
        if (info.reason is not { } reason || session == null) return default;

        if (awaitingSession && !ReferenceEquals(session, droppedSession) && ReferenceEquals(session.connector, connector))
        {
            lastAttemptSession = session;
            awaitingSession = false;
        }

        var settings = Multiplayer.settings;
        var drop = new DropInfo
        {
            Reason = reason,
            Stage = session.client?.State switch
            {
                ConnectionStateEnum.ClientLoading => DropStage.Loading,
                ConnectionStateEnum.ClientPlaying => DropStage.Playing,
                _ => DropStage.Joining
            },
            Standalone = session.isStandaloneServer,
            OwnAttempt = lastAttemptSession != null && ReferenceEquals(session, lastAttemptSession),
            AutoEnabled = settings.autoReconnect,
            BudgetMinutes = settings.autoReconnectMinutes
        };

        var offer = Sequence.OnDrop(drop);
        if (offer.Advice == ReconnectAdvice.None) return offer;

        connector = session.connector;
        droppedSession = session;
        keptUsername = Multiplayer.username;
        info.specialButtonTranslated = "Reconnect";
        info.specialButtonAction = StartAttempt;

        if (offer.Advice == ReconnectAdvice.Auto)
            Log.Message($"Multiplayer: reconnect attempt {offer.Attempt} in {Math.Ceiling(offer.DelaySeconds)} s " +
                        $"after {reason}");
        else if (offer.GaveUp)
            Log.Message($"Multiplayer: automatic reconnect gave up after {Sequence.Attempts} attempts");

        return offer;
    }

    public static void StartAttempt()
    {
        if (connector == null) return;

        Sequence.OnAttemptStarted();
        Multiplayer.username = keptUsername;

        lastAttemptSession = null;
        awaitingSession = true;
        ClientJoiningState.ReconnectFromGame(connector);

        // At the entry scene the call connected at once and the session exists.
        if (Multiplayer.session != null && !ReferenceEquals(Multiplayer.session, droppedSession) &&
            ReferenceEquals(Multiplayer.session.connector, connector))
        {
            lastAttemptSession = Multiplayer.session;
            awaitingSession = false;
        }
    }

    public static void CancelAuto() => Sequence.CancelAuto();

    public static void End()
    {
        Sequence.End();
        lastAttemptSession = null;
        droppedSession = null;
        awaitingSession = false;
    }
}
