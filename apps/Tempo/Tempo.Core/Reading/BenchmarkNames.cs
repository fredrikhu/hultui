using System.Text;

namespace Tempo.Core.Reading;

/// <summary>
/// The parameters and the job of a BenchmarkDotNet case, from the names its report gives it. The
/// report's <c>Parameters</c> field (<c>N=100&amp;Label=b c</c>) is not escaped, so a value with
/// <c>&amp;</c> or <c>=</c> in it cannot be split back; <c>FullName</c>
/// (<c>Ns.Type.Sum(N: 100, Label: "b c")</c>) quotes strings, so the parameters are read from it.
/// The job appears only in <c>DisplayInfo</c> (<c>Type.Sum: ShortRun(…) [N=100, Label=b c]</c>).
/// </summary>
internal static class BenchmarkNames
{
    /// <summary>The parameters in <paramref name="fullName"/>'s parentheses, or, where it has none,
    /// the <c>Parameters</c> field split at <c>&amp;</c> and <c>=</c>.</summary>
    public static List<Parameter> Parameters(string? fullName, string? ns, string? type, string? method, string? field)
    {
        if (fullName is not null && Inner(fullName, ns, type, method) is { } inner)
            return Split(inner);
        var result = new List<Parameter>();
        if (string.IsNullOrEmpty(field)) return result;
        foreach (var pair in field.Split('&'))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0) result.Add(new Parameter(pair[..eq], pair[(eq + 1)..]));
        }
        return result;
    }

    /// <summary>What is between the parentheses that end <paramref name="fullName"/>, or null.</summary>
    private static string? Inner(string fullName, string? ns, string? type, string? method)
    {
        if (!fullName.EndsWith(')')) return null;
        string prefix = string.Join('.', new[] { ns, type, method }.Where(p => !string.IsNullOrEmpty(p)));
        int open = prefix.Length > 0 && fullName.StartsWith(prefix + "(", StringComparison.Ordinal)
            ? prefix.Length
            : fullName.IndexOf('(');
        return open < 0 ? null : fullName[(open + 1)..^1];
    }

    /// <summary>
    /// <c>N: 100, Label: "b, c"</c> into its parameters: split at the commas outside quotes and
    /// brackets, then at the first <c>": "</c>. A piece with no name of its own (a value that had a
    /// bare comma in it) is put back on the one before.
    /// </summary>
    private static List<Parameter> Split(string inner)
    {
        var result = new List<Parameter>();
        foreach (var piece in TopLevel(inner))
        {
            int colon = piece.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && IsIdentifier(piece.AsSpan(0, colon)))
                result.Add(new Parameter(piece[..colon], Unquote(piece[(colon + 2)..])));
            else if (result.Count > 0)
                result[^1] = result[^1] with { Value = result[^1].Value + ", " + piece };
            else if (piece.Length > 0)
                result.Add(new Parameter("", Unquote(piece)));
        }
        return result;
    }

    private static IEnumerable<string> TopLevel(string s)
    {
        int depth = 0, start = 0;
        char quote = '\0';
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0')
            {
                if (c == '\\') i++;
                else if (c == quote) quote = '\0';
                continue;
            }
            switch (c)
            {
                case '"' or '\'': quote = c; break;
                case '(' or '[' or '{' or '<': depth++; break;
                case ')' or ']' or '}' or '>': depth = Math.Max(0, depth - 1); break;
                case ',' when depth == 0:
                    yield return s[start..i].Trim();
                    start = i + 1;
                    break;
            }
        }
        if (start < s.Length) yield return s[start..].Trim();
    }

    private static bool IsIdentifier(ReadOnlySpan<char> s)
    {
        if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
        foreach (char c in s)
            if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
        return true;
    }

    /// <summary>A string value without its quotes and escapes (<c>"b \"c\""</c> is <c>b "c"</c>);
    /// anything else as written.</summary>
    private static string Unquote(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"') return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 1; i < value.Length - 1; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length - 1)
            {
                char n = value[++i];
                sb.Append(n switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => n });
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The job in <paramref name="displayInfo"/>: what follows <c>Type.Method: </c>, without the
    /// parameters in brackets at its end. Null when there is no display info.
    /// </summary>
    public static string? Job(string? displayInfo, string? type, string? methodTitle, string? method, bool hasParameters)
    {
        if (string.IsNullOrEmpty(displayInfo)) return null;
        int start = -1;
        foreach (var m in new[] { methodTitle, method })
        {
            if (string.IsNullOrEmpty(m)) continue;
            string prefix = $"{type}.{m}: ";
            if (displayInfo.StartsWith(prefix, StringComparison.Ordinal)) { start = prefix.Length; break; }
        }
        if (start < 0)
        {
            int colon = displayInfo.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0) return null;
            start = colon + 2;
        }
        string job = displayInfo[start..];
        if (hasParameters && job.EndsWith(']') && OpeningBracket(job) is > 0 and var open)
            job = job[..open];
        job = job.Trim();
        return job.Length == 0 ? null : job;
    }

    /// <summary>Where the <c>[</c> matching the last <c>]</c> is.</summary>
    private static int OpeningBracket(string s)
    {
        int depth = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            if (s[i] == ']') depth++;
            else if (s[i] == '[' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>A method title without the quotes BenchmarkDotNet puts round a description.</summary>
    public static string Title(string? methodTitle, string? method)
    {
        string t = string.IsNullOrEmpty(methodTitle) ? method ?? "" : methodTitle;
        return t.Length >= 2 && t[0] == '\'' && t[^1] == '\'' ? t[1..^1] : t;
    }
}
