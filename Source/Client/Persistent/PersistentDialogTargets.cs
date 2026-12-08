#nullable enable
using System;
using System.Linq;
using Verse;

namespace Multiplayer.Client
{
    /// <summary>The kind of the object a persistent dialog option's delegate is bound to.</summary>
    public enum PersistentTargetKind
    {
        /// <summary>A compiler generated closure or lambda class: saved with its fields, rebuilt on load.</summary>
        Closure,

        /// <summary>A <see cref="ILoadReferenceable"/> (a thing, a pawn, a faction): saved by reference.</summary>
        Reference,

        /// <summary>A <see cref="ThingComp"/>: saved as its parent thing plus its type name (<see cref="PersistentDialogTargets.CompMode"/>).</summary>
        Comp,

        /// <summary>Anything else; the saved dialog cannot load it (as before).</summary>
        Other
    }

    /// <summary>
    /// What a persistent dialog saves of an option delegate's target. v0.1.2 saved the target and every declared field of
    /// it, and the plain object mode it used for a target or a field of no other kind has a loader only for a compiler
    /// generated closure (FieldSave.ExposeData throws for any other type).
    /// The bytes change for a dialog with a delegate target that is not a closure and is either a comp (the new
    /// <see cref="CompMode"/> without fields, where the target was a plain object with its fields), or a thing that declares
    /// a field of a type with no loader (<see cref="SavesFields"/> false: the thing by reference only). Only the fields the
    /// target's own class declares count. In the game's code (1.6.4871) that is the monolith level dialog's "View quest"
    /// option (a thing target with effecter fields) and the comps CompVoidNode and CompCerebrexCore (the node's choice dialog
    /// and CompCerebrexCore.OpenDialog). A closure target keeps its bytes whatever it holds (the monolith's research, codex
    /// and Investigate dialogs, quest parts, faction dialogs, trades, the grav engine quest dialog), except that a field of
    /// a closure typed as a comp is now saved as <see cref="CompMode"/> instead of a plain object; a golden test pins the
    /// closure.
    /// </summary>
    public static class PersistentDialogTargets
    {
        /// <summary>The save mode of a comp target: the comp's parent thing by reference plus the comp's type name.</summary>
        public const LookMode CompMode = (LookMode)102;

        public static PersistentTargetKind Kind(object target)
        {
            if (target.GetType().IsCompilerGenerated()) return PersistentTargetKind.Closure;
            if (target is ILoadReferenceable) return PersistentTargetKind.Reference;
            if (target is ThingComp) return PersistentTargetKind.Comp;
            return PersistentTargetKind.Other;
        }

        /// <summary>
        /// Whether the save of a value of this type would be a plain object that is not a closure: the one save mode that has
        /// no loader. Mirrors the order of the mode choice in the dialog's FieldSave (everything before the plain object
        /// mode), so it is true only for what 0.1.2 wrote and could not read back.
        /// </summary>
        public static bool IsUnloadablePlain(Type type) =>
            !type.IsCompilerGenerated()
            && !typeof(Delegate).IsAssignableFrom(type)
            && !ParseHelper.HandlesType(type)
            && !typeof(Def).IsAssignableFrom(type)
            && !typeof(ILoadReferenceable).IsAssignableFrom(type)
            && !typeof(IExposable).IsAssignableFrom(type);

        /// <summary>
        /// Whether the declared fields of a delegate's target go into the saved dialog. True for a closure, and for a target
        /// whose every declared field 0.1.2 could save and load, so those saves keep their bytes. False for a target that is
        /// itself unloadable (a comp saves as <see cref="CompMode"/> without fields) and for a thing or comp with a field of a
        /// plain type that has no loader, such as an effecter: the target alone is saved, by reference.
        /// </summary>
        public static bool SavesFields(Type target)
        {
            if (target.IsCompilerGenerated()) return true;
            if (IsUnloadablePlain(target)) return false;

            return !target.GetDeclaredInstanceFields()
                .Any(f => !f.FieldType.IsCompilerGenerated() && IsUnloadablePlain(f.FieldType));
        }

        /// <summary>Whether a value of this declared type saves as <see cref="CompMode"/> when it would otherwise be a plain object.</summary>
        public static bool IsComp(Type type) => typeof(ThingComp).IsAssignableFrom(type);

        /// <summary>The comp of the parent thing with this full type name, or null when there is none.</summary>
        public static ThingComp? FindComp(ThingWithComps? parent, string? typeName)
        {
            if (parent == null || typeName == null) return null;
            return parent.AllComps.FirstOrDefault(c => c.GetType().FullName == typeName);
        }
    }
}
