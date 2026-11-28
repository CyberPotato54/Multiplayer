using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// The two events that tell an owner a start is done: server.started when the server runs, and server.ready, once per
/// run, the first second a friend would be admitted. ModPin.AdmitsEveryone says when that is.
/// </summary>
public sealed class ReadySignal(MultiplayerServer server)
{
    private bool started;

    /// <summary>True once server.ready was raised in this run.</summary>
    public bool Raised { get; private set; }

    public static string StartedText(bool waits) =>
        $"The server started on build {MpVersion.Version}." + (waits ? " Friends can join after an admin's first join." : "");

    public static string ReadyText() => $"Build {MpVersion.Version} is ready. Friends can join.";

    /// <summary>Raises server.started, then server.ready when friends can already join.</summary>
    public void RaiseStarted()
    {
        var waits = false;
        try
        {
            waits = !(server.modPin?.AdmitsEveryone ?? true);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Ready: the admission check failed ({e.GetType().Name}). server.started is raised anyway.");
        }

        server.events.Raise("server.started", StartedText(waits), data: new Dictionary<string, string>
        {
            ["build"] = MpVersion.Version,
            ["protocol"] = MpVersion.Protocol.ToString(),
            ["waits"] = waits ? "true" : "false"
        });
        started = true;
        OnSecond();
    }

    public void OnSecond()
    {
        if (!started || Raised || server.BootstrapMode) return;
        try
        {
            if (server.modPin is not { AdmitsEveryone: true }) return;
        }
        catch (Exception)
        {
            return;
        }

        Raised = true;
        server.events.Raise("server.ready", ReadyText(),
            data: new Dictionary<string, string> { ["build"] = MpVersion.Version });
    }
}
