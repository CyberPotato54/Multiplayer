#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Common.Presence;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>One card of another colony in the While you were away window. Changed is false for "No change since your visit".</summary>
public sealed record AwayCard(string Title, List<string> Lines, bool Changed, int FactionId = -1);

/// <summary>What the window shows. A second source (the social page of last visits) adds cards or lines through AwayCollector.Sources.</summary>
public sealed class AwayData
{
    public string? LastHere;
    public readonly List<string> ServerLines = new();

    // Lines a second source adds to the server block. They are shown but never decide that the window opens.
    public readonly List<string> ExtraServerLines = new();
    public List<string> Own = new();
    public bool OwnHasNews;
    public readonly List<AwayCard> Cards = new();

    public bool HasContent => ServerLines.Count > 0 || OwnHasNews || Cards.Any(c => c.Changed);
}

/// <summary>
/// Collects the lines the server sends at a join (only the kinds ChatLineClassifier.IsAwayLine accepts), loads the
/// snapshots saved at the last leave, and opens the While you were away window once at the first quiet moment when the
/// rules say there is something to show. It also saves the snapshots every five minutes. It only reads and draws.
/// </summary>
public static class AwayCollector
{
    private const int MaxLines = 40;
    private const float SnapshotSeconds = 300f;
    private const float GiveUpSeconds = 300f;

    /// <summary>Extra sources that add cards or lines to the data after the built-in ones. Task 4b plugs the social page in here.</summary>
    public static readonly List<Action<AwayData>> Sources = new() { PageColonyAway.AddTo };

    private static readonly List<string> lines = new();
    private static float readyAt = -1f;
    private static float lastLineAt;
    private static float lastSnapshot;
    private static bool decided;
    private static ServerMemory previous = new();
    private static long awaySeconds;
    private static AwayData? last;

    /// <summary>A join has finished: start collecting, and read what the file held before this session overwrites it.</summary>
    public static void Begin()
    {
        lines.Clear();
        decided = false;
        last = null;
        readyAt = Time.realtimeSinceStartup;
        lastLineAt = readyAt;
        lastSnapshot = readyAt;

        PageColonyAway.Reset();
        previous = MemoryStore.Load(MemoryStore.CurrentKey());
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // A PC with no file has no leave time: the server's own lines then decide whether there is news.
        awaySeconds = previous.LastLeaveUnix > 0 ? Math.Max(0, now - previous.LastLeaveUnix) : long.MaxValue;
    }

    /// <summary>Called for each server chat line.</summary>
    public static void Note(string? msg)
    {
        if (readyAt < 0f || Multiplayer.session == null || string.IsNullOrEmpty(msg)) return;

        var kind = Multiplayer.session.KindOf(msg!);
        var now = Time.realtimeSinceStartup;
        if (kind != ChatLineKind.Player) lastLineAt = now;

        if (decided || now - readyAt > AwayRules.CollectorSeconds || lines.Count >= MaxLines) return;
        if (ChatLineClassifier.IsAwayLine(msg!, kind)) lines.Add(msg!);
    }

