using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Client;

// Rules: the world rules of the server's settings, null from a server that sent none. Refusal: why the server did not
// take the last save upload, or empty.
public readonly record struct BootstrapServerState(bool Enabled, bool SettingsMissing, bool SaveMissing,
    BootstrapWorldRules? Rules = null, string Refusal = "")
{
    public static BootstrapServerState None => new(false, false, false);

    public bool RequiresSettingsUpload => Enabled && SettingsMissing;
    public bool RequiresSaveUpload => Enabled && !SettingsMissing && SaveMissing;

    public static BootstrapServerState FromPacket(ServerBootstrapPacket packet) =>
        new(packet.bootstrap, packet.settingsMissing, packet.saveMissing, packet.rules, packet.refusal ?? "");
}