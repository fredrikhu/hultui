using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// The page round a rich text editor follows its caret (docs/FOCUS.md, "Scrolled into view"): an editor as tall as
/// its document (<see cref="RichTextEditorElement.AutoHeight"/>) has nothing to scroll itself, so what was typed
/// past the end of the view went where nobody saw it. What the user points at moves no page.
/// </summary>
public sealed class RichTextPageTests
{
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session;
        public readonly RichTextEditorElement Editor;
        public readonly TextInputElement Title;
        public readonly ScrollViewElement Page;
        public HeadlessWindow Window => Session.Window;
        public RichEditState State => Editor.State;
        public void Dispose() => Session.Dispose();

        /// <summary>A form in a page 300 high: a title, an editor that grows, and 500 of something else. The caret
        /// is at the end of the editor's <paramref name="lines"/> paragraphs, the page at its top.</summary>
        public Rig(int lines, Action<RichTextEditorElement>? configure = null)
        {
            Session = HeadlessSession.Create(width: 400, height: 300);
            Title = TextInput.New("Title").Height(Dimension.Px(30)).FlexShrink(0);
            Editor = RichTextEditor.New(new RichDocument(Enumerable.Range(1, lines).Select(i => RichBlock.Paragraph($"Line {i}")).ToArray()))
                .AutoHeight(60).FlexShrink(0);
            configure?.Invoke(Editor);
            Page = ScrollView.Vertical().FlexGrow(1);
            Page.Children(Flex.Column(gap: 10).Children(Title, Editor, Box.New().Height(Dimension.Px(500)).FlexShrink(0)));
            Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(Page));
            Session.PumpFrame();
            Editor.Focus();
            State.Select(RichSelection.Caret(Editor.Document.End));
            Session.PumpFrame();
            Page.ScrollOffsetY = 0;
            Session.PumpFrame();
        }

        public Rect Caret => Editor.CaretBounds(State.Selection.Focus);

        public bool Shown => Caret.Y >= Page.WindowContentBox.Y - 0.5f && Caret.Bottom <= Page.WindowContentBox.Bottom + 0.5f;

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public void ScrollTo(float y)
        {
            Page.ScrollOffsetY = y;
            Session.PumpFrame();
        }
    }

    // ── Text that grows ──

    /// <summary>In the frame the text is drawn in, so none shows it without its caret. The editor's bottom edge
    /// comes with its last line.</summary>
    [Fact]
    public void ThePageFollows_TextTypedPastTheEndOfTheView()
    {
        using var rig = new Rig(lines: 1);
        Assert.True(rig.Shown);
        for (int i = 0; i < 30; i++)
        {
            rig.Window.PressKey(KeyCode.Enter);
            rig.Window.TypeText($"More {i}");
            rig.Session.PumpFrame();
            Assert.True(rig.Shown, $"line {i}: the caret at {rig.Caret.Y}, the page scrolled {rig.Page.ScrollOffsetY}");
            Assert.True(rig.Editor.WindowBorderBox.Bottom <= rig.Page.WindowContentBox.Bottom + 0.5f, $"line {i}: the editor's edge is cut off");
        }
        Assert.True(rig.Page.ScrollOffsetY > 200);
    }

    /// <summary>A line inside the text: the least scroll, and nothing of what is under it.</summary>
    [Fact]
    public void ThePageFollows_ToTheCaretsLine_AndNoFurther()
    {
        using var rig = new Rig(lines: 40);
        rig.State.Select(RichSelection.Caret(30, 0));
        rig.Session.PumpFrame();
        Assert.Equal(rig.Page.WindowContentBox.Bottom, rig.Caret.Bottom, 0.5f);
        float at = rig.Page.ScrollOffsetY;

        rig.Window.TypeText("x");
        rig.Press(KeyCode.Up);
        Assert.Equal(at, rig.Page.ScrollOffsetY);   // in view already
        for (int i = 0; i < 30; i++) rig.Press(KeyCode.Up);
        Assert.Equal(new RichPosition(0, 0), rig.State.Selection.Focus with { Offset = 0 });
        Assert.Equal(rig.Page.WindowContentBox.Y, rig.Editor.WindowBorderBox.Y, 0.5f);   // the first line, with the editor's edge
    }

    /// <summary>Wheeled away from, to read something else, and then typed in again.</summary>
    [Fact]
    public void ThePageComesBack_WhenTypingGoesOn()
    {
        using var rig = new Rig(lines: 40);
        Assert.False(rig.Shown);
        rig.Window.TypeText("x");
        rig.Session.PumpFrame();
        Assert.True(rig.Shown);
        rig.ScrollTo(0);
        rig.Press(KeyCode.Backspace);
        Assert.True(rig.Shown);
        rig.ScrollTo(0);
        rig.Press(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.True(rig.Shown);
    }

    [Fact]
    public void AnInputMethodsText_IsFollowedToo()
    {
        using var rig = new Rig(lines: 40);
        rig.Window.Compose("にほ");
        rig.Session.PumpFrame();
        Assert.True(rig.Shown);
    }

    [Fact]
    public void AMenusPaste_IsFollowed_ThoughTheMenuHadTheFocus()
    {
        using var rig = new Rig(lines: 3);
        rig.Window.Clipboard.SetText(string.Join('\n', Enumerable.Range(0, 30).Select(i => $"pasted {i}")));
        rig.Window.RightClick(rig.Editor);
        rig.Session.PumpFrames(2);
        rig.Press(KeyCode.Down);   // past what is disabled: Paste
        rig.Press(KeyCode.Enter);
        rig.Session.PumpFrames(2);
        Assert.Equal(32, rig.State.Document.BlockCount);
        Assert.True(rig.Shown);
    }

    /// <summary>An editor that stops growing scrolls itself, and the page scrolls to show that.</summary>
    [Fact]
    public void AnEditorAtItsTallest_ScrollsItself_AndThePageShowsIt()
    {
        using var rig = new Rig(lines: 1, e => e.AutoHeight(60, 200));
        rig.Page.Children[0].InsertChild(0, Box.New().Height(Dimension.Px(200)).FlexShrink(0));
        rig.Session.PumpFrame();
        for (int i = 0; i < 30; i++)
        {
            rig.Press(KeyCode.Enter);
            Assert.True(rig.Shown, $"line {i}");
        }
        Assert.Equal(200, rig.Editor.Layout.AbsoluteBorderBox.Height, 0.5f);
        Assert.True(rig.Editor.ScrollOffsetY > 0);
        Assert.Equal(rig.Page.WindowContentBox.Bottom, rig.Editor.WindowBorderBox.Bottom, 0.5f);
    }

    [Fact]
    public void ViewsInsideViews_EachScrollsAsFarAsItNeeds()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var editor = RichTextEditor.New(RichDocument.Empty).AutoHeight(40).FlexShrink(0);
        var inner = ScrollView.Vertical().Height(Dimension.Px(200)).FlexShrink(0);
        inner.Children(editor);
        var outer = ScrollView.Vertical().FlexGrow(1);
        outer.Children(Flex.Column().Children(Box.New().Height(Dimension.Px(250)).FlexShrink(0), inner,
            Box.New().Height(Dimension.Px(400)).FlexShrink(0)));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(outer));
        session.PumpFrame();
        editor.Focus();
        for (int i = 0; i < 25; i++) session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();

        var caret = editor.CaretBounds(editor.State.Selection.Focus);
        Assert.True(inner.ScrollOffsetY > 0 && outer.ScrollOffsetY > 0);
        Assert.InRange(caret.Bottom, inner.WindowContentBox.Y, inner.WindowContentBox.Bottom + 0.5f);
        Assert.InRange(caret.Bottom, outer.WindowContentBox.Y, outer.WindowContentBox.Bottom + 0.5f);
    }

    // ── Keys ──

    /// <summary>A page down is what is seen at once, not the whole of an editor that shows all it has.</summary>
    [Fact]
    public void PageDown_GoesDownByWhatThePageShows()
    {
        using var rig = new Rig(lines: 60);
        rig.State.Select(RichSelection.Caret(0, 0));
        rig.Session.PumpFrame();
        rig.Press(KeyCode.PageDown);
        int first = rig.State.Selection.Focus.Block;
        Assert.InRange(first, 5, 15);
        Assert.True(rig.Shown);
        rig.Press(KeyCode.PageDown);
        Assert.InRange(rig.State.Selection.Focus.Block, first + 5, first + 15);
        Assert.True(rig.Shown);
        rig.Press(KeyCode.PageUp);
        Assert.InRange(rig.State.Selection.Focus.Block, first - 1, first + 1);
        rig.Press(KeyCode.End, KeyModifiers.Ctrl);
        Assert.Equal(rig.State.Document.End, rig.State.Selection.Focus);
        Assert.True(rig.Shown);
    }

    // ── What moves no page ──

    /// <summary>A press goes where the user is looking, also on a line the view cuts through, and a drag from it.</summary>
    [Fact]
    public void APress_MovesNoPage()
    {
        using var rig = new Rig(lines: 40);
        float bottom = rig.Page.WindowContentBox.Bottom, x = rig.Editor.WindowContentBox.X + 5;
        rig.ScrollTo(rig.Caret.Height / 2);
        float at = rig.Page.ScrollOffsetY;
        rig.Window.MouseDown(x, bottom - 1);
        rig.Session.PumpFrame();
        Assert.NotEqual(rig.State.Document.End, rig.State.Selection.Focus);
        rig.Window.MoveMouse(x + 20, bottom - 2);
        rig.Session.PumpFrame();
        rig.Window.MouseUp(x + 20, bottom - 2);
        rig.Session.PumpFrame();
        Assert.False(rig.State.Selection.IsCollapsed);
        rig.Window.RightClick(x, bottom - 40);
        rig.Session.PumpFrame();
        Assert.Equal(at, rig.Page.ScrollOffsetY);
    }

    [Fact]
    public void SelectAll_MovesNoPage()
    {
        using var rig = new Rig(lines: 40);
        rig.State.Select(RichSelection.Caret(0, 0));
        rig.Session.PumpFrame();
        rig.Press(KeyCode.A, KeyModifiers.Ctrl);
        Assert.False(rig.State.Selection.IsCollapsed);
        Assert.Equal(0, rig.Page.ScrollOffsetY);
        // The first key after it is followed again.
        rig.Press(KeyCode.Right);
        Assert.True(rig.Shown);
    }

    /// <summary>A box ticked far from the caret.</summary>
    [Fact]
    public void ATaskTicked_MovesNoPage()
    {
        using var rig = new Rig(lines: 40);
        rig.State.Select(RichSelection.Caret(0, 0));
        rig.State.SetBlockKind(BlockKind.TaskItem);
        rig.State.Select(RichSelection.Caret(rig.State.Document.End));
        rig.Session.PumpFrame();
        rig.ScrollTo(0);
        var line = rig.Editor.CaretBounds(new RichPosition(0, 0));
        rig.Window.Click(rig.Editor.WindowContentBox.X + 10, line.Y + line.Height / 2);
        rig.Session.PumpFrame();
        Assert.True(rig.State.Document[0].Checked);
        Assert.Equal(0, rig.Page.ScrollOffsetY);
    }

    /// <summary>What an app does to an editor the user is not in: writes to it, or loads another document.</summary>
    [Fact]
    public void AnEditorWithoutTheFocus_AndADocumentHandedIn_MoveNoPage()
    {
        using var rig = new Rig(lines: 40);
        rig.Editor.Document = new RichDocument(Enumerable.Range(1, 50).Select(i => RichBlock.Paragraph($"Other {i}")).ToArray());
        rig.Session.PumpFrame();
        Assert.Equal(0, rig.Page.ScrollOffsetY);

        rig.Title.Focus();
        rig.State.Select(RichSelection.Caret(rig.State.Document.End));
        rig.State.InsertText("written by the app");
        rig.Session.PumpFrame();
        Assert.Equal(0, rig.Page.ScrollOffsetY);
        // Nor when the focus comes back: a press on it is what brings it.
        rig.Window.Click(rig.Editor.WindowContentBox.X + 5, 100);
        rig.Session.PumpFrame();
        Assert.Equal(0, rig.Page.ScrollOffsetY);
    }

    // ── Find ──

    /// <summary>The bar has the focus, not the text. A match selected already is shown again.</summary>
    [Fact]
    public void AMatchFound_IsShown_ThoughTheBarHasTheFocus()
    {
        var search = new TextSearch(() => { });
        using var rig = new Rig(lines: 40, e => e.HighlightSearch(search));
        rig.Title.Focus();
        search.SetQuery("Line 35");
        rig.Editor.RevealSearchMatch();
        rig.Session.PumpFrame();
        Assert.Equal(34, rig.State.Selection.Focus.Block);
        Assert.True(rig.Shown);
        rig.ScrollTo(0);
        rig.Editor.RevealSearchMatch();
        rig.Session.PumpFrame();
        Assert.True(rig.Shown);
    }

    // ── Pictures ──

    private sealed class Picture : HultUI.Core.Rendering.IImageSource
    {
        public Size IntrinsicSize => new(300, 250);
        public bool IsLoaded { get; set; }
        public string? AlternateText => null;
    }

    private static (Rig Rig, TaskCompletionSource<RichImage?> Stored, Picture Picture) Pasted(bool loaded)
    {
        var stored = new TaskCompletionSource<RichImage?>();
        var picture = new Picture { IsLoaded = loaded };
        var rig = new Rig(lines: 3, e => e.OnImagePasted((_, _) => stored.Task).Images(_ => picture));
        rig.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = [0x89, (byte)'P', (byte)'N', (byte)'G'] });
        rig.Press(KeyCode.V, KeyModifiers.Ctrl);
        return (rig, stored, picture);
    }

    [Fact]
    public void APictureThatComes_IsFollowed_WhileTheCaretWasInView()
    {
        var (rig, stored, _) = Pasted(loaded: true);
        using var _r = rig;
        Assert.True(rig.Editor.IsAddingImages);
        stored.SetResult(new RichImage("shot.png"));
        rig.Session.PumpFrames(2);
        Assert.False(rig.Editor.IsAddingImages);
        Assert.Equal(BlockKind.Image, rig.State.Document[3].Kind);
        Assert.True(rig.Page.ScrollOffsetY > 0);
        Assert.True(rig.Shown);
    }

    /// <summary>The user has scrolled on to read what is under the editor.</summary>
    [Fact]
    public void APictureThatComes_LeavesAPageThatWasScrolledOn()
    {
        var (rig, stored, _) = Pasted(loaded: true);
        using var _r = rig;
        rig.ScrollTo(250);
        Assert.False(rig.Shown);
        stored.SetResult(new RichImage("shot.png"));
        rig.Session.PumpFrames(2);
        Assert.Equal(BlockKind.Image, rig.State.Document[3].Kind);
        Assert.Equal(250, rig.Page.ScrollOffsetY);
    }

    /// <summary>Its pixels come after it, as from a server, and it takes their room then.</summary>
    [Fact]
    public void APicturesPixels_PushNoCaretOutOfView()
    {
        var (rig, stored, picture) = Pasted(loaded: false);
        using var _r = rig;
        stored.SetResult(new RichImage("shot.png"));
        rig.Session.PumpFrames(2);
        Assert.Equal(0, rig.Page.ScrollOffsetY);
        picture.IsLoaded = true;
        rig.Editor.ImageResolver = _ => picture;   // a rebuild asks again
        rig.Session.PumpFrame();
        Assert.True(rig.Editor.Layout.AbsoluteBorderBox.Height > 250);
        Assert.True(rig.Shown);
    }

    /// <summary>An app holds its Send while a picture is on its way. One that does not come is told, as a toolbar's
    /// Undo no longer has it.</summary>
    [Fact]
    public void IsAddingImages_SaysWhetherOneIsToCome_AndItsEndIsTold()
    {
        var (rig, stored, _) = Pasted(loaded: true);
        using var _r = rig;
        Assert.True(rig.Editor.IsAddingImages && rig.Editor.CanUndo);
        bool? told = null;
        rig.Editor.SelectionChanged = () => told = rig.Editor.IsAddingImages;
        stored.SetResult(null);
        rig.Session.PumpFrames(2);
        Assert.False(told);
        Assert.False(rig.Editor.CanUndo);
    }

    // ── A soft keyboard ──

    /// <summary>A tall editor tapped near its end: the caret above the keyboard, not the editor's top, which is
    /// what a field taller than the room left shows.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AKeyboardComingUp_LeavesTheCaretInView_AndWhatIsTypedUnderItToo(bool above)
    {
        using var rig = new Rig(lines: 40);
        rig.Window.Window.LaysOutAboveKeyboard = above;
        rig.Window.TypeText("x");
        rig.Session.PumpFrame();
        rig.Window.SetKeyboardInset(150);
        rig.Session.PumpFrame();
        Assert.InRange(rig.Caret.Bottom, 0, 150.5f);
        for (int i = 0; i < 5; i++)
        {
            rig.Press(KeyCode.Enter);
            Assert.InRange(rig.Caret.Bottom, 0, 150.5f);
        }
    }
}
