using System;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

// Window and scene calls of Keep trying. The rules live in Common.PinWaitSequence. This class holds the sequence, the
// connector and name of its attempts, and the session of the last attempt. Each attempt is an ordinary connect, so the
// login sends the saved key and never a password.
public static class PinWaitRetrier
{
    private static readonly PinWaitSequence Sequence = new(() => Time.realtimeSinceStartupAsDouble);

    private static IConnector connector;
    private static string keptUsername;
    private static MultiplayerSession lastAttemptSession;

    // After an attempt from a loaded game the connect call runs later, once the entry scene is reached, so the new
    // session does not exist yet. It is then the first session with the kept connector that is not the dropped one.
    private static MultiplayerSession droppedSession;
    private static bool awaitingSession;

    // Every drop passes here, also a connection failure, which has no joining state to mark the info: the running
    // sequence sees it from its reason. Only the drop of the sequence's own attempt counts on; a join the player started
    // by hand, after cancelling an attempt, ends the sequence and is a fresh drop.
    public static PinWaitOffer Offer(in SessionDisconnectInfo info, MultiplayerSession session)
    {
        var connect = session?.connector?.GetConnectionString();
        if (connect == null)
        {
            End();
            return default;
        }

        if (awaitingSession && !ReferenceEquals(session, droppedSession) && ReferenceEquals(session.connector, connector))
        {
            lastAttemptSession = session;
            awaitingSession = false;
        }

        var ownAttempt = lastAttemptSession != null && ReferenceEquals(session, lastAttemptSession);
        // Only a drop during a join keeps the count going; a drop while loading or playing ends the sequence.
        var joining = session.client == null || session.client.State == ConnectionStateEnum.ClientJoining;
        var offer = Sequence.OnDrop(info.pinWaitEligible, joining && PinWaitSequence.KeepsCounting(info.reason),
            ownAttempt, connect);
        if (offer.Step == PinWaitStep.None) return offer;

        connector = session.connector;
        droppedSession = session;
        keptUsername = Multiplayer.username;

        if (offer.Step == PinWaitStep.Counting)
            Log.Message($"Multiplayer: Keep trying attempt {offer.Attempt} in {Math.Ceiling(offer.DelaySeconds)} s " +
                        $"after {info.reason}");
        else if (offer.Step == PinWaitStep.GaveUp)
            Log.Message($"Multiplayer: Keep trying stopped after {Sequence.Attempts} attempts");

        return offer;
    }

    // The player pressed Keep trying. None when no drop kept a connector.
    public static PinWaitOffer Start()
    {
        if (connector == null) return default;
        return Sequence.Start(connector.GetConnectionString());
    }

    // The window's count ran out. False, with nothing started, when no sequence runs; the window then stays open.
    public static bool StartAttempt()
    {
        if (connector == null || !Sequence.OnAttemptStarted()) return false;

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

        return true;
    }

    // Stop, Close or Quit to main menu. The connector and name stay, so Keep trying can start again from the same
    // window.
    public static void End()
    {
        Sequence.End();
        lastAttemptSession = null;
        awaitingSession = false;
    }

    // The join went through.
    public static void OnJoined() => End();
}
