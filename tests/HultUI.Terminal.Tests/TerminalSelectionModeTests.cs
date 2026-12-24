using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using Xunit;

namespace HultUI.Terminal.Tests;

/// <summary>The selection mode: the text on the screen and in the scrollback moved through, selected,
/// copied and its links opened by keyboard, while the program runs on (docs/plans/25, step 3.5a).</summary>
public class TerminalSelectionModeTests
{
    private const string E = "\x1b";
    private const KeyModifiers Shift = KeyModifiers.Shift, Ctrl = KeyModifiers.Ctrl, CtrlShift = Ctrl | Shift;

    private static string Link(string url, string text, string? id = null) =>
        $"{E}]8;{(id is null ? "" : "id=" + id)};{url}{E}\\{text}{E}]8;;{E}\\";

    /// <summary>A terminal with <paramref name="output"/> on it and the mode on.</summary>
    private static Term InMode(string output, int width = 400, int height = 300, TerminalOptions? options = null)
    {
        var t = Term.Shown(options, width, height);
        t.Emit(output);
        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Session.PumpFrame();
        Assert.True(t.Element!.SelectionMode);
        return t;
    }

    private static string Lines(int count, int from = 1) =>
        string.Concat(Enumerable.Range(from, count).Select(i => $"line {i}\r\n"));

    /// <summary>Presses keys, then says what is selected ("" for nothing).</summary>
    private static string Keys(Term t, params (KeyCode Key, KeyModifiers Modifiers)[] keys)
    {
        foreach (var (key, modifiers) in keys) t.Window.PressKey(key, modifiers);
        return t.Element!.SelectedText ?? "";
    }

    private static string Clipboard(Term t) => t.Window.Window.Clipboard.GetText() ?? "";

    // ──── Moving and selecting ────

    [Fact]
    public void ThePlace_StartsAtTheCursor_AndMovesByCharacterWordRowAndLine()
    {
        using var t = InMode("alpha beta(x)\r\n\r\ntwo words\r\n$ run");

        Assert.Equal("n", Keys(t, (KeyCode.Left, Shift)));
        Assert.Equal("run", Keys(t, (KeyCode.Left, CtrlShift)));
        Assert.Equal("$ run", Keys(t, (KeyCode.Home, Shift)));
        Assert.Equal("words\n$ run", Keys(t, (KeyCode.Left, CtrlShift)));
        Assert.Equal("alpha beta(x)\n\ntwo words\n$ run", Keys(t, (KeyCode.Home, CtrlShift)));

        // Without Shift nothing is selected, and the next one starts where the place is.
        Assert.Equal("", Keys(t, (KeyCode.Right, Ctrl)));
        Assert.Equal("beta", Keys(t, (KeyCode.Right, CtrlShift)));
        Assert.Equal("beta(x)", Keys(t, (KeyCode.End, Shift)));
        Assert.Equal("beta(x)\n", Keys(t, (KeyCode.Right, Shift)));
        // Past the empty line in one step, as in a text field.
        Assert.Equal("beta(x)\n\ntwo", Keys(t, (KeyCode.Right, CtrlShift), (KeyCode.Right, CtrlShift)));

        Assert.Equal("alpha beta(x)\n\ntwo words\n$ run", Keys(t, (KeyCode.A, Ctrl)));
        Assert.Equal("", t.Settle());
    }

    [Fact]
    public void UpAndDown_KeepTheColumn_AndStopAtTheEnds()
    {
        using var t = InMode("first row\r\nab\r\nthird row");

        Keys(t, (KeyCode.Left, Ctrl), (KeyCode.Right, 0));   // third r|ow
        Assert.Equal("\nthird r", Keys(t, (KeyCode.Up, Shift)));   // "ab" is shorter
        Assert.Equal("ow\nab\nthird r", Keys(t, (KeyCode.Up, Shift)));
        Assert.Equal("ow\nab\nthird r", Keys(t, (KeyCode.Up, Shift)));
        Assert.Equal("", Keys(t, (KeyCode.Down, Shift), (KeyCode.Down, Shift), (KeyCode.Down, Shift)));
        Assert.Equal("ow", Keys(t, (KeyCode.Right, CtrlShift), (KeyCode.Right, CtrlShift), (KeyCode.Right, Shift)));
    }

