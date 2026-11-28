namespace Multiplayer.Common
{
    /// <summary>
    /// The rule both game lines share: which line a protocol number belongs to, and the refusal text for a client of
    /// the other line. This file is the same on both lines; GameLine.cs holds this line's own constants.
    /// </summary>
    public static class GameLines
    {
        // Every line's protocol offset, the largest first. A fork protocol is upstream's number times 100 plus a
        // revision (ProtocolNumberTest), so it lies in [ForkMin, ForkMax) above its line's offset: 5xxx on 1.6 and
        // 17xxxx on 1.7. The range ends 10000 above the offset, so a later line's 18xxxx is never read as 1.7.
        // Upstream's own numbers (57 and the like) belong to no line.
        private static readonly (int Offset, string Name)[] Known = { (170000, "1.7"), (0, "1.6") };
        private const int ForkMin = 5000;
        private const int ForkMax = 10000;

        /// <summary>True for the name of a known line ("1.6", "1.7").</summary>
        public static bool IsLine(string name)
        {
            foreach (var (_, known) in Known)
                if (known == name) return true;
            return false;
        }

        /// <summary>The protocol offset of a known line, or null. A newer line has a larger offset.</summary>
        public static int? OffsetOf(string name)
        {
            foreach (var (offset, known) in Known)
                if (known == name) return offset;
            return null;
        }

        /// <summary>The line a protocol number belongs to, or null for a number of no line.</summary>
        public static string? LineOf(int protocol)
        {
            foreach (var (offset, name) in Known)
            {
                var fork = protocol - offset;
                if (fork >= ForkMin && fork < ForkMax) return name;
            }

            return null;
        }

        /// <summary>
        /// The version string a refused client shows. For a client of the other line it gains a second line that
        /// names both lines; otherwise it stays as given.
        /// </summary>
        public static string RefusalVersion(int clientProtocol, string version)
        {
            var clientLine = LineOf(clientProtocol);
            if (clientLine == null || clientLine == GameLine.Name) return version;
            return $"{version}\nThis server runs RimWorld {GameLine.Name}, and your Multiplayer build is for RimWorld " +
                   $"{clientLine}. Start RimWorld {GameLine.Name} with a Multiplayer build for {GameLine.Name} to join " +
                   "this server.";
        }
    }
}
