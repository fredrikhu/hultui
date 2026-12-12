using HultUI.Core.Platform;

namespace Reel;

/// <summary>
/// <c>reel --register</c> and <c>reel --unregister</c> on a freedesktop.org desktop: the empty
/// window's "Make Reel the default" for a script, an installer, or a person at a terminal, and its
/// undoing. Both change only the person's own <c>mimeapps.list</c>
/// (<see cref="DesktopApps.MakeDefault"/>, <see cref="DesktopApps.RemoveDefault"/>), and work only
/// for an installed Reel: the types are the ones its desktop file names.
/// </summary>
internal static class DefaultPlayer
{
    internal const string Made = "Reel now opens your videos. Your desktop's settings for default apps can change that.";
    internal const string Removed = "Reel is no longer your default video player.";

    /// <summary>Makes Reel the default (<paramref name="register"/>) or stops it being one. Returns
    /// whether that worked and what to tell the person.</summary>
    public static (bool Ok, string Message) Change(DesktopApps? apps, bool register)
    {
        if (apps?.Find(ReelApp.DesktopId) is not { } reel)
            return (false, $"Reel isn't installed on this desktop (there is no {ReelApp.DesktopId}), "
                + (register ? "so it can't be made the default." : "so it isn't the default."));
        var failed = register
            ? apps.MakeDefault(ReelApp.DesktopId, reel.MimeTypes)
            : apps.RemoveDefault(ReelApp.DesktopId, reel.MimeTypes);
        return failed is null ? (true, register ? Made : Removed) : (false, failed);
    }
}
