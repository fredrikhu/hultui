using Android.Content;
using Android.Net;
using Android.Net.Wifi;
using Android.OS;
using Aperture.Core.Downloads;

namespace Aperture.Android;

/// <summary>
/// Downloads on Android (docs/design/OFFLINE-DOWNLOADS.md §3, §4): the app's own storage, the network
/// Android says it is on, a wake lock and a Wi-Fi lock while bytes move, and the download service with
/// its notification, which keeps the process alive with the screen off or Aperture in the background.
/// One per process: the network watch and the service outlive any one window.
/// </summary>
internal sealed class AndroidDownloads : IDownloadPlatform
{
    private static AndroidDownloads? _instance;

    private readonly Context _context;
    private readonly ConnectivityManager? _connectivity;
    private readonly PowerManager? _power;
    private readonly WifiManager? _wifi;

    private AndroidDownloads(Context context)
    {
        _context = context;
        _connectivity = context.GetSystemService(Context.ConnectivityService) as ConnectivityManager;
        _power = context.GetSystemService(Context.PowerService) as PowerManager;
        _wifi = context.GetSystemService(Context.WifiService) as WifiManager;
        StorageRoot = RootOf(context);
        _connectivity?.RegisterDefaultNetworkCallback(new Watch(this));
    }

    /// <summary>The process's platform, made on first use.</summary>
    public static AndroidDownloads Get(Context context) =>
        _instance ??= new AndroidDownloads(context.ApplicationContext ?? context);

    /// <summary>
    /// The app's own storage for films: no permission needed, other apps cannot read it, and
    /// uninstalling Aperture removes it. The first volume is the device's own; a memory card, when
    /// there is one, is the second (<see cref="Storages"/>). A <c>.nomedia</c> file keeps the gallery out.
    /// </summary>
    private static string RootOf(Context context)
    {
        var dirs = context.GetExternalFilesDirs(global::Android.OS.Environment.DirectoryMovies);
        string root = dirs is { Length: > 0 } && dirs[0] is { } own
            ? own.AbsolutePath
            : Path.Combine(context.FilesDir!.AbsolutePath, "Movies");
        KeepGalleryOut(root);
        return root;
    }

    private static void KeepGalleryOut(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            var nomedia = Path.Combine(root, ".nomedia");
            if (!File.Exists(nomedia)) File.WriteAllBytes(nomedia, []);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public string StorageRoot { get; }

    /// <summary>
    /// The device's own storage, then each other volume Android gives the app a folder on that is
    /// mounted now: a memory card ("SD card"), or a USB drive. Asked each time, as a card comes and goes.
    /// </summary>
    public IReadOnlyList<DownloadStorage> Storages
    {
        get
        {
            var list = new List<DownloadStorage> { new(StorageRoot, "This device") };
            Java.IO.File?[]? dirs;
            try { dirs = _context.GetExternalFilesDirs(global::Android.OS.Environment.DirectoryMovies); }
            catch (Java.Lang.Exception) { return list; }
            if (dirs is null) return list;
            for (int i = 1; i < dirs.Length; i++)
            {
                if (dirs[i] is not { } dir) continue;   // a volume that is not mounted
                if (global::Android.OS.Environment.GetExternalStorageState(dir) != global::Android.OS.Environment.MediaMounted) continue;
                bool removable = global::Android.OS.Environment.InvokeIsExternalStorageRemovable(dir);
                KeepGalleryOut(dir.AbsolutePath);
                list.Add(new DownloadStorage(dir.AbsolutePath, removable ? "SD card" : "Other storage", removable));
            }
            return list;
        }
    }

    public long? FreeBytes(string path)
    {
        try
        {
            // The deepest folder of the path that exists: StatFs needs one.
            var at = path;
            while (!Directory.Exists(at) && Path.GetDirectoryName(at) is { Length: > 0 } parent) at = parent;
            return new StatFs(at).AvailableBytes;
        }
        catch (Exception ex) when (ex is Java.Lang.IllegalArgumentException or IOException)
        {
            return null;
        }
    }

    /// <summary>Mobile data, or a phone's hotspot: Android's own word.</summary>
    public bool IsMetered => _connectivity?.IsActiveNetworkMetered ?? false;

    public event Action? NetworkChanged;

    public IDisposable KeepAwake() => new Hold(this);

    /// <summary>The queue's state, from its thread: starts, updates or stops the download service.</summary>
    public void ShowProgress(DownloadQueueStatus status)
    {
        var notice = DownloadNotice.For(status);
        if (notice is { Ongoing: true }) ApertureAndroid.AskForNotifications();
        DownloadService.Show(_context, notice);
    }

    /// <summary>The notification's Pause: stops what downloads, and keeps it.</summary>
    internal static void Pause()
    {
        if (ApertureAndroid.Queue() is { RunningId: { } id } queue) queue.Pause(id);
    }

    /// <summary>Android's daily allowance for a background transfer ran out (Android 15 and later):
    /// the queue holds until Aperture is next opened.</summary>
    internal static void Suspend()
    {
        if (ApertureAndroid.Queue() is { } queue) queue.Suspended = true;
    }

    /// <summary>A partial wake lock (the processor runs with the screen off) and a Wi-Fi lock (the radio
    /// stays fast), held while bytes move.</summary>
    private sealed class Hold : IDisposable
    {
        private readonly PowerManager.WakeLock? _wake;
        private readonly WifiManager.WifiLock? _wifi;

        public Hold(AndroidDownloads platform)
        {
            _wake = platform._power?.NewWakeLock(WakeLockFlags.Partial, "Aperture:download");
            if (_wake is not null)
            {
                _wake.SetReferenceCounted(false);
                _wake.Acquire();
            }
#pragma warning disable CA1422, CS0618 // high-performance mode is what a long transfer wants on the Android versions that honour it
            _wifi = platform._wifi?.CreateWifiLock(WifiMode.FullHighPerf, "Aperture:download");
#pragma warning restore CA1422, CS0618
            if (_wifi is not null)
            {
                _wifi.SetReferenceCounted(false);
                _wifi.Acquire();
            }
        }

        public void Dispose()
        {
            if (_wifi is { IsHeld: true }) _wifi.Release();
            if (_wake is { IsHeld: true }) _wake.Release();
        }
    }

    /// <summary>
    /// The default network's comings and goings. A change of capabilities counts only when it turns the
    /// network metered or back: on mobile data they change with the signal's strength, and each change
    /// would start the queue's retries over.
    /// </summary>
    private sealed class Watch(AndroidDownloads platform) : ConnectivityManager.NetworkCallback
    {
        private bool? _unmetered;

        public override void OnAvailable(Network network) => platform.NetworkChanged?.Invoke();

        public override void OnLost(Network network)
        {
            _unmetered = null;
            platform.NetworkChanged?.Invoke();
        }

        public override void OnCapabilitiesChanged(Network network, NetworkCapabilities capabilities)
        {
            bool unmetered = capabilities.HasCapability(NetCapability.NotMetered);
            if (_unmetered == unmetered) return;
            // The first word on a network too: OnAvailable may come before Android counts it as the
            // active one, so the queue asks again once its cost is known.
            _unmetered = unmetered;
            platform.NetworkChanged?.Invoke();
        }
    }
}