    [Fact]
    public void AWideCharacterAndACluster_AreOneStep()
    {
        using var t = InMode("a東e\u0301👩‍💻z");

        Assert.Equal("z", Keys(t, (KeyCode.Left, Shift)));
        Assert.Equal("👩‍💻z", Keys(t, (KeyCode.Left, Shift)));
        Assert.Equal("e\u0301👩‍💻z", Keys(t, (KeyCode.Left, Shift)));
        Assert.Equal("東e\u0301👩‍💻z", Keys(t, (KeyCode.Left, Shift)));
        Assert.Equal("a", Keys(t, (KeyCode.Left, 0), (KeyCode.Left, 0), (KeyCode.Right, Shift)));
        Assert.Equal("a東", Keys(t, (KeyCode.Right, Shift)));
        Assert.Equal("a東e\u0301", Keys(t, (KeyCode.Right, Shift)));
        Assert.Equal("a東e\u0301👩‍💻", Keys(t, (KeyCode.Right, Shift)));
        Assert.Equal("a東e\u0301👩‍💻z", Keys(t, (KeyCode.Right, Shift)));
    }

    [Fact]
    public void ALineThatWraps_IsOneLine_AndHomeAndEndAreTheRows()
    {
        using var t = Term.Shown();
        int columns = t.Controller.Columns;
        t.Emit(new string('x', columns - 3) + " wrapped\r\nnext");
        t.Element!.SelectionMode = true;

        Keys(t, (KeyCode.Home, Ctrl));
        Assert.Equal(new string('x', columns - 3) + " wr", Keys(t, (KeyCode.End, Shift)));
        Assert.Equal(new string('x', columns - 3) + " wra", Keys(t, (KeyCode.Right, Shift)));
        Assert.Equal("wrapped\n", Keys(t, (KeyCode.Home, Ctrl), (KeyCode.Right, Ctrl), (KeyCode.Right, CtrlShift)));
        Assert.Equal("apped", Keys(t, (KeyCode.Up, 0), (KeyCode.Home, 0), (KeyCode.End, Shift)));
    }

    [Fact]
    public void PagesAndTheBuffersEnds_BringThePlaceIntoView()
    {
        using var t = InMode(Lines(200) + "end");
        int rows = t.Controller.Rows;

        Assert.StartsWith($"e {202 - rows}\nline", Keys(t, (KeyCode.PageUp, Shift)));
        t.Session.PumpFrame();
        Assert.Equal("end", t.Row(rows - 1));
        Keys(t, (KeyCode.PageUp, 0));
        t.Session.PumpFrame();
        Assert.NotEqual("end", t.Row(rows - 1));

        Keys(t, (KeyCode.Home, Ctrl));
        Assert.Equal("line 1", t.Row(0));
        Assert.Equal("line 1", Keys(t, (KeyCode.End, Shift)));
        Keys(t, (KeyCode.End, Ctrl));
        Assert.Equal("end", t.Row(rows - 1));
    }

    // ──── Copying and leaving the mode ────

    [Fact]
    public void Enter_CopiesTheSelection_AndEndsTheMode_AndCtrlC_CopiesAndGoesOn()
    {
        using var t = InMode("one two");

        Keys(t, (KeyCode.Left, CtrlShift), (KeyCode.C, Ctrl));
        Assert.Equal("two", Clipboard(t));
        Assert.True(t.Element!.SelectionMode);

        Keys(t, (KeyCode.Left, CtrlShift), (KeyCode.Enter, 0));
        Assert.Equal("one two", Clipboard(t));
        Assert.Equal((false, null), (t.Element.SelectionMode, t.Element.SelectedText));
        Assert.Equal("", t.Settle());

        t.Window.PressKey(KeyCode.Enter);
        Assert.Equal("\r", t.Expect("\r"));
    }

    [Theory]
    [InlineData(KeyCode.Escape, KeyModifiers.None)]
    [InlineData(KeyCode.M, CtrlShift)]
    public void EscapeAndTheShortcut_EndTheMode_AndTheSelection(KeyCode key, KeyModifiers modifiers)
    {
        using var t = InMode("one two");
        Assert.Equal("two", Keys(t, (KeyCode.Left, CtrlShift)));
        Assert.Equal("", Keys(t, (key, modifiers)));
        Assert.False(t.Element!.SelectionMode);
        Assert.Equal("", t.Settle());
    }

