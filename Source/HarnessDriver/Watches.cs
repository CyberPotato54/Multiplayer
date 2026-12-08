using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Multiplayer.Harness.Shared;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The log callback only enqueues (rule 7). Drain runs on the main thread. G27 gives the key, G28 the
    /// log limit notice.</summary>
    internal sealed class ErrorWatch
    {
        public const string LimitNotice = "Reached max messages limit";

        private readonly string dataDir;
        private readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> marks = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> refusals = new ConcurrentQueue<string>();
        private readonly Dictionary<string, int> refusalCounts = new Dictionary<string, int>();
        private readonly ConcurrentQueue<string> sitterRefusals = new ConcurrentQueue<string>();
        private readonly Dictionary<string, int> sitterRefusalCounts = new Dictionary<string, int>();
        private readonly ConcurrentQueue<string> logWarnings = new ConcurrentQueue<string>();
        private readonly Dictionary<string, int> logWarningCounts = new Dictionary<string, int>();
        private volatile bool limitSeen;
        private bool limitWritten;
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> markLines = new Dictionary<string, int>();
        private readonly List<string> order = new List<string>();

        public ErrorWatch(string dataDir)
        {
            this.dataDir = dataDir;
        }

        public static ErrorWatch Instance { get; private set; }

        /// <summary>Every error Drain has dequeued, first sight or not (expect-no-error, A234 L7).</summary>
        public int Total { get; private set; }

        /// <summary>The errors Drain has dequeued that no known pattern covers (expect-no-error unknown); it counts
        /// only once LoadKnownPatterns found the rig's file.</summary>
        public int UnknownTotal { get; private set; }

        /// <summary>The known patterns of this instance's mode (KnownErrorLines), or null when the rig wrote none.
        /// </summary>
        public List<Regex> KnownPatterns { get; private set; }

        /// <summary>Reads the rig's known-patterns.txt beside the plan; a missing file leaves KnownPatterns null.
        /// </summary>
        public void LoadKnownPatterns(string path)
        {
            if (File.Exists(path))
                KnownPatterns = KnownErrorLines.Parse(File.ReadAllText(path));
        }

        /// <summary>How often Drain has dequeued this exact log mark line since the process started (the read key
        /// `cancels`, plan U).</summary>
        public int MarkLineCount(string line) => markLines.TryGetValue(line, out var n) ? n : 0;

        /// <summary>How many colony difficulty refusal warnings Drain has dequeued under the key of RefusalLines (the read key
        /// `refusals`; `any` counts every one).</summary>
        public int RefusalCount(string key) => refusalCounts.TryGetValue(key, out var n) ? n : 0;

        /// <summary>How many sitter refusal lines and owner check refusal lines Drain has dequeued under the key of SitterRows (the
        /// read key `sitter-refusals`; `any` counts every sitter line, `owner` every owner check line).</summary>
        public int SitterRefusalCount(string key) => sitterRefusalCounts.TryGetValue(key, out var n) ? n : 0;

        /// <summary>How many warning lines Drain has dequeued under the key of LogWarnings (the read key `log-warnings`).</summary>
        public int LogWarningCount(string key) => logWarningCounts.TryGetValue(key, out var n) ? n : 0;

        public static ErrorWatch Install(string dataDir)
        {
            var watch = new ErrorWatch(dataDir);
            Application.logMessageReceivedThreaded += watch.OnLog;
            Instance = watch;
            return watch;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                queue.Enqueue(condition ?? "");
            else if (type == LogType.Warning && condition != null && condition.StartsWith(LimitNotice, StringComparison.Ordinal))
                limitSeen = true;
            else if (type == LogType.Log && LogMarks.Matches(condition))
                marks.Enqueue(condition);
            else if (type == LogType.Warning && RefusalLines.Matches(condition))
                refusals.Enqueue(condition);
            else if (type == LogType.Warning && SitterRows.Matches(condition))
                sitterRefusals.Enqueue(condition);
            else if (type == LogType.Warning && LogWarnings.Matches(condition))
                logWarnings.Enqueue(condition);
        }

        public void Drain(EventWriter events)
        {
            while (marks.TryDequeue(out var line))
            {
                markLines[line] = MarkLineCount(line) + 1;
                events.Write("logmark", (EventLine.TextKey, line));
            }

            while (refusals.TryDequeue(out var refusal))
            {
                foreach (var key in RefusalLines.KeysOf(refusal))
                    refusalCounts[key] = RefusalCount(key) + 1;
                events.Write("refusal", ("keys", string.Join(",", RefusalLines.KeysOf(refusal))), (EventLine.TextKey, refusal));
            }

            while (sitterRefusals.TryDequeue(out var line))
            {
                foreach (var key in SitterRows.KeysOf(line))
                    sitterRefusalCounts[key] = SitterRefusalCount(key) + 1;
                events.Write("sitter-refusal", ("keys", string.Join(",", SitterRows.KeysOf(line))), (EventLine.TextKey, line));
            }

            while (logWarnings.TryDequeue(out var warning))
            {
                foreach (var key in LogWarnings.KeysOf(warning))
                    logWarningCounts[key] = LogWarningCount(key) + 1;
                events.Write("log-warning", ("keys", string.Join(",", LogWarnings.KeysOf(warning))), (EventLine.TextKey, warning));
            }

            while (queue.TryDequeue(out var message))
            {
                Total++;
                var text = ErrorKey.Normalize(message, dataDir);
                if (KnownPatterns != null && !KnownErrorLines.Covers(KnownPatterns, text))
                    UnknownTotal++;
                var key = ErrorKey.Hex(ErrorKey.Of(message, dataDir));
                if (counts.TryGetValue(key, out var n))
                {
                    counts[key] = n + 1;
                    continue;
                }
                counts[key] = 1;
                order.Add(key);
                events.Write("error", ("key", key), (EventLine.TextKey, text));
            }

            if (limitSeen && !limitWritten)
            {
                limitWritten = true;
                events.Write("loglimit");
            }
        }

        /// <summary>The fields of the errors event: one key=count pair per distinct key, in order of first sight.</summary>
        public (string Key, string Value)[] Summary()
        {
            var fields = new (string Key, string Value)[order.Count];
            for (var i = 0; i < order.Count; i++)
                fields[i] = (order[i], counts[order[i]].ToString());
            return fields;
        }
    }

    /// <summary>Each frame, one chat event per chat message the session got after the last one seen. The cursor is a
    /// message object held as object, so the mod's chat type stays out of this class.</summary>
    internal sealed class ChatWatch
    {
        private object lastSeen;

        public void Update(EventWriter events)
        {
            if (!Mp.HasClient())
            {
                lastSeen = null;
                return;
            }

            foreach (var line in Mp.NewChatLines(ref lastSeen))
                events.Write("chat", (EventLine.TextKey, line));
        }
    }

    /// <summary>Once a second, while the instance is not playing, one window event per open window.</summary>
    internal sealed class WindowWatch
    {
        private float next;

        public void Update(EventWriter events, float now)
        {
            if (now < next)
                return;
            next = now + 1f;
            if (Find.UIRoot == null)
                return;
            var windows = Find.WindowStack?.Windows;
            if (windows == null)
                return;
            foreach (var window in windows)
                events.Write("window", ("type", window.GetType().Name));
        }
    }

    /// <summary>Writes the desynced event once per desync: with the tick and the Desync-*.zip written after boot, or
    /// zip=none when none appears within 30 seconds. A false Desynced() (a rejoin) rearms it.</summary>
    internal sealed class DesyncWatch
    {
        private const float WaitSeconds = 30f;

        private readonly DateTime bootUtc;
        private bool active;
        private bool reported;
        private int tick;
        private float startedAt;
        private float nextLook;

        public DesyncWatch(DateTime bootUtc)
        {
            this.bootUtc = bootUtc;
        }

        public void Update(EventWriter events, float now)
        {
            if (!Mp.Desynced())
            {
                active = false;
                reported = false;
                return;
            }

            if (!active)
            {
                active = true;
                reported = false;
                tick = Mp.Timer();
                startedAt = now;
                nextLook = now;
            }

            if (reported || now < nextLook)
                return;
            nextLook = now + 1f;

            var zip = FindZip();
            if (zip != null)
            {
                reported = true;
                events.Write("desynced", ("tick", tick.ToString()), ("zip", zip));
            }
            else if (now - startedAt >= WaitSeconds)
            {
                reported = true;
                events.Write("desynced", ("tick", tick.ToString()), ("zip", "none"));
            }
        }

        private string FindZip()
        {
            try
            {
                var dir = Mp.DesyncsDir();
                if (!Directory.Exists(dir))
                    return null;
                string best = null;
                var bestTime = DateTime.MinValue;
                foreach (var file in new DirectoryInfo(dir).GetFiles("Desync-*.zip"))
                {
                    var written = file.LastWriteTimeUtc;
                    if (written >= bootUtc && written >= bestTime)
                    {
                        best = file.FullName;
                        bestTime = written;
                    }
                }
                return best;
            }
            catch (IOException)
            {
                return null;
            }
        }
    }
}
