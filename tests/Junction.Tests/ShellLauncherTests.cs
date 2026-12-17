using System.Diagnostics;
using HultUI.Testing;
using Junction.Platform;
using Tmds.DBus.Protocol;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// Showing and opening files on Linux: "Show in file manager" asks the file manager to select the
/// file (<c>org.freedesktop.FileManager1.ShowItems</c>) with the click's activation token, and opens
/// the folder only where nothing answers that. The D-Bus tests run their own bus, which starts no
/// services, with a stand-in file manager on it; nothing real is opened.
/// </summary>
[Collection("JunctionDiff")]   // the launcher's stand-ins are static, as is the Ctrl+O test's
public sealed class ShellLauncherTests
{
    [Fact]
    public void RevealAsksTheFileManagerToSelectTheFile_WithTheToken()
    {
        if (!OperatingSystem.IsLinux()) return;
        var asked = new List<string>();
        using var standIns = StandIns((paths, token) => { asked.Add($"show {string.Join(' ', paths)} {token}"); return null; },
            (path, token) => { asked.Add($"open {path} {token}"); return null; });

        Assert.True(ShellLauncher.Reveal("/home/me/repo/src/app.cs", out var error, "token-7"));

        Assert.Equal("", error);
        Assert.Equal(["show /home/me/repo/src/app.cs token-7"], asked);
    }

    [Fact]
    public void WithNoFileManagerToAsk_RevealOpensTheFolder()
    {
        if (!OperatingSystem.IsLinux()) return;
        var asked = new List<string>();
        using var standIns = StandIns((paths, token) => "No file manager here shows a file in its folder",
            (path, token) => { asked.Add($"open {path} {token}"); return null; });

        Assert.True(ShellLauncher.Reveal("/home/me/repo/src/app.cs", out _, "token-7"));

        Assert.Equal(["open /home/me/repo/src token-7"], asked);
    }

    [Fact]
    public void AnOpenThatFails_SaysWhy()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var standIns = StandIns((paths, token) => null, (path, token) => "Couldn't start Kate: gone");

        Assert.False(ShellLauncher.Open("/home/me/notes.txt", out var error, "token-1"));

        Assert.Equal("Couldn't start Kate: gone", error);
    }

    [Fact]
    public void ShowItemsSendsFileUris_AndTheTokenAsTheStartupId()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using (bus)
        {
            var fileManager = bus.Serve(FileManagerItems.Service, new FakeFileManager());

            Assert.Null(FileManagerItems.Show(["/home/me/my repo/a#b.txt", "/home/me/ö.txt"], "token-3", bus.Address));

            var call = Assert.Single(fileManager.Calls);
            Assert.Equal(["file:///home/me/my%20repo/a%23b.txt", "file:///home/me/%C3%B6.txt"], call.Uris);
            Assert.Equal("token-3", call.StartupId);
        }
    }

    [Fact]
    public void ShowItemsWithNoFileManagerOnTheBus_SaysSo()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using (bus)
        {
            Assert.Equal("No file manager here shows a file in its folder",
                FileManagerItems.Show(["/home/me/a.txt"], null, bus.Address));
        }
    }

    [Fact]
    public void ShowItemsRefusesARelativePath() =>
        Assert.Equal("Not a path on this computer: src/a.txt", FileManagerItems.Show(["src/a.txt"], null, "unix:path=/nowhere"));

    // ── Harness ──────────────────────────────────────────────────────────

    private static Restore StandIns(Func<IReadOnlyList<string>, string?, string?> show, Func<string, string?, string?> open)
    {
        var restore = new Restore(ShellLauncher.ShowItems, ShellLauncher.OpenOnDesktop);
        ShellLauncher.ShowItems = show;
        ShellLauncher.OpenOnDesktop = open;
        return restore;
    }

    private sealed record Restore(Func<IReadOnlyList<string>, string?, string?> Show, Func<string, string?, string?> Open) : IDisposable
    {
        public void Dispose()
        {
            ShellLauncher.ShowItems = Show;
            ShellLauncher.OpenOnDesktop = Open;
        }
    }

    internal sealed class FakeFileManager : IPathMethodHandler
    {
        public List<(string[] Uris, string StartupId)> Calls { get; } = [];
        public string Path => "/org/freedesktop/FileManager1";
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            var request = context.Request;
            if (request.InterfaceAsString != FileManagerItems.Service || request.MemberAsString != "ShowItems")
            {
                context.ReplyUnknownMethodError();
                return default;
            }
            var reader = request.GetBodyReader();
            var uris = reader.ReadArrayOfString();
            var startupId = reader.ReadString();
            lock (Calls) Calls.Add((uris, startupId));
            using var writer = context.CreateReplyWriter(null);
            context.Reply(writer.CreateMessage());
            return default;
        }
    }
}
