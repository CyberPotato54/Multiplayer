namespace Multiplayer.Common;

/// <summary>
/// The tables of settings.toml that only a standalone server reads, one class per plan. The server holds one
/// instance in MultiplayerServer.standaloneSettings and replaces it as a whole.
/// </summary>
public sealed class StandaloneSettings
{
    public static readonly StandaloneSettings Default = new();

    public IdentitySettings Identity { get; init; } = IdentitySettings.Default;
    public HistorySettings History { get; init; } = HistorySettings.Default;
    public OpsSettings Ops { get; init; } = OpsSettings.Default;
    public LagSettings Lag { get; init; } = LagSettings.Default;

    /// <summary>Reads the four table classes in the order identity, history, ops, lag.</summary>
    public static StandaloneSettings Read(TomlTables t)
    {
        var identity = IdentitySettings.Read(t);
        var history = HistorySettings.Read(t);
        var ops = OpsSettings.Read(t);
        var lag = LagSettings.Read(t);
        return new StandaloneSettings { Identity = identity, History = history, Ops = ops, Lag = lag };
    }
}
