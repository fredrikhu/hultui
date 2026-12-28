using System.Diagnostics;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Headless;
using HultUI.Terminal.Emulation;
using Xunit;

namespace HultUI.Terminal.Pty.Tests;

/// <summary>
/// Keys and resizes through ConPTY, driven through the element as a user would, to a native
/// console program (the test child's <c>events</c> mode, which reports every input record) and
/// to Git for Windows' own programs.
/// </summary>
public class ConPtyInputTests
{
    /// <summary>The element on a real pseudoconsole, focused, in a headless window.</summary>
    private sealed class Shown : IDisposable
    {
        public Shown(PtyLaunch launch)
        {
            Session = HeadlessSession.Create(900, 600);
            // The program starts at the size it is shown at, once the element has laid out its
            // grid. Started at another and resized as it lays out, the resize lands while the
            // program starts, and Git for Windows' programs miss about one resize in six until the
            // next input arrives, throwing away its first key (problem 22). In vim that key was
            // the first round's A: `hello` ran as normal-mode commands, its o opened a line in
            // insert mode, and the file came out a hello short — on CI once, and 4 of 30 times
            // here with a resize forced into vim's start.
            Controller = new TerminalController(new DeferredConnection(
                async (size, ct) => await PtyConnection.StartAsync(launch, size.Columns, size.Rows, ct)));
            var element = TerminalElement.New(Controller).FlexGrow(1);
            Session.Window.SetRoot(Flex.Column().Children(element));
            Session.PumpFrames(2);
            element.Focus();
            Session.PumpFrame();
        }

        public HeadlessSession Session { get; }
        public TerminalController Controller { get; }
        public HeadlessWindow Window => Session.Window;
        public string Screen => Controller.ReadScreen();

        public void WaitFor(Func<string, bool> condition, string what)
        {
            try { Session.PumpUntil(() => condition(Screen), PtyTerm.Patience); }
            catch (TimeoutException) { Assert.Fail($"timed out waiting for {what}; the screen shows:\n{Screen}"); }
        }

        public bool Within(Func<string, bool> condition, int milliseconds) =>
            Within(condition, TimeSpan.FromMilliseconds(milliseconds));

        public bool Within(Func<string, bool> condition, TimeSpan time)
        {
            try { Session.PumpUntil(() => condition(Screen), time); return true; }
            catch (TimeoutException) { return false; }
        }

        public void Command(string command)
        {
            Window.TypeText(command);
            Window.PressKey(KeyCode.Enter, text: "");
        }

        /// <summary>Resizes the window between two sizes, and waits until the grid follows.</summary>
        public void Resize(int round)
        {
            int columns = Controller.Columns;
            Window.SetClientSize(round % 2 == 0 ? 700 : 900, round % 2 == 0 ? 450 : 600);
            Session.PumpUntil(() => Controller.Columns != columns, TimeSpan.FromSeconds(10));
        }

        public void AssertWin32InputMode()
        {
            var snapshot = new TerminalSnapshot();
            Controller.CopySnapshot(snapshot);
            Assert.True((snapshot.Modes & TerminalModes.Win32Input) != 0, "ConPTY did not ask for win32-input-mode");
        }

        public void Dispose()
        {
            Controller.Dispose();
            Session.Dispose();
        }
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void ANativeConsoleProgram_ReadsTheAmbiguousKeysExactly()
    {
        // What a program reading console key events (PSReadLine, .NET's Console.ReadKey) gets. As
        // VT bytes, Ctrl+Space arrived as virtual key 0x40 with no character, and the others each
        // after a bare press of their modifier.
        using var t = new Shown(PtyTerm.ChildLaunch("events"));
        t.WaitFor(s => s.Contains("READY"), "the program");
        t.AssertWin32InputMode();
        string[] Keys() => t.Screen.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("KEY ")).ToArray();

        t.Window.PressKey(KeyCode.Space, KeyModifiers.Ctrl, layoutKey: ' ', modifierKeys: ModifierKeys.CtrlLeft, text: " ");
        t.Window.PressKey(KeyCode.Backspace, KeyModifiers.Ctrl, modifierKeys: ModifierKeys.CtrlLeft, text: "");
        t.Window.PressKey(KeyCode.A, KeyModifiers.Alt, layoutKey: 'a', modifierKeys: ModifierKeys.AltLeft, text: "");
        t.Window.PressKey(KeyCode.Escape, text: "");
        t.Window.TypeText("b");
        t.Within(_ => Keys().Length >= 5, PtyTerm.Patience);

