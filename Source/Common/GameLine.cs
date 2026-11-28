namespace Multiplayer.Common
{
    /// <summary>
    /// The RimWorld version line this build is for. Each line has its own copy of this file: the 1.6 line (dev) holds
    /// "1.6" and 0, the RimWorld 1.7 line (line/rw17) holds "1.7" and 170000. Nothing else in the two files differs,
    /// and dev never edits it, so a merge forward keeps the line's copy (plan 2.4, docs/rw17-patches.md, T6 and T6a).
    /// MpVersion.Protocol adds the offset to the fork number, so a 1.7 build speaks 17xxxx on the wire and never a
    /// 1.6 protocol. tools/protocol.sh reads the two constants below; GameLineTest keeps their shape.
    /// </summary>
    public static class GameLine
    {
        public const string Name = "1.6";
        public const int ProtocolOffset = 0;
    }
}
