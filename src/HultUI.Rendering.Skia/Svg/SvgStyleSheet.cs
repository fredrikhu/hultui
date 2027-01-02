namespace HultUI.Rendering.Skia.Svg;

/// <summary>
/// The CSS of an SVG file, as far as drawing programs write it: rules for names, classes, ids, attributes and
/// what is inside what. A selector it does not know matches nothing.
/// </summary>
internal sealed class SvgStyleSheet
{
    private sealed record Part(string? Name, string? Id, string[] Classes, (string Name, char How, string Value)[] Attributes,
        string[] States, char Before);

    private sealed record Rule(Part[] Parts, int Weight, int Order, List<(string Name, string Value, bool Important)> Says);

    private readonly List<Rule> _rules = [];

    public static SvgStyleSheet Parse(List<string> texts)
    {
        var sheet = new SvgStyleSheet();
        foreach (var text in texts) sheet.Add(WithoutComments(text));
        // The more exact rule wins, and of two alike the later.
        sheet._rules.Sort(static (a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.Order.CompareTo(b.Order));
        return sheet;
    }

    /// <summary>What the sheet and the element's own style attribute say of it; null for nothing.</summary>
    public Dictionary<string, string>? For(SvgNode node)
    {
        Dictionary<string, string>? said = null;
        List<(string Name, string Value)>? important = null;
        foreach (var rule in _rules)
            if (Matches(rule.Parts, rule.Parts.Length - 1, node))
                Take(rule.Says);
        if (node.Attribute("style") is { } style) Take(Declarations(WithoutComments(style)));
        if (important is not null)
            foreach (var (name, value) in important) said![name] = value;
        return said;

        void Take(List<(string Name, string Value, bool Important)> says)
        {
            said ??= new(StringComparer.Ordinal);
            foreach (var (name, value, matters) in says)
            {
                said[name] = value;
                if (matters) (important ??= []).Add((name, value));
            }
        }
    }

    // ──── Reading ────

    private static string WithoutComments(string css)
    {
        for (int start; (start = css.IndexOf("/*", StringComparison.Ordinal)) >= 0;)
        {
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            css = end < 0 ? css[..start] : css.Remove(start, end + 2 - start);
        }
        return css.Replace("<!--", "").Replace("-->", "");
    }

    private void Add(string css)
    {
        int at = 0;
        while (at < css.Length)
        {
            int stop = Find(css, at, '{', ';');
            if (stop >= css.Length) return;
            string head = css[at..stop].Trim();
            if (css[stop] == ';') { at = stop + 1; continue; }   // @import, @charset
            int end = Closing(css, stop);
            string body = css[(stop + 1)..end];
            at = end + 1;
            if (head.StartsWith('@'))
            {
                if (head.StartsWith("@media", StringComparison.OrdinalIgnoreCase) && Applies(head[6..])) Add(body);
                continue;
            }
            var says = Declarations(body);
            if (says.Count == 0) continue;
            foreach (var selector in Split(head, ','))
                if (Selector(selector) is { } rule)
                    _rules.Add(new Rule(rule.Parts, rule.Weight, _rules.Count, says));
        }
    }

    /// <summary>A picture on a screen, in the light: a dark variant is for a page that says it is dark.</summary>
    private static bool Applies(string media)
    {
        foreach (var query in media.Split(','))
        {
            var q = query.Trim().ToLowerInvariant();
            if (q is "" or "all" or "screen" or "only screen" || q.Contains("prefers-color-scheme: light") || q.Contains("prefers-color-scheme:light"))
                return true;
        }
        return false;
    }

    public static List<(string Name, string Value, bool Important)> Declarations(string body)
    {
        var says = new List<(string, string, bool)>();
        foreach (var part in Split(body, ';'))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            string name = part[..colon].Trim(), value = part[(colon + 1)..].Trim();
            if (!name.StartsWith("--", StringComparison.Ordinal)) name = name.ToLowerInvariant();
            bool important = false;
            int mark = value.LastIndexOf('!');
            if (mark >= 0 && value.AsSpan(mark + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
            {
                important = true;
                value = value[..mark].TrimEnd();
            }
            if (value.Length > 0) says.Add((name, value, important));
        }
        return says;
    }

    /// <summary>The parts of <paramref name="text"/> between <paramref name="separator"/>s, those in quotes, brackets and
    /// parentheses left alone: a picture in a url() has semicolons.</summary>
    internal static IEnumerable<string> Split(string text, char separator)
    {
        for (int at = 0; at < text.Length;)
        {
            int end = Find(text, at, separator, separator);
            var part = text[at..end].Trim();
            if (part.Length > 0) yield return part;
            at = end + 1;
        }
    }

    private static int Find(string text, int at, char one, char other)
    {
        int inside = 0;
        for (; at < text.Length; at++)
        {
            char c = text[at];
            if (inside == 0 && (c == one || c == other)) return at;
            if (c is '"' or '\'')
            {
                int close = text.IndexOf(c, at + 1);
                if (close < 0) return text.Length;
                at = close;
            }
            else if (c is '(' or '[') inside++;
            else if (c is ')' or ']') inside = Math.Max(0, inside - 1);
        }
        return text.Length;
    }

    /// <summary>Where the block that opens at <paramref name="at"/> closes.</summary>
    private static int Closing(string text, int at)
    {
        int inside = 0;
        for (; at < text.Length; at++)
        {
            if (text[at] == '{') inside++;
            else if (text[at] == '}' && --inside == 0) return at;
        }
        return text.Length;
    }

    private static (Part[] Parts, int Weight)? Selector(string text)
    {
        var parts = new List<Part>();
        int weight = 0, at = 0;
        char before = ' ';
        while (true)
        {
            while (at < text.Length && (SvgScanner.IsSpace(text[at]) || text[at] is '>' or '+' or '~'))
            {
                if (!SvgScanner.IsSpace(text[at])) before = text[at];
                at++;
            }
            if (at >= text.Length) break;
            string? name = null, id = null;
            var classes = new List<string>();
            var attributes = new List<(string, char, string)>();
            var states = new List<string>();
            int start = at;
            while (at < text.Length && !SvgScanner.IsSpace(text[at]) && text[at] is not ('>' or '+' or '~'))
            {
                char c = text[at];
                switch (c)
                {
                    case '*': at++; break;
                    case '#': at++; id = Word(); weight += 10_000; break;
                    case '.': at++; classes.Add(Word()); weight += 100; break;
                    case ':':
                        at++;
                        if (at < text.Length && text[at] == ':') return null;
                        states.Add(Word());
                        if (at < text.Length && text[at] == '(') return null;
                        weight += 100;
                        break;
                    case '[':
                        int close = text.IndexOf(']', at);
                        if (close < 0) return null;
                        attributes.Add(AttributeTest(text[(at + 1)..close]));
                        weight += 100;
                        at = close + 1;
                        break;
                    default:
                        name = Word();
                        if (name.Length == 0) return null;
                        weight++;
                        break;
                }
            }
            if (at == start) return null;
            parts.Add(new Part(name, id, [.. classes], [.. attributes], [.. states], parts.Count == 0 ? '\0' : before));
            before = ' ';
        }
        return parts.Count == 0 ? null : ([.. parts], weight);

        string Word()
        {
            int start = at;
            while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '-' or '_' or '\\' || text[at] > 127))
                at += text[at] == '\\' ? 2 : 1;
            at = Math.Min(at, text.Length);
            return text[start..at].Replace("\\", "");
        }
    }

