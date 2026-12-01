#nullable enable
using System;
using System.IO;
using Multiplayer.Common.Presence;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The player's local memory file of one server and account (the file model of ServerMemoryFile). It lives in the cache
/// folder, is named by a hash, and is never sent anywhere. A read or write that fails is logged once and gives an empty
/// memory or no file; it never breaks the game.
/// </summary>
public static class MemoryStore
{
    private const int FailedKey = 0x4D530001;

    /// <summary>The key of the current server and account, or null before the session knows its connection.</summary>
    public static string? CurrentKey()
    {
        var connect = Multiplayer.session?.connector?.GetConnectionString();
        var user = Multiplayer.username;
        if (string.IsNullOrEmpty(connect) || string.IsNullOrEmpty(user)) return null;
        return ServerMemoryKey.Of(connect!, user);
    }

    // The viewer's own colony, which the bound keeps longest. -1 before the game knows it.
    private static int OwnFactionId()
    {
        try
        {
            return Multiplayer.Client != null && Multiplayer.game != null ? Multiplayer.RealPlayerFaction?.loadID ?? -1 : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    public static string PathOf(string key) => Path.Combine(Multiplayer.CacheDir, "memory-" + key + ".txt");

    public static ServerMemory Load(string? key)
    {
        if (key == null) return new ServerMemory();
        try
        {
            var path = PathOf(key);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > ServerMemoryFile.MaxBytes * 4) return new ServerMemory();
            return ServerMemoryFile.Parse(File.ReadAllText(path));
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Reading the local memory file failed: {e.Message}", FailedKey);
            return new ServerMemory();
        }
    }

    /// <summary>Reads the memory of the current server and account, lets the action change it, and writes it back.</summary>
    public static void Update(Action<ServerMemory> change)
    {
        var key = CurrentKey();
        if (key == null) return;
        var memory = Load(key);
        change(memory);
        Save(key, memory);
    }

    public static void Save(string? key, ServerMemory memory)
    {
        if (key == null) return;
        try
        {
            var path = PathOf(key);
            var temp = path + ".tmp";
            File.WriteAllText(temp, AwayRules.WriteBounded(memory, OwnFactionId()));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Writing the local memory file failed: {e.Message}", FailedKey + 1);
        }
    }
}
