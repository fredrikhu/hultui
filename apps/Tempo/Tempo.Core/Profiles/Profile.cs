namespace Tempo.Core.Profiles;

// A profile (plan 23 §4.2): where a program spent its time, as one call tree per thread. Read
// from a Speedscope file or a .nettrace (Tempo.NetTrace); both go through ProfileBuilder, which
// strips the grouping frames the .NET converters add and keeps BenchmarkDotNet's stages.

/// <summary>The file a profile was read from.</summary>
public enum ProfileFormat
{
    /// <summary>A Speedscope JSON file (<c>*.speedscope.json</c>): BenchmarkDotNet's, dotnet-trace's, any tool's.</summary>
    Speedscope,

    /// <summary>An EventPipe trace (<c>*.nettrace</c>), read with TraceEvent.</summary>
    NetTrace,
}

/// <summary>What a profile's weights count.</summary>
public enum ProfileUnit
{
    /// <summary>Time, in milliseconds: the .NET converters' thread time.</summary>
    Milliseconds,

    /// <summary>Bytes: a memory profile.</summary>
    Bytes,

    /// <summary>A count: samples, or a weight the file gives no unit for.</summary>
    Count,
}

/// <summary>What a frame is.</summary>
public enum FrameKind
{
    /// <summary>A method: <c>module!Namespace.Type.Method(signature)</c>.</summary>
    Code,

    /// <summary>Time the thread spent outside managed code below its caller (EventPipe's
    /// <c>UNMANAGED_CODE_TIME</c>): native code, the allocator, the GC, waiting.</summary>
    Native,

    /// <summary>An EventSource activity around the frames below: BenchmarkDotNet's
    /// <c>Benchmark</c> and its stages (<c>WorkloadActual</c>, the measured part).</summary>
    Activity,

    /// <summary>A thread: the root of its call tree.</summary>
    Thread,
}

/// <summary>
/// One frame in a call tree: a method called on one path, with the time spent in it and below it
/// (<see cref="Total"/>) and in it alone (<see cref="Self"/>). Children are heaviest first.
/// </summary>
public sealed class CallNode
{
    private readonly List<CallNode> _children = [];
    private Dictionary<string, CallNode>? _byName;

    internal CallNode(string name, FrameKind kind, CallNode? parent)
    {
        Name = name;
        Kind = kind;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    /// <summary>The frame as the file names it: <c>bench!TraceRead.Bench.HotPath.Run(int32)</c>, a
    /// stage's name (<c>WorkloadActual</c>), <see cref="ProfileBuilder.NativeFrame"/>.</summary>
    public string Name { get; }

    public FrameKind Kind { get; }
    public CallNode? Parent { get; }

    /// <summary>0 for a tree's root.</summary>
    public int Depth { get; }

    /// <summary>The weight of this frame and everything it called.</summary>
    public double Total { get; private set; }

    /// <summary>The weight of this frame alone: <see cref="Total"/> less its children's.</summary>
    public double Self { get; private set; }

    public IReadOnlyList<CallNode> Children => _children;

    /// <summary>The frame's name in parts: module, type, method.</summary>
    public FrameName Frame => _frame ??= FrameName.Parse(Name);
    private FrameName? _frame;

    /// <summary>The child named <paramref name="name"/> of that kind, made when there is none.</summary>
    internal CallNode Child(string name, FrameKind kind)
    {
        if (_byName is null)
        {
            // Most frames have one or two callees; a dictionary only pays past a few.
            foreach (var c in _children)
                if (c.Kind == kind && c.Name == name) return c;
            if (_children.Count >= 8)
            {
                _byName = new Dictionary<string, CallNode>(StringComparer.Ordinal);
                foreach (var c in _children) _byName.TryAdd(Key(c.Name, c.Kind), c);
            }
        }
        else if (_byName.TryGetValue(Key(name, kind), out var found)) return found;
        var child = new CallNode(name, kind, this);
        _children.Add(child);
        _byName?.Add(Key(name, kind), child);
        return child;
    }

    private static string Key(string name, FrameKind kind) => kind == FrameKind.Code ? name : $"{(int)kind}|{name}";

    internal void AddSelf(double weight) => Self += weight;

    /// <summary>Sums the totals up the tree and puts the children heaviest first; once, when built.</summary>
    internal double Seal()
    {
        double total = Self;
        foreach (var c in _children) total += c.Seal();
        Total = total;
        // Ties by name, so a tree reads the same whatever order its stacks came in.
        _children.Sort(static (a, b) => b.Total != a.Total ? b.Total.CompareTo(a.Total) : string.CompareOrdinal(a.Name, b.Name));
        _byName = null;
        return total;
    }

    /// <summary>A copy of this tree under <paramref name="parent"/>, merged into what is there.</summary>
    internal void MergeInto(CallNode parent)
    {
        var copy = parent.Child(Name, Kind);
        copy.Self += Self;
        foreach (var c in _children) c.MergeInto(copy);
    }

    /// <summary>The frames from the root down to this one.</summary>
    public IEnumerable<CallNode> Path()
    {
        var path = new List<CallNode>();
        for (var n = this; n is not null; n = n.Parent) path.Add(n);
        path.Reverse();
        return path;
    }

    /// <summary>The heaviest child, then its heaviest child, to the end: where the time went.</summary>
    public IReadOnlyList<CallNode> HeaviestPath()
    {
        var path = new List<CallNode>();
        for (var n = this; n.Children.Count > 0; n = n.Children[0]) path.Add(n.Children[0]);
        return path;
    }

    /// <summary>Every frame of this tree, this one first, depth first.</summary>
    public IEnumerable<CallNode> Descendants()
    {
        var stack = new Stack<CallNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            for (int i = n._children.Count - 1; i >= 0; i--) stack.Push(n._children[i]);
        }
    }

