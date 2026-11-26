namespace Multiplayer.Common;

/// <summary>Why a join point was started, as the timing lines name it.</summary>
public static class JoinPointCauses
{
    public const string SaveRequest = "save request", WorldView = "world view", Command = "command",
        Desync = "desync", Shutdown = "shutdown", Autosave = "autosave", Other = "other", QuitSave = "quit save",
        Created = "colony created";

    public static string Of(JoinPointRequestReason reason) => reason switch
    {
        JoinPointRequestReason.Save => SaveRequest,
        JoinPointRequestReason.WorldTravel => WorldView,
        JoinPointRequestReason.Quit => QuitSave,
        JoinPointRequestReason.Created => Created,
        _ => Other
    };
}
