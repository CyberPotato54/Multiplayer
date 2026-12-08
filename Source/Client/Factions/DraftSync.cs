using System;
using Multiplayer.Common.Multifaction;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Builds a difficulty (or a copy of one) with sync off, so the game's synced <c>Difficulty.CopyFrom</c>, which
/// <c>new Difficulty(def)</c> calls, runs instead of being intercepted. The rule is <see cref="SyncSuppression"/>.
/// </summary>
public static class DraftSync
{
    public static T Run<T>(Func<T> build) => SyncSuppression.Run(() => Multiplayer.dontSync, v => Multiplayer.dontSync = v, build);
}
