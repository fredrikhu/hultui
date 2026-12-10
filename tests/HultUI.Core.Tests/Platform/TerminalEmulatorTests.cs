using System.Diagnostics;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Core.Tests.Platform;

/// <summary>
/// Which terminal a Linux desktop opens, and the arguments it gets. Installed programs are faked
/// (a lookup that knows a few names), so the choice is tested on any machine; the shell wrapper is
/// run for real through /bin/sh.
/// </summary>
public class TerminalEmulatorTests
{
    private static Func<string, string?> Installed(params string[] names) =>
        name => names.Contains(Path.GetFileName(name)) ? "/usr/bin/" + Path.GetFileName(name) : null;

    private static string[] Args(ProcessStartInfo psi) => [.. psi.ArgumentList];

    [Fact]
    public void OnKde_ItIsKonsole_ToldTheFolderAndTheCommand()
    {
        var t = TerminalEmulator.Find(null, Installed("gnome-terminal", "konsole", "ghostty"), null, "KDE")!;

        Assert.Equal("konsole", t.Name);
        var open = t.Open("/home/me/a b");
        Assert.Equal("/usr/bin/konsole", open.FileName);
        Assert.Equal(["--workdir", "/home/me/a b"], Args(open));
        Assert.Equal("/home/me/a b", open.WorkingDirectory);
        Assert.False(open.UseShellExecute);
        Assert.Equal(["--workdir", "/d", "-e", "ls", "-la"], Args(t.Run("/d", ["ls", "-la"])!));
    }

    [Fact]
    public void OnGnome_PtyxisThenConsoleThenGnomeTerminal_EachToldTheFolder()
    {
        // gnome-terminal and ptyxis open the window from a server: the launch's working
        // directory never reaches it, so the folder has to be an argument.
        var fedora = TerminalEmulator.Find(null, Installed("ptyxis", "gnome-terminal"), null, "GNOME")!;
        Assert.Equal("ptyxis", fedora.Name);
        Assert.Equal(["--new-window", "--working-directory=/d", "--", "htop"], Args(fedora.Run("/d", ["htop"])!));

        var older = TerminalEmulator.Find(null, Installed("gnome-terminal"), null, "ubuntu:GNOME")!;
        Assert.Equal("gnome-terminal", older.Name);
        Assert.Equal(["--working-directory=/d", "--", "htop"], Args(older.Run("/d", ["htop"])!));
    }

    [Fact]
    public void TheAppsChoiceComesFirst_ThenTerminalVariable_ThenTheDesktop()
    {
        var installed = Installed("konsole", "ghostty", "kitty");

        Assert.Equal("kitty", TerminalEmulator.Find("kitty", installed, "ghostty", "KDE")!.Name);
        Assert.Equal("ghostty", TerminalEmulator.Find(null, installed, "ghostty", "KDE")!.Name);
        // A choice that is not installed (a Windows setting carried over) falls through.
        Assert.Equal("konsole", TerminalEmulator.Find("wt.exe", installed, null, "KDE")!.Name);

        var ghostty = TerminalEmulator.Find(null, installed, "ghostty", "KDE")!;
        Assert.Equal(["--working-directory=/d", "-e", "vim", "x"], Args(ghostty.Run("/d", ["vim", "x"])!));
        var kitty = TerminalEmulator.Find("kitty", installed, null, null)!;
        Assert.Equal(["--directory", "/d", "vim"], Args(kitty.Run("/d", ["vim"])!));
    }

    [Fact]
    public void AnUnknownTerminalIsOpenedInTheFolder_ButNotGivenCommands()
    {
        var t = TerminalEmulator.Find(null, Installed("my-term"), "my-term", "KDE")!;

        Assert.Equal("my-term", t.Name);
        Assert.False(t.CanRun);
        Assert.Empty(Args(t.Open("/d")));
        Assert.Equal("/d", t.Open("/d").WorkingDirectory);
        Assert.Null(t.Run("/d", ["ls"]));
    }

    [Fact]
    public void WithoutADesktopAnyKnownTerminalOnPathWillDo_AndNoneIsNull()
    {
        Assert.Equal("xterm", TerminalEmulator.Find(null, Installed("xterm"), null, null)!.Name);
        Assert.Equal("x-terminal-emulator", TerminalEmulator.Find(null, Installed("x-terminal-emulator", "xterm"), null, "")!.Name);
        Assert.Null(TerminalEmulator.Find(null, Installed(), null, "KDE"));
    }

    [Fact]
    public void ATypedLineRunsInThePersonsShell_ThenThatShellStaysOpen()
    {
        Assert.Equal(["/bin/zsh", "-c", "ls *.txt\nexec \"$0\"", "/bin/zsh"], TerminalEmulator.ShellCommand("ls *.txt", "/bin/zsh"));
        // fish does not take -c the POSIX way: the line runs in sh, and fish is what stays open.
        Assert.Equal(["/bin/sh", "-c", "ls\nexec \"$0\"", "/usr/bin/fish"], TerminalEmulator.ShellCommand("ls", "/usr/bin/fish"));
        Assert.Equal(["/bin/sh", "-c", "ls\nexec \"$0\"", "/bin/sh"], TerminalEmulator.ShellCommand("ls", null));
        Assert.Equal(["/bin/sh", "-c", "ls\nexec \"$0\"", "/bin/sh"], TerminalEmulator.ShellCommand("ls", "zsh"));   // not a path
    }

    /// <summary>The wrapper for real: the line's output, then the shell it hands over to — here a
    /// stand-in that says it started. A line ending in a comment or in <c>&amp;</c> still gets there,
    /// which a <c>;</c> between them would not have managed.</summary>
    [Theory]
    [InlineData("echo 'a \"b\" & c'", "a \"b\" & c\nSHELL\n")]
    [InlineData("echo hi # and a comment", "hi\nSHELL\n")]
    [InlineData("true &", "SHELL\n")]
    public void TheWrapperRunsTheLineAndThenTheShell(string line, string expected)
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("hultui-shell-").FullName;
        try
        {
            var fakeShell = Path.Combine(dir, "fish");          // not POSIX: the line runs in /bin/sh
            File.WriteAllText(fakeShell, "#!/bin/sh\necho SHELL\n");
            File.SetUnixFileMode(fakeShell, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var argv = TerminalEmulator.ShellCommand(line, fakeShell);
            var psi = new ProcessStartInfo(argv[0]) { RedirectStandardOutput = true, RedirectStandardInput = true };
            foreach (var a in argv[1..]) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();

            Assert.Equal(expected, output);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
