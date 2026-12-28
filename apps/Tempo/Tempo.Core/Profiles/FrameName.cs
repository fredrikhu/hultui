using System.Text;

namespace Tempo.Core.Profiles;

/// <summary>
/// A .NET frame's name in parts. TraceEvent names a method
/// <c>module!Namespace.Type.Method(signature)</c> (plan 23 §4.2):
/// <c>bench!TraceRead.Bench.Hasher`1[System.Int32].Mix(!!0,int32)</c>. The type's generic
/// arguments are there, the method's own are not (<c>!!0</c>), and shared generic code shows
/// <c>System.__Canon</c>. A name in another form (another tool's, a pseudo-frame) is all
/// <see cref="Method"/>.
/// </summary>
public sealed record FrameName(string? Module, string? Namespace, string? Type, string Method, string? Signature)
{
    /// <summary>
    /// The type and method as a person writes them, without the namespace and signature, generic
    /// arguments in angle brackets by their short names: <c>Hasher&lt;Int32&gt;.Mix</c>.
    /// </summary>
    public string ShortName => Type is null ? Method : $"{ShortType(Type)}.{Method}";

    public static FrameName Parse(string name)
    {
        // A .NET frame has its module first; anything else (another tool's frame, a pseudo-frame,
        // "?!?" for one TraceEvent could not resolve) is a name and nothing more.
        int bang = name.IndexOf('!');
        int firstParen = name.IndexOf('(');
        if (name == "?!?" || bang <= 0 || bang == name.Length - 1 || (firstParen >= 0 && firstParen < bang))
            return new FrameName(null, null, null, name, null);
        string module = NormalizeModule(name[..bang]);
        string rest = name[(bang + 1)..];

        string? signature = null;
        if (rest.EndsWith(')') && Open(rest, rest.Length - 1) is int open and > 0)
        {
            signature = rest[(open + 1)..^1];
            rest = rest[..open];
        }

        int dot = LastDot(rest);
        if (dot <= 0) return new FrameName(module, null, null, rest, signature);
        // ".ctor" and ".cctor": the method's own dot is not the type's.
        if (rest[dot - 1] == '.') dot--;
        string type = rest[..dot], method = rest[(dot + 1)..];
        int nsDot = LastDot(type);
        return nsDot <= 0
            ? new FrameName(module, null, type, method, signature)
            : new FrameName(module, type[..nsDot], type[(nsDot + 1)..], method, signature);
    }

    /// <summary>The module as one name whichever converter wrote it: dotnet-trace 9's says
    /// <c>System.Private.CoreLib.il</c> where TraceEvent 3.2 and 4.0 say <c>System.Private.CoreLib</c>.</summary>
    public static string NormalizeModule(string module) =>
        module.EndsWith(".il", StringComparison.OrdinalIgnoreCase) ? module[..^3]
        : module.EndsWith(".ni", StringComparison.OrdinalIgnoreCase) ? module[..^3]
        : module;

    /// <summary>Where the parenthesis closing at <paramref name="close"/> opens.</summary>
    private static int? Open(string s, int close)
    {
        int depth = 0;
        for (int i = close; i >= 0; i--)
        {
            if (s[i] == ')') depth++;
            else if (s[i] == '(' && --depth == 0) return i;
        }
        return null;
    }

    /// <summary>The last dot outside generic arguments' brackets.</summary>
    private static int LastDot(string s)
    {
        int depth = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            char c = s[i];
            if (c is ']' or '>') depth++;
            else if (c is '[' or '<') depth--;
            else if (c == '.' && depth == 0) return i;
        }
        return -1;
    }

    /// <summary><c>Hasher&lt;Int32&gt;</c> from <c>Hasher`1[System.Int32]</c>: arities dropped,
    /// arguments by their last name.</summary>
    internal static string ShortType(string type)
    {
        string head = type;
        string? args = null;
        if (type.EndsWith(']'))
        {
            int depth = 0;
            for (int i = type.Length - 1; i >= 0; i--)
            {
                if (type[i] == ']') depth++;
                else if (type[i] == '[' && --depth == 0)
                {
                    if (i > 0) (head, args) = (type[..i], type[(i + 1)..^1]);
                    break;
                }
            }
        }
        var sb = new StringBuilder(head.Length + 16);
        for (int i = 0; i < head.Length; i++)
        {
            if (head[i] == '`')
            {
                while (i + 1 < head.Length && char.IsAsciiDigit(head[i + 1])) i++;
                continue;
            }
            sb.Append(head[i]);
        }
        if (args is null) return sb.ToString();
        sb.Append('<');
        var parts = Split(args);
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            string arg = parts[i].Trim();
            int dot = LastDot(arg);
            sb.Append(ShortType(dot >= 0 ? arg[(dot + 1)..] : arg));
        }
        return sb.Append('>').ToString();
    }

    /// <summary>Generic arguments split at their top-level commas.</summary>
    private static List<string> Split(string s)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '[' or '<') depth++;
            else if (c is ']' or '>') depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(s[start..i]);
                start = i + 1;
            }
        }
        parts.Add(s[start..]);
        return parts;
    }

    public override string ToString() => ShortName;
}
