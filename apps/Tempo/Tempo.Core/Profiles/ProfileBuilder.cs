using System.Globalization;

namespace Tempo.Core.Profiles;

/// <summary>
/// Makes a profile's call trees from stacks, whoever read them. Stacks go into a tree of the raw
/// frames first, one node per distinct path, so a stack seen 18,000 times is cleaned once.
///
/// <para>The .NET converters (TraceEvent's thread-time computer, which BenchmarkDotNet's and
/// dotnet-trace's Speedscope files come from) put frames around every stack that are not code
/// (plan 23 §4.2):</para>
/// <list type="bullet">
/// <item>at the root, <c>Process64 dotnet (pid) Args: …</c>, <c>(Non-Activities)</c> or
/// <c>(Activities)</c>, <c>Threads</c> and <c>Thread (tid)</c>: dropped, the thread kept as the
/// tree's root;</item>
/// <item><c>Activity Benchmark(…)</c> and its stages, <c>Activity WorkloadActual(…)</c>: kept as
/// <see cref="FrameKind.Activity"/> frames under the thread, by name, so a stage's two activity
/// ids merge;</item>
/// <item>at the top, <c>CPU_TIME</c>: dropped, its time the caller's own; and
/// <c>UNMANAGED_CODE_TIME</c>: kept, as a <see cref="FrameKind.Native"/> frame
/// (<see cref="NativeFrame"/>), or an allocating benchmark looks almost empty (3,828 such
/// samples to 17 managed ones in the spike's).</item>
/// </list>
/// <para>A stack with none of them (another tool's Speedscope file) is kept as it is, on the
/// thread the file names.</para>
/// </summary>
public sealed class ProfileBuilder
{
    /// <summary>The name of the frame that holds a thread's time outside managed code.</summary>
    public const string NativeFrame = "Native code";

    /// <summary>BenchmarkDotNet's measured stage.</summary>
    public const string WorkloadActivity = "WorkloadActual";

    private const string CpuTime = "CPU_TIME", UnmanagedTime = "UNMANAGED_CODE_TIME";

    private readonly List<string> _names = [];
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RawNode> _roots = new(StringComparer.Ordinal);

    /// <summary>A number for <paramref name="name"/>, the same for the same name.</summary>
    public int Intern(string name)
    {
        if (_ids.TryGetValue(name, out int id)) return id;
        id = _names.Count;
        _names.Add(name);
        _ids.Add(name, id);
        return id;
    }

    /// <summary>The raw tree of the stacks a file gives for <paramref name="thread"/> (Speedscope's
    /// profile name): where a stack names no thread, its frames go on this one.</summary>
    internal RawNode Root(string thread)
    {
        if (!_roots.TryGetValue(thread, out var root)) _roots.Add(thread, root = new RawNode(-1, null));
        return root;
    }

    /// <summary>A stack, root first (frame numbers from <see cref="Intern"/>), that had
    /// <paramref name="weight"/>.</summary>
    public void Add(string thread, ReadOnlySpan<int> rootFirst, double weight)
    {
        if (!(weight > 0) || !double.IsFinite(weight)) return;
        var node = Root(thread);
        foreach (int frame in rootFirst) node = node.Child(frame);
        node.Self += weight;
    }

    /// <summary>The cleaned call tree of every thread, the one with the most managed time first.</summary>
    public IReadOnlyList<ProfileThread> Build()
    {
        var threads = new Dictionary<string, CallNode>(StringComparer.Ordinal);
        foreach (var (defaultThread, root) in _roots) Clean(root, defaultThread, threads);

        var result = new List<ProfileThread>(threads.Count);
        foreach (var (name, root) in threads)
        {
            root.Seal();
            double managed = 0;
            bool workload = false;
            foreach (var n in root.Descendants())
            {
                if (n.Kind != FrameKind.Native) managed += n.Self;
                if (n.Kind == FrameKind.Activity && n.Name == WorkloadActivity) workload = true;
            }
            result.Add(new ProfileThread(name, ThreadId(name), root) { Managed = managed, HasWorkload = workload });
        }
        result.Sort(static (a, b) => b.Managed != a.Managed ? b.Managed.CompareTo(a.Managed) : b.Total.CompareTo(a.Total));
        return result;
    }

