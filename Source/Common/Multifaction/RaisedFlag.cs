#nullable enable
using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>A flag that is true for the length of a body and put back to what it was after it, also when the body throws.</summary>
public static class RaisedFlag
{
    public static T Run<T>(Func<bool> read, Action<bool> write, Func<T> body)
    {
        var before = read();
        write(true);
        try
        {
            return body();
        }
        finally
        {
            write(before);
        }
    }
}
