namespace HultUI;

/// <summary>Activation tokens on their way into and out of this process.</summary>
public static class ActivationTokens
{
    internal const string XdgActivationToken = "XDG_ACTIVATION_TOKEN";
    internal const string DesktopStartupId = "DESKTOP_STARTUP_ID";

    /// <summary>The variables a started program reads its token from, both set to the same token
    /// as GLib does: <c>XDG_ACTIVATION_TOKEN</c> (Wayland) and <c>DESKTOP_STARTUP_ID</c> (X11
    /// startup notification, which GTK 3 also reads on Wayland).</summary>
    public static IReadOnlyList<string> EnvironmentVariables { get; } = [XdgActivationToken, DesktopStartupId];

    /// <summary>Gives a program about to start <paramref name="token"/>: sets each of
    /// <see cref="EnvironmentVariables"/> to it, or removes them all when it is null, so the program
    /// never inherits the token this process was started with (already used by its own first
    /// window). Takes <c>ProcessStartInfo.Environment</c>.</summary>
    public static void ApplyTo(IDictionary<string, string?> environment, string? token)
    {
        ArgumentNullException.ThrowIfNull(environment);
        foreach (var name in EnvironmentVariables)
        {
            if (token is null) environment.Remove(name);
            else environment[name] = token;
        }
    }
}
