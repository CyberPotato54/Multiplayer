using System;
using System.Collections.Generic;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// Helpers for the guard postfixes in this folder. The table itself is Multiplayer.Common.UnsafeActionTable. Every
    /// guard runs only in the interface of a multiplayer game and only changes what is drawn and clicked.
    /// </summary>
    public static class UnsafeActions
    {
        /// <summary>The server's allowUnsafeActions as the world holds it. The server's UnsafeActions command sets it
        /// at each join and at a live reload, so every client reads the same value at the same tick.</summary>
        public static bool Allowed => Multiplayer.GameComp?.unsafeActionsAllowed == true;

        /// <summary>
        /// Called by a cancel point that skips an action the server does not allow. It logs, shows the guard's tooltip
        /// and returns false, so a Harmony prefix can return it. It changes no simulation state and draws no random number.
        /// </summary>
        public static bool Cancel(string id)
        {
            Log.Message($"Unsafe action {id} was cancelled: the server does not allow it.");
            Messages.Message(UnsafeActionTable.TooltipOf(id), MessageTypeDefOf.RejectInput, historical: false);
            return false;
        }

        /// <summary>Disables each gizmo that matches with the tooltip as its reason, as vanilla's Gizmo.Disable does.</summary>
        public static IEnumerable<Gizmo> Disabled(IEnumerable<Gizmo> gizmos, Func<Gizmo, bool> which, string tooltip)
        {
            foreach (var gizmo in gizmos)
            {
                if (which(gizmo)) gizmo.Disable(tooltip);
                yield return gizmo;
            }
        }

        /// <summary>
        /// Replaces each live option that matches with a dead one, "label: tooltip", which is vanilla's own shape of a
        /// disabled float menu option. A dead option stays as it is.
        /// </summary>
        public static IEnumerable<FloatMenuOption> Dead(IEnumerable<FloatMenuOption> options,
            Func<FloatMenuOption, bool> which, string tooltip)
        {
            foreach (var option in options)
            {
                if (option.action != null && which(option))
                    yield return new FloatMenuOption(option.Label + ": " + tooltip, null);
                else
                    yield return option;
            }
        }

        // MONO-AWAKEN. The rule plan-L2 shares in its "Interface for L6"; these three are the only lines of this folder
        // that read vanilla state.

        /// <summary>
        /// True while the monolith's next level is void awakening. Without the Anomaly DLC NextLevelDef and
        /// MonolithLevelDefOf.VoidAwakened can both be null, and that is not a match.
        /// </summary>
        public static bool NextIsVoidAwakening =>
            Find.Anomaly?.NextLevelDef is { } next && next == MonolithLevelDefOf.VoidAwakened;

        /// <summary>
        /// The Activate command of Building_VoidMonolith.GetGizmos: a Command_Action with the monolith's UIIcon
        /// (decompile Building_VoidMonolith.cs:125-134, :654-665) that vanilla has not disabled already, so vanilla's
        /// own reason stays.
        /// </summary>
        public static bool IsActivateGizmo(Gizmo gizmo, Building_VoidMonolith monolith) =>
            gizmo.GetType() == typeof(Command_Action) && ((Command_Action)gizmo).icon == monolith.UIIcon &&
            !gizmo.Disabled;

        /// <summary>The label of the live Activate option, vanilla's own expression (Building_VoidMonolith.cs:729-732),
        /// trimmed at the end as FloatMenuOption's Label setter trims it (FloatMenuOption.cs:117), so a translation
        /// that ends in a space is still greyed out (A248).</summary>
        public static string ActivateOptionLabel(Building_VoidMonolith monolith) =>
            ((string)Find.Anomaly.LevelDef.activateFloatMenuText.Formatted(monolith.Label).CapitalizeFirst()).TrimEnd();
    }
}
