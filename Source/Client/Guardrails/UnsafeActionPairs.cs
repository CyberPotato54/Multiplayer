using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// A guard (the greyed button) and its cancel (the refusal in the command) agree only while both are in place. A pair
    /// is all or nothing: Resolve looks up every method the pair's classes patch, and when one is gone or cannot take the
    /// patch's parameters, it logs one error that names the pair and what is missing and answers false. Each class of the
    /// pair returns that one answer from its Prepare, so either the button is greyed and the command refuses, or neither
    /// does (0.1.2's behavior, loudly). The answer is a property of the installed game and mods, the same on every PC that
    /// runs the same build.
    /// </summary>
    internal static class UnsafeActionPairs
    {
        /// <summary>One thing a pair patches: its name for the error, and the method or null when it is gone.</summary>
        internal readonly struct Target
        {
            internal readonly string What;
            internal readonly Func<MethodBase> Find;
            internal readonly string[] Parameters;

            internal Target(string what, Func<MethodBase> find, params string[] parameters)
            {
                What = what;
                Find = find;
                Parameters = parameters;
            }
        }

        internal static bool Resolve(string id, params Target[] targets)
        {
            var missing = new List<string>();
            foreach (var target in targets)
            {
                try
                {
                    var method = target.Find();
                    if (method == null)
                    {
                        missing.Add(target.What);
                        continue;
                    }

                    var names = method.GetParameters().Select(p => p.Name).ToList();
                    foreach (var parameter in target.Parameters)
                        if (!names.Contains(parameter))
                            missing.Add($"{target.What} (parameter {parameter})");
                }
                catch (Exception)
                {
                    missing.Add(target.What);
                }
            }

            if (missing.Count == 0) return true;

            Log.Error($"{id}: the guard and its cancel are both off because the game has no {string.Join(", ", missing)}. " +
                      "Was the game changed? The action is neither greyed out nor refused.");
            return false;
        }
    }
}
