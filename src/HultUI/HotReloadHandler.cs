#if !NATIVE_AOT
using HultUI.Core.Reactivity;

[assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(HultUI.HotReloadHandler))]

namespace HultUI;

/// <summary>
/// Integrates with .NET hot reload. When dotnet watch or an IDE applies a code change,
/// it calls ClearCache and then UpdateApplication, which has every mounted component
/// build again. What that does and does not show is in docs/HOT-RELOAD.md.
/// </summary>
internal static class HotReloadHandler
{
    /// <summary>Called once the code is replaced, before any <see cref="UpdateApplication"/>: what the
    /// old code computed or made is not to be handed out again.</summary>
    public static void ClearCache(Type[]? updatedTypes) => CodeUpdates.Applied();

    /// <summary>Called after every handler's <see cref="ClearCache"/>.</summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        // Update handlers are called on hot reload's own thread, not the UI thread, so
        // rebuilding every mounted component directly here would run Build() and
        // reconcile the live tree off-thread. Post it instead, which wakes the run loop.
        Application.InvokeOnMainThread(() => Application.Current?.RebuildAll());
    }
}
#endif
