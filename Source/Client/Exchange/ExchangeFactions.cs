#nullable enable
using Multiplayer.Client.Factions;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Exchange;

/// <summary>The multifaction questions of the exchange code. It reads only; it pushes no faction context.</summary>
public static class ExchangeFactions
{
    public static bool IsReal(Faction? f) => PlayerFactions.IsReal(f);

    // Stand-in until multifaction's PlayerDiplomacy.CanExchange exists. A missing relation logs nothing (allowNull).
    public static bool CanExchange(Faction? a, Faction? b) =>
        IsReal(a) && IsReal(b) && a != b && !a!.temporary && !b!.temporary
        && a.RelationWith(b, allowNull: true)?.kind != FactionRelationKind.Hostile;

    public static string NameOf(Faction f) => f.Name;
}
