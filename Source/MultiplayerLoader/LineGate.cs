using Multiplayer.Common;

namespace MultiplayerLoader
{
    // The rule of the loader's self-check: does the running game belong to the line this build is made for?
    //
    // This file uses the base class library and the const members of Common only (GameLine.Name and the texts are
    // compiled into this assembly), so it needs nothing of Verse, Mono, Harmony or MultiplayerCommon.dll at run time.
    // It runs before LoadAssembliesCustom, and on a game of another line it is the only code of the mod that runs.
    // The rest of the mod reads the line the same way (LineOfGameVersion in Common); LineGateTest keeps the two
    // in step. The Tests project compiles this file too.
    internal static class LineGate
    {
        private const int MaxShown = 24;

        /// <summary>The line ("1.6") of a game version text such as "1.6.4871", or null when it has no such start.</summary>
        public static string? LineOf(string? version)
        {
            if (string.IsNullOrEmpty(version)) return null;
            var text = version!;
            var i = 0;
            var major = ReadNumber(text, ref i);
            if (major == null || i >= text.Length || text[i] != '.') return null;
            i++;
            var minor = ReadNumber(text, ref i);
            if (minor == null) return null;
            if (i < text.Length && text[i] != '.' && text[i] != ' ') return null;
            return major.Value + "." + minor.Value;
        }

        private static int? ReadNumber(string text, ref int i)
        {
            var start = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
            if (i == start) return null;
            return int.TryParse(text.Substring(start, i - start), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : (int?)null;
        }

        /// <summary>True when the running game is of this build's line. A version text of no line is not.</summary>
        public static bool Allows(string? runningVersion) => LineOf(runningVersion) == GameLine.Name;

        /// <summary>What the message names as the running game: its line, or a short copy of its text.</summary>
        public static string Running(string? runningVersion)
        {
            var line = LineOf(runningVersion);
            if (line != null) return line;
            var text = (runningVersion ?? "").Trim();
            if (text.Length == 0) return "of another version";
            return text.Length > MaxShown ? text.Substring(0, MaxShown) : text;
        }

        /// <summary>The message the player sees when the mod stays off.</summary>
        public static string StaysOffText(string? runningVersion) =>
            GameLineTexts.StaysOff.Replace(GameLineTexts.RunningPlaceholder, Running(runningVersion));
    }
}
