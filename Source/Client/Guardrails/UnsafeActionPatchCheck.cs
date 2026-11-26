using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Common;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// The startup check of the cancel points. A cancel patch that fails to apply is caught by the patch loop and logged
    /// as a FAIL line among others. Without it this game would run an action that the other games cancel. After the
    /// annotated patches, this check reads Harmony's patch info and logs one error that names every cancel class of
    /// UnsafeActionTable without its patch (the decision is UnsafeActionTable.CancelsNotInPlace).
    /// </summary>
    public static class UnsafeActionPatchCheck
    {
        public static void Run(Harmony harmony, Assembly client)
        {
            var missing = UnsafeActionTable.CancelsNotInPlace(PatchOwners(harmony), PlainClasses(client));
            var error = UnsafeActionTable.CancelsNotInPlaceError(missing);
            if (error != null) Log.Error(error);
        }

        // The classes that declare an applied prefix, postfix, transpiler or finalizer of this Harmony instance.
        private static HashSet<string> PatchOwners(Harmony harmony)
        {
            var owners = new HashSet<string>();
            foreach (var method in harmony.GetPatchedMethods())
            {
                var info = Harmony.GetPatchInfo(method);
                if (info == null) continue;
                foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                {
                    var owner = patch.PatchMethod?.DeclaringType;
                    if (patch.owner == harmony.Id && owner != null) owners.Add(owner.Name);
                }
            }
            return owners;
        }

        // The client's classes without a HarmonyPatch attribute.
        private static HashSet<string> PlainClasses(Assembly client) =>
            new(client.GetTypes().Where(t => t.IsClass && !t.IsDefined(typeof(HarmonyPatch), false)).Select(t => t.Name));
    }
}
