// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A one-line field tells a reader where its caret is (plan 17, round 21, the user's word on
/// question 86). Since it offered its text (plan 20 phase 6) a reader knew its caret's offset but
/// not its place: every range's boxes were empty, and a magnifier or a caret tracker following the
/// caret got nothing in a URL bar or a search field. The text now answers its boxes from the x of
/// each character boundary of the value as shown, laid out on the UI thread only once a reader has
/// asked where something is, and from where the line is in the window, scrolled as the field
/// scrolls it.
/// </summary>
public sealed class TextInputCaretGeometryTests : IDisposable
{
    public TextInputCaretGeometryTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    private const float Exact = 0.01f;

    private static TextInputElement Mount(HeadlessSession session, TextInputElement input, float width = 300f)
    {
        session.Window.SetRoot(Flex.Column(gap: 8).Padding(8).Children(TextB.New("Address"), input.Width(width)));
        session.PumpFrames(2);
        session.Window.Click(input);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        return input;
    }

    /// <summary>Where the field draws its caret (and, with a selection, the caret at each end).</summary>
    private static (Rect Start, Rect End) Drawn(TextInputElement input) =>
        ((ITouchTextEditing)input).TouchCaretBoxes() ?? throw new InvalidOperationException("not drawn");

    /// <summary>What a reader on its own thread reads: the text, as the bridges read it.</summary>
    private static T Read<T>(TextInputElement input, Func<AccessibleText, T> read) =>
        OtherThread.Run(() => read(input.AccessibleTextSource!.AccessibleText!));

    private static IReadOnlyList<Rect> CaretRange(TextInputElement input) =>
        Read(input, t => t.RangeBounds(t.Caret, t.Caret));

    /// <summary>The first ask in a field answers no boxes and has them made on the UI thread; the
    /// frame after, they are there.</summary>
    private static void FirstAsk(HeadlessSession session, TextInputElement input)
    {
        Assert.Empty(CaretRange(input));
        session.PumpFrame();
        Assert.Single(CaretRange(input));
    }

    private static void AssertAtCaret(TextInputElement input)
    {
        var box = Assert.Single(CaretRange(input));
        var drawn = Drawn(input).Start;
        Assert.Equal(drawn.X, box.X, Exact);
        Assert.Equal(drawn.Y, box.Y, Exact);
        Assert.Equal(drawn.Height, box.Height, Exact);
        Assert.Equal(0f, box.Width);   // an empty range: a box of no width where the caret stands
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void TheCaretRange_IsWhereTheFieldDrawsItsCaret_AfterTypingHomeAndEnd(float scale)
    {
        using var session = HeadlessSession.Create(600, 400, scale: scale);
        session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New("hello world"));
        FirstAsk(session, input);
        AssertAtCaret(input);

        // While a reader keeps asking, each keystroke's boxes are made as its version is taken.
        session.Window.TypeText("x");
        session.PumpFrame();
        AssertAtCaret(input);
        session.Window.PressKey(KeyCode.Home);
        session.PumpFrame();
        Assert.Equal(0, Read(input, t => t.Caret));
        AssertAtCaret(input);
        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();
        Assert.Equal(12, Read(input, t => t.Caret));
        AssertAtCaret(input);
    }

