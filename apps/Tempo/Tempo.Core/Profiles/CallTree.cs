namespace Tempo.Core.Profiles;

/// <summary>A function's weight across a whole call tree: what a "top functions" table lists.</summary>
/// <param name="Self">The weight in the function itself, wherever it was called from.</param>
/// <param name="Total">The weight in it and below it, a recursive call counted once.</param>
/// <param name="Calls">The call-tree frames it is.</param>
public sealed record FunctionWeight(string Name, FrameKind Kind, double Self, double Total, int Calls)
{
    // Read once: a table sorts and draws by it every build.
    public FrameName Frame { get; } = FrameName.Parse(Name);
}

/// <summary>Views of call trees: merged, focused, by function.</summary>
public static class CallTree
{
    /// <summary>The trees merged under one root named <paramref name="name"/>.</summary>
    public static CallNode Merge(IEnumerable<CallNode> roots, string name)
    {
        var merged = new CallNode(name, FrameKind.Thread, null);
        foreach (var root in roots)
        {
            merged.AddSelf(root.Self);
            foreach (var c in root.Children) c.MergeInto(merged);
        }
        merged.Seal();
        return merged;
    }

    /// <summary>
    /// What ran under every frame that <paramref name="match"/> takes, merged under one root
    /// named <paramref name="name"/>: BenchmarkDotNet's measured stage, or every call of one
    /// method. A match inside a match is part of the outer one, not counted again.
    /// </summary>
    public static CallNode Focus(CallNode root, Func<CallNode, bool> match, string name)
    {
        var focused = new CallNode(name, FrameKind.Thread, null);
        var work = new Stack<CallNode>();
        work.Push(root);
        while (work.Count > 0)
        {
            var n = work.Pop();
            if (match(n))
            {
                focused.AddSelf(n.Self);
                foreach (var c in n.Children) c.MergeInto(focused);
                continue;
            }
            foreach (var c in n.Children) work.Push(c);
        }
        focused.Seal();
        return focused;
    }

    /// <summary>Every call of <paramref name="name"/>, with what it called, merged: a
    /// "callees of" view of one function, rooted at it.</summary>
    public static CallNode Callees(CallNode root, string name) =>
        Focus(root, n => n.Name == name, name);

    /// <summary>
    /// Each function's weight across <paramref name="root"/>, heaviest self first: the "top
    /// functions" table. A function's total counts each path once, so a recursive call is not
    /// counted twice. Activities and the root are left out.
    /// </summary>
    public static IReadOnlyList<FunctionWeight> Functions(CallNode root)
    {
        var self = new Dictionary<string, (FrameKind Kind, double Self, double Total, int Calls)>(StringComparer.Ordinal);
        // On the current path: how many frames of each function, so only the outermost adds its total.
        var onPath = new Dictionary<string, int>(StringComparer.Ordinal);
        var work = new Stack<(CallNode Node, bool Leaving)>();
        foreach (var c in root.Children) work.Push((c, false));
        while (work.Count > 0)
        {
            var (n, leaving) = work.Pop();
            bool counted = n.Kind is FrameKind.Code or FrameKind.Native;
            if (leaving)
            {
                if (counted && --onPath[n.Name] == 0) onPath.Remove(n.Name);
                continue;
            }
            if (counted)
            {
                var held = self.GetValueOrDefault(n.Name, (n.Kind, 0, 0, 0));
                bool outermost = !onPath.ContainsKey(n.Name);
                self[n.Name] = (n.Kind, held.Self + n.Self, held.Total + (outermost ? n.Total : 0), held.Calls + 1);
                onPath[n.Name] = onPath.GetValueOrDefault(n.Name) + 1;
                work.Push((n, true));
            }
            foreach (var c in n.Children) work.Push((c, false));
        }
        return self.Select(kv => new FunctionWeight(kv.Key, kv.Value.Kind, kv.Value.Self, kv.Value.Total, kv.Value.Calls))
            .OrderByDescending(f => f.Self).ThenByDescending(f => f.Total).ThenBy(f => f.Name, StringComparer.Ordinal)
            .ToList();
    }
}
