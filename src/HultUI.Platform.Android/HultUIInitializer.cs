using Android.Content;
using Android.Database;
using Uri = Android.Net.Uri;

namespace HultUI.Platform.Android;

/// <summary>
/// Registers the platform's services that need only a <c>Context</c> in every process the app runs,
/// as AndroidX's startup library does (docs/design/NOTIFICATIONS.md §5.4): Android creates content
/// providers before <c>Application.OnCreate</c> and before any receiver runs. A process Android starts
/// for a receiver alone (an alarm, a re-plan) then finds <c>Notifications.Default</c> and
/// <c>CredentialStore.Default</c> and <c>Widgets</c> as the app's activity does. What needs an activity (Back, autofill,
/// TalkBack) is <see cref="HultUIActivity"/>'s.
/// </summary>
[ContentProvider(["${applicationId}.hultui-initializer"], Name = "org.hultui.Initializer", Exported = false)]
internal sealed class HultUIInitializer : ContentProvider
{
    private static readonly Lock s_gate = new();
    private static bool s_registered;

    public override bool OnCreate()
    {
        if (Context is { } context) Register(context);
        return true;
    }

    /// <summary>Once per process: from the provider, and from the activity in case an app's manifest
    /// left the provider out.</summary>
    internal static void Register(Context context)
    {
        lock (s_gate)
        {
            if (s_registered) return;
            s_registered = true;
        }
        var app = context.ApplicationContext ?? context;
        CredentialStore.UsePlatformStore(new AndroidKeystoreCredentialStore(app.FilesDir!.AbsolutePath));
        Notifications.UsePlatform(new AndroidNotifier(app));
        Widgets.UsePlatform(new AndroidWidgets(app));
    }

    // Not a provider of anything: no data to query.
    public override ICursor? Query(Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder) => null;
    public override string? GetType(Uri uri) => null;
    public override Uri? Insert(Uri uri, ContentValues? values) => null;
    public override int Delete(Uri uri, string? selection, string[]? selectionArgs) => 0;
    public override int Update(Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;
}