    [Fact]
    public void AScrolledLongValue_PlacesItsCaretWhereItIsDrawn()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New(string.Concat(Enumerable.Repeat("scroll ", 20))), width: 120f);
        FirstAsk(session, input);

        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();
        AssertAtCaret(input);
        // Scrolled: the value's start is left of the field.
        Assert.True(Read(input, t => t.Geometry!.CharacterBounds(t, 0).X) < input.Layout.AbsoluteContentBox.X - 100);

        session.Window.TypeText("abc");
        session.PumpFrame();
        AssertAtCaret(input);
        session.Window.PressKey(KeyCode.Home);
        session.PumpFrame();
        AssertAtCaret(input);
        Assert.Equal(input.Layout.AbsoluteContentBox.X, Read(input, t => t.Geometry!.CharacterBounds(t, 0).X), Exact);
    }

    /// <summary>A bridge that reads the caret's box on the UI thread as each change is told, in the
    /// frame's accessibility pass, before the frame scrolls the field and draws it: what a reader that
    /// asks at once may get.</summary>
    private sealed class ReadsAsTold(IAccessibilityBridge inner, Func<Rect?> read) : IAccessibilityBridge
    {
        public readonly List<Rect?> Reads = [];
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) { inner.ApplyChanges(diff, root); Reads.Add(read()); }
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) { inner.ApplyPatchedProperties(patch, root); Reads.Add(read()); }
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    [Fact]
    public void ACaretRead_AsTheKeystrokeIsTold_IsWhereTheFrameThenDrawsIt_ScrollIncluded() =>
        AssertReadsAsToldAreDrawn(() => TextInput.New(string.Concat(Enumerable.Repeat("scroll ", 20))), "m");

    [Fact]
    public void WithAtomicRuns_ACaretRead_AsTheKeystrokeIsTold_IsWhereTheFrameThenDrawsIt() =>
        // Each escape typed is one character of the value and four of what is drawn.
        AssertReadsAsToldAreDrawn(() => TextInput.New(string.Concat(Enumerable.Repeat("caf\uDCE9 ", 12))).FindAtomicRuns(Escapes),
            "\uDCE9");

    private static void AssertReadsAsToldAreDrawn(Func<TextInputElement> make, string typed)
    {
        using var session = HeadlessSession.Create(600, 400);
        TextInputElement? field = null;
        Rect? ReadNow() => field?.AccessibleTextSource?.AccessibleText is { } t && t.RangeBounds(t.Caret, t.Caret) is [var box] ? box : null;
        var bridge = new ReadsAsTold(new HeadlessAccessibilityBridge(), ReadNow);
        session.Window.InstallAccessibilityBridge(bridge);
        var input = field = Mount(session, make(), width: 120f);
        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();

        // Each character typed at the end scrolls the field before it is drawn.
        for (int i = 0; i < 4; i++)
        {
            bridge.Reads.Clear();
            session.Window.TypeText(typed);
            session.PumpFrame();
            Assert.NotEmpty(bridge.Reads);
            foreach (var told in bridge.Reads)
            {
                Assert.NotNull(told);
                Assert.Equal(Drawn(input).Start.X, told.Value.X, Exact);
                Assert.Equal(Drawn(input).Start.Y, told.Value.Y, Exact);
            }
        }
    }

    [Fact]
    public void ASelection_AndACharacter_AreTheirBoxes()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New("hello world"));
        FirstAsk(session, input);
        input.CursorPosition = 1;
        session.PumpFrame();
        for (int i = 0; i < 3; i++) session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();

        var (start, end) = Drawn(input);
        var selection = Assert.Single(Read(input, t => t.RangeBounds(t.SelectionStart, t.SelectionEnd)));
        Assert.Equal((1, 4), Read(input, t => (t.SelectionStart, t.SelectionEnd)));
        Assert.Equal(start.X, selection.X, Exact);
        Assert.Equal(end.X - start.X, selection.Width, Exact);
        Assert.Equal(start.Y, selection.Y, Exact);
        Assert.Equal(start.Height, selection.Height, Exact);

        // The selection's first character: from its caret to the next one.
        input.CursorPosition = 1;
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        (start, end) = Drawn(input);
        var e = Read(input, t => t.Geometry!.CharacterBounds(t, 1));
        Assert.Equal(start.X, e.X, Exact);
        Assert.Equal(end.X - start.X, e.Width, Exact);
        Assert.True(e.Width > 0);
        // And a point in it finds it.
        Assert.Equal(1, Read(input, t => t.OffsetAt(new Point(e.X + e.Width / 2, e.Y + e.Height / 2))));
    }

    [Fact]
    public void AMaskedField_TellsWhereItsCaretIs_AndOnlyItsBullets()
    {
        const string secret = "hunter2";
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New(secret).Password());
        FirstAsk(session, input);
        AssertAtCaret(input);
        session.Window.TypeText("x");
        session.PumpFrame();
        AssertAtCaret(input);

        string bullets = new(TextInputElement.MaskGlyph, secret.Length + 1);
        Assert.Equal(bullets, Read(input, t => t.Text));
        var node = Find(bridge.CurrentTree!, input.Id)!;
        Assert.Equal(bullets, node.Value);
        Assert.Equal(bullets, node.Text!.Text);
        // Nothing a reader's thread can reach holds the value: not the version, not the boxes.
        Assert.DoesNotContain(Strings(Field(input, "_textVersion")), s => s.Contains("hunter", StringComparison.Ordinal));
        Assert.DoesNotContain(Strings(Field(input, "_textSource")), s => s.Contains("hunter", StringComparison.Ordinal));
    }

    [Fact]
    public void TheMaskGoingOnOrOff_TellsNoTextChange()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New("hunter2"));
        bridge.ClearDiffs();

        input.Masked = true;
        session.PumpFrame();
        input.Masked = false;
        session.PumpFrame();

        var told = bridge.Diffs.SelectMany(d => d.PropertyChanged).Where(c => c.Node.ElementId == input.Id)
            .Select(c => c.PropertyName).ToList();
        Assert.Equal(2, told.Count(p => p == AccessibilityProperties.IsPassword));
        Assert.DoesNotContain(AccessibilityProperties.Text, told);
    }

    // An undecodable byte held as U+DC80 + byte, shown as \xHH.
    private static IReadOnlyList<AtomicRun>? Escapes(string value)
    {
        List<AtomicRun>? runs = null;
        for (int i = 0; i < value.Length; i++)
            if (value[i] is >= '\uDC80' and <= '\uDCFF')
                (runs ??= []).Add(new AtomicRun(i, 1, $"\\x{value[i] - 0xDC00:X2}"));
        return runs;
    }

    [Fact]
    public void WithAtomicRuns_TheCaretRange_IsAtTheCaretsShownOffset_WhereItIsDrawn()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New("a\uDCE9bc").FindAtomicRuns(Escapes));
        FirstAsk(session, input);
        Assert.Equal(@"a\xE9bc", Read(input, t => t.Text));
        Assert.Equal(7, Read(input, t => t.Caret));
        AssertAtCaret(input);

        // Past the escape: one step in the value, four in the text a reader is given.
        session.Window.PressKey(KeyCode.Home);
        session.Window.PressKey(KeyCode.Right);
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal(2, input.CursorPosition);
        Assert.Equal(5, Read(input, t => t.Caret));
        AssertAtCaret(input);
    }

    [Fact]
    public void AComboBoxsCaretRead_AsTheKeystrokeIsTold_IsWhereTheFrameThenDrawsIt_LeftOfItsButton() =>
        // A source gives the field its button's slot: the text scrolls in the narrower box.
        AssertReadsAsToldAreDrawn(() => ComboBox.New(string.Concat(Enumerable.Repeat("scroll ", 20)))
            .CompleteWith((_, _) => Task.FromResult(CompletionResult.Empty)), "m");

    [Fact]
    public void WithAtomicRuns_ACaretMove_IsToldByItsShownOffset()
    {
        using var session = HeadlessSession.Create(600, 400);
        var bridge = session.Window.InstallAccessibilityBridge();
        var input = Mount(session, TextInput.New("\uDCE9abcdef").FindAtomicRuns(Escapes));
        input.CursorPosition = 1;
        session.PumpFrame();
        bridge.ClearDiffs();

        // Value offset 4 is the shown offset the reader was told before (past the escape, 1): still a move.
        input.CursorPosition = 4;
        session.PumpFrame();
        var change = Assert.Single(bridge.Diffs.SelectMany(d => d.PropertyChanged),
            c => c.PropertyName == AccessibilityProperties.TextSelection);
        Assert.Equal(7, change.Node.Text!.Caret);
        Assert.Equal(4, change.Previous!.Text!.Caret);
    }

    [Fact]
    public void TheValueIsLaidOutForAReader_OnlyWhileOneAsksWhereSomethingIs()
    {
        // No reader: no tree, and nothing laid out.
        AccessibilityClients.Force = false;
        using (var session = HeadlessSession.Create(600, 400))
        {
            var input = Mount(session, TextInput.New("hello"));
            session.Window.TypeText("abc");
            session.Window.PressKey(KeyCode.Home);
            session.PumpFrame();
            Assert.Equal(0, input.CaretXArraysMade);
        }
        AccessibilityClients.Force = true;

        // A reader that reads the text and the caret, never where they are: nothing laid out.
        using (var session = HeadlessSession.Create(600, 400))
        {
            session.Window.InstallAccessibilityBridge();
            var input = Mount(session, TextInput.New("hello"));
            for (int i = 0; i < 3; i++)
            {
                session.Window.TypeText("a");
                session.PumpFrame();
                Assert.Equal(i + 1, Read(input, t => t.Text.Count(c => c == 'a')));
                Assert.True(Read(input, t => t.Caret) > 0);
            }
            Assert.Equal(0, input.CaretXArraysMade);
        }

        // A reader that asks where the caret is after each keystroke: one array a keystroke, and a
        // caret move (Home) lays nothing out again. Once it stops asking, at most one more.
        using (var session = HeadlessSession.Create(600, 400))
        {
            session.Window.InstallAccessibilityBridge();
            var input = Mount(session, TextInput.New("hello"));
            FirstAsk(session, input);
            Assert.Equal(1, input.CaretXArraysMade);
            for (int i = 0; i < 3; i++)
            {
                session.Window.TypeText("a");
                session.PumpFrame();
                Assert.Single(CaretRange(input));
            }
            Assert.Equal(4, input.CaretXArraysMade);
            session.Window.PressKey(KeyCode.Home);
            session.PumpFrame();
            Assert.Single(CaretRange(input));
            Assert.Equal(4, input.CaretXArraysMade);

            for (int i = 0; i < 3; i++)
            {
                session.Window.TypeText("b");
                session.PumpFrame();
            }
            Assert.Equal(5, input.CaretXArraysMade);
        }
    }

    // ── UI Automation: TextPattern2's caret range, and its rectangles in screen pixels ──

    [SupportedOSPlatform("windows")]
    private sealed class UiaRig : IDisposable
    {
        private readonly TestHwnd _hwnd = TestHwnd.Create();
        public HeadlessSession Session { get; }
        public WindowsAccessibilityBridge Bridge { get; }

        public UiaRig(float scale)
        {
            Session = HeadlessSession.Create(600, 400, scale: scale);
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host);
            Session.Window.InstallAccessibilityBridge(new AlwaysActive(Bridge));
        }

        /// <summary>The caret range's rectangles as a client reads them, on its own thread.</summary>
        public double[] CaretRectangles(Element element) => OtherThread.Run(() =>
        {
            var native = Bridge.NativeFragment(element.Id);
            UiaTextProvider provider;
            try
            {
                var fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native));
                Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_TextPattern2Id, out var pattern));
                Assert.NotEqual(IntPtr.Zero, pattern);
                try { provider = Assert.IsType<UiaTextProvider>(NativeProvider.LogicOf(pattern)); }
                finally { Marshal.Release(pattern); }
            }
            finally { Marshal.Release(native); }
            Assert.Equal(0, provider.GetCaretRange(out int active, out var caret));
            try
            {
                Assert.Equal(1, active);
                var range = Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(caret));
                Assert.Equal(0, range.GetBoundingRectangles(out var array));
                return Doubles(array);
            }
            finally { Marshal.Release(caret); }
        });

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    private sealed class AlwaysActive(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit
    {
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    [WindowsTheory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [SupportedOSPlatform("windows")]
    public void UIA_TheCaretRange_HasTheCaretsBox_InScreenPixels(float scale)
    {
        using var rig = new UiaRig(scale);
        var input = Mount(rig.Session, TextInput.New("https://example.org/path"));
        Assert.Empty(rig.CaretRectangles(input));   // the first ask: made on the UI thread
        rig.Session.PumpFrame();

        foreach (var key in new[] { KeyCode.End, KeyCode.Home, KeyCode.Right })
        {
            rig.Session.Window.PressKey(key);
            rig.Session.PumpFrame();
            var values = rig.CaretRectangles(input);
            Assert.Equal(4, values.Length);
            var drawn = rig.Bridge.ToScreen(Drawn(input).Start);
            // Within a device pixel of the caret the field draws; of no width, as an empty range is.
            Assert.InRange(values[0], drawn.X - 1, drawn.X + 1);
            Assert.InRange(values[1], drawn.Y - 1, drawn.Y + 1);
            Assert.Equal(0d, values[2]);
            Assert.InRange(values[3], drawn.Height - 1, drawn.Height + 1);
        }
    }

    /// <summary>On UIA a password field offers no text pattern, as a Win32 password edit offers none, and its
    /// caret boxes go with it (question 99 (a), plan 17 round 22 step 10; round 21 gave its bullets as text
    /// with their boxes). What the bridge holds of its text is still only the bullets.</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_APasswordField_OffersNoTextPattern_AndHoldsOnlyItsBullets()
    {
        using var rig = new UiaRig(1f);
        var input = Mount(rig.Session, TextInput.New("hunter2").Password());
        rig.Session.PumpFrame();
        var native = rig.Bridge.NativeFragment(input.Id);
        try
        {
            var fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native));
            Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_TextPattern2Id, out var pattern));
            Assert.Equal(IntPtr.Zero, pattern);
        }
        finally { Marshal.Release(native); }
        Assert.Equal(new string(TextInputElement.MaskGlyph, 7), OtherThread.Run(() => rig.Bridge.GetText(input.Id)!.Text));
    }

    // ── AT-SPI: character and range extents, in device pixels ──

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ATSPI_TheCaretsExtents_AreTheCaretsBox_InDevicePixels(float scale)
    {
        using var session = HeadlessSession.Create(600, 400, scale: scale);
        using var bridge = new LinuxAccessibilityBridge(new NoSignals());
        session.Window.InstallAccessibilityBridge(new AlwaysActive(bridge));
        var input = Mount(session, TextInput.New("search terms"));
        var obj = ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + input.Id.Value)!;
        obj.Scale = scale;

        (int X, int Y, int Width, int Height) Caret() => OtherThread.Run(() =>
        {
            var text = obj.CurrentText!;
            return AtSpiText.GetRangeExtents(text, text.Caret, text.Caret, obj.Scale);
        });
        Assert.Equal(default, Caret());
        session.PumpFrame();
        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();

        var drawn = Drawn(input).Start;
        var (x, y, width, height) = Caret();
        Assert.InRange(x, drawn.X * scale - 1, drawn.X * scale + 1);
        Assert.InRange(y, drawn.Y * scale - 1, drawn.Y * scale + 1);
        Assert.Equal(0, width);
        Assert.InRange(height, drawn.Height * scale - 1, drawn.Height * scale + 1);
        var character = OtherThread.Run(() => AtSpiText.GetCharacterExtents(obj.CurrentText!, 0, obj.Scale));
        Assert.True(character.Width > 0);
    }

    private sealed class NoSignals : IAtSpiSignals
    {
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) { }
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) { }
        public void EmitValueChanged(string path, double value) { }
        public void EmitRoleChange(string path, uint role) { }
        public void EmitStateChanged(string path, string state, bool active) { }
        public void EmitTextChanged(string path, bool insert, int offset, string text) { }
        public void EmitTextCaretMoved(string path, int offset) { }
        public void EmitTextSelectionChanged(string path) { }
        public void EmitAnnouncement(string path, string text, int politeness) { }
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) { }
        public void EmitCacheRemove(string path) { }
    }

    // ── Helpers ──

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static object? Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner);

    /// <summary>Every string an object holds, in its fields and its fields' fields (arrays aside).</summary>
    private static List<string> Strings(object? root)
    {
        var found = new List<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Walk(object? o, int depth)
        {
            if (o is null || depth > 3 || !seen.Add(o)) return;
            if (o is string s) { found.Add(s); return; }
            var type = o.GetType();
            if (type.IsPrimitive || type.IsArray || o is Element) return;
            for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (!f.FieldType.IsValueType || f.FieldType.IsGenericType) Walk(f.GetValue(o), depth + 1);
        }
        Walk(root, 0);
        return found;
    }

    // ──── SAFEARRAY reading ────

    [DllImport("oleaut32.dll")] private static extern int SafeArrayGetUBound(IntPtr psa, uint dim, out int bound);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayAccessData(IntPtr psa, out IntPtr data);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayUnaccessData(IntPtr psa);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayDestroy(IntPtr psa);

    private static double[] Doubles(IntPtr psa)
    {
        try
        {
            Assert.Equal(0, SafeArrayGetUBound(psa, 1, out int upper));
            var values = new double[upper + 1];
            if (values.Length == 0) return values;
            Assert.Equal(0, SafeArrayAccessData(psa, out var data));
            Marshal.Copy(data, values, 0, values.Length);
            SafeArrayUnaccessData(psa);
            return values;
        }
        finally { SafeArrayDestroy(psa); }
    }
}
