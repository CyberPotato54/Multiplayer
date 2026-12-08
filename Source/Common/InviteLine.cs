using System;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public enum InviteError : byte { Empty, NotAnInvite, NewerVersion, Damaged, BadField }

public sealed record InviteData(string Address, int Port, string Build, ulong WorkshopId);

/// <summary>
/// The invite line: "rwmp1:" and the base32 of flags, port, Workshop item, address, build and a 4 byte check. It holds
/// no secret and grants nothing (v0.1.2 Q8). The format is in docs/hosting-unraid.md and plan-invite-hardening.md.
/// The decoder reads text that a player pasted from anywhere, so it never throws and accepts only the exact format.
/// </summary>
public static class InviteLine
{
    public const int Version = 1;
    public const int MaxTextLength = 400, MaxAddressLength = 253, MaxBuildLength = 64, CheckBytes = 4;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private static readonly Regex HostName = new(
        @"^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\z");
    private static readonly Regex Quad = new(@"^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\z");
    private static readonly Regex BuildChars = new(@"^[0-9A-Za-z.+_-]{1,64}\z");

    public static bool IsValidAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address!.Length > MaxAddressLength) return false;
        if (address.IndexOf(':') >= 0)
        {
            // Only the characters of an IPv6 literal: no brackets, no zone, no white space, no non-ASCII digit.
            foreach (var c in address)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == ':' ||
                      c == '.'))
                    return false;
            return LnlAddress.IsIPv6Literal(address) && IPAddress.TryParse(address, out var v6) &&
                   v6.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        }

        var quad = Quad.Match(address);
        if (quad.Success)
        {
            for (var i = 1; i <= 4; i++)
                if (int.Parse(quad.Groups[i].Value) > 255) return false;
            return true;
        }

        if (!HostName.IsMatch(address)) return false;
        var last = address.Substring(address.LastIndexOf('.') + 1);
        // A name whose last label is a number (decimal digits only, or 0x and hex digits) could be read as an address
        // by a resolver, so it is refused. This is the URL standard's "ends in a number" test. nas1 and PC-4F2K are names.
        return last.Length > 0 && !IsNumberLabel(last);
    }

    private static bool IsNumberLabel(string label)
    {
        var allDigits = true;
        foreach (var c in label)
            if (c < '0' || c > '9') { allDigits = false; break; }
        if (allDigits) return true;
        if (label.Length < 2 || label[0] != '0' || (label[1] != 'x' && label[1] != 'X')) return false;
        for (var i = 2; i < label.Length; i++)
        {
            var c = label[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
        }

        return true;
    }

    public static bool IsValid(InviteData d) =>
        IsValidAddress(d.Address) && d.Port >= 1 && d.Port <= 65535 && d.Build != null && BuildChars.IsMatch(d.Build) &&
        BuildCheck.Clean(d.Build) == d.Build;

    public static string Encode(InviteData d)
    {
        if (!IsValid(d)) throw new ArgumentException("The invite holds a value that cannot be encoded.", nameof(d));
        var address = Encoding.ASCII.GetBytes(d.Address);
        var build = Encoding.ASCII.GetBytes(d.Build);
        var body = new byte[1 + 2 + 8 + 1 + address.Length + 1 + build.Length];
        var at = 0;
        body[at++] = 0;
        body[at++] = (byte)(d.Port >> 8);
        body[at++] = (byte)d.Port;
        for (var shift = 56; shift >= 0; shift -= 8) body[at++] = (byte)(d.WorkshopId >> shift);
        body[at++] = (byte)address.Length;
        Buffer.BlockCopy(address, 0, body, at, address.Length);
        at += address.Length;
        body[at++] = (byte)build.Length;
        Buffer.BlockCopy(build, 0, body, at, build.Length);

        var all = new byte[body.Length + CheckBytes];
        Buffer.BlockCopy(body, 0, all, 0, body.Length);
        Buffer.BlockCopy(Check(body), 0, all, body.Length, CheckBytes);
        return "rwmp" + Version + ":" + Base32(all);
    }

    /// <summary>Never throws. On false, data is null and error says why.</summary>
    public static bool TryDecode(string? text, out InviteData? data, out InviteError error)
    {
        data = null;
        error = InviteError.Empty;
        if (text == null) return false;

        // Stop copying once the text is too long for any invite, so a huge paste costs little.
        var sb = new StringBuilder();
        var tooLong = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (sb.Length >= MaxTextLength) { tooLong = true; break; }
            sb.Append(c);
        }

        var line = sb.ToString();
        if (line.Length == 0) return false;

        error = InviteError.NotAnInvite;
        if (line.Length < 7 || !line.StartsWith("rwmp", StringComparison.OrdinalIgnoreCase)) return false;
        var colon = line.IndexOf(':');
        if (colon < 5) return false;
        var digits = line.Substring(4, colon - 4);
        foreach (var c in digits)
            if (c < '0' || c > '9') return false;
        if (digits.Length > 3 || (digits.Length > 1 && digits[0] == '0')) return false; // exactly "1", no leading zero
        var version = int.Parse(digits);
        if (version > Version) { error = InviteError.NewerVersion; return false; }
        if (version != Version) return false;

        error = InviteError.Damaged;
        if (tooLong || line.Length > MaxTextLength) return false;
        var all = FromBase32(line.Substring(colon + 1));
        if (all == null || all.Length < 1 + 2 + 8 + 1 + 1 + 1 + 1 + CheckBytes) return false;
        var bodyLength = all.Length - CheckBytes;
        var body = new byte[bodyLength];
        Buffer.BlockCopy(all, 0, body, 0, bodyLength);
        var expected = Check(body);
        for (var i = 0; i < CheckBytes; i++)
            if (all[bodyLength + i] != expected[i]) return false;

        var at = 0;
        var flags = body[at++];
        var port = (body[at] << 8) | body[at + 1];
        at += 2;
        ulong workshop = 0;
        for (var i = 0; i < 8; i++) workshop = (workshop << 8) | body[at++];
        var addressLength = body[at++];
        if (addressLength == 0 || at + addressLength + 1 > bodyLength) return false;
        var address = Encoding.ASCII.GetString(body, at, addressLength);
        at += addressLength;
        var buildLength = body[at++];
        if (buildLength == 0 || at + buildLength != bodyLength) return false;
        var build = Encoding.ASCII.GetString(body, at, buildLength);

        if (flags != 0) { error = InviteError.NewerVersion; return false; }
        var decoded = new InviteData(address, port, build, workshop);
        if (!IsValid(decoded)) { error = InviteError.BadField; return false; }
        data = decoded;
        error = InviteError.Empty;
        return true;
    }

    private static byte[] Check(byte[] body)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(body);
        var check = new byte[CheckBytes];
        Buffer.BlockCopy(hash, 0, check, 0, CheckBytes);
        return check;
    }

    private static string Base32(byte[] bytes)
    {
        var sb = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var b in bytes)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    // Null for a character outside the alphabet or leftover bits that are not zero.
    private static byte[]? FromBase32(string text)
    {
        var bytes = new System.Collections.Generic.List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var raw in text)
        {
            var index = Alphabet.IndexOf(char.ToUpperInvariant(raw));
            if (index < 0) return null;
            buffer = (buffer << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 255));
                bits -= 8;
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits >= 5 || buffer != 0) return null;
        return bytes.ToArray();
    }
}
