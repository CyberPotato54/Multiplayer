using System.Runtime.CompilerServices;
using Multiplayer.Common;
using Multiplayer.Server.Social;

namespace Multiplayer.Server.Modules;

/// <summary>
/// The page module. AfterLoad creates the <see cref="PageService"/> of a standalone server and sets
/// <c>server.pages</c>; a hosted game runs no module and answers no page request. The streams that own a page register
/// its provider with <c>PageModule.For(server)?.Register(kind, provider)</c> in their own AfterLoad, after this one.
/// </summary>
public static class PageModule
{
    private static readonly ConditionalWeakTable<MultiplayerServer, PageService> Services = new();

    public static void BeforeLoad(ServerHost host) { }

    public static void AfterLoad(ServerHost host)
    {
        var server = host.Server;
        if (!server.IsStandaloneServer) return;

        var service = new PageService(server);
        Services.Remove(server);
        Services.Add(server, service);
        server.pages = service;
    }

    /// <summary>The service of a server, or null on a hosted game.</summary>
    public static PageService? For(MultiplayerServer server) =>
        Services.TryGetValue(server, out var service) ? service : null;

    public static void Started(ServerHost host) { }

    public static void Stopped(ServerHost host) { }
}