        // virtual key, scan code, character, modifier state: Ctrl+Space, Ctrl+Backspace, Alt+A,
        // Escape, b.
        string[] expected = ["KEY 32 57 32 8", "KEY 8 14 127 8", "KEY 65 30 97 2", "KEY 27 1 27 0", "KEY 66 48 98 0"];
        var read = Keys();
        Assert.True(read.SequenceEqual(expected), "the program read: " + string.Join(", ", read));
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void ANativeConsoleProgram_SeesEveryResize_AndTheKeyAfterIt()
    {
        // ConPTY's side of problem 22: the resize reaches a native program at once and loses no
        // key. Git for Windows' programs lose one (GitsPrograms_LoseNoKeyAfterAResize).
        using var t = new Shown(PtyTerm.ChildLaunch("events"));
        t.WaitFor(s => s.Contains("READY"), "the program");
        string Last() => t.Screen.Split('\n').Select(l => l.TrimEnd()).LastOrDefault(l => l.Length > 0) ?? "";
        for (int round = 0; round < 20; round++)
        {
            t.Resize(round);
            var size = $"SIZE {t.Controller.Columns} {t.Controller.Rows}";
            Assert.True(t.Within(_ => Last().StartsWith(size), PtyTerm.Patience), $"round {round}: no '{size}', the screen ends '{Last()}'");
            char key = (char)('a' + round % 16); // a to p: q ends the child
            t.Window.TypeText(key.ToString());
            Assert.True(t.Within(_ => Last().StartsWith("KEY ") && Last().Split(' ')[3] == ((int)key).ToString(), PtyTerm.Patience),
                $"round {round}: '{key}' lost, the screen ends '{Last()}'");
        }
        t.Window.TypeText("q");
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterAResize_TheCursorIsWhereConPtyHasIt()
    {
        // A program that asks the console where its cursor is (PSReadLine does) writes there next, and
        // ConPTY says so by row and column. So the emulator's cursor has to be in the same cell. The
        // prompts here have the cursor right after the text, or after a space, and widths that end
        // before the cursor, at it, and in the middle of a wide character.
        // The last has it on the first row, with text below it that grows past the last one.
        string[] texts =
        [
            "C:\\dir>", "PS C:\\> ", "one|two|PS C:\\dir> ab \u6771\u4EAC", "$ \u6771\u4EACab ",
            string.Join("|", Enumerable.Repeat("a line of text", 12)) + "^[[1;4H",
        ];
        int[] widths = [30, 12, 9, 8, 7, 6, 5, 11, 4, 30];
        var steps = string.Join(" ", widths.Select(w => $"{w}x12"));
        AssertAgrees(screens: false, [.. texts.Select(text => (steps, new[] { text }))]);
    }

    // Thirty lines and a prompt fill every screen here, and leave rows above it.
    private static readonly string Lines = string.Join("|", Enumerable.Range(1, 30).Select(i => $"line {i} of the output")) + "|PS> ";
    private static readonly string LongLines =
        string.Join("|", Enumerable.Range(1, 30).Select(i => $"line {i} " + new string((char)('a' + i % 26), 50))) + "|PS> ";

    [ProgramFact("dotnet", windowsOnly: true)]
    public void WithAFullScreen_WhatIsTypedAfterAResize_GoesWhereConPtyHasIt()
    {
        // ConPTY has no scrollback. A taller window, or a wider one in which wrapped lines join, brings no
        // row back in the console, and when one came back here the text typed next was in the middle of the
        // old output. The whole screens are compared, with that text on them. At the top the console can
        // have the end of a line that is whole here.
        string[] lines = [Lines, "abc"];
        AssertAgrees(screens: true,
            ("40x10 40x15 n", lines),                     // taller
            ("40x12 40x13 40x14 40x16 n", lines),         // taller, as a drag has it
            ("16x10 40x10 n", lines),                     // wider: wrapped lines join
            ("16x10 40x15 n", lines),                     // both
            ("40x12 16x12 40x12 n", lines),               // narrower and back
            ("40x12 40x5 40x12 n", lines),                // shorter and back
            ("40x12 40x5 n 40x12 n", [Lines, "a|b", "c"]));
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void WithAFullScreenOfWrappedLines_TheCursorIsOnTheRowConPtyHasItOn()
    {
        // The console can have lost the first rows of the line at the top of its screen. It wraps what
        // it has left of that line by itself, and it can take another number of rows than the whole line
        // does here. So the cursor alone is compared: the top line is not the same text.
        string[] lines = [LongLines, "abc"];
        AssertAgrees(screens: false,
            ("40x12 60x12 n", lines),
            ("40x12 20x12 40x12 n", lines),
            ("40x12 40x5 40x12 n", lines),
            ("41x11 60x11 25x11 41x11 n", lines),
            ("40x12 38x11 33x9 27x7 22x6 27x8 35x10 44x13 60x15 n", lines));
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterALineFeedInAWrappedLine_TheRowsJoinAsInConPty()
    {
        // Three rows at the first width. The console ends the line with each line feed, IND and NEL that
        // leaves a row of it, with text on the row or without, and joins only the rest in a wider window.
        const string line = "the first row of it the second row of i the third";
        string[] after =
        [
            "ab|cd", "ab^[Dcd", "ab^[Ecd", // written over
            "||^[[9C", "|^[[3Cx",          // moved in, as bash's End key does
            "ab||cd", "",
        ];
        AssertAgrees(screens: true, [.. after.Select(text => ("20x12 60x12 n 15x12 60x12", new[] { $"one|{line}^[[2A^[[1G{text}", "z" }))]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterRowsMoveInAPartOfTheScreen_TheRowsJoinAsInConPty()
    {
        // Two lines of three rows at the first width. A row takes its wrap along in the console, and one that
        // is emptied keeps the wrap it had, so blank rows join with the text around them. The widths after
        // the first are those at which a blank row at the end of a line takes a row of its own.
        const string line = "abcdefghijklmnopqrstuvwxy|ABCDEFGHIJKLMNOPQRSTUVWXY|end";
        string[] moves =
        [
            "^[[2;5r^[[5;1H|", "^[[2;5r^[[S", "^[[2;5r^[[2S", "^[[2;5r^[[9S",    // up
            "^[[2;5r^[[2;1H^[M", "^[[2;5r^[[2T", "^[[2;6r^[[T",                // down
            "^[[1;4r^[[4;1H|", "^[[1;5r^[[S",                                  // from the first row on
            "^[[2;5r^[[5;1H0123456789xy", "^[[1;5r^[[5;1H0123456789xy",         // a wrap that scrolls
            "^[[2;1H^[[M", "^[[2;1H^[[2M", "^[[3;1H^[[L", "^[[1;1H^[[L",        // DL and IL
            "^[[2;3r^[[2S", "^[[1;6r^[[T^[[2;1H^[[2M",
        ];
        AssertAgrees(screens: true, [.. moves.Select(move => ("10x20 60x20 15x20 20x20 n 60x20", new[] { $"{line}{move}^[[r^[[12;1H", "z" })),
            .. moves[^2..].Select(move => ("10x24 5x24 20x24 n", new[] { $"{line}{move}^[[r^[[12;1H", "z" }))]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterAnErase_TheRowsJoinAsInConPty()
    {
        // The console only blanks the cells: a row keeps its wrap, and blank rows join with the text around
        // them. ESC[2J is the exception, because it scrolls the rows away.
        const string line = "abcdefghijklmnopqrstuvwxy|ABCDEFGHIJKLMNOPQRSTUVWXY|end";
        string[] erases =
        [
            "^[[2;5H^[[K", "^[[1;5H^[[K", "^[[2;1H^[[Kxyz", "^[[2;5H^[[1K", "^[[2;5H^[[2K",      // EL
            "^[[2;5H^[[J", "^[[H^[[J", "^[[H^[[Jxyz|123", "^[[2;5H^[[1J", "^[[5;1H^[[1J^[[Hxyz", // ED
            "^[[2J^[[Hxyz^[[2;1H123", "^[[H^[[J^[[2J^[[Hxyz^[[2;1H123",
            "^[[2;5H^[[?K", "^[[2;5H^[[?J", "^[[2;5H^[[?1J", "^[[?2J",                           // DECSEL, DECSED
            "^[[2;5H^[[1\"qPQR^[[0\"q^[[?2J",
            "^[[?45h^[[1;5H^[[K^[[2;1H\bX^[[?45l", "^[[?1045h^[[2;1H^[[5DX^[[?1045l",            // no reverse wraparound
        ];
        AssertAgrees(screens: true, [.. erases.Select(erase => ("10x20 60x20 15x20 n 60x20", new[] { $"{line}{erase}^[[12;1H", "z" }))]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterAnEraseRightAfterAFullRow_TheTextGoesOnWhereConPtyHasIt()
    {
        // The console forgets the wrap that is due after a full row, with every erase: it blanks the last cell
        // and puts the next character there. So the texts differ at once, before any resize.
        string[] erases = ["K", "1K", "2K", "J", "1J", "2J", "3J", "?K", "?1K", "?2K", "?J", "?1J", "?2J", "X"];
        AssertAgrees(screens: true,
        [
            .. erases.Select(erase => ("10x14 60x14 15x14 n", new[] { $"one|abcdefghij^[[{erase}xyz^[[12;1H", "z" })),
            .. new[] { "K", "J", "?K" }.Select(erase => ("10x14 60x14 n", new[] { $"one|abcdefghij^[[{erase}", "z" })),
            ("10x14 60x14 n", ["abcdefgh\u6771^[[Kxyz^[[12;1H", "z"]),                      // half of a wide character
            ("10x14 n", ["^[[?69h^[[2;6s^[[1;2Habcde^[[Kxyz^[[?69l^[[12;1H", "z"]),        // at a right margin
            ("10x14 n", ["^[[?1049h^[[Habcdefghij^[[Kxyz^[[12;1H", "z"]),
        ]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void OtherCommandsRightAfterAFullRow_LeaveTheTextWhereConPtyHasIt()
    {
        // Autowrap off, and a line size, forget the wrap too. DECIC and DECDC keep it, and change the last column
        // of every row.
        string[] commands = ["[?7l^[[?7h", "#5", "['}", "['~", "[2'}", "[2'~"];
        AssertAgrees(screens: true,
        [
            .. commands.Select(command => ("10x14 60x14 15x14 n", new[] { $"abcdefghijklmnop|abcdefghij^[{command}xyz^[[12;1H", "z" })),
            .. new[] { "['}", "['~" }.Select(command => ("10x14 n", new[] { $"abcdefgh\u6771^[{command}xyz^[[12;1H", "z" })),
            .. new[] { "#5", "['}", "['~" }.Select(command => ("10x14 n", new[] { $"^[[?69h^[[2;6s^[[1;2Habcde^[{command}xyz^[[?69l^[[12;1H", "z" })),
        ]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterAReset_TheRowsAreApartAsInConPty()
    {
        // ESC c blanks the screen, and the console has no wrapped row on it then. What is written on two of
        // the rows stays two lines in a wider window.
        const string line = "abcdefghijklmnopqrstuvwxy|ABCDEFGHIJKLMNOPQRSTUVWXY|end";
        AssertAgrees(screens: true,
            [.. new[] { "", "^[[Hxyz^[[2;1H123", "abcdefghijklmnopqrstuvwxy" }
                .Select(text => ("10x14 60x14 6x14 n 20x14", new[] { $"{line}^[c{text}^[[12;1H", "z" })),
             ("10x14 60x14 n", [$"{line}^[[?1049h{line}^[c^[[Hxyz^[[2;1H123^[[12;1H", "z"])]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AfterAnEraseBelowTheCursor_ASmallerWindow_KeepsTheRowsConPtyKeeps()
    {
        // The erased rows are still a line, so they take rows in a smaller window and the text above goes up.
        // The console wraps at the new width first and takes rows off after that, and each step takes one
        // blank row off the end of the line.
        const string lines = "AB|CD|EF|GH|abcdefghijklmnopqrstuvwxy";
        string[] steps =
        [
            "10x8 7x5 n 20x8", "10x8 7x6 n", "10x8 6x5 n", "10x8 10x5 n", "10x8 10x4 n", "10x8 20x5 n",
            "10x8 10x7 10x6 10x5 10x4 n", "10x8 7x8 7x5 n", "10x8 9x7 8x6 7x5 12x4 n 10x8",
        ];
        AssertAgrees(screens: true, [.. from erase in new[] { "^[[5;1H^[[J", "^[[6;1H^[[J" }
            from step in steps select (step, new[] { $"{lines}{erase}^[[4;1H", "z" })]);
    }

    [ProgramFact("dotnet", windowsOnly: true)]
    public void AResizeUnderAFullScreenProgram_LeavesThePromptWhereConPtyHasIt()
    {
        // The console host resizes its main screen once, when the program ends, and then puts the cursor on
        // the row it was saved on.
        string[] texts = [LongLines, "^[[?1049h^[[Hfull screen|two", "^[[?1049l", "abc"];
        AssertAgrees(screens: false,
            ("40x12 n 40x16 n n", texts),
            ("40x12 n 40x5 40x12 n n", texts),
            ("40x12 n 60x12 n n", texts),
            ("40x12 n 20x12 30x9 60x14 n n", texts));
    }

    /// <summary>
    /// Takes the test child through each run on a ConPTY of its own, with the emulator beside it, and fails
    /// where the two have the cursor in different cells, or other text on the screen. The steps of a run
    /// are sizes ("40x12", the first being the one it starts at) and "n", at which the child prints
    /// the next of its texts.
    /// </summary>
    private static void AssertAgrees(bool screens, params (string Steps, string[] Texts)[] runs)
    {
        var wrong = new List<string>();
        Parallel.ForEach(runs, new ParallelOptions { MaxDegreeOfParallelism = 2 }, run =>
        {
            bool agreed;
            lock (wrong) agreed = wrong.Count == 0;
            var found = Differences(run.Steps, run.Texts, screens, patient: agreed);
            lock (wrong) wrong.AddRange(found);
        });
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    internal static List<string> Differences(string steps, string[] texts, bool screens = false, bool patient = true)
    {
        var wrong = new List<string>();
        var file = Path.Combine(Path.GetTempPath(), $"hultui-cursor-{Environment.ProcessId}-{Guid.NewGuid():N}.txt");
        try
        {
            var sizes = steps.Split(' ');
            var (columns, rows) = SizeOf(sizes[0]);
            // The program starts once the emulator has its first size: text that came before would be
            // wrapped at another width.
            using var controller = new TerminalController(new DeferredConnection(async (size, ct) =>
                await PtyConnection.StartAsync(PtyTerm.ChildLaunch(["cursor", file, .. texts]), size.Columns, size.Rows, ct)));
            int written = 1;
            for (int i = 0; i < sizes.Length; i++)
            {
                if (sizes[i] == "n")
                {
                    written++;
                    controller.Send("n");
                }
                else
                {
                    (columns, rows) = SizeOf(sizes[i]);
                    controller.Resize(columns, rows);
                }
                string[]? there = null;
                var limit = Stopwatch.StartNew();
                while (there is null)
                {
                    Assert.True(limit.Elapsed < PtyTerm.Patience, $"'{texts[0]}' at step {i + 1} of {steps}: the program did not answer");
                    Thread.Sleep(5);
                    if (LastLine(file) is { } last && last.Split(' ', 6) is var report
                        && report[0] == $"{columns}" && report[1] == $"{rows}" && report[4] == $"{written}") there = report;
                }
                // The text itself is on its way through the pipe at first, for seconds on a busy machine. After a
                // difference the later steps and runs mostly differ too, and are not worth that wait each.
                var settle = patient && wrong.Count == 0 ? PtyTerm.Patience : TimeSpan.FromSeconds(1.5);
                var expected = Said(there[2], there[3], there[5]);
                var here = "";
                limit.Restart();
                while (!Same(here, expected) && limit.Elapsed < settle)
                {
                    if (here.Length > 0) Thread.Sleep(10);
                    var snapshot = new TerminalSnapshot();
                    controller.CopySnapshot(snapshot);
                    here = Said($"{snapshot.CursorColumn}", $"{snapshot.CursorRow}", controller.ReadScreen().Replace('\n', '|'));
                }
                if (!Same(here, expected))
                    wrong.Add($"'{string.Join("' '", texts)}' at step {i + 1} of {steps}: {here}, and in the console {expected}");
            }
            controller.Send("q");
        }
        finally { File.Delete(file); }
        return wrong;

        string Said(string x, string y, string screen) => screens ? $"{x},{y} |{screen.TrimEnd('|')}" : $"{x},{y}";

        // "x,y", and then "|" before each row.
        static bool Same(string here, string there) => here.Split('|', 3) is var h && there.Split('|', 3) is var t
            && h[0] == t[0] && h.Length == t.Length && (h.Length < 2 || h[1].EndsWith(t[1], StringComparison.Ordinal)) && h.Skip(2).SequenceEqual(t.Skip(2));

        static (int, int) SizeOf(string size) => (int.Parse(size.Split('x')[0]), int.Parse(size.Split('x')[1]));

        // The last whole line of a file that another process is writing.
        static string? LastLine(string file)
        {
            if (!File.Exists(file)) return null;
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var lines = reader.ReadToEnd().Split('\n');
            return lines.Length < 2 ? null : lines[^2];
        }
    }

    [GitVimFact]
    public void GitsVim_LeavesInsertModeOnEscape()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hultui-vim-{Environment.ProcessId}.txt");
        File.Delete(file);
        // -n: no swap file, or a run that is killed leaves one that stops the next at a prompt.
        using var t = new Shown(new PtyLaunch(GitVimFactAttribute.Vim!, "-u", "NONE", "-i", "NONE", "-N", "-n", file));
        t.WaitFor(s => s.Split('\n').Count(l => l.TrimEnd() == "~") > 5, "vim");
        t.AssertWin32InputMode();

        for (int round = 0; round < 3; round++)
        {
            t.Window.TypeText("Ahello");
            t.WaitFor(s => s.Contains("-- INSERT --"), $"insert mode, round {round}");
            t.Window.PressKey(KeyCode.Escape, text: "");
            t.WaitFor(s => !s.Contains("-- INSERT --"), $"Escape to leave insert mode, round {round}");
        }
        t.Command(":wq");
        t.Session.PumpUntil(() => t.Controller.State == TerminalState.Exited, PtyTerm.Patience);
        Assert.Equal("hellohellohello", File.ReadAllText(file).Trim());
        File.Delete(file);
    }

    /// <summary>
    /// Problem 22, measured: Git for Windows' MSYS2 runtime (3.6.6 in Git 2.53) misses about one
    /// resize in six until the next input arrives, and throws away the first character of it. Not
    /// the terminal's to fix (docs/design/TERMINAL.md), so this runs only when asked
    /// (<c>HULTUI_TERMINAL_MEASURE=1</c>), to see whether a newer Git still loses keys.
    /// </summary>
    [GitVimFact(measurement: true)]
    public void GitsPrograms_LoseNoKeyAfterAResize()
    {
        var bash = Path.Combine(Path.GetDirectoryName(GitVimFactAttribute.Vim!)!, "bash.exe");
        using var t = new Shown(new PtyLaunch(bash, "--norc", "--noprofile", "-i"));
        t.WaitFor(s => s.Contains('$'), "bash");
        var lost = new List<int>();
        for (int round = 0; round < 30; round++)
        {
            t.Resize(round);
            t.Within(_ => false, 300);
            t.Command($"echo R{round}X");
            if (!t.Within(s => s.Contains($"\nR{round}X"), 3000)) lost.Add(round); // "cho: command not found"
            t.Command("clear");
            t.Within(_ => false, 200);
        }
        Assert.True(lost.Count == 0, $"the first key after the resize was lost in {lost.Count} of 30 rounds ({string.Join(", ", lost)})");
    }
}

/// <summary>Runs on Windows where Git for Windows' vim is installed; a measurement also only when
/// <c>HULTUI_TERMINAL_MEASURE=1</c>.</summary>
internal sealed class GitVimFactAttribute : FactAttribute
{
    public static readonly string? Vim = OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "Git", "usr", "bin", "vim.exe") is var vim && File.Exists(vim) ? vim : null
        : null;

    public GitVimFactAttribute(bool measurement = false)
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only: this is about ConPTY";
        else if (Vim is null) Skip = "Git for Windows' vim is not installed";
        else if (measurement && Environment.GetEnvironmentVariable("HULTUI_TERMINAL_MEASURE") != "1")
            Skip = "a measurement: set HULTUI_TERMINAL_MEASURE=1";
    }
}
