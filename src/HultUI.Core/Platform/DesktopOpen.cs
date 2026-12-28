using System.Diagnostics;
using HultUI.Core.Localization;

namespace HultUI.Core.Platform;

/// <summary>
/// Opens a file, a folder or a web address with the desktop's default program, as
/// <c>xdg-open</c> would, but with the program found here so that the launch can carry an
/// activation token.
///
/// <para><b>Why not just xdg-open.</b> On Wayland a window comes to the front only when its launch
/// carries a token made from the person's latest key or click (<c>Window.RequestActivationToken</c>).
/// <c>xdg-open</c> hands the file to a helper (<c>kde-open</c>, <c>gio open</c>) that has no
/// window and so no such token: the program opens behind, or only asks for attention in the task
/// bar. Started from here, with <see cref="DesktopEntry.Launch"/>, the token goes with it.</para>
///
/// <para><b>Which program.</b> The first of <see cref="DesktopApps.ForFiles"/> for a path, the
/// person's default when there is one; for a web address, the default for its scheme
/// (<c>x-scheme-handler/https</c>), and only a program that takes addresses (<c>%u</c> or
/// <c>%U</c>). When there is none, or it will not start, <c>xdg-open</c> is asked after all, with
/// the token in its environment for whatever honours it there.</para>
///
/// <para>Linux and the BSDs. Thread-safe, and the token may be made on the UI thread and the
/// opening done off it: <see cref="DesktopApps.Current"/> reads a few hundred small files the first
/// time.</para>
/// </summary>
public static class DesktopOpen
{
    /// <summary>Opens <paramref name="target"/> (an absolute path, a <c>file:</c> URI or a web
    /// address) with the desktop's program for it. Null when something was started, else why not,
    /// in words for the person.</summary>
    public static string? Open(string target, string? activationToken = null) =>
        Open(target, activationToken, DesktopApps.Current, static (app, args, token) => app.Launch(args, token), XdgOpen);

    internal static string? Open(string target, string? activationToken, DesktopApps? apps,
        Func<DesktopEntry, IReadOnlyList<string>, string?, string?> launch,
        Func<string, string?, string?> xdgOpen)
    {
        string? failed = null;
        if (apps is not null && ProgramFor(apps, target) is { } program)
        {
            // A token that started nothing is still unused, so xdg-open may have it.
            if ((failed = launch(program.App, [program.Argument], activationToken)) is null) return null;
        }
        return xdgOpen(target, activationToken) is { } error ? failed ?? error : null;
    }

    /// <summary>The program that opens <paramref name="target"/>, and what to hand it: the path,
    /// for a <c>file:</c> URI. Null when there is none, or none that can be trusted to take it.</summary>
    internal static (DesktopEntry App, string Argument)? ProgramFor(DesktopApps apps, string target)
    {
        if (target.Length == 0) return null;
        // A freedesktop path is absolute when it starts with '/': what Path.IsPathFullyQualified
        // says on Linux, but not on Windows, where this is tested too.
        if (target[0] == '/') return Program(apps.ForFiles([target]).FirstOrDefault(), target, url: false);
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return null;
        if (uri.IsFile)
            return uri.Host is "" or "localhost" && Uri.UnescapeDataString(uri.AbsolutePath) is var path
                ? Program(apps.ForFiles([path]).FirstOrDefault(), path, url: false)
                : null;
        return Program(apps.Default("x-scheme-handler/" + uri.Scheme), target, url: true);
    }

    // A program whose command takes no file would start without it; one that takes only local files
    // (%f, %F) would be handed an address it reads as a file name.
    private static (DesktopEntry, string)? Program(DesktopEntry? app, string argument, bool url)
    {
        if (app is null) return null;
        bool takes = url
            ? app.Exec.Contains("%u") || app.Exec.Contains("%U")
            : app.CommandLines([argument]).Any(c => c.Contains(argument));
        return takes ? (app, argument) : null;
    }

    /// <summary>Puts <paramref name="activationToken"/> where a program started with
    /// <paramref name="psi"/> looks for it (<c>XDG_ACTIVATION_TOKEN</c>, and X11's
    /// <c>DESKTOP_STARTUP_ID</c>), or for none, takes away any this process was itself started
    /// with: that one is spent. The start must not use the shell, which has no environment to give.</summary>
    public static void WithActivationToken(ProcessStartInfo psi, string? activationToken) =>
        DesktopEntry.ActivationTokenEnvironment(psi.Environment, activationToken);

    private static string? XdgOpen(string target, string? activationToken)
    {
        if (TerminalEmulator.Which("xdg-open") is not { } xdgOpen) return HultUIStrings.Current.NothingOpensFiles;
        var psi = new ProcessStartInfo(xdgOpen) { UseShellExecute = false };
        psi.ArgumentList.Add(target);
        DesktopEntry.ActivationTokenEnvironment(psi.Environment, activationToken);
        try { using var _ = Process.Start(psi); return null; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return e.Message;
        }
    }
}