    private static (string, char, string) AttributeTest(string test)
    {
        int equals = test.IndexOf('=');
        if (equals < 0) return (test.Trim(), '\0', "");
        char how = equals > 0 && test[equals - 1] is '~' or '|' or '^' or '$' or '*' ? test[equals - 1] : '=';
        return (test[..(how == '=' ? equals : equals - 1)].Trim(), how, test[(equals + 1)..].Trim().Trim('"', '\''));
    }

    // ──── Matching ────

    private static bool Matches(Part[] parts, int last, SvgNode node)
    {
        if (!Matches(parts[last], node)) return false;
        if (last == 0) return true;
        switch (parts[last].Before)
        {
            case '>':
                return node.Parent is { } parent && Matches(parts, last - 1, parent);
            case '+' or '~':
                for (var n = Before(node); n is not null; n = Before(n))
                {
                    if (Matches(parts, last - 1, n)) return true;
                    if (parts[last].Before == '+') return false;
                }
                return false;
            default:
                for (var n = node.Parent; n is not null; n = n.Parent)
                    if (Matches(parts, last - 1, n)) return true;
                return false;
        }
    }

    private static SvgNode? Before(SvgNode node)
    {
        if (node.Parent is not { } parent) return null;
        for (int i = parent.Children.IndexOf(node) - 1; i >= 0; i--)
            if (!parent.Children[i].IsText) return parent.Children[i];
        return null;
    }

    private static bool Matches(Part part, SvgNode node)
    {
        if (part.Name is not null && part.Name != node.Name) return false;
        if (part.Id is not null && part.Id != node.Attribute("id")) return false;
        if (part.Classes.Length > 0)
        {
            if (node.Attribute("class") is not { } classes) return false;
            foreach (var c in part.Classes)
                if (!HasWord(classes, c)) return false;
        }
        foreach (var (name, how, value) in part.Attributes)
        {
            if (node.Attribute(name) is not { } has) return false;
            bool fits = how switch
            {
                '\0' => true,
                '~' => HasWord(has, value),
                '|' => has == value || has.StartsWith(value + "-", StringComparison.Ordinal),
                '^' => value.Length > 0 && has.StartsWith(value, StringComparison.Ordinal),
                '$' => value.Length > 0 && has.EndsWith(value, StringComparison.Ordinal),
                '*' => value.Length > 0 && has.Contains(value, StringComparison.Ordinal),
                _ => has == value,
            };
            if (!fits) return false;
        }
        foreach (var state in part.States)
        {
            bool fits = state switch
            {
                "root" => node.Parent is null,
                "first-child" => node.Parent is not null && Before(node) is null,
                "last-child" => node.Parent is { } p && p.Children.FindLast(static c => !c.IsText) == node,
                "link" => node.Name == "a",
                _ => false,     // hover, focus and the like: nobody points at a picture
            };
            if (!fits) return false;
        }
        return true;
    }

    private static bool HasWord(string list, string word)
    {
        foreach (var range in list.AsSpan().SplitAny(" \t\r\n\f"))
            if (list.AsSpan()[range].SequenceEqual(word)) return true;
        return false;
    }
}
