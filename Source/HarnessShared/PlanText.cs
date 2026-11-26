using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>Writes a plan as the text PlanParser reads, and substitutes the plan variables of Part C.</summary>
public static class PlanText
{
    /// <summary>A name starts with a lower case letter, a digit or a hyphen and goes on with letters, digits and
    /// hyphens. The first character keeps a capital after a dollar sign ($Bad) out of the grammar; the capitals after
    /// it let the scenario names read as they do in the plans ($aFaction, $bMap, $pod1Allowed).</summary>
    public static bool IsBindName(string s)
    {
        if (s.Length == 0)
            return false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var lower = c >= 'a' && c <= 'z';
            var digit = c >= '0' && c <= '9';
            if (!(lower || digit || c == '-' || i > 0 && c >= 'A' && c <= 'Z'))
                return false;
        }
        return true;
    }

    /// <summary>Replaces every $name in the argument with its bound value. A dollar sign that no name follows stays.
    /// An unbound name throws KeyNotFoundException that names it.</summary>
    public static string Substitute(string arg, IReadOnlyDictionary<string, string> binds)
    {
        if (arg.IndexOf('$') < 0)
            return arg;
        var sb = new StringBuilder();
        var i = 0;
        while (i < arg.Length)
        {
            var c = arg[i];
            if (c != '$')
            {
                sb.Append(c);
                i++;
                continue;
            }
            var end = i + 1;
            while (end < arg.Length && IsBindName(arg.Substring(i + 1, end - i)))
                end++;
            if (end == i + 1)
            {
                sb.Append(c);
                i++;
                continue;
            }
            var name = arg.Substring(i + 1, end - i - 1);
            if (!binds.TryGetValue(name, out var value))
                throw new KeyNotFoundException($"unbound variable ${name}");
            sb.Append(value);
            i = end;
        }
        return sb.ToString();
    }

    public static string Format(Plan plan)
    {
        var sb = new StringBuilder();
        sb.Append("role = ").Append(plan.Role).Append('\n');
        sb.Append("events = ").Append(plan.EventsPath).Append('\n');
        if (plan.DigestPath != null)
        {
            sb.Append("digest = ").Append(plan.DigestPath).Append('\n');
            if (plan.Sample > 0)
                sb.Append("sample = ").Append(plan.Sample).Append('\n');
        }
        foreach (var s in plan.Steps)
        {
            sb.Append("when ").Append(s.Condition).Append(" do ").Append(s.Verb);
            foreach (var a in s.Args)
                sb.Append(' ').Append(a);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
