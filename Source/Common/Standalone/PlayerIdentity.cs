using System;

namespace Multiplayer.Common;

/// <summary>
/// Who a login is. The name comes from the username of the connection; Verified says whether the login proved it
/// (a plan fills that in, F0 always gives false). Admin is changed by the plan that owns the admin list.
/// </summary>
public sealed class PlayerIdentity
{
    public PlayerIdentity(string name, bool verified, bool admin)
    {
        Name = name;
        Key = name.ToLowerInvariant();
        Verified = verified;
        Admin = admin;
    }

    /// <summary>The name in lower case, for comparisons.</summary>
    public string Key { get; }

    public string Name { get; }
    public bool Verified { get; }
    public bool Admin { get; set; }
}
