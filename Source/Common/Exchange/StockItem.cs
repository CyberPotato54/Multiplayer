namespace Multiplayer.Common.Exchange;

/// <summary>One spawned item on a trade beacon cell, as plain values. It holds no market value (spec rule 8).</summary>
/// <param name="ThingId">thingIDNumber of the spawned thing (the outer thing when minified).</param>
/// <param name="DefName">Def name of the inner thing when minified.</param>
/// <param name="StuffDefName">Null when the thing has no stuff.</param>
/// <param name="Label">The thing label of the inner thing for one item: no quality, no count.</param>
/// <param name="Quality">The quality category as an int, 0 to 6; -1 when the thing has no quality.</param>
/// <param name="HitPoints">0 when MaxHitPoints is 0.</param>
/// <param name="MaxHitPoints">0 when the def does not use hit points.</param>
/// <param name="Count">stackCount of the spawned thing.</param>
/// <param name="Minified">True when the thing is a minified building.</param>
/// <param name="Forbidden">Forbidden for the colony that owns the beacon.</param>
public sealed record StockItem(
    int ThingId,
    string DefName,
    string? StuffDefName,
    string Label,
    int Quality,
    int HitPoints,
    int MaxHitPoints,
    int Count,
    bool Minified,
    bool Forbidden);
