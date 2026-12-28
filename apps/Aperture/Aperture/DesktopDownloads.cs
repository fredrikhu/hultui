using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Aperture.Core.Downloads;
using HultUI.Core.Storage;

namespace Aperture;

/// <summary>
/// Downloads on the desktop (docs/design/OFFLINE-DOWNLOADS.md §3, §4): a folder in the user's data,
/// the free space of the drive it is on, and the machine kept awake while bytes move, so an idle laptop
/// does not sleep halfway through a film — Windows' power request, the Linux desktop's portal
/// (<see cref="LinuxDownloadHost"/>). The queue runs while Aperture is open; there is no
/// notification, as the Downloads page and the item's button show the progress.
/// </summary>
internal sealed class DesktopDownloads : IDownloadPlatform, IDisposable
{
    public DesktopDownloads(string? root = null)
    {
        StorageRoot = root ?? DefaultRoot;
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
        // Marking a connection metered moves no address: only NetworkManager says so.
        if (OperatingSystem.IsLinux()) _meteredWatch = LinuxDownloadHost.WatchMetered(() => NetworkChanged?.Invoke());
    }

    private readonly IDisposable? _meteredWatch;

    /// <summary><c>%LOCALAPPDATA%\Aperture\Downloads</c> on Windows, <c>$XDG_DATA_HOME/Aperture/Downloads</c>
    /// (else <c>~/.local/share/Aperture/Downloads</c>) elsewhere.</summary>
    public static string DefaultRoot => Path.Combine(AppFolders.Data("Aperture"), "Downloads");

    public string StorageRoot { get; }

    /// <summary>Whether the connection costs by the byte: Windows says (Settings → Network → Metered
    /// connection, or a phone's hotspot it knows), and on Linux NetworkManager does (the connection's
    /// own setting, else its guess). Elsewhere every network counts as unmetered.</summary>
    public bool IsMetered =>
        OperatingSystem.IsWindows() ? WindowsNetworkCost.IsMetered()
        : OperatingSystem.IsLinux() && LinuxDownloadHost.IsMetered();

    public event Action? NetworkChanged;

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => NetworkChanged?.Invoke();
    private void OnAddressChanged(object? sender, EventArgs e) => NetworkChanged?.Invoke();

    public long? FreeBytes(string path) => FreeBytesOn(path);

    /// <summary>The free space of the volume that holds <paramref name="path"/>: the drive's root on
    /// Windows, the longest mount point that contains it elsewhere.</summary>
    internal static long? FreeBytesOn(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
                return Path.GetPathRoot(full) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
            DriveInfo? best = null;
            foreach (var drive in DriveInfo.GetDrives())
            {
                var mount = drive.RootDirectory.FullName;
                if (!full.StartsWith(mount, StringComparison.Ordinal)) continue;
                if (best is null || mount.Length > best.RootDirectory.FullName.Length) best = drive;
            }
            return best?.AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public IDisposable KeepAwake() =>
        OperatingSystem.IsWindows() ? new WindowsPowerRequest()
        : OperatingSystem.IsLinux() ? LinuxDownloadHost.KeepAwake("Aperture is downloading")
        : NoHold.Instance;

    public void ShowProgress(DownloadQueueStatus status) { }

    /// <summary>Nothing outside the app shows progress, so the queue need not work it out.</summary>
    public bool ShowsProgress => false;

    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        _meteredWatch?.Dispose();
    }

    /// <summary>
    /// The Network List Manager's connection cost (<c>INetworkCostManager::GetCost</c>), called through
    /// its vtable: one call needs no COM interop layer, which a trimmed AOT build would not have. Asked
    /// at most every two seconds; the queue asks before each download and while it waits for Wi-Fi.
    /// </summary>
    internal static unsafe class WindowsNetworkCost
    {
        private static readonly Guid NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
        private static readonly Guid INetworkCostManager = new("DCB00008-570F-4A9B-8D69-199FDBA5723B");
        private const uint ClsctxAll = 0x17;
        private const uint CoinitMultithreaded = 0;
        private const int RpcEChangedMode = unchecked((int)0x80010106);

        // NLM_CONNECTION_COST: a plan that charges by the byte, or one over or out of its allowance.
        private const uint CostFixed = 0x2, CostVariable = 0x4, CostOverDataLimit = 0x10000, CostRoaming = 0x40000;

        private static readonly object Gate = new();
        private static long _askedAt = long.MinValue;
        private static bool _metered;

        public static bool IsMetered()
        {
            lock (Gate)
            {
                long now = Environment.TickCount64;
                if (now - _askedAt < 2000) return _metered;
                _askedAt = now;
                _metered = Cost() is { } cost && (cost & (CostFixed | CostVariable | CostOverDataLimit | CostRoaming)) != 0;
                return _metered;
            }
        }

        /// <summary>The cost flags, or null when Windows will not say.</summary>
        internal static uint? Cost()
        {
            // A pool thread has no apartment; the UI thread's is single-threaded, which serves as well.
            int init = CoInitializeEx(IntPtr.Zero, CoinitMultithreaded);
            bool uninit = init >= 0;
            if (init < 0 && init != RpcEChangedMode) return null;
            try
            {
                if (CoCreateInstance(NetworkListManager, IntPtr.Zero, ClsctxAll, INetworkCostManager, out var manager) < 0
                    || manager == IntPtr.Zero)
                    return null;
                try
                {
                    var getCost = (delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr, int>)(*(void***)manager)[3];
                    uint cost;
                    return getCost(manager, &cost, IntPtr.Zero) >= 0 ? cost : null;
                }
                finally
                {
                    Marshal.Release(manager);
                }
            }
            finally
            {
                if (uninit) CoUninitialize();
            }
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);
    }

    private sealed class NoHold : IDisposable
    {
        public static readonly NoHold Instance = new();
        public void Dispose() { }
    }

    /// <summary>
    /// A power request that keeps the system from sleeping while it is held: Windows' own way for a
    /// download to say so, and the reason shows in <c>powercfg /requests</c>. Not
    /// <c>SetThreadExecutionState</c>, which holds per thread: the queue's work hops between pool
    /// threads.
    /// </summary>
    private sealed class WindowsPowerRequest : IDisposable
    {
        private const uint PowerRequestContextVersion = 0;
        private const uint PowerRequestContextSimpleString = 0x1;
        private const int PowerRequestSystemRequired = 1;

        private readonly IntPtr _handle;
        private readonly IntPtr _reason;

        public WindowsPowerRequest()
        {
            _reason = Marshal.StringToHGlobalUni("Aperture is downloading");
            var context = new ReasonContext
            {
                Version = PowerRequestContextVersion,
                Flags = PowerRequestContextSimpleString,
                SimpleReasonString = _reason,
            };
            _handle = PowerCreateRequest(ref context);
            if (_handle == IntPtr.Zero || _handle == new IntPtr(-1))
            {
                _handle = IntPtr.Zero;
                return;
            }
            PowerSetRequest(_handle, PowerRequestSystemRequired);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                PowerClearRequest(_handle, PowerRequestSystemRequired);
                CloseHandle(_handle);
            }
            Marshal.FreeHGlobal(_reason);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ReasonContext
        {
            public uint Version;
            public uint Flags;
            public IntPtr SimpleReasonString;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr PowerCreateRequest(ref ReasonContext context);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(IntPtr handle, int requestType);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(IntPtr handle, int requestType);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