    /// <summary>In the legacy encoding, the kitty protocol with every key as an escape code, and
    /// win32-input-mode: the program hears what is typed and nothing else.</summary>
    [Theory]
    [InlineData("", TerminalConnectionTraits.None)]
    [InlineData("\x1b[>9u", TerminalConnectionTraits.None)]
    [InlineData("\x1b[?9001h", TerminalConnectionTraits.WantsWin32Input)]
    [InlineData("\x1b[?1049h", TerminalConnectionTraits.None)]
    public void NoKeyReachesTheProgram_ButTypingEndsTheMode(string modes, TerminalConnectionTraits traits)
    {
        using var t = Term.Shown(traits: traits);
        t.Emit(modes + "one two");
        t.Settle();
        t.Window.PressKey(KeyCode.M, CtrlShift);

        Keys(t, (KeyCode.F5, 0), (KeyCode.Delete, 0), (KeyCode.Backspace, 0), (KeyCode.D, Ctrl), (KeyCode.B, KeyModifiers.Alt),
            (KeyCode.Up, Ctrl), (KeyCode.Left, 0), (KeyCode.Escape, KeyModifiers.Alt), (KeyCode.Space, Ctrl));
        Assert.True(t.Element!.SelectionMode);
        Assert.Equal("", t.Settle());

        t.Window.TypeText("x");
        Assert.False(t.Element.SelectionMode);
        Assert.NotEqual("", t.Settle());
    }

    [Fact]
    public void APress_EndsTheMode_AndSelectsAsEver()
    {
        using var t = InMode("one two");
        Keys(t, (KeyCode.Left, CtrlShift));
        var (x, y) = t.CellCentre(1, 0);
        t.Window.DoubleClick(x, y);
        Assert.Equal((false, "one"), (t.Element!.SelectionMode, t.Element.SelectedText));
    }

    [Fact]
    public void APasteAndAnInputMethod_EndTheMode_AndGoToTheProgram()
    {
        using var t = InMode("one two");
        t.Window.Window.Clipboard.SetText("pasted");
        t.Window.PressKey(KeyCode.V, CtrlShift);
        Assert.False(t.Element!.SelectionMode);
        Assert.Equal("pasted", t.Expect("pasted"));

        t.Element.SelectionMode = true;
        t.Window.Compose("にほ");
        Assert.False(t.Element.SelectionMode);
        t.Window.TypeText("日本");
        Assert.Equal("日本", t.Expect("日本"));
    }

    /// <summary>The focus gone, the selection stays for an application's own Copy button; and the program's
    /// output scrolls the view again.</summary>
    [Fact]
    public void WhenTheFocusLeaves_TheModeEnds_AndTheSelectionStays()
    {
        Core.Elements.ButtonElement? after = null;
        using var t = Term.Shown(around: e => Flex.Column().Children(e, after = Button.New("After")));
        t.Emit("one two");
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Keys(t, (KeyCode.Left, CtrlShift));
        after!.Focus();
        t.Session.PumpFrame();
        Assert.Equal((false, "two"), (t.Element!.SelectionMode, t.Element.SelectedText));
        t.Emit("\r\n" + Lines(50));
        Assert.Contains("line 50", t.Screen());
    }

    [Fact]
    public void AnotherController_StartsWithoutTheMode()
    {
        using var t = InMode(Lines(50) + "one two");
        using var other = new TerminalController(new Testing.FakeConnection());
        var first = t.Controller;
        t.Element!.Controller = other;
        Assert.False(t.Element.SelectionMode);
        t.Element.Controller = first;
        t.Emit("\r\n" + Lines(50, 51));   // the first one no longer holds its view
        Assert.Contains("line 100", t.Screen());
    }

    [Fact]
    public void ThePlace_StartsAtTheTop_OfWhatTheUserScrolledUpTo()
    {
        using var t = Term.Shown();
        t.Emit(Lines(200));
        t.Window.PressKey(KeyCode.PageUp, Shift);
        t.Window.PressKey(KeyCode.PageUp, Shift);
        t.Session.PumpFrame();
        string top = t.Row(0);

        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.Equal(top, Keys(t, (KeyCode.End, Shift)));
        t.Window.PressKey(KeyCode.Escape);
        t.Session.PumpFrame();
        Assert.Equal(top, t.Row(0));   // it was not at the bottom, so it stays
    }

