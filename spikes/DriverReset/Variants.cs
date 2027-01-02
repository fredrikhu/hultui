namespace DriverReset;

internal enum Api { OpenGL, Vulkan, Software }

/// <summary>An OpenGL context beside a Vulkan device, as HultUI has one for video and web pages.</summary>
internal enum Hidden { None, Plain, Notified }

/// <summary>One way to come back, tried by a process of its own.</summary>
internal sealed record Variant(string Name, string What)
{
    public Api Api { get; init; } = Api.OpenGL;
    /// <summary>What to come back with, when it is not the same.</summary>
    public Api? Back { get; init; }
    /// <summary>Draws nothing after its first frames, and only asks four times a second.</summary>
    public bool Rest { get; init; }
    /// <summary>OpenGL: LOSE_CONTEXT_ON_RESET.</summary>
    public bool Notify { get; init; } = true;
    public Hidden Hidden { get; init; }
    /// <summary>Ask the OpenGL context until it says NO_ERROR, 20 s at most, before anything else.</summary>
    public bool WaitStatus { get; init; }
    /// <summary>Then no call to the driver for so long.</summary>
    public int QuietMs { get; init; }
    /// <summary>The lost objects are left as they are, never destroyed.</summary>
    public bool Leak { get; init; }
    public bool NewWindow { get; init; }
    /// <summary>OpenGL: every context and window goes, and the library with them.</summary>
    public bool Unload { get; init; }
    /// <summary>Vulkan: the instance and surface stay, only the device is made again.</summary>
    public bool KeepInstance { get; init; }

    public static readonly Variant[] All =
    [
        new("gl-now", "destroys and makes the context at the first reset status (what HultUI did)"),
        new("gl-status", "waits for NO_ERROR, then destroys and makes") { WaitStatus = true },
        new("gl-status-2s", "waits for NO_ERROR and 2 s more") { WaitStatus = true, QuietMs = 2000 },
        new("gl-status-leak", "waits for NO_ERROR, leaves the old context") { WaitStatus = true, Leak = true },
        new("gl-status-window", "waits for NO_ERROR, new window too") { WaitStatus = true, NewWindow = true },
        new("gl-status-unload", "waits for NO_ERROR, unloads the driver too") { WaitStatus = true, NewWindow = true, Unload = true },
        new("gl-5s", "no call at all for 5 s, then destroys and makes") { QuietMs = 5000 },
        new("gl-rest-status", "at rest; waits for NO_ERROR") { Rest = true, WaitStatus = true },
        new("gl-plain", "a context without reset notification, which is never told") { Notify = false },
        new("gl-to-software", "never calls the driver again, same window") { Back = Api.Software, Leak = true },
        new("gl-to-software-window", "never calls the driver again, new window") { Back = Api.Software, Leak = true, NewWindow = true },
        new("gl-to-vulkan", "waits for NO_ERROR, then Vulkan in a new window") { WaitStatus = true, Back = Api.Vulkan, NewWindow = true },
        new("vk-now", "destroys and makes everything at once (what HultUI did)") { Api = Api.Vulkan },
        new("vk-5s", "no call for 5 s, then destroys and makes everything") { Api = Api.Vulkan, QuietMs = 5000 },
        new("vk-5s-leak", "no call for 5 s, leaves the old device and instance") { Api = Api.Vulkan, QuietMs = 5000, Leak = true },
        new("vk-5s-leak-window", "the same, in a new window") { Api = Api.Vulkan, QuietMs = 5000, Leak = true, NewWindow = true },
        new("vk-5s-device", "no call for 5 s, then a new device of the old instance") { Api = Api.Vulkan, QuietMs = 5000, KeepInstance = true },
        new("vk-5s-window", "no call for 5 s, new window too") { Api = Api.Vulkan, QuietMs = 5000, NewWindow = true },
        new("vk-rest-5s", "at rest; no call for 5 s") { Api = Api.Vulkan, Rest = true, QuietMs = 5000 },
        new("vk-gl-5s", "with a hidden OpenGL context without notification") { Api = Api.Vulkan, Hidden = Hidden.Plain, QuietMs = 5000 },
        new("vk-gl-status", "with a hidden OpenGL context that is asked until NO_ERROR") { Api = Api.Vulkan, Hidden = Hidden.Notified, WaitStatus = true },
        new("vk-to-software", "never calls the driver again, same window") { Api = Api.Vulkan, Back = Api.Software, Leak = true },
        new("vk-to-software-window", "never calls the driver again, new window") { Api = Api.Vulkan, Back = Api.Software, Leak = true, NewWindow = true },
        new("vk-to-gl", "no call for 5 s, then OpenGL in a new window") { Api = Api.Vulkan, Back = Api.OpenGL, QuietMs = 5000, NewWindow = true },
    ];
}
