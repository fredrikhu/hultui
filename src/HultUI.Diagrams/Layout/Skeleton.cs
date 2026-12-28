namespace HultUI.Diagrams.Layout;

/// <summary>
/// The edges placement follows (DIAGRAMS.md §4, step 0): the transitive reduction of the view's
/// edges, every edge inside a cycle kept, then each node's <c>strongest</c> heaviest outgoing
/// edges of what is left. Every edge is still drawn; the others are drawn faded.
/// </summary>
/// <remarks>
/// The spike's comparison (spikes/LayoutCompare) cut Junction's type view from 422 edges to 208
/// with the reduction, and to 86 keeping each node's strongest one. Without it every engine drew a
/// hairball; with it every layered engine was readable.
/// </remarks>
internal static class Skeleton
{
    /// <summary>For each edge, whether placement follows it.</summary>
    /// <param name="nodeCount">Nodes are numbered from 0.</param>
    /// <param name="edges">From, to and count, no two with the same ends, none from a node to itself.</param>
    /// <param name="strongest">How many outgoing edges a node keeps at most; 0 or less keeps all of
    /// the reduction.</param>
    public static bool[] Of(int nodeCount, IReadOnlyList<(int From, int To, int Count)> edges, int strongest)
    {
        var keep = new bool[edges.Count];
        if (edges.Count == 0) return keep;

        var outgoing = new List<int>[nodeCount];
        for (int i = 0; i < nodeCount; i++) outgoing[i] = [];
        for (int e = 0; e < edges.Count; e++) outgoing[edges[e].From].Add(e);

        int[] component = Components(nodeCount, edges, outgoing, out int components);

        // The condensation's edges, each once, and the reach of every component: itself and what it
        // reaches. Tarjan numbers a component after every component it reaches, so ascending
        // numbers are a reverse topological order.
        var succ = new HashSet<int>[components];
        for (int c = 0; c < components; c++) succ[c] = [];
        foreach (var (from, to, _) in edges)
            if (component[from] != component[to]) succ[component[from]].Add(component[to]);
        int words = (components + 63) / 64;
        var reach = new ulong[components][];
        for (int c = 0; c < components; c++)
        {
            var r = reach[c] = new ulong[words];
            r[c >> 6] |= 1UL << (c & 63);
            foreach (int s in succ[c])
            {
                var rs = reach[s];
                for (int w = 0; w < words; w++) r[w] |= rs[w];
            }
        }

        // An edge between components goes when its target is reached through another successor.
        var redundant = new Dictionary<(int, int), bool>();
        for (int e = 0; e < edges.Count; e++)
        {
            int a = component[edges[e].From], b = component[edges[e].To];
            if (a == b) { keep[e] = true; continue; }
            if (!redundant.TryGetValue((a, b), out bool gone))
            {
                gone = false;
                foreach (int s in succ[a])
                    if (s != b && (reach[s][b >> 6] & (1UL << (b & 63))) != 0) { gone = true; break; }
                redundant[(a, b)] = gone;
            }
            keep[e] = !gone;
        }

        if (strongest <= 0) return keep;
        var kept = new List<int>();
        for (int n = 0; n < nodeCount; n++)
        {
            kept.Clear();
            foreach (int e in outgoing[n]) if (keep[e]) kept.Add(e);
            if (kept.Count <= strongest) continue;
            // Heaviest first; a tie goes to the edge given first, so the answer does not depend on
            // the sort.
            kept.Sort((x, y) => edges[y].Count != edges[x].Count ? edges[y].Count.CompareTo(edges[x].Count) : x.CompareTo(y));
            for (int k = strongest; k < kept.Count; k++) keep[kept[k]] = false;
        }
        return keep;
    }

    /// <summary>Strongly connected components (Tarjan, without recursion: a view of thousands of
    /// nodes in one long chain would overflow the stack).</summary>
    private static int[] Components(int nodeCount, IReadOnlyList<(int From, int To, int Count)> edges, List<int>[] outgoing,
        out int count)
    {
        var index = new int[nodeCount];
        var low = new int[nodeCount];
        var component = new int[nodeCount];
        var onStack = new bool[nodeCount];
        Array.Fill(index, -1);
        var stack = new Stack<int>();
        var work = new Stack<(int Node, int Next)>();
        int next = 0;
        count = 0;
        for (int root = 0; root < nodeCount; root++)
        {
            if (index[root] >= 0) continue;
            work.Push((root, 0));
            index[root] = low[root] = next++;
            stack.Push(root);
            onStack[root] = true;
            while (work.Count > 0)
            {
                var (v, i) = work.Pop();
                var outs = outgoing[v];
                if (i < outs.Count)
                {
                    work.Push((v, i + 1));
                    int w = edges[outs[i]].To;
                    if (index[w] < 0)
                    {
                        index[w] = low[w] = next++;
                        stack.Push(w);
                        onStack[w] = true;
                        work.Push((w, 0));
                    }
                    else if (onStack[w]) low[v] = Math.Min(low[v], index[w]);
                    continue;
                }
                if (low[v] == index[v])
                {
                    int w;
                    do
                    {
                        w = stack.Pop();
                        onStack[w] = false;
                        component[w] = count;
                    } while (w != v);
                    count++;
                }
                if (work.Count > 0)
                {
                    int parent = work.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[v]);
                }
            }
        }
        return component;
    }
}
