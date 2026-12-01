using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The line under a server's name in the join menu and the Direct tab: what the server tells a stranger about itself
/// (its state, its build and, if the owner allows, how many are in). It draws a cached line and starts a probe on a
/// worker thread when the line is due; the main menu never waits for it. The probe uses a short-lived manager of its
/// own, never the game's connection, asks once, waits at most two seconds for the answer (the lookup of the name
/// included), stops its manager and ends. A probe that nobody draws for three seconds ends early. One probe runs at a
/// time and a line is asked again at most every 30 seconds, while it is drawn.
/// </summary>
public static class ServerGlance
{
    public const float LineHeight = 20f;
    private const int TimeoutMs = 2000, AbandonedMs = 3000, MaxEntries = 4;

    private sealed class Entry
    {
        public string Host = "";
        public int Port;
        public volatile string Text = GlanceTexts.Checking;
        public long CheckedAtTicks;          // UTC ticks of the last finished probe; 0 before the first
        public long DrawnAtTicks;            // UTC ticks of the last draw
        public volatile bool Probing;

        // Each line has its own, so the menu line and the Direct tab line, drawn in the same frames, settle separately.
        public readonly GlanceScheduler Scheduler = new GlanceScheduler();
    }

    private static readonly Dictionary<string, Entry> Entries = new();
    private static int running;

    /// <summary>Draws the line for the target (an address text) in the rect, and starts a probe when it is due.</summary>
    public static void Draw(Rect rect, string target)
    {
        if (!GlanceRules.TryParseTarget(target, out var host, out var port)) return;

        var entry = EntryFor(host, port);
        var now = DateTime.UtcNow.Ticks;
        entry.DrawnAtTicks = now;
        // Asks only about an address that has stood unchanged for a second, so typing sends nothing for each prefix.
        var nowMs = now / TimeSpan.TicksPerMillisecond;
        long? checkedMs = entry.CheckedAtTicks == 0 ? null : entry.CheckedAtTicks / TimeSpan.TicksPerMillisecond;
        if (entry.Scheduler.ShouldProbe(host + ":" + port, nowMs, checkedMs, entry.Probing)) Start(entry);

        var font = Text.Font;
        var color = GUI.color;
        Text.Font = GameFont.Tiny;
        GUI.color = Color.gray;
        Widgets.Label(rect, entry.Text);
        GUI.color = color;
        Text.Font = font;

        var age = entry.CheckedAtTicks == 0 ? 0 : (int)((now - entry.CheckedAtTicks) / TimeSpan.TicksPerSecond);
        TooltipHandler.TipRegion(rect, GlanceTexts.Tooltip(age));
    }

    private static Entry EntryFor(string host, int port)
    {
        var key = host + ":" + port;
        if (Entries.TryGetValue(key, out var found)) return found;

        if (Entries.Count >= MaxEntries)
        {
            // Drops the one drawn longest ago, never the whole table.
            string oldest = null;
            foreach (var pair in Entries)
                if (oldest == null || pair.Value.DrawnAtTicks < Entries[oldest].DrawnAtTicks)
                    oldest = pair.Key;
            if (oldest != null) Entries.Remove(oldest);
        }

        var entry = new Entry { Host = host, Port = port };
        Entries[key] = entry;
        return entry;
    }

    private static void Start(Entry entry)
    {
        // One probe at a time: another that is still running makes this line wait for the next frame.
        if (Interlocked.CompareExchange(ref running, 1, 0) != 0) return;

        entry.Probing = true;
        try
        {
            new Thread(() => Run(entry)) { IsBackground = true, Name = "mp-server-glance" }.Start();
        }
        catch (Exception)
        {
            entry.Probing = false;
            Interlocked.Exchange(ref running, 0);
        }
    }

    private static void Run(Entry entry)
    {
        var timer = Stopwatch.StartNew();
        string text;
        try
        {
            text = Probe(entry, timer);
        }
        catch (Exception)
        {
            text = GlanceTexts.NoAnswer;
        }

        // A probe that ended because nobody drew the line any more stores nothing: the menu was closed, not the server.
        if (text != null)
        {
            entry.Text = text;
            entry.CheckedAtTicks = DateTime.UtcNow.Ticks;
        }

        entry.Probing = false;
        Interlocked.Exchange(ref running, 0);
    }

    private static string Probe(Entry entry, Stopwatch timer)
    {
        var lookup = Dns.GetHostAddressesAsync(entry.Host);
        if (!lookup.Wait(TimeoutMs)) return GlanceTexts.NoAnswer;

        IPAddress address = null;
        foreach (var candidate in lookup.Result)
            if (address == null || candidate.AddressFamily == AddressFamily.InterNetwork)
                address = candidate;
        if (address == null) return GlanceTexts.NoAnswer;

        var nonce = new byte[StatusProbe.NonceLength];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(nonce);

        ProbeAnswer answer = null;
        var listener = new EventBasedNetListener();
        listener.NetworkReceiveUnconnectedEvent += (_, reader, _) =>
        {
            if (reader.AvailableBytes > StatusProbe.MaxAnswerLength) return;
            var data = reader.GetRemainingBytes();
            answer ??= StatusProbe.DecodeAnswer(data, 0, data.Length, nonce);
        };

        var net = new NetManager(listener)
        {
            UnconnectedMessagesEnabled = true,
            IPv6Enabled = address.AddressFamily == AddressFamily.InterNetworkV6
        };
        try
        {
            if (!net.Start()) return GlanceTexts.NoAnswer;
            net.SendUnconnectedMessage(StatusProbe.EncodeRequest(MpVersion.Protocol, nonce), new IPEndPoint(address, entry.Port));

            while (answer == null && timer.ElapsedMilliseconds < TimeoutMs)
            {
                if (TimeSpan.FromTicks(DateTime.UtcNow.Ticks - entry.DrawnAtTicks).TotalMilliseconds > AbandonedMs)
                    return null;
                net.PollEvents();
                Thread.Sleep(10);
            }
        }
        finally
        {
            net.Stop();
        }

        return GlanceRules.Describe(answer, MpVersion.Protocol, MpVersion.Version);
    }
}
