using System;

namespace Multiplayer.Server.Modules;

public static class ServerModules
{
    /// <summary>
    /// Calls the identity, history, ops, lag and notes module for the phase, in that order. onModule gets "name.Phase"
    /// before each call, for example "identity.AfterLoad".
    /// </summary>
    public static void Run(ServerPhase phase, ServerHost host, Action<string>? onModule = null)
    {
        onModule?.Invoke($"identity.{phase}");
        switch (phase)
        {
            case ServerPhase.BeforeLoad: IdentityModule.BeforeLoad(host); break;
            case ServerPhase.AfterLoad: IdentityModule.AfterLoad(host); break;
            case ServerPhase.Started: IdentityModule.Started(host); break;
            case ServerPhase.Stopped: IdentityModule.Stopped(host); break;
        }

        onModule?.Invoke($"history.{phase}");
        switch (phase)
        {
            case ServerPhase.BeforeLoad: HistoryModule.BeforeLoad(host); break;
            case ServerPhase.AfterLoad: HistoryModule.AfterLoad(host); break;
            case ServerPhase.Started: HistoryModule.Started(host); break;
            case ServerPhase.Stopped: HistoryModule.Stopped(host); break;
        }

        onModule?.Invoke($"ops.{phase}");
        switch (phase)
        {
            case ServerPhase.BeforeLoad: OpsModule.BeforeLoad(host); break;
            case ServerPhase.AfterLoad: OpsModule.AfterLoad(host); break;
            case ServerPhase.Started: OpsModule.Started(host); break;
            case ServerPhase.Stopped: OpsModule.Stopped(host); break;
        }

        onModule?.Invoke($"lag.{phase}");
        switch (phase)
        {
            case ServerPhase.BeforeLoad: LagModule.BeforeLoad(host); break;
            case ServerPhase.AfterLoad: LagModule.AfterLoad(host); break;
            case ServerPhase.Started: LagModule.Started(host); break;
            case ServerPhase.Stopped: LagModule.Stopped(host); break;
        }

        onModule?.Invoke($"notes.{phase}");
        switch (phase)
        {
            case ServerPhase.BeforeLoad: NotesModule.BeforeLoad(host); break;
            case ServerPhase.AfterLoad: NotesModule.AfterLoad(host); break;
            case ServerPhase.Started: NotesModule.Started(host); break;
            case ServerPhase.Stopped: NotesModule.Stopped(host); break;
        }
    }
}
