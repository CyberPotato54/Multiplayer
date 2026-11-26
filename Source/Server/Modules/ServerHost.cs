using Multiplayer.Common;

namespace Multiplayer.Server.Modules;

/// <summary>What a module gets at each phase: the server, the data directory and the command line arguments.</summary>
public sealed record ServerHost(MultiplayerServer Server, string DataDir, string[] Args);

/// <summary>
/// The phases of the start. BeforeLoad runs before the saved state is loaded, AfterLoad after it and before the
/// network starts, Started after the server loop runs, and Stopped after the server thread ended.
/// </summary>
public enum ServerPhase
{
    BeforeLoad,
    AfterLoad,
    Started,
    Stopped
}
