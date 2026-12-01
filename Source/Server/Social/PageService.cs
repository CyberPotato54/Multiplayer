using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Multiplayer.Server.Social;

/// <summary>
/// The registry of page providers and the answer to <c>ClientPageRequestPacket</c>. A stream registers one provider per
/// <see cref="PageKind"/> in its module's AfterLoad, through <c>PageModule.For(server)?.Register(kind, provider)</c>. A
/// provider runs on the server thread and returns the rows of the page for the asking player. The service cuts the rows
/// to <see cref="ServerPagePacket.MaxRows"/> and every field to <see cref="PageRow.MaxFieldBytes"/>, so the packet always
/// writes. A kind with no provider is not answered: the request is dropped and the player stays connected.
/// </summary>
public sealed class PageService(MultiplayerServer server) : IPageAnswers
{
    private readonly Dictionary<byte, Func<ServerPlayer, IReadOnlyList<PageRow>>> providers = new();

    /// <summary>Sets the provider of a kind. A second call for the same kind replaces the first.</summary>
    public void Register(PageKind kind, Func<ServerPlayer, IReadOnlyList<PageRow>> provider) =>
        providers[(byte)kind] = provider;

    public bool Has(PageKind kind) => providers.ContainsKey((byte)kind);

    public void Answer(ServerPlayer player, byte kind)
    {
        // Every request spends the chat bucket, answered or not, so a flood of requests is cut like a flood of chat.
        if (!server.playerManager.AdmitRelay(player, Relay.Chat)) return;
        if (!providers.TryGetValue(kind, out var provider)) return;

        IReadOnlyList<PageRow>? rows;
        try
        {
            rows = provider(player);
        }
        catch (Exception e)
        {
            ServerLog.Error($"The page {kind} for {player.Username} failed: {e.GetType().Name}.");
            return;
        }

        var count = Math.Min(rows?.Count ?? 0, ServerPagePacket.MaxRows);
        var clipped = new PageRow[count];
        for (var i = 0; i < count; i++)
            clipped[i] = rows![i].Clipped();

        player.SendPacket(new ServerPagePacket(kind, clipped));
    }
}
