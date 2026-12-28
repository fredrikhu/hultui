namespace HultUI.Core.Reactivity;

/// <summary>
/// The code updates that hot reload has applied to this process, counted, so that what keeps a result
/// of the app's code (<see cref="Computed{T}"/>, <see cref="Components.KeptElements{TState}"/>) can tell
/// that the code may give another one now. Nothing the result was made from has changed then, so nothing
/// else says so: the edit was applied, and the screen went on showing what the old code had made.
/// </summary>
internal static class CodeUpdates
{
    /// <summary>
    /// Moves with every update; 0 in a process without hot reload. It is written on hot reload's thread,
    /// before the rebuild it posts to the UI thread. A byte, which fits in the padding a
    /// <see cref="Computed{T}"/> has anyway; that it comes round after 256 updates matters only to a
    /// result nobody asked for during all of them.
    /// </summary>
    public static byte Version { get; private set; }

    public static void Applied() => Version++;
}
