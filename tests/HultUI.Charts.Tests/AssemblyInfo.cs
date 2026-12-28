using Xunit;

// A HeadlessSession switches process-global state to itself when a test drives it
// (Application.Current, the tween list, the SynchronizationContext, the UI thread the
// Debug build's cross-thread check binds), so the golden and interaction tests, each on a
// session of its own, run one at a time: side by side, a Debug run failed four to six of
// them with "MarkLayoutDirty was called from a thread-pool thread".
[assembly: CollectionBehavior(DisableTestParallelization = true)]
