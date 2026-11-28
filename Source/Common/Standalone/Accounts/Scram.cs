using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// The SCRAM-SHA-256 primitives (RFC 5802 and RFC 7677) that the login handshake uses, plus the device seal that
/// carries a device key under the client key. Only the types that RimWorld's Mono runtime has are used here.
/// </summary>
public static class Scram
{
    public const string VerifierPrefix = "scram-sha256";
    public const int NonceBytes = 24, KeyBytes = 32;

    private static readonly byte[] ClientKeyLabel = Encoding.ASCII.GetBytes("Client Key");
    private static readonly byte[] ServerKeyLabel = Encoding.ASCII.GetBytes("Server Key");
    private static readonly byte[] DeviceEncLabel = Encoding.ASCII.GetBytes("RWMP device key enc");
    private static readonly byte[] DeviceMacLabel = Encoding.ASCII.GetBytes("RWMP device key mac");

    /// <summary>PBKDF2 with HMAC-SHA256 over the UTF-8 bytes of the password, one 32-byte block.</summary>
    public static byte[] SaltedPassword(string password, byte[] salt, int iterations) =>
        PasswordHash.Derive(Encoding.UTF8.GetBytes(password), salt, iterations);

    public static byte[] ClientKey(byte[] saltedPassword) => Hmac(saltedPassword, ClientKeyLabel);

    public static byte[] ServerKey(byte[] saltedPassword) => Hmac(saltedPassword, ServerKeyLabel);

