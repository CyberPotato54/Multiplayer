using System.Collections.Generic;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rules of the growth vat row (R-BIO-VAT: a child in a growth vat has no map position, so the growth moment session must read
/// the pawn's MapHeld, which the v0.1.0 fix does; the row proves it with a real vat and a real child). The read keys `vat-state` and
/// `vat-occupied` read the vat; the verb `vat-enter` makes the child enter it.
/// </summary>
public static class VatRows
{
    /// <summary>The reading of `vat-state`: `none` for a thing that is no growth vat; `unpowered` for a vat without power (it accepts no pawn and
    /// does not work); `empty`; else `occupied:<pawn id>`, the pawn the vat holds.</summary>
    public static string StateText(bool found, bool powered, int? occupant) =>
        !found ? "none" : !powered ? "unpowered" : occupant == null ? "empty" : "occupied:" + occupant.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The reading of `vat-occupied`: `1` when the vat holds a pawn, else `0` (a vat that is missing or unpowered holds none that
    /// the row can rest on). A row keeps it (`*>entered`) once the child entered and compares the growth session with it, so a child
    /// that never entered expects no session and the leg precondition says why.</summary>
    public static string OccupiedText(bool found, int? occupant) => found && occupant != null ? "1" : "0";

    /// <summary>The reason `vat-enter` sent nothing: `no-vat`, `no-pawn` or the vat's own reason for refusing the pawn as one token
    /// (`cannot-enter:nopower`).</summary>
    public const string Ok = "ok", NoVat = "no-vat", NoPawn = "no-pawn";

    public static string CannotEnter(string reason) => "cannot-enter" + OrbitRows.CannotLaunch(reason).Substring("cannot-launch".Length);

    /// <summary>The reason the arguments of vat-enter (a pawn id and a vat id, each a number or a $name) are refused, or null.</summary>
    public static string? CheckEnter(IReadOnlyList<string> args)
    {
        const string verb = "vat-enter";
        if (args.Count != 2)
            return $"{verb} takes 2 arguments, got {args.Count}";
        if (!DlcChecks.IdOrName(args[0]))
            return $"{verb}: the pawn must be a thing id or a $name, got '{args[0]}'";
        if (!DlcChecks.IdOrName(args[1]))
            return $"{verb}: the vat must be a thing id or a $name, got '{args[1]}'";
        return null;
    }
}
