using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness.Driver
{
    /// <summary>One canonical save being hashed on a background thread (G60).</summary>
    internal sealed class HashJob
    {
        public int Tick;
        public string FileName;
        public int Elements;
        public Exception Error;
        public Thread Worker;
        public volatile bool Done;
    }

    /// <summary>The canonical save (level 2, spec 3.2): the save document is made on the main thread, then split,
    /// hashed and written on a background thread so the game goes on (spec 3.11).</summary>
    internal static class CanonicalSave
    {
        /// <summary>Takes the save inside a tick step's long event. The files carry tick, the state they hold. Each
        /// file is written under a temporary name and renamed, so it is whole or absent when the process is
        /// killed.</summary>
        public static void Take(PlanRunner runner, int tick, string suffix, bool xml)
        {
            var saved = Mp.CanonicalSaveDocument();
            var elements = SaveElements.Of(saved.Key, saved.Value);
            // Built after Of on purpose: Of removes the local fields from the document in place, so the dump is the
            // document the hashes describe.
            var xmlBytes = xml ? Encoding.UTF8.GetBytes(saved.Key.OuterXml) : null;
            var job = new HashJob { Tick = tick, FileName = SaveFiles.Sha(tick, suffix), Elements = elements.Count };
            var folder = runner.HarnessDir;
            job.Worker = new Thread(() =>
            {
                try
                {
                    var shaBytes = new UTF8Encoding(false).GetBytes(SaveElements.ShaFile(elements));
                    SaveFiles.WriteWhole(Path.Combine(folder, SaveFiles.Sha(tick, suffix)),
                        stream => stream.Write(shaBytes, 0, shaBytes.Length));
                    if (xmlBytes != null)
                        SaveFiles.WriteWhole(Path.Combine(folder, SaveFiles.Xml(tick, suffix)), stream =>
                        {
                            using (var gzip = new GZipStream(stream, CompressionMode.Compress, true))
                                gzip.Write(xmlBytes, 0, xmlBytes.Length);
                        });
                }
                catch (Exception e)
                {
                    job.Error = e;
                }
                finally
                {
                    job.Done = true;
                }
            }) { IsBackground = true, Name = "harness-save-hash" };
            job.Worker.Start(); // before AddHashJob, so a job that WaitForHashes joins always has a started thread
            runner.AddHashJob(job);
        }
    }
}