    public static byte[] StoredKey(byte[] clientKey)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(clientKey);
    }

    public static byte[] ClientProof(byte[] saltedPassword, byte[] authMessage)
    {
        var clientKey = ClientKey(saltedPassword);
        return Xor(clientKey, Hmac(StoredKey(clientKey), authMessage));
    }

    /// <summary>
    /// Recovers the client key from the proof and accepts it when its hash is the stored key. The client key is
    /// only meaningful when this returns true.
    /// </summary>
    public static bool CheckClientProof(byte[] storedKey, byte[] authMessage, byte[]? proof, out byte[] clientKey)
    {
        clientKey = Array.Empty<byte>();
        if (proof == null || proof.Length != KeyBytes) return false;

        var recovered = Xor(proof, Hmac(storedKey, authMessage));
        if (!PasswordHash.FixedTimeEquals(StoredKey(recovered), storedKey)) return false;

        clientKey = recovered;
        return true;
    }

    public static byte[] ServerSignature(byte[] serverKey, byte[] authMessage) => Hmac(serverKey, authMessage);

    /// <summary>The hash of a device key, masked by a pad from the client key and tagged: 32 bytes of mask, 32 of tag.</summary>
    public static byte[] SealDevice(byte[] clientKey, byte[] authMessage, string deviceKey)
    {
        var masked = Xor(Sha256(Encoding.UTF8.GetBytes(deviceKey)), DevicePad(clientKey, DeviceEncLabel, authMessage));
        var tag = Hmac(DevicePad(clientKey, DeviceMacLabel, authMessage), masked);
        var result = new byte[masked.Length + tag.Length];
        Buffer.BlockCopy(masked, 0, result, 0, masked.Length);
        Buffer.BlockCopy(tag, 0, result, masked.Length, tag.Length);
        return result;
    }

    /// <summary>The <see cref="DeviceKey.Hash"/> text of the sealed device key, or null when the seal does not verify.</summary>
    public static string? OpenDevice(byte[] clientKey, byte[] authMessage, byte[]? sealedDevice)
    {
        if (sealedDevice == null || sealedDevice.Length != 2 * KeyBytes) return null;

        var masked = new byte[KeyBytes];
        var tag = new byte[KeyBytes];
        Buffer.BlockCopy(sealedDevice, 0, masked, 0, KeyBytes);
        Buffer.BlockCopy(sealedDevice, KeyBytes, tag, 0, KeyBytes);
        if (!PasswordHash.FixedTimeEquals(Hmac(DevicePad(clientKey, DeviceMacLabel, authMessage), masked), tag)) return null;

        return Convert.ToBase64String(Xor(masked, DevicePad(clientKey, DeviceEncLabel, authMessage)));
    }

    /// <summary>
    /// A new verifier on the wire: salt (16), StoredKey (32) and ServerKey (32). Sealed, the same 80 bytes are masked
    /// and followed by a 32-byte tag. Its count is the constant PasswordHash.Iterations on both sides and is not sent.
    /// </summary>
    public const int VerifierBytes = 80, SealedVerifierBytes = VerifierBytes + KeyBytes;

    private static readonly byte[] VerifierEncLabel = Encoding.ASCII.GetBytes("RWMP verifier enc");
    private static readonly byte[] VerifierMacLabel = Encoding.ASCII.GetBytes("RWMP verifier mac");

    /// <summary>
    /// True when the new verifier of a round travels sealed: a SetPassword with a server set (sealed under the server
    /// password's client key) and a ChangePassword with an account set (under the current own password's client key).
    /// Both sides decide it from the challenge alone, so the wire carries no flag. Login carries no new verifier.
    /// </summary>
    public static bool NewVerifierIsSealed(LoginIntent intent, ServerLoginChallengePacket challenge) => intent switch
    {
        LoginIntent.SetPassword => challenge.serverSet.HasValue,
        LoginIntent.ChangePassword => challenge.accountSet.HasValue,
        _ => false
    };

    /// <summary>
    /// The 80 verifier bytes masked by an HMAC keystream and tagged (encrypt then MAC): 80 bytes of mask, 32 of tag.
    /// Both keys come from the client key and the AuthMessage built with an empty verifier field.
    /// </summary>
    public static byte[] SealVerifier(byte[] clientKey, byte[] baseAuthMessage, byte[] verifierBytes)
    {
        if (verifierBytes is not { Length: VerifierBytes })
            throw new ArgumentException("A new verifier must hold " + VerifierBytes + " bytes.", nameof(verifierBytes));

        var masked = Xor(verifierBytes, VerifierKeystream(clientKey, baseAuthMessage));
        var tag = Hmac(DevicePad(clientKey, VerifierMacLabel, baseAuthMessage), masked);
        var result = new byte[SealedVerifierBytes];
        Buffer.BlockCopy(masked, 0, result, 0, VerifierBytes);
        Buffer.BlockCopy(tag, 0, result, VerifierBytes, KeyBytes);
        return result;
    }

    /// <summary>The 80 verifier bytes, or null when the seal has another length or its tag does not verify.</summary>
    public static byte[]? OpenVerifier(byte[] clientKey, byte[] baseAuthMessage, byte[]? sealedVerifier)
    {
        if (sealedVerifier is not { Length: SealedVerifierBytes } || clientKey is not { Length: KeyBytes }) return null;

        var masked = new byte[VerifierBytes];
        var tag = new byte[KeyBytes];
        Buffer.BlockCopy(sealedVerifier, 0, masked, 0, VerifierBytes);
        Buffer.BlockCopy(sealedVerifier, VerifierBytes, tag, 0, KeyBytes);
        if (!PasswordHash.FixedTimeEquals(Hmac(DevicePad(clientKey, VerifierMacLabel, baseAuthMessage), masked), tag))
            return null;

        return Xor(masked, VerifierKeystream(clientKey, baseAuthMessage));
    }

    // Three HMAC blocks under the enc key, counters 1 to 3, cut to 80 bytes.
    private static byte[] VerifierKeystream(byte[] clientKey, byte[] baseAuthMessage)
    {
        var encKey = DevicePad(clientKey, VerifierEncLabel, baseAuthMessage);
        var stream = new byte[VerifierBytes];
        for (int block = 1, at = 0; at < VerifierBytes; block++, at += KeyBytes)
        {
            var bytes = Hmac(encKey, new[] { (byte)block });
            Buffer.BlockCopy(bytes, 0, stream, at, Math.Min(KeyBytes, VerifierBytes - at));
        }

        return stream;
    }

    private static readonly byte[] AuthMessageLabel = Encoding.ASCII.GetBytes("RWMP-SCRAM-1");

    /// <summary>
    /// The bytes every proof, the device seal and the server signature of one login are bound to: the label, the
    /// protocol (int32 big-endian), the intent byte, the name (1-byte length and UTF-8), the client and the server
    /// nonce (24 bytes each), the account set and then the server set (each the byte 0, or the byte 1, the 16-byte salt
    /// and the int32 big-endian count), and the new verifier field as it travels (2-byte big-endian length and the
    /// bytes: 112 sealed, 80 plain, none for Login). The verifier seal itself is keyed by this message with an empty
    /// verifier field.
    /// </summary>
    public static byte[] AuthMessage(int protocol, string name, LoginIntent intent, byte[] clientNonce,
        ServerLoginChallengePacket challenge, byte[] newVerifier)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var verifierBytes = newVerifier ?? throw new ArgumentNullException(nameof(newVerifier));
        if (nameBytes.Length > byte.MaxValue) throw new ArgumentException("The name is too long for a login.", nameof(name));
        if (verifierBytes.Length > ushort.MaxValue)
            throw new ArgumentException("The new verifier is too long for a login.", nameof(newVerifier));
        if (clientNonce is not { Length: NonceBytes })
            throw new ArgumentException("The client nonce must hold " + NonceBytes + " bytes.", nameof(clientNonce));
        if (challenge.serverNonce is not { Length: NonceBytes })
            throw new ArgumentException("The server nonce must hold " + NonceBytes + " bytes.", nameof(challenge));

        using var stream = new MemoryStream();
        stream.Write(AuthMessageLabel, 0, AuthMessageLabel.Length);
        WriteInt32BigEndian(stream, protocol);
        stream.WriteByte((byte)intent);
        stream.WriteByte((byte)nameBytes.Length);
        stream.Write(nameBytes, 0, nameBytes.Length);
        stream.Write(clientNonce, 0, NonceBytes);
        stream.Write(challenge.serverNonce, 0, NonceBytes);
        WriteSet(stream, challenge.accountSet);
        WriteSet(stream, challenge.serverSet);
        stream.WriteByte((byte)(verifierBytes.Length >> 8));
        stream.WriteByte((byte)verifierBytes.Length);
        stream.Write(verifierBytes, 0, verifierBytes.Length);
        return stream.ToArray();
    }

    private static void WriteSet(MemoryStream stream, LoginParams? set)
    {
        if (set is not { } value)
        {
            stream.WriteByte(0);
            return;
        }

        if (value.salt is not { Length: PasswordHash.SaltBytes })
            throw new ArgumentException("A login set's salt must hold " + PasswordHash.SaltBytes + " bytes.", nameof(set));

        stream.WriteByte(1);
        stream.Write(value.salt, 0, PasswordHash.SaltBytes);
        WriteInt32BigEndian(stream, value.iterations);
    }

    private static void WriteInt32BigEndian(MemoryStream stream, int value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    public static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        return bytes;
    }

    private static byte[] DevicePad(byte[] clientKey, byte[] label, byte[] authMessage)
    {
        var input = new byte[label.Length + authMessage.Length];
        Buffer.BlockCopy(label, 0, input, 0, label.Length);
        Buffer.BlockCopy(authMessage, 0, input, label.Length, authMessage.Length);
        return Hmac(clientKey, input);
    }

    private static byte[] Hmac(byte[] key, byte[] data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(data);
    }

    private static byte[] Sha256(byte[] data)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(data);
    }

    private static byte[] Xor(byte[] a, byte[] b)
    {
        var result = new byte[a.Length];
        for (var i = 0; i < result.Length; i++) result[i] = (byte)(a[i] ^ b[i]);
        return result;
    }
}