    [Fact]
    public void SelectAll_WithoutTheMode_TakesTheScrollbackToo()
    {
        using var t = Term.Shown();
        t.Emit(Lines(200) + "end");
        t.Element!.SelectAll();
        Assert.Equal(Lines(200).ReplaceLineEndings("\n") + "end", t.Element.SelectedText);
        Assert.False(t.Element.SelectionMode);
    }

    // ──── The program runs on ────

    [Fact]
    public void Output_LeavesTheViewAndTheSelectionWhereTheyAre_AndTheEndGoesBackToTheNewest()
    {
        using var t = InMode(Lines(100) + "$ ");
        Keys(t, (KeyCode.Home, 0), (KeyCode.Up, 0), (KeyCode.Up, 0));
        Assert.Equal("line 99\nline 100", Keys(t, (KeyCode.Down, Shift), (KeyCode.End, Shift)));
        string screen = t.Screen();

        t.Emit("\r\n" + Lines(50, 101));
        Assert.Equal(screen, t.Screen());
        Assert.Equal("line 99\nline 100", t.Element!.SelectedText);
        Assert.Equal("line 99\nline 100\n$", Keys(t, (KeyCode.Down, Shift), (KeyCode.End, Shift)));

        t.Window.PressKey(KeyCode.Escape);
        t.Session.PumpFrame();
        Assert.Contains("line 150", t.Screen());
    }

