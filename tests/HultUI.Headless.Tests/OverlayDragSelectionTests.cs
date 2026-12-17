using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A drag that starts in an overlay — a dialog, a popover — and leaves the element it started
/// in. The window takes such a drag over in the main tree: every move goes to the element
/// wherever the pointer is, and the release ends it wherever it lands. In an overlay it never
/// did, so the field heard only the moves over itself and never heard the release. The selection
/// stopped growing at the field's edge, and when the pointer came back the field still took the
/// button for down and moved the caret to it: a dragged-over "30" was left unselected, and the
/// "45" typed to replace it made "3045".
/// </summary>
public class OverlayDragSelectionTests
{
    private sealed class Page : System.IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(500, 400);
        public readonly BoxElement Root = Box.New();
        public int MovesOnPage;

        public Page()
        {
            Root.On<PointerMoveEvent>(_ => MovesOnPage++);
            Session.Window.SetRoot(Root);
            Session.PumpFrame();
        }

        public void Dispose() => Session.Dispose();

        public IOverlayHost Host => Root.OverlayHost!;
        public HeadlessWindow Window => Session.Window;

        public IDialogController<string>? ShowDialog(Element child, float height = 0f)
        {
            IDialogController<string>? controller = null;
            _ = Dialog.Show<string>(Host, c =>
            {
                controller = c;
                var panel = Box.New().Width(240).Children(child);
                return height > 0f ? panel.Height(height) : panel;
            });
            Session.PumpFrame();
            return controller;
        }
    }

    private static float MidY(Element e) => e.WindowContentBox.Y + e.WindowContentBox.Height / 2f;

    // ── The steps from the report ──

    [Fact]
    public void ADragOutOfAFieldInADialog_SelectsIt_AndTypingReplacesIt()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        page.ShowDialog(field);
        float y = MidY(field);
        float end = field.WindowContentBox.Right - 4f;

        page.Window.MouseDown(end, y);          // just right of "30"
        page.Window.MoveMouse(20f, y);          // left, out of the field and the dialog
        page.Window.MouseUp(20f, y);

        Assert.False(field.IsDragging);
        Assert.Equal("30", field.SelectedText);

        page.Window.MoveMouse(end, y);          // back over the field, right of the text
        page.Window.TypeText("45");

        Assert.Equal("45", field.Text);
    }

    [Fact]
    public void AReleaseInsideTheDialogButOutsideTheField_EndsTheDrag()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        page.ShowDialog(field, height: 120f);
        float y = MidY(field);
        float end = field.WindowContentBox.Right - 4f;
        float belowField = field.WindowBorderBox.Bottom + 30f;   // still in the 120-tall panel

        page.Window.MouseDown(end, y);
        page.Window.MoveMouse(field.WindowContentBox.X - 1f, belowField);
        page.Window.MouseUp(field.WindowContentBox.X - 1f, belowField);

        Assert.False(field.IsDragging);
        Assert.Equal("30", field.SelectedText);

        page.Window.MoveMouse(end, y);
        page.Window.TypeText("45");
        Assert.Equal("45", field.Text);
    }

    [Fact]
    public void ADragOutOfATextAreaInADialog_SelectsIt_AndTypingReplacesIt()
    {
        using var page = new Page();
        var area = TextArea.New("30").Height(60f);
        page.ShowDialog(area);
        float y = area.WindowContentBox.Y + 8f;   // the first line
        float end = area.WindowContentBox.Right - 20f;

        page.Window.MouseDown(end, y);
        page.Window.MoveMouse(20f, y);
        page.Window.MouseUp(20f, y);

        Assert.False(area.IsDragging);
        Assert.Equal("30", area.SelectedText);

        page.Window.MoveMouse(end, y);
        page.Window.TypeText("45");
        Assert.Equal("45", area.Text);
    }

    // ── While it is outside, the selection follows the pointer ──

    [Fact]
    public void HeldOutsideTheField_TheSelectionKeepsFollowingThePointer()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        page.ShowDialog(field);
        float y = MidY(field);
        float start = field.WindowContentBox.X + 1f;

        page.Window.MouseDown(start, y);
        page.Window.MoveMouse(480f, y);          // past the end, outside the dialog
        Assert.Equal("30", field.SelectedText);

        page.Window.MoveMouse(20f, y);           // past the start: back to the anchor
        Assert.Equal("", field.SelectedText);
        Assert.Equal(0, field.CursorPosition);

        page.Window.MoveMouse(480f, y - 100f);   // past the end again, and above
        Assert.Equal("30", field.SelectedText);
        page.Window.MouseUp(480f, y - 100f);
        Assert.False(field.IsDragging);
    }

    /// <summary>An overlay away from the window's corner, as a popover is: its elements are laid
    /// out from its own corner, so the window's point has to be taken into its space first. Taken
    /// as it is, a pointer left of the popover would land right of the text.</summary>
    [Fact]
    public void InAnOverlayAwayFromTheCorner_TheDragTakesThePointerIntoItsSpace()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        page.Host.ShowOverlay(Box.New().Width(120).Children(field), 250, 10);
        page.Session.PumpFrame();
        float y = MidY(field);
        float end = field.WindowContentBox.Right - 4f;

        page.Window.MouseDown(end, y);
        page.Window.MoveMouse(200f, y);          // 50 left of the overlay
        Assert.Equal("30", field.SelectedText);

        page.Window.MouseUp(200f, y);
        Assert.False(field.IsDragging);
    }

    // ── Labels ──

    [Fact]
    public void ADragOutOfASelectableLabelInADialog_SelectsItAndEnds()
    {
        using var page = new Page();
        var label = TextElement.New("hello");
        label.Selectable = true;
        page.ShowDialog(label);
        float y = MidY(label);
        float start = label.WindowContentBox.X + 1f;

        page.Window.MouseDown(start, y);
        page.Window.MoveMouse(480f, y);
        page.Window.MouseUp(480f, y);

        Assert.False(label.IsDragging);
        Assert.Equal("hello", label.SelectedText);

        page.Window.MoveMouse(start, y);         // a hover afterwards changes nothing
        Assert.Equal("hello", label.SelectedText);
    }

    [Fact]
    public void AGroupDragInAPopover_SelectsAcrossItsLabels()
    {
        using var page = new Page();
        var group = new TextSelectionGroup();
        group.Bind("rows", 4, i => $"line number {i}");
        var rows = new TextElement[4];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = TextElement.New($"line number {i}");
            row.Selectable = true;
            row.SelectionGroup = group;
            row.SelectionIndex = i;
            row.Box.Height = 20f;
            rows[i] = row;
        }
        page.Host.ShowOverlay(Flex.Column().Width(200).Children(rows.Cast<Element>().ToArray()), 250, 10);
        page.Session.PumpFrame();

        page.Window.MouseDown(rows[0].WindowContentBox.X + 1f, MidY(rows[0]));
        page.Window.MoveMouse(480f, MidY(rows[2]));   // right of the popover, on row 2's line
        page.Window.MouseUp(480f, MidY(rows[2]));

        Assert.True(rows[0].HasSelection);
        Assert.Equal("line number 1", rows[1].SelectedText);
        Assert.True(rows[2].HasSelection);
        Assert.False(rows[3].HasSelection);
        Assert.All(rows, r => Assert.False(r.IsDragging));
    }

    // ── Scrollbars ──

    [Fact]
    public void AScrollbarThumbInADialog_DragsPastTheBar_AndLetsGo()
    {
        using var page = new Page();
        var scroll = ScrollView.Vertical().Width(200).Height(100).Children(Box.New().Height(400).FlexShrink(0));
        page.ShowDialog(scroll);
        var bar = scroll.WindowContentBox;

        page.Window.MouseDown(bar.Right - 3f, bar.Y + 5f);   // the thumb, at the top
        Assert.True(scroll.IsDraggingScrollbar);
        page.Window.MoveMouse(20f, bar.Y + 45f);             // down, and out of the dialog
        float dragged = scroll.ScrollOffsetY;
        Assert.True(dragged > 0f, "the thumb should have followed the pointer outside the bar");

        page.Window.MouseUp(20f, bar.Y + 45f);
        Assert.False(scroll.IsDraggingScrollbar);
        page.Window.MoveMouse(bar.Right - 3f, bar.Y + 5f);
        Assert.Equal(dragged, scroll.ScrollOffsetY);
    }

    [Fact]
    public void AScrollbarThumbInAPopover_TakesThePointerIntoItsSpace()
    {
        using var page = new Page();
        var scroll = ScrollView.Vertical().Width(120).Height(100).Children(Box.New().Height(400).FlexShrink(0));
        page.Host.ShowOverlay(scroll, 250, 10);
        page.Session.PumpFrame();
        var bar = scroll.WindowContentBox;

        page.Window.MouseDown(bar.Right - 3f, bar.Y + 5f);
        Assert.True(scroll.IsDraggingScrollbar);
        page.Window.MoveMouse(bar.Right - 3f, bar.Y + 25f);   // 20 down: 80 of 400 at a quarter's thumb
        Assert.InRange(scroll.ScrollOffsetY, 70f, 90f);
        page.Window.MouseUp(bar.Right - 3f, bar.Y + 25f);
    }

    // ── The drag ends with its element ──

    [Fact]
    public void ADialogClosedMidDrag_GivesThePointerBackToThePage()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        var controller = page.ShowDialog(field)!;
        float y = MidY(field);

        page.Window.MouseDown(field.WindowContentBox.Right - 4f, y);
        controller.Close("closed");
        page.Session.PumpFrame();
        int before = page.MovesOnPage;

        page.Window.MoveMouse(20f, y);
        Assert.True(page.MovesOnPage > before, "the page should hear the pointer once the dialog is gone");
        page.Window.MouseUp(20f, y);
    }

    // ── Touch still never selects by dragging (GESTURES.md §2) ──

    [Fact]
    public void AFingerInADialogField_StartsNoDragSelection()
    {
        using var page = new Page();
        var field = TextInput.New("30");
        page.ShowDialog(field);
        float y = MidY(field);

        page.Window.TouchDown(0, field.WindowContentBox.Right - 4f, y);
        Assert.False(field.IsDragging);
        page.Window.TouchMove(0, 20f, y);
        Assert.Equal("", field.SelectedText);
        page.Window.TouchUp(0);
    }
}
