#nullable enable
using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The rule for building a working copy in the interface: sync is switched off for the build and the previous value is put
/// back in a <c>finally</c>. A synced method (the game's <c>Difficulty.CopyFrom</c>, called by <c>new Difficulty(def)</c>) is
/// intercepted and skipped while sync is on, which leaves the copy empty and sends a command nobody asked for. The flag is
/// given as two delegates so a test can run the rule against a fake flag.
/// </summary>
public static class SyncSuppression
{
    public static T Run<T>(Func<bool> readDontSync, Action<bool> writeDontSync, Func<T> build) =>
        RaisedFlag.Run(readDontSync, writeDontSync, build);
}