    /// <summary>A top row drawer, once a frame. Returns no height.</summary>
    public static float Tick(float y)
    {
        if (Event.current == null || Event.current.type != EventType.Repaint) return 0f;
        if (Multiplayer.session == null || Multiplayer.Client == null || readyAt < 0f) return 0f;
        if (ViewRecallClient.Pending) return 0f;

        var now = Time.realtimeSinceStartup;
        var inInterface = Multiplayer.InInterface && !TickPatch.Simulating;

        if (!decided)
        {
            var since = now - readyAt;
            if (since > GiveUpSeconds)
            {
                decided = true;
            }
            else if (inInterface)
            {
                // The summary page is asked for once the join digest has been served: 5 seconds without a server line, or 20
                // seconds after the world is ready. The window then waits for the page (or 8 seconds) before it opens.
                if (since >= AwayRules.MinSecondsAfterReady && (since >= 20f || now - lastLineAt >= 5f))
                    PageColonyAway.RequestOnce();

                // Busy: a desynced game, a join or mismatch window, a lost connection, any dialog, or a long event.
                var dialog = Multiplayer.session.desynced || LongEventHandler.AnyEventNowOrWaiting ||
                             Find.WindowStack.Windows.Any(w => w is JoinDataWindow || w is DisconnectedWindow ||
                                                               w is Dialog_MessageBox || w.layer == WindowLayer.Dialog);
                if (AwayRules.ReadyToOpen(since, now - lastLineAt, dialog) && PageColonyAway.Settled())
                {
                    decided = true;
                    try
                    {
                        var data = BuildData();
                        last = data;
                        if (AwayRules.ShouldOpen(awaySeconds, data.HasContent, Multiplayer.settings.showAwayWindow))
                            Find.WindowStack.Add(new AwayWindow(data));
                    }
                    catch (Exception e)
                    {
                        Log.ErrorOnce($"Building the While you were away window failed: {e}", 0x41570001);
                    }
                }
            }
        }

        // The snapshots of the colonies, so that a crash keeps at most five minutes of staleness.
        if (inInterface && now - lastSnapshot >= SnapshotSeconds)
        {
            lastSnapshot = now;
            try
            {
                AwayRecorder.SaveSnapshots();
            }
            catch (Exception e)
            {
                Log.ErrorOnce($"Saving the colony snapshots failed: {e}", 0x41570002);
            }
        }

        return 0f;
    }

    /// <summary>The Who is on and Factions windows open the window again for the last join of this session.</summary>
    public static void OpenAgain()
    {
        if (readyAt < 0f) return;
        Find.WindowStack.Add(new AwayWindow(last ?? BuildData()));
    }

    private static AwayData BuildData()
    {
        var data = new AwayData();
        // The standing board count is shown but never decides that the window opens: it goes with the extra lines.
        foreach (var line in lines)
            (ChatLineClassifier.IsStandingLine(line) ? data.ExtraServerLines : data.ServerLines).Add(line);
        if (previous.LastLeaveUnix > 0)
        {
            var ago = TimeSpan.FromSeconds(Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - previous.LastLeaveUnix));
            data.LastHere = AwayTexts.LastHere(PresenceTexts.Ago(ago));
        }

        var now = ColonySnapshotReader.Read();
        var ownId = Multiplayer.RealPlayerFaction?.loadID ?? -1;
        var before = previous.Colonies;
        foreach (var snapshot in now)
        {
            var was = before.FirstOrDefault(c => c.FactionId == snapshot.FactionId);
            if (snapshot.FactionId == ownId)
            {
                var choices = ChoiceLetterBadge.OpenChoices().Count;
                data.Own = AwayRules.Own(snapshot, was, choices);
                data.OwnHasNews = AwayRules.OwnHasNews(snapshot, was, choices);
            }
            else if (before.Count > 0)
            {
                var compare = AwayRules.Compare(was, snapshot);
                data.Cards.Add(new AwayCard(snapshot.Name, compare.Lines.ToList(), compare.Changed, snapshot.FactionId));
            }
        }

        foreach (var gone in before)
            if (gone.FactionId != ownId && now.All(n => n.FactionId != gone.FactionId))
            {
                var compare = AwayRules.Compare(gone, null);
                data.Cards.Add(new AwayCard(gone.Name, compare.Lines.ToList(), compare.Changed, gone.FactionId));
            }

        foreach (var source in Sources)
            source(data);

        return data;
    }
}

/// <summary>Writes the colony snapshots into the local memory file. Never called per frame.</summary>
public static class AwayRecorder
{
    public static void SaveSnapshots()
    {
        try
        {
            var snapshots = ColonySnapshotReader.Read();
            if (snapshots.Count == 0) return;
            MemoryStore.Update(memory => memory.Colonies = snapshots);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Saving the colony snapshots failed: {e}", 0x41570003);
        }
    }
}
