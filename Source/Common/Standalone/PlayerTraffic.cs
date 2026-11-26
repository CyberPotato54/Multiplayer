using System;

namespace Multiplayer.Common;

/// <summary>A count that refills once a second, up to its capacity.</summary>
public sealed class TokenBucket(int capacity, int refillPerSecond)
{
    public int Capacity { get; } = capacity;
    public int RefillPerSecond { get; } = refillPerSecond;
    public int Tokens { get; private set; } = capacity;

    public bool TryTake(int amount = 1)
    {
        if (Tokens < amount) return false;
        Tokens -= amount;
        return true;
    }

    public void OnSecond() => Tokens = Math.Min(Capacity, Tokens + RefillPerSecond);
}

/// <summary>The packets of a player that the server relays to the others.</summary>
public enum Relay { Chat, Selected, Ping }

/// <summary>
/// What one logged-in player may send on a standalone server (final sweep M-4): commands, the packets the server relays
/// to the others, and rejoins, each of which sends the whole world. A busy player stays far below every limit: the
/// command log between two join points is kilobytes to a few megabytes, and a rejoin follows a desync or an admin's
/// resync. PlayerManager refills the buckets each second.
/// </summary>
public sealed class PlayerTraffic
{
    public const int CommandBurst = 600, CommandsPerSecond = 100;
    public const int CommandByteBurst = 4 << 20, CommandBytesPerSecond = 64 << 10;
    public const int ChatBurst = 20, ChatPerSecond = 2;
    public const int SelectedBurst = 60, SelectedPerSecond = 20;
    public const int PingBurst = 20, PingPerSecond = 4;

    /// <summary>The least time between two rejoins of one connection, in seconds.</summary>
    public const int RejoinMinSeconds = 15;

    /// <summary>
    /// Reliable packets still queued for the player above which a world send counts as still on its way. A world is
    /// thousands of 1 KiB fragments; commands and chat queue a few.
    /// </summary>
    public const int WorldQueuedPackets = 1024;

    /// <summary>A relay that goes over its budget is logged at most once per player and kind this often.</summary>
    public const int RelayLogSeconds = 60;

    public readonly TokenBucket Commands = new(CommandBurst, CommandsPerSecond);
    public readonly TokenBucket CommandBytes = new(CommandByteBurst, CommandBytesPerSecond);
    public readonly TokenBucket Chat = new(ChatBurst, ChatPerSecond);
    public readonly TokenBucket Selected = new(SelectedBurst, SelectedPerSecond);
    public readonly TokenBucket Ping = new(PingBurst, PingPerSecond);

    /// <summary>When the last accepted rejoin came, in PlayerManager seconds.</summary>
    public long? LastRejoinAt;

    private readonly long?[] loggedAt = new long?[3];

    /// <summary>One command of this many data bytes, or false (and nothing taken) when either budget is spent.</summary>
    public bool TakeCommand(int bytes)
    {
        if (Commands.Tokens < 1 || CommandBytes.Tokens < bytes) return false;
        Commands.TryTake();
        CommandBytes.TryTake(bytes);
        return true;
    }

    public TokenBucket BucketOf(Relay relay) => relay switch
    {
        Relay.Chat => Chat,
        Relay.Selected => Selected,
        _ => Ping
    };

    /// <summary>True when an over-budget relay of this kind should be logged now, at most once per RelayLogSeconds.</summary>
    public bool ShouldLog(Relay relay, long now)
    {
        var i = (int)relay;
        if (loggedAt[i] is { } at && now - at < RelayLogSeconds) return false;
        loggedAt[i] = now;
        return true;
    }

    public void OnSecond()
    {
        Commands.OnSecond();
        CommandBytes.OnSecond();
        Chat.OnSecond();
        Selected.OnSecond();
        Ping.OnSecond();
    }
}

/// <summary>
/// The log lines of the connection and abuse limits: at most LinesPerMinute a minute, then one line a minute that
/// counts the rest, so a flood cannot flood the log.
/// </summary>
public sealed class LimitLog
{
    public const int LinesPerMinute = 10;

    private int lines, unlogged, seconds;

    public void Line(string text)
    {
        if (lines < LinesPerMinute)
        {
            lines++;
            ServerLog.Log(text);
        }
        else unlogged++;
    }

    public void OnSecond()
    {
        if (++seconds < 60) return;
        if (unlogged > 0)
            ServerLog.Log($"Limits: {unlogged} more lines like the ones above were not logged in the last minute.");
        seconds = 0;
        lines = 0;
        unlogged = 0;
    }
}
