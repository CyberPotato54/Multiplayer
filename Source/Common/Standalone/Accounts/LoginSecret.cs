using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common;

/// <summary>
/// The server's own secret, kept in server-secret.bin. It makes the fake account sets and the plain-password salt
/// stable per name, so a name that does not exist looks like one that does. It is never sent or logged.
/// </summary>
public sealed class LoginSecret
{
    public const string FileName = "server-secret.bin";
    public const int Length = 32;

    public const string DamagedLine =
        "server-secret.bin in the data directory must hold 32 bytes. Restore it from your backup, or delete it and the server makes a new one.";

    public const string UnreadableLine =
        "The server cannot read server-secret.bin in the data directory. The user the server runs as must own the data directory and everything in it.";

    public const string UnwritableLine =
        "The server cannot write server-secret.bin in the data directory. The user the server runs as must own the data directory and everything in it.";

    private readonly byte[] key;

    public LoginSecret(byte[] key)
    {
        if (key == null || key.Length != Length)
            throw new ArgumentException("The login secret must hold " + Length + " bytes.", nameof(key));
        this.key = (byte[])key.Clone();
    }

    public static LoginSecret CreateRandom() => new(Scram.RandomBytes(Length));

    public static LoginSecret LoadOrCreate(string dataDir)
    {
        var path = Path.Combine(dataDir, FileName);
        if (File.Exists(path))
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ServerStartException(UnreadableLine);
            }

            if (bytes.Length != Length) throw new ServerStartException(DamagedLine);
            return new LoginSecret(bytes);
        }

        var secret = CreateRandom();
        try
        {
            AtomicFile.Write(path, secret.key, durable: true, secret: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ServerStartException(UnwritableLine);
        }

        ServerLog.Log("Created server-secret.bin in the data directory.");
        return secret;
    }

    public byte[] FakeSalt(string key) => Take(Mac("rwmp fake salt", key), PasswordHash.SaltBytes);

    public int FakeIterations(string key, IReadOnlyList<int> counts)
    {
        if (counts.Count == 0) return PasswordHash.Iterations;
        var sorted = counts.OrderBy(c => c).ToList();
        var mac = Mac("rwmp fake iterations", key);
        var number = ((uint)mac[0] << 24) | ((uint)mac[1] << 16) | ((uint)mac[2] << 8) | mac[3];
        return sorted[(int)(number % (uint)sorted.Count)];
    }

    public ScramVerifier FakeVerifier(string key, IReadOnlyList<int> counts) =>
        new(FakeIterations(key, counts), FakeSalt(key), Mac("rwmp fake stored key", key), Mac("rwmp fake server key", key));

    public byte[] PlainPasswordSalt() => Take(Mac("rwmp server password salt", null), PasswordHash.SaltBytes);

    public override string ToString() => "LoginSecret(hidden)";

    private byte[] Mac(string label, string? name)
    {
        var data = Encoding.ASCII.GetBytes(label);
        if (name != null)
        {
            var text = Encoding.UTF8.GetBytes(name);
            var joined = new byte[data.Length + 1 + text.Length];
            Buffer.BlockCopy(data, 0, joined, 0, data.Length);
            Buffer.BlockCopy(text, 0, joined, data.Length + 1, text.Length);
            data = joined;
        }

        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(data);
    }

    private static byte[] Take(byte[] bytes, int count)
    {
        var part = new byte[count];
        Buffer.BlockCopy(bytes, 0, part, 0, count);
        return part;
    }
}
