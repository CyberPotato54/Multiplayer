using Multiplayer.Client.Util;
using Multiplayer.Common.Accounts.Client;

namespace Multiplayer.Client
{
    /// <summary>Holds the one login policy of the game's lifetime and the name an accepted login should keep.</summary>
    public static class SavedLogins
    {
        private static ClientLoginPolicy policy;

        /// <summary>The name a login window sent when the player changed it. Null when the name stayed as it was.</summary>
        public static string PendingName;

        // Windows encrypts the saved passwords and device keys with DPAPI for this user. Linux and macOS keep them as
        // text in a file only its owner can read (mode 600).
        public static ClientLoginPolicy Policy => policy ??= new ClientLoginPolicy(CreateStore());

        private static SavedLoginStore CreateStore()
        {
            UnixOwnerOnly.failed = () =>
                MpLog.Warn($"Could not make {SavedLoginStore.FileName} readable by its owner only.");
            return new SavedLoginStore(MpUtil.RwDataFile(SavedLoginStore.FileName),
                writeFailed: type => MpLog.Warn(type == SavedLoginStore.NotProtectedReport
                    ? $"Could not encrypt a saved password or key. {SavedLoginStore.FileName} was saved without it."
                    : $"Could not save {SavedLoginStore.FileName}: {type}."),
                protector: SavedLoginProtection.Protector,
                restrictToOwner: SavedLoginProtection.RestrictToOwner);
        }

        /// <summary>Called when the server accepted the login: stores a changed name as the player's name.</summary>
        public static void ApplyPendingName()
        {
            var name = PendingName;
            PendingName = null;
            ApplyName(name);
        }

        /// <summary>Makes a name from the login window the player's name. Null or the current name changes nothing.</summary>
        public static void ApplyName(string name)
        {
            if (name == null || name == Multiplayer.username) return;

            Multiplayer.username = name;
            if (Multiplayer.settings != null)
                Multiplayer.settings.username = name;
        }
    }
}
