using System;
using System.Globalization;
using System.Threading;
using HarmonyLib;
using Multiplayer.Harness.Shared;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>-mpculture=&lt;name&gt;: runs the game under another culture, so the rig can reproduce the region
    /// settings of a player. RimWorld 1.6 resets the culture to en-US with CultureInfoUtility.EnsureEnglish on the main
    /// thread in Root.Start (Root.cs:38) and on every long-event worker thread (LongEventHandler.cs:447,
    /// RunEventFromAnotherThread). A second Windows account does not help for that reason. This class sets the default
    /// culture and the current thread's culture, and patches EnsureEnglish to set the chosen culture instead of en-US.
    /// The harness boots in a StaticConstructorOnStartup, a synchronous long event on the main thread that runs after
    /// Root.Start, so Apply runs on the main thread in every run and writes the culture event there.</summary>
    internal static class CultureOverride
    {
        public const string Arg = "mpculture";

        private static CultureInfo culture;
        private static string cultureName;
        private static EventWriter eventWriter;
        private static bool written;

        public static void Apply(string name, EventWriter events)
        {
            CultureInfo found;
            try
            {
                found = CultureInfo.GetCultureInfo(name);
            }
            catch (ArgumentException)
            {
                // CultureNotFoundException is an ArgumentException. The harness checks the name against .NET's list,
                // and Mono may know fewer names. The run must not go on under en-US, so the planerror event ends it
                // with a plan error (Rig, HostedRun and ReplayRun read it).
                events.Write("culture", ("error", "unknown"), ("name", name));
                events.Write("planerror", ("line", "0"), (EventLine.TextKey,
                    "-" + Arg + "=" + name + " names a culture that this game's runtime does not know"));
                events.Flush();
                Log.Error("[harness] culture error=unknown name=" + name);
                return;
            }

            culture = found;
            cultureName = name;
            eventWriter = events;
            CultureInfo.DefaultThreadCurrentCulture = found;
            Thread.CurrentThread.CurrentCulture = found;
            new Harmony("rwmt.multiplayer.harness.culture").Patch(
                AccessTools.Method(typeof(CultureInfoUtility), nameof(CultureInfoUtility.EnsureEnglish)),
                prefix: new HarmonyMethod(typeof(CultureOverride), nameof(EnsureEnglishPrefix)));
            WriteOnMainThread();
        }

        private static bool EnsureEnglishPrefix()
        {
            Thread.CurrentThread.CurrentCulture = culture;
            WriteOnMainThread();
            return false;
        }

        private static void WriteOnMainThread()
        {
            if (written || !UnityData.IsInMainThread) return;
            written = true;
            eventWriter.Write("culture", ("name", cultureName), ("sample", 1.5f.ToString()), ("thread", "main"));
            eventWriter.Flush();
        }
    }
}
