using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

public readonly record struct HandlerEntry(
    int Position, string Kind, string DeclaringType, string Member, IReadOnlyList<string> ArgumentTypes);

public readonly record struct SyncSimpleEntry(string TypeName, IReadOnlyList<string> FieldNames);

/// <summary>
/// A 32-bit digest of the list of registered handlers and of the synced record types, in a form that does not
/// depend on the game. Handler order matters; the order of the record types does not.
/// </summary>
public static class HandlerListHash
{
    private const uint OffsetBasis = 2166136261;
    private const uint Prime = 16777619;

    public static (int Count, int Hash) Compute(IReadOnlyList<HandlerEntry> handlers,
        IReadOnlyList<SyncSimpleEntry> syncSimples)
    {
        var hash = OffsetBasis;

        foreach (var handler in handlers)
        {
            Int32(ref hash, handler.Position);
            Byte(ref hash, 0x1F);
            Str(ref hash, handler.Kind);
            Str(ref hash, handler.DeclaringType);
            Str(ref hash, handler.Member);
            Int32(ref hash, handler.ArgumentTypes.Count);
            foreach (var argument in handler.ArgumentTypes)
                Str(ref hash, argument);
            Byte(ref hash, 0x1E);
        }

        Byte(ref hash, 0x1D);

        foreach (var simple in syncSimples.OrderBy(s => s.TypeName, StringComparer.Ordinal))
        {
            Str(ref hash, simple.TypeName);
            Int32(ref hash, simple.FieldNames.Count);
            foreach (var field in simple.FieldNames)
                Str(ref hash, field);
            Byte(ref hash, 0x1E);
        }

        return (handlers.Count, unchecked((int)hash));
    }

    private static void Byte(ref uint hash, byte value) => hash = unchecked((hash ^ value) * Prime);

    private static void Int32(ref uint hash, int value)
    {
        Byte(ref hash, (byte)(value & 0xFF));
        Byte(ref hash, (byte)((value >> 8) & 0xFF));
        Byte(ref hash, (byte)((value >> 16) & 0xFF));
        Byte(ref hash, (byte)((value >> 24) & 0xFF));
    }

    private static void Str(ref uint hash, string s)
    {
        foreach (var c in s)
        {
            Byte(ref hash, (byte)(c & 0xFF));
            Byte(ref hash, (byte)(c >> 8));
        }

        Byte(ref hash, 0x1F);
    }
}
