using System;

namespace Multiplayer.Common;

public enum PinWaitStep : byte { None, Offer, Counting, GaveUp }

/// <summary>What the Disconnected window shows for Keep trying. DelaySeconds and Attempt belong to Counting.</summary>
public readonly record struct PinWaitOffer(PinWaitStep Step, double DelaySeconds, int Attempt);

/// <summary>
/// Bookkeeping of Keep trying: while a standalone server waits for an admin's first join (the two refusal texts of
/// <see cref="ModPin"/>), the game tries again every 30 seconds for up to 15 minutes. One sequence belongs to one
/// connect string and counts only the drops of its own attempts. Inside it, the pin refusal, a connection failure,
/// ServerStarting and Throttled schedule the next attempt; any other drop ends it. Attempt k falls at the start plus
/// k times 30 seconds, so the time a refusal takes does not push the later attempts back. The game's calls live in the
/// client's PinWaitRetrier.
/// </summary>
public sealed class PinWaitSequence(Func<double> nowSeconds)
{
    public const double IntervalSeconds = 30, BudgetSeconds = 900;
    public const int MaxAttempts = 30;

    private double startedAt;

    public bool Active { get; private set; }

    /// <summary>The attempts started in the current or last sequence.</summary>
    public int Attempts { get; private set; }

    /// <summary>The connect string of the current or last sequence. Null before the first.</summary>
    public string? Connect { get; private set; }

    /// <summary>True for exactly the two texts a standalone server refuses with while it waits for an admin.</summary>
    public static bool IsPinWait(MpDisconnectReason? reason, string? text) =>
        reason == MpDisconnectReason.GenericKeyed && (text == ModPin.NoReferenceText || text == ModPin.NewBuildText);

    /// <summary>
    /// The drops that keep a running sequence counting: a connection failure (a connect that failed reads as NetFailed
    /// on LiteNetLib, because the session already holds the connection), ServerStarting and Throttled.
    /// </summary>
    public static bool KeepsCounting(MpDisconnectReason? reason) => reason is MpDisconnectReason.ConnectingFailed
        or MpDisconnectReason.NetFailed or MpDisconnectReason.ServerStarting or MpDisconnectReason.Throttled;

    /// <summary>
    /// A drop. eligible: the server refused with a pin text and the game can log in by itself. keepsCounting:
    /// <see cref="KeepsCounting"/> of the drop's reason during a join. ownAttempt: the dropped session is the one the
    /// last attempt of this sequence opened; any other drop (a join the player started by hand) ends a running
    /// sequence first. connect: the dropped session's connect string.
    /// </summary>
    public PinWaitOffer OnDrop(bool eligible, bool keepsCounting, bool ownAttempt, string connect)
    {
        if (Active && (!ownAttempt || connect != Connect)) End();

        if (!Active) return eligible ? new PinWaitOffer(PinWaitStep.Offer, 0, 0) : default;

        if (!eligible && !keepsCounting)
        {
            End();
            return default;
        }

        // The next attempt keeps its place in the schedule. When a slow attempt ran past that place, the next one
        // follows at once; attempts never overlap, since each starts after the drop of the one before.
        var now = nowSeconds();
        var next = Math.Max(startedAt + (Attempts + 1) * IntervalSeconds, now);
        if (Attempts >= MaxAttempts || next > startedAt + BudgetSeconds)
        {
            End();
            return new PinWaitOffer(PinWaitStep.GaveUp, 0, 0);
        }

        return new PinWaitOffer(PinWaitStep.Counting, next - now, Attempts + 1);
    }

    /// <summary>The player pressed Keep trying: a new sequence starts now, and its first attempt in 30 seconds.</summary>
    public PinWaitOffer Start(string connect)
    {
        Active = true;
        Connect = connect;
        Attempts = 0;
        startedAt = nowSeconds();
        return new PinWaitOffer(PinWaitStep.Counting, IntervalSeconds, 1);
    }

    /// <summary>The count ran out and an attempt begins. False with no sequence.</summary>
    public bool OnAttemptStarted()
    {
        if (!Active) return false;
        Attempts++;
        return true;
    }

    /// <summary>The player pressed Stop, Close or Quit to main menu, or the join went through.</summary>
    public void End() => Active = false;
}

/// <summary>The Disconnected window's texts for Keep trying.</summary>
public static class PinWaitTexts
{
    public const string OfferLine = "The game can try again every 30 seconds for up to 15 minutes.";
    public const string KeepTryingButton = "Keep trying";
    public const string StopButton = "Stop";
    public const string GaveUpLine = "The game stopped trying after 15 minutes. The server still waits for an admin.";

    public static string CountingLine(int seconds, int attempt) =>
        $"Trying again in {seconds} s (attempt {attempt} of {PinWaitSequence.MaxAttempts}).";
}