    public override string ToString() => $"{Name} ({Total:0.###} total, {Self:0.###} self)";
}

/// <summary>A thread's call tree. <see cref="Root"/> is the thread itself; its children are what
/// ran on it, under BenchmarkDotNet's activities where there were any.</summary>
public sealed record ProfileThread(string Name, int? Id, CallNode Root)
{
    /// <summary>All of the thread's weight.</summary>
    public double Total => Root.Total;

    /// <summary>The weight in managed code: everything but <see cref="FrameKind.Native"/> frames.
    /// An idle thread has almost none.</summary>
    public double Managed { get; init; }

    /// <summary>The weight outside managed code (<see cref="FrameKind.Native"/>).</summary>
    public double Native => Total - Managed;

    /// <summary>Whether BenchmarkDotNet's measured stage (<c>WorkloadActual</c>) ran on this thread.</summary>
    public bool HasWorkload { get; init; }
}

/// <summary>A profile: one call tree per thread, busiest first.</summary>
public sealed record Profile
{
    /// <summary>The file it was read from.</summary>
    public required string Source { get; init; }

    public required ProfileFormat Format { get; init; }

    /// <summary>The file's own name for it, else its file name.</summary>
    public string Title { get; init; } = "";

    public ProfileUnit Unit { get; init; } = ProfileUnit.Milliseconds;

    /// <summary>When it was recorded, where the name says (BenchmarkDotNet's <c>-yyyyMMdd-HHmmss</c>),
    /// else when the file was written.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>The tool that wrote it (Speedscope's <c>exporter</c>).</summary>
    public string? Exporter { get; init; }

    /// <summary>The threads, the one with the most managed time first.</summary>
    public required IReadOnlyList<ProfileThread> Threads { get; init; }

    /// <summary>The thread to show first: the one BenchmarkDotNet measured on, else the one with
    /// the most managed time. Null for a profile with no threads.</summary>
    public ProfileThread? Main => Threads.FirstOrDefault(t => t.HasWorkload) ?? Threads.FirstOrDefault();

    /// <summary>Whether BenchmarkDotNet's stages are in it, so <see cref="Workload"/> is the measured part.</summary>
    public bool HasWorkload => Threads.Any(t => t.HasWorkload);

    /// <summary>
    /// The measured part of the main thread: what ran under every <c>WorkloadActual</c> activity,
    /// merged under one root, without BenchmarkDotNet's jitting, pilot and warm-up. The main
    /// thread's whole tree when there are no stages.
    /// </summary>
    public CallNode Workload() => Main is not { } main ? ProfileBuilder.Empty("(no threads)")
        : main.HasWorkload ? CallTree.Focus(main.Root, n => n.Kind == FrameKind.Activity && n.Name == ProfileBuilder.WorkloadActivity, main.Name)
        : main.Root;

    /// <summary>Every thread's tree merged under one root.</summary>
    public CallNode AllThreads() => CallTree.Merge(Threads.Select(t => t.Root), "All threads");
}
