using System;
using System.IO;
using System.Text;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness.Driver
{
    /// <summary>Buffers G26 event lines and appends them to events.log on Flush. Main thread only.</summary>
    internal sealed class EventWriter
    {
        private readonly string path;
        private readonly StringBuilder pending = new StringBuilder();

        public EventWriter(string path)
        {
            this.path = path;
        }

        public void Write(string name, params (string Key, string Value)[] fields)
        {
            var clean = new (string Key, string Value)[fields.Length];
            for (var i = 0; i < fields.Length; i++)
                clean[i] = (fields[i].Key, Sanitize(fields[i].Key, fields[i].Value));
            var line = EventLine.Format(HarnessEvent.Create(DateTime.UtcNow, name, clean));
            pending.Append(line).Append('\n');
        }

        public void Flush()
        {
            if (pending.Length == 0)
                return;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(pending.ToString());
                    stream.Write(bytes, 0, bytes.Length);
                }
                pending.Clear();
            }
            catch (IOException)
            {
                // The orchestrator may hold the file for a moment. The lines stay buffered for the next flush.
            }
        }

        // A value is one token (text excepted). An empty or spaced value would make Format throw.
        private static string Sanitize(string key, string value)
        {
            if (key == EventLine.TextKey)
                return value ?? "";
            if (string.IsNullOrEmpty(value))
                return "-";
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (char.IsWhiteSpace(chars[i]))
                    chars[i] = '_';
            return new string(chars);
        }
    }
}
