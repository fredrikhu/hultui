using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Media;
using HultUI.Media.Mpv;
using Application = HultUI.Application;

namespace Aperture.Android;

/// <summary>
/// Aperture on Android: what the desktop's Program.cs does, but the window. The settings and the
/// token go where the platform keeps them (CredentialStore.Default is the Android Keystore there);
/// a Vulkan request draws with GL ES on Android (RendererSelection).
///
/// <para>Downloads (docs/design/OFFLINE-DOWNLOADS.md §4) run in the process, not the window: when the
/// window ends with downloads waiting (Aperture swiped away), the app hands its queue on and the
/// download service keeps the process until the queue is idle. A TV gets no download platform, so
/// no download control.</para>
/// </summary>
internal static class ApertureAndroid
{
    /// <summary>Debug builds: browse a made-up library, with no server (<c>-e demo 1</c>).</summary>
    public static bool Demo;

    /// <summary>Debug builds: the made-up library's server, for its downloads
    /// (<c>-e demoserver http://10.0.2.2:8765</c>, a file server on the emulator's host).</summary>
    public static string? DemoServer;

    /// <summary>Debug builds: run as on a TV, with no download control (<c>-e tv 1</c>).</summary>
    public static bool ForceTelevision;

    /// <summary>The notification's tap: an intent extra that opens the Downloads page.</summary>
    internal const string OpenExtra = "open";
    internal const string OpenDownloads = "downloads";

    /// <summary>The activity while it exists, for the notification permission.</summary>
    internal static volatile MainActivity? Activity;

    private static volatile ApertureApp? _app;
    private static volatile DownloadHandoff? _kept;
    private static int _askedForNotifications;

    /// <summary>The queue downloading now: the window's, or the one a window that ended handed on.</summary>
    internal static DownloadQueue? Queue() => _app?.Downloads ?? _kept?.Queue;

    public static void Run()
    {
        // A queue an earlier window of this process handed on: this window's account opens its own,
        // over the same files, so that one ends first. (SDL usually starts a new process instead.)
        Interlocked.Exchange(ref _kept, null)?.Dispose();

        using var app = new Application("Aperture", 412, 915, WindowStyle.Borderless,
            renderer: RendererKind.Vulkan);
        app.Theme = Halide.ToHultTheme();
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice
        // A phone's card sizes, on a screen whose shorter side is under 600 DIP; a tablet keeps the
        // desktop's. Before anything is built: the sizes are read as it is.
        var window = app.PrimaryWindow;
        if (Math.Min(window.LayoutWidth, window.LayoutHeight) < 600f) Halide.UsePhoneSizes();

        Func<IMediaBackend>? backends = MpvBackend.IsAvailable ? () => new MpvBackend() : null;
        var settings = new ApertureSettings(CredentialStore.Default);
        var context = global::Android.App.Application.Context;
        WebLink.Opener = (url, _) => OpenInBrowser(context, url);
        IDownloadPlatform? downloads = IsTelevision(context) ? null : AndroidDownloads.Get(context);
        var aperture = new ApertureApp(app, app.PrimaryWindow, settings, Demo ? DemoLibrary.Make(DemoServer) : null,
            backends, downloads: downloads);
        _app = aperture;
        app.SetRoot(aperture.Mount());
        app.Run();
        _app = null;
        if (aperture.DisposeKeepingDownloads() is { } kept) Keep(kept);
    }

