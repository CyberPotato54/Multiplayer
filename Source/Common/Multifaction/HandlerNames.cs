using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The names the handler list hash reads. They come from namespaces and type names only, never from an assembly
/// name or a version, so two builds of the same source give the same text.
/// </summary>
public static class HandlerNames
{
    public const string Category = "SyncHandlers";

    /// <summary>
    /// Namespace and name, nested types joined by '/', generic arguments in angle brackets separated by ',' with no
    /// space, arrays as "T[]", by-ref as "T&amp;". Null gives "".
    /// </summary>
    public static string TypeName(Type? type)
    {
        if (type == null) return "";

        var sb = new StringBuilder();
        Append(sb, type);
        return sb.ToString();
    }

    public static HandlerEntry Entry(int position, string kind, Type? declaringType, string member,
        IEnumerable<Type?> argumentTypes) =>
        new(position, kind, TypeName(declaringType), member, argumentTypes.Select(TypeName).ToList());

    public static SyncSimpleEntry SyncSimple(Type type, IEnumerable<string> fieldNames) =>
        new(TypeName(type), fieldNames.ToList());

    private static void Append(StringBuilder sb, Type type) => Append(sb, type, null);

    // closedArguments names the arguments of a generic declaring type: Type.DeclaringType gives the open definition, so
    // the nested type passes its own leading arguments for it.
    private static void Append(StringBuilder sb, Type type, Type[]? closedArguments)
    {
        if (type.IsByRef)
        {
            Append(sb, type.GetElementType()!);
            sb.Append('&');
            return;
        }

        if (type.IsArray)
        {
            Append(sb, type.GetElementType()!);
            sb.Append('[').Append(',', type.GetArrayRank() - 1).Append(']');
            return;
        }

        if (type.IsPointer)
        {
            Append(sb, type.GetElementType()!);
            sb.Append('*');
            return;
        }

        if (type.IsGenericParameter)
        {
            sb.Append(type.Name);
            return;
        }

        var arguments = closedArguments ?? (type.IsGenericType ? type.GetGenericArguments() : Type.EmptyTypes);
        var ownArguments = arguments.Length;

        if (type.IsNested)
        {
            var declaring = type.DeclaringType!;
            var declaringCount = declaring.IsGenericType ? declaring.GetGenericArguments().Length : 0;
            Append(sb, declaring, declaringCount > 0 ? arguments.Take(declaringCount).ToArray() : null);
            sb.Append('/');
            ownArguments = arguments.Length - declaringCount;
        }
        else if (!string.IsNullOrEmpty(type.Namespace))
        {
            sb.Append(type.Namespace).Append('.');
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        sb.Append(tick >= 0 ? name.Substring(0, tick) : name);

        if (ownArguments > 0)
        {
            sb.Append('<');
            for (var i = arguments.Length - ownArguments; i < arguments.Length; i++)
            {
                if (i > arguments.Length - ownArguments) sb.Append(',');
                Append(sb, arguments[i]);
            }
            sb.Append('>');
        }
    }
}
