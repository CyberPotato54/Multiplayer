using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using UnityEngine;

namespace Multiplayer.Client.Util;

/// The Copy invite button: ask the server for the line, and copy the reply that comes within a few seconds.
public static class InviteCapture
{
    public const float WaitSeconds = 10f;
    private static float waitUntil;

    public static void Request()
    {
        waitUntil = Time.realtimeSinceStartup + WaitSeconds;
        Multiplayer.Client.Send(ClientChatPacket.Create("/invite"));
    }

    /// Called for each server chat text. Copies only a reply the player asked for.
    public static void NoteServerChat(string msg)
    {
        if (waitUntil == 0f || Time.realtimeSinceStartup > waitUntil) return;
        if (msg == null || !msg.StartsWith(InviteTexts.ChatPrefix, System.StringComparison.Ordinal)) return;
        if (!InviteLine.TryDecode(msg.Substring(InviteTexts.ChatPrefix.Length), out var decoded, out _)) return;

        GUIUtility.systemCopyBuffer = InviteLine.Encode(decoded);
        waitUntil = 0f;
        Multiplayer.session?.AddMsg(InviteTexts.Copied, notify: false);
    }
}