    /// <summary>A web page in the phone's browser, or in the app that owns the address. Null when it was
    /// handed over.</summary>
    private static string? OpenInBrowser(Context context, Uri url)
    {
        try
        {
            context.StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url.AbsoluteUri))
                .AddFlags(ActivityFlags.NewTask));
            return null;
        }
        catch (ActivityNotFoundException)
        {
            return "nothing on this device opens web pages";
        }
    }

    /// <summary>A TV downloads nothing: the remote has no use for it, and the box has little room.</summary>
    private static bool IsTelevision(Context context) =>
        ForceTelevision
        || (context.GetSystemService(Context.UiModeService) as UiModeManager)?.CurrentModeType == UiMode.TypeTelevision;

    /// <summary>Holds a queue the ended window handed on, until nothing waits in it.</summary>
    private static void Keep(DownloadHandoff kept)
    {
        _kept = kept;
        kept.Queue.Changed += () =>
        {
            // Not on the queue's own thread: disposing it waits for that thread.
            if (!kept.Queue.HasWork) Task.Run(() => Drop(kept));
        };
        if (!kept.Queue.HasWork) Drop(kept);
    }

    private static void Drop(DownloadHandoff kept)
    {
        if (Interlocked.CompareExchange(ref _kept, null, kept) == kept) kept.Dispose();
    }

    /// <summary>Android 13 and later show a notification only with the viewer's leave: asked once a
    /// run, when a download first needs the service. Refused, the downloads run without one.</summary>
    internal static void AskForNotifications()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || Activity is not { } activity) return;
        const string Permission = "android.permission.POST_NOTIFICATIONS";
        if (activity.CheckSelfPermission(Permission) == global::Android.Content.PM.Permission.Granted) return;
        if (Interlocked.Exchange(ref _askedForNotifications, 1) == 1) return;
        activity.RunOnUiThread(() => activity.RequestPermissions([Permission], 4101));
    }

    /// <summary>The notification's tap, with Aperture already open: its Downloads page.</summary>
    internal static void ShowDownloads() => _app?.PostShowDownloads();

    /// <summary>Aperture in front again: a queue Android held at its daily limit goes on.</summary>
    internal static void Resumed()
    {
        if (Queue() is { Suspended: true } queue) queue.Suspended = false;
    }
}

/// <summary>
/// A made-up library for looking at the app with no server: made-up titles, no artwork. Its "server"
/// is a folder of the app's own, so a film plays what is put where its stream would be:
/// <c>files/demo/Videos/&lt;id&gt;/stream?static=true</c> (the fake's stream address, a file URL here),
/// as scripts put a test clip there.
/// </summary>
internal static class DemoLibrary
{
    /// <param name="server">A file server whose <c>/Items/&lt;id&gt;/Download</c> the downloads fetch;
    /// none, and the library offers no download.</param>
    public static IMediaLibrary Make(string? server = null)
    {
        string folder = Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath, "demo");
        var library = new FakeMediaLibrary(new ServerInfo(server?.TrimEnd('/') ?? "file://" + folder, "Demo library", "12.1.0", "demo"))
        {
            AllowDownloads = server is not null,
        };
        library
            .AddLibrary("films", "Films", LibraryKind.Movies)
            .AddLibrary("shows", "Series", LibraryKind.TvShows);
        string[] films =
        [
            "Northern Lights", "The Quiet Harbour", "Paper Kites", "A Long Way Down", "Lanterns",
            "The Glass Orchard", "Midnight Ferry", "Salt and Iron", "Winter Station", "The Last Signal",
            "Copper Sky", "Small Hours",
        ];
        for (int i = 0; i < films.Length; i++)
            library.AddMovie("f" + i, films[i], "films", 1990 + i * 3, 88 + i * 7,
                resume: i == 1 ? TimeSpan.FromMinutes(40) : null, played: i % 4 == 3);
        string[] shows = ["Harbour Lights", "The Cartographers", "Static"];
        for (int i = 0; i < shows.Length; i++)
        {
            library.AddItem(new MediaItem
            {
                Id = "s" + i, Name = shows[i], Kind = MediaKind.Series, PrimaryImageTag = "tag-s" + i,
                ChildCount = 2, UnplayedItemCount = 6, Overview = $"{shows[i]} is made up.",
            }, "shows");
            library.AddSeason("s" + i, 1, 8, watched: 3).AddSeason("s" + i, 2, 6);
        }
        library.ResumeIds.Add("f1");
        library.NextUpIds.Add("s0-s1e4");
        return library;
    }
}