    /// <summary>An empty tree, for a profile with nothing in it.</summary>
    internal static CallNode Empty(string name)
    {
        var root = new CallNode(name, FrameKind.Thread, null);
        root.Seal();
        return root;
    }

    /// <summary>Activities seen above the thread frame, root first, waiting for the thread.</summary>
    private sealed record Pending(string Activity, Pending? Before);

    private void Clean(RawNode raw, string defaultThread, Dictionary<string, CallNode> threads)
    {
        CallNode Thread(string name, Pending? pending)
        {
            if (!threads.TryGetValue(name, out var root)) threads.Add(name, root = new CallNode(name, FrameKind.Thread, null));
            return Apply(root, pending);
        }

        static CallNode Apply(CallNode node, Pending? pending)
        {
            if (pending is null) return node;
            return Apply(node, pending.Before).Child(pending.Activity, FrameKind.Activity);
        }

        // Depth first without recursion: a recursive program's stacks are thousands deep.
        var work = new Stack<(RawNode Raw, CallNode? Node, Pending? Pending)>();
        foreach (var child in raw.Children) work.Push((child, null, null));
        if (raw.Self > 0) Thread(defaultThread, null).AddSelf(raw.Self);
        while (work.Count > 0)
        {
            var (r, node, pending) = work.Pop();
            string name = _names[r.Frame];
            CallNode? at = node;
            if (IsGrouping(name)) { }
            else if (ActivityName(name) is { } activity)
            {
                if (node is null) pending = new Pending(activity, pending);
                else at = node.Child(activity, FrameKind.Activity);
            }
            else if (node is null && name.StartsWith("Thread (", StringComparison.Ordinal))
            {
                at = Thread(name, pending);
                pending = null;
            }
            else
            {
                at = node ?? Thread(defaultThread, pending);
                pending = null;
                if (name == CpuTime) { }
                else if (name == UnmanagedTime) at = at.Child(NativeFrame, FrameKind.Native);
                else at = at.Child(name, FrameKind.Code);
            }

            if (r.Self > 0) (at ?? Thread(defaultThread, pending)).AddSelf(r.Self);
            foreach (var child in r.Children) work.Push((child, at, pending));
        }
    }

    private static bool IsGrouping(string name) =>
        name is "(Non-Activities)" or "(Activities)" or "Threads"
        || name.StartsWith("Process64 ", StringComparison.Ordinal) || name.StartsWith("Process32 ", StringComparison.Ordinal);

    /// <summary><c>WorkloadActual</c> from <c>Activity WorkloadActual(/#36728/1/72/0/)</c>.</summary>
    internal static string? ActivityName(string name)
    {
        if (!name.StartsWith("Activity ", StringComparison.Ordinal)) return null;
        var rest = name.AsSpan("Activity ".Length);
        int paren = rest.IndexOf('(');
        return (paren < 0 ? rest : rest[..paren]).Trim().ToString();
    }

    /// <summary>44964 from <c>Thread (44964)</c> or <c>Thread (37352) (.NET ThreadPool)</c>.</summary>
    internal static int? ThreadId(string name)
    {
        if (!name.StartsWith("Thread (", StringComparison.Ordinal)) return null;
        var rest = name.AsSpan("Thread (".Length);
        int close = rest.IndexOf(')');
        return close > 0 && int.TryParse(rest[..close], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;
    }

    /// <summary>A frame on one raw path, and the weight of stacks that end there.</summary>
    internal sealed class RawNode(int frame, RawNode? parent)
    {
        private Dictionary<int, RawNode>? _children;

        public int Frame { get; } = frame;
        public RawNode? Parent { get; } = parent;
        public double Self { get; set; }

        public IEnumerable<RawNode> Children => _children?.Values ?? Enumerable.Empty<RawNode>();

        public RawNode Child(int frame)
        {
            _children ??= [];
            if (!_children.TryGetValue(frame, out var child)) _children.Add(frame, child = new RawNode(frame, this));
            return child;
        }
    }
}