    [Fact]
    public void OutputThatDropsLines_FromAFullScrollback_MovesNothingEither()
    {
        using var t = InMode(Lines(100), options: new TerminalOptions { Scrollback = 60 });
        for (int i = 0; i < 20; i++) t.Window.PressKey(KeyCode.Up);
        string selected = Keys(t, (KeyCode.End, Shift)), screen = t.Screen();
        Assert.StartsWith("line ", selected);

        t.Emit(Lines(25, 101));
        Assert.Equal(screen, t.Screen());
        Assert.Equal(selected, t.Element!.SelectedText);

        // Its line gone, the place is at the oldest there is.
        t.Emit(Lines(300, 126));
        Assert.Equal(t.Row(0), Keys(t, (KeyCode.Home, 0), (KeyCode.End, Shift)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResize_KeepsTheSelectionOnItsText(bool byPointer)
    {
        using var t = Term.Shown(width: 500);
        int columns = t.Controller.Columns;
        // Whatever the font's width: a wide character with no room at a row's end, and the word on one row.
        t.Emit(new string('0', 2 * columns - 1) + "東\r\n" + new string('0', 2 * columns + 2) + " a needle here\r\n$ ");
        int row = Enumerable.Range(0, t.Controller.Rows).First(r => t.Row(r).Contains("needle"));
        int column = t.Row(row).IndexOf("needle", StringComparison.Ordinal);
        if (byPointer)
        {
            var (x, y) = t.CellCentre(column + 2, row);
            t.Window.DoubleClick(x, y);
        }
        else
        {
            t.Window.PressKey(KeyCode.M, CtrlShift);
            Keys(t, (KeyCode.Up, 0), (KeyCode.End, 0), (KeyCode.Left, Ctrl), (KeyCode.Left, 0), (KeyCode.Left, CtrlShift));
        }
        Assert.Equal("needle", t.Element!.SelectedText);

        foreach (var (width, height) in new[] { (230, 300), (640, 300), (500, 120), (310, 400), (500, 300) })
        {
            t.Window.SetClientSize(width, height);
            t.Session.PumpFrames(4);
            Assert.Equal("needle", t.Element.SelectedText);
        }
        Assert.Equal(columns, t.Controller.Columns);
        if (!byPointer) Assert.Equal(" needle", Keys(t, (KeyCode.Left, Shift)));
    }

    /// <summary>Every character of lines of all lengths, some with wide characters at the edge they wrap at,
    /// through one new width after another. A wide character with no room at a row's end leaves a cell there
    /// that the engine takes for a space, until another width closes it up; so no line has a space of its own
    /// before one, and that cell counts for nothing.</summary>
    [Fact]
    public void EveryPlace_StaysOnItsCharacter_AtAnyWidth()
    {
        var random = new Random(7);
        using var t = Term.Headless(columns: 31, rows: 8);
        t.Emit(string.Concat(Enumerable.Range(0, 60).Select(_ => string.Concat(Enumerable.Range(0, random.Next(120))
            .Select(_ => random.Next(6) switch { 0 => "東", 1 => " ", 2 => "e\u0301", _ => ((char)('a' + random.Next(26))).ToString() }))
            .Replace(" 東", "x東") + "\r\n")));

        var controller = t.Controller;
        foreach (int columns in new[] { 17, 80, 23, 22, 200, 5, 31, 64 })
        {
            var places = new List<Emulation.TerminalPosition>();
            var characters = new List<(string Line, int Offset)>();
            for (var line = controller.ReadLine(0)!; ; line = controller.ReadLine(line.LastRow + 1)!)
            {
                for (int i = 0; i <= line.Text.Length; i++)
                {
                    if (i > 0 && line.Cells[i] == line.Cells[i - 1]) continue;
                    places.Add(line.Cells[i]);
                    characters.Add(Character(line, i));
                }
                if (controller.ReadLine(line.LastRow + 1)!.FirstRow == line.FirstRow) break;
            }
            Assert.True(places.Count > 1000);
            var moved = places.ToArray();
            controller.Resize(columns, 8, moved);
            Assert.Equal(characters, moved.Select(p => controller.ReadLine(p.Line)!).Zip(moved, (line, p) => Character(line, line.OffsetOf(p))));
        }

        static (string Line, int Offset) Character(Emulation.TextLine line, int offset)
        {
            string before = line.Text[..offset];
            if (line.Text.AsSpan(offset).StartsWith("東")) before = before.TrimEnd(' ');
            return (line.Text.Replace(" 東", "東"), before.Replace(" 東", "東").Length);
        }
    }

    [Fact]
    public void ABlock_IsDroppedByANewWidth_AndKeptByANewHeight()
    {
        using var t = Term.Shown();
        t.Emit("abcd\r\nefgh");
        var (x0, y0) = t.CellCentre(1, 0);
        var (x1, y1) = t.CellCentre(2, 1);
        t.Window.MouseDown(x0, y0, modifiers: KeyModifiers.Alt);
        t.Window.MoveMouse(x1, y1, KeyModifiers.Alt);
        t.Window.MouseUp(x1, y1, modifiers: KeyModifiers.Alt);
        Assert.Equal("bc\nfg", t.Element!.SelectedText);

        t.Window.SetClientSize(400, 200);
        t.Session.PumpFrames(4);
        Assert.Equal("bc\nfg", t.Element.SelectedText);
        t.Window.SetClientSize(300, 200);
        t.Session.PumpFrames(4);
        Assert.Null(t.Element.SelectedText);
    }

    [Fact]
    public void AnotherScreen_EndsTheMode()
    {
        using var t = InMode(Lines(100) + "$ ");
        Keys(t, (KeyCode.Home, CtrlShift));
        t.Emit($"{E}[?1049h{E}[Hfull screen");
        Assert.Equal((false, null), (t.Element!.SelectionMode, t.Element.SelectedText));

        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.Equal("full screen", Keys(t, (KeyCode.A, Ctrl)));
        t.Emit($"{E}[?1049l");
        Assert.False(t.Element.SelectionMode);
        Assert.Contains("line 100", t.Screen());
        t.Emit(Lines(50, 101));
        Assert.Contains("line 150", t.Screen());
    }

    [Fact]
    public void AProgramThatEnded_CanStillBeReadAndCopiedFrom()
    {
        using var t = Term.Shown();
        t.Emit("one two");
        t.Connection.End(0);
        t.Session.PumpUntil(() => t.Controller.State == TerminalState.Exited, TimeSpan.FromSeconds(10));
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Keys(t, (KeyCode.Left, CtrlShift), (KeyCode.Enter, 0));
        Assert.Equal("two", Clipboard(t));
    }

    [Fact]
    public void ADisabledTerminal_HasNoMode()
    {
        using var t = InMode("one two");
        Keys(t, (KeyCode.Left, CtrlShift));
        t.Element!.IsEnabled = false;
        Assert.False(t.Element.SelectionMode);
        t.Element.SelectionMode = true;
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.False(t.Element.SelectionMode);

        t.Element.IsEnabled = true;
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.True(t.Element.SelectionMode);
    }

    // ──── Links ────

    [Fact]
    public void Tab_GoesFromLinkToLink_AndThenOutOfTheTerminal_AndEnterOpens()
    {
        Core.Elements.ButtonElement? after = null;
        using var t = Term.Shown(around: e => Flex.Column().Children(e, after = Button.New("After")));
        using var reader = new Reader(t);
        var opened = new List<string>();
        t.Controller.LinkActivated += link => opened.Add(link.Url);
        t.Emit("see " + Link("https://a.test/", "one") + " and " + Link("https://b.test/", "two") + "\r\n$ ");
        Assert.Equal("Terminal", reader.On);

        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Window.PressKey(KeyCode.Tab, Shift);   // back from the prompt: the nearest is the last
        Assert.Equal("two", reader.On);
        t.Window.PressKey(KeyCode.Tab, Shift);
        Assert.Equal("one", reader.On);
        t.Window.PressKey(KeyCode.Tab);
        Assert.Equal("two", reader.On);
        Assert.Equal("two", Keys(t, (KeyCode.End, Shift)));   // the place went with it
        t.Window.PressKey(KeyCode.Home);
        Assert.Equal("Terminal", reader.On);
        t.Window.PressKey(KeyCode.Tab);
        Assert.Equal("one", reader.On);

        t.Window.PressKey(KeyCode.Enter);
        Assert.Equal(["https://a.test/"], opened);
        Assert.False(t.Element!.SelectionMode);
        Assert.Equal("", t.Settle());

        // Past the last, out; with none, out at once.
        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Window.PressKey(KeyCode.Tab);
        Assert.True(after!.IsFocused);
        Assert.False(t.Element.SelectionMode);
    }

    [Fact]
    public void Enter_OpensTheLinkThePlaceIsIn_AndDoesNothingWhereThereIsNone()
    {
        using var t = InMode("see " + Link("https://a.test/", "one") + " now");
        var opened = new List<string>();

        // Nothing opens links here, and nothing is selected.
        Keys(t, (KeyCode.Left, Ctrl), (KeyCode.Left, Ctrl), (KeyCode.Right, 0), (KeyCode.Enter, 0));
        Assert.True(t.Element!.SelectionMode);

        t.Controller.LinkActivated += link => opened.Add(link.Url);
        Keys(t, (KeyCode.Home, 0), (KeyCode.Enter, 0));
        Assert.Empty(opened);
        Keys(t, (KeyCode.Right, Ctrl), (KeyCode.Right, 0), (KeyCode.Enter, 0));
        Assert.Equal(["https://a.test/"], opened);
    }

    /// <summary>The links are made again with the screen: the current one is found by its place, for several
    /// can go to one address, and one above it comes and goes with the size.</summary>
    [Fact]
    public void TheCurrentLink_StaysTheSame_ThroughOutputAScrollAndAResize()
    {
        using var t = Term.Shown(width: 500);
        using var reader = new Reader(t);
        t.Emit(Lines(100) + Link("https://a.test/", "above") + "\r\n" + Lines(8) + Link("https://a.test/", "first") + " " + Link("https://a.test/", "second") + " "
            + Link("https://a.test/", "third") + "\r\n$ ");
        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Window.PressKey(KeyCode.Tab, Shift);
        t.Window.PressKey(KeyCode.Tab, Shift);
        Assert.Equal("second", reader.On);

        t.Emit(Lines(10, 200) + Link("https://a.test/", "new") + "\r\n");
        Assert.Equal("second", reader.On);
        var (x, y) = t.CellCentre(3, 3);
        t.Window.Wheel(x, y, 0, 1);
        Assert.Equal("Terminal", reader.On);   // off the screen
        t.Window.Wheel(x, y, 0, -1);
        Assert.Equal("second", reader.On);
        foreach (var (width, height) in new[] { (500, 120), (500, 300), (100, 300), (300, 300), (500, 300) })
        {
            t.Window.SetClientSize(width, height);
            t.Session.PumpFrames(4);
            Assert.Equal("second", reader.On);
        }
        t.Window.PressKey(KeyCode.Tab);
        Assert.Equal("third", reader.On);
    }

    /// <summary>What a screen reader's focus is on: the terminal, or the link the keyboard is on.</summary>
    private sealed class Reader : IDisposable
    {
        private readonly Term _t;

        public Reader(Term t)
        {
            AccessibilityClients.Force = true;
            _t = t;
            t.Window.InstallAccessibilityBridge();
        }

        public string? On
        {
            get
            {
                // The links are told of with the screen they are on, once it settles.
                _t.Session.PumpFrame(TerminalElement.ScreenSettle + TimeSpan.FromMilliseconds(50));
                _t.Session.PumpFrames(2);
                var node = _t.Window.FindByRole(AccessibilityRole.Document)!.Node;
                return (node.CurrentItem < 0 ? node : node.Children[node.CurrentItem]).Name;
            }
        }

        public void Dispose() => AccessibilityClients.Force = null;
    }

    // ──── What a reader hears, and what shows ────

    [Fact]
    public void AReader_IsToldOfTheMode_OfThePlaceAndOfTheSelection()
    {
        AccessibilityClients.Force = true;
        try
        {
            using var t = Term.Shown();
            var bridge = t.Window.InstallAccessibilityBridge();
            t.Emit("see " + Link("https://a.test/", "one") + "\r\nsecond line\r\n$ ");
            t.Session.PumpFrame(TerminalElement.ScreenSettle + TimeSpan.FromMilliseconds(50));
            t.Session.PumpFrames(2);
            bridge.ClearAnnouncements();

            AccessibilityNode Node() => t.Window.FindByRole(AccessibilityRole.Document)!.Node;
            Assert.Equal("Leave the terminal: Ctrl+Shift+L, Selection mode: Ctrl+Shift+M", Node().Description);
            Assert.False(Node().Children[0].IsFocusable);

            t.Window.PressKey(KeyCode.M, CtrlShift);
            t.Session.PumpFrame();
            Assert.Equal(HultUIStrings.Current.SelectionModeKeys, Assert.Single(bridge.Announcements).Text);
            Assert.True(Node().Children[0].IsFocusable);

            t.Window.PressKey(KeyCode.Up);
            t.Window.PressKey(KeyCode.Home);
            bridge.ClearDiffs();
            t.Window.PressKey(KeyCode.Right, CtrlShift);
            t.Session.PumpFrame();   // at once, not when the output settles
            Assert.Contains(bridge.Diffs, d => d.PropertyChanged.Any(p => p.PropertyName == AccessibilityProperties.TextSelection));
            var text = Node().Text!;
            Assert.Equal((8 + 7, "second "), (text.Caret, text.Text[text.SelectionStart..text.SelectionEnd]));

            t.Window.PressKey(KeyCode.Home);
            t.Window.PressKey(KeyCode.Tab, Shift);
            t.Session.PumpFrame();
            Assert.Equal(0, Node().CurrentItem);   // the reader's focus is on the link

            bridge.ClearAnnouncements();
            t.Window.PressKey(KeyCode.Escape);
            t.Session.PumpFrame();
            Assert.Equal(HultUIStrings.Current.SelectionModeOff, Assert.Single(bridge.Announcements).Text);
            Assert.False(Node().Children[0].IsFocusable);
        }
        finally { AccessibilityClients.Force = null; }
    }

    [Fact]
    public void TheModeShows_ItsPlace_ItsKeysAndAHollowCursor()
    {
        using var t = Term.Shown(width: 800, recording: true);
        t.Emit(Lines(3) + "$ ");
        Assert.Equal((false, true), Drawn());
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.Equal((true, false), Drawn());

        // At the top while the place is not there.
        float top = Badge();
        t.Window.PressKey(KeyCode.Home, Ctrl);
        Assert.True(Badge() > top);
        t.Window.PressKey(KeyCode.Escape);
        Assert.Equal((false, true), Drawn());

        (bool Note, bool SolidCursor) Drawn()
        {
            Frame();
            return (t.Window.RenderLog.Named("DrawText").Any(o => o.Args.Contains("Selection mode")),
                t.Window.RenderLog.Named("DrawRect").Any(o => o.Args.EndsWith("#FFFFFF")));
        }

        float Badge()
        {
            Frame();
            string note = t.Window.RenderLog.Named("DrawText").Single(o => o.Args.Contains("Selection mode")).Args;
            return float.Parse(note.Split("ends\"")[1].Split(',')[1].Trim().Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        }

        void Frame()
        {
            t.Window.RenderLog.Clear();
            t.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        }
    }
}
