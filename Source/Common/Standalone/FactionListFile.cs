using System;
using System.Linq;
using System.Security.Cryptography;

namespace Multiplayer.Common;

/// <summary>
/// Saved/factions.bin: the join point's faction list, saved next to the world save it was sent with, so a restarted
/// server judges a player's move into a faction by the list from its first minute (and not by the looser rule that holds
/// until a join point). Layout: byte version (1), the 32 byte SHA-256 of world.dat, then the tail of FactionList.Write.
/// The hash ties the list to its world: a world.dat that another world replaced (a rollback, a restored checkpoint, a
/// seeded save.zip, a hand copy) makes the list unusable, never wrong. The file is a world file of a generation, so a
/// restore brings the list of its own world or none.
/// </summary>
public static class FactionListFile
{
    public const string FileName = "factions.bin";
    public const byte Version = 1;

    private const int HashBytes = 32;

    private static byte[] HashOf(byte[] world)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(world);
    }

    public static byte[] Write(byte[] world, FactionList list)
    {
        var w = new ByteWriter();
        w.WriteByte(Version);
        foreach (var b in HashOf(world)) w.WriteByte(b);
        FactionList.Write(w, list.NextId, list.IsPlayerById.Select(f => (f.Key, f.Value)).ToList());
        return w.ToArray();
    }

    /// <summary>The list of the file for this world, or null with the reason (for the one log line).</summary>
    public static FactionList? TryRead(byte[] file, byte[] world, out string? reason)
    {
        reason = null;
        if (file.Length < 1 + HashBytes)
        {
            reason = "it is cut short";
            return null;
        }

        try
        {
            var data = new ByteReader(file);
            var version = data.ReadByte();
            if (version != Version)
            {
                reason = $"it has version {version}, and this server reads version {Version}";
                return null;
            }

            if (data.Left < HashBytes)
            {
                reason = "it is cut short";
                return null;
            }

            var hash = new byte[HashBytes];
            for (var i = 0; i < HashBytes; i++) hash[i] = data.ReadByte();
            if (!hash.SequenceEqual(HashOf(world)))
            {
                reason = "it was written for another world than the one in Saved/world.dat";
                return null;
            }

            var list = FactionList.TryRead(data, out var tailReason);
            if (list == null) reason = tailReason ?? "it holds no list";
            return list;
        }
        catch (ReaderException e)
        {
            reason = e.Message;
            return null;
        }
    }
}
