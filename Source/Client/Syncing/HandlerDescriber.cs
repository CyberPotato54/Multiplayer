#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Common.Multifaction;

namespace Multiplayer.Client;

/// <summary>
/// Turns the registered sync handlers and the synced record types into the plain entries that
/// <see cref="HandlerListHash"/> reads.
/// </summary>
internal static class HandlerDescriber
{
    /// <summary>One entry per handler in list order. The position is the index, which is the syncId after PostInitHandlers.</summary>
    public static IReadOnlyList<HandlerEntry> Entries(IReadOnlyList<SyncHandler> handlers)
    {
        var entries = new List<HandlerEntry>(handlers.Count);
        for (var i = 0; i < handlers.Count; i++)
            entries.Add(Describe(i, handlers[i]));
        return entries;
    }

    /// <summary>One entry per ISyncSimple type, field names in AccessTools.GetDeclaredFields order.</summary>
    public static IReadOnlyList<SyncSimpleEntry> SyncSimples(IEnumerable<Type> types) =>
        types.Select(t => HandlerNames.SyncSimple(t, AccessTools.GetDeclaredFields(t).Select(f => f.Name))).ToList();

    private static HandlerEntry Describe(int position, SyncHandler handler)
    {
        switch (handler)
        {
            // SyncDelegate derives from SyncMethod, so it is tested first.
            case SyncDelegate d:
                return HandlerNames.Entry(position, "SyncDelegate", d.method.DeclaringType, d.method.Name,
                    ArgumentTypes(d));
            case SyncMethod m:
                return HandlerNames.Entry(position, "SyncMethod", m.method.DeclaringType, m.method.Name,
                    ArgumentTypes(m));
            case SyncField f:
                return HandlerNames.Entry(position, "SyncField", f.targetType, f.memberPath, [f.fieldType.type]);
        }

        var type = handler.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(SyncAction<,,,>))
        {
            var func = (Delegate?)AccessTools.Field(type, "func")?.GetValue(handler);
            return HandlerNames.Entry(position, "SyncAction", func?.Method.DeclaringType, func?.Method.Name ?? "",
                type.GetGenericArguments());
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        return HandlerNames.Entry(position, tick >= 0 ? name.Substring(0, tick) : name, null,
            handler.ToString() ?? "", []);
    }

    private static IEnumerable<Type?> ArgumentTypes(SyncMethod method) =>
        (method.argTypes ?? []).Select(t => t.type);
}
