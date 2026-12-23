using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <c>.Enabled(false)</c> on any element (<see cref="Element.IsEnabled"/>): it and everything inside it
/// takes no input and no focus, is dimmed and is told to readers as unavailable. Only buttons and switches
/// had it, so an app that turned off a form did so control by control, in part by hand.
/// </summary>
public class EnabledTests
{
    private static (HeadlessSession Session, Element Root) Mount(Element content)
    {
        var session = HeadlessSession.Create(500, 400);
        var root = Flex.Column(gap: 8).Padding(8).AlignItems(AlignItems.FlexStart).Children(content);
        session.Window.SetRoot(root);
        session.PumpFrame();
        return (session, root);
    }

    private static AccessibilityNode NodeOf(HeadlessSession session, Element element) =>
        session.Window.Find(n => n.ElementId == element.Id)?.Node ?? throw new InvalidOperationException("no node");

    // ── Focus and keys ───────────────────────────────────────────────────

    [Fact]
    public void ADisabledGroup_TakesEverythingInsideOutOfTabsOrder_AndGivesItBack()
    {
        var before = Button.New("Before");
        var name = TextInput.New("Ada").Width(120f);
        var agree = Checkbox.New(label: "Agree");
        var volume = Slider.New(30).Width(120f);
        var count = NumericUpDown.New(3);
        var group = Flex.Column(gap: 4).Children(name, agree, volume, count);
        var after = Button.New("After");
        var (session, _) = Mount(Flex.Column(gap: 4).Children(before, group, after));
        using var _1 = session;

        List<Element?> Stops()
        {
            before.Focus();
            var stops = new List<Element?>();
            for (int i = 0; i < 8; i++)
            {
                session.Window.PressKey(KeyCode.Tab);
                if (ReferenceEquals(session.Window.Window.FocusedElement, before)) break;
                stops.Add(session.Window.Window.FocusedElement);
            }
            return stops;
        }

        Assert.Equal([name, agree, volume, count, after], Stops());
        group.Enabled(false);
        session.PumpFrame();
        Assert.Equal([after], Stops());
        name.Focus();
        Assert.NotSame(name, session.Window.Window.FocusedElement);

        group.Enabled();
        session.PumpFrame();
        Assert.Equal([name, agree, volume, count, after], Stops());
    }

    [Fact]
    public void TheFocusedField_Disabled_KeepsTheFocus_TakesNoKeys_AndTabGoesOnFromIt()
    {
        var first = TextInput.New("one").Width(120f);
        var second = TextInput.New("two").Width(120f);
        var third = TextInput.New("three").Width(120f);
        var keys = new List<KeyCode>();
        var form = Flex.Column(gap: 4).Children(first, second, third);
        form.On<KeyDownEvent>(e => keys.Add(e.Key));
        var (session, _) = Mount(form);
        using var _1 = session;
        second.Focus();
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.IsTextInputActive);

        second.Enabled(false);
        session.PumpFrame();
        Assert.Same(second, session.Window.Window.FocusedElement);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);   // no phone keyboard for it
        session.Window.TypeText("x");
        session.Window.PressKey(KeyCode.Backspace);
        Assert.Equal("two", second.Text);
        Assert.Contains(KeyCode.Backspace, keys);   // what holds it still hears the keys

        session.Window.PressKey(KeyCode.Tab);
        Assert.Same(third, session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.Same(first, session.Window.Window.FocusedElement);
    }

    [Fact]
    public void AFieldEnabledAgainWithTheFocusOnIt_TakesTyping()
    {
        var field = TextInput.New("").Width(120f);
        var (session, _) = Mount(field);
        using var _1 = session;
        field.Focus();
        field.Enabled(false);
        session.PumpFrame();
        field.Enabled();
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
        session.Window.TypeText("hi");
        Assert.Equal("hi", field.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInputMethodsComposition_EndsAsItsFieldIsDisabled(bool area)
    {
        Element field = area ? TextArea.New("ab").Width(200f).Height(60f) : TextInput.New("ab").Width(200f);
        var (session, _) = Mount(field);
        using var _1 = session;
        field.Focus();
        session.Window.PressKey(KeyCode.End);
        session.Window.TypeText("c");
        session.Window.Compose("にほ");
        session.PumpFrame();
        int cleared = session.Window.TextInputHost.CompositionClearCount;

        field.IsEnabled = false;
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.CompositionClearCount > cleared);
        field.IsEnabled = true;
        // Undo is refused while a composition is in the field.
        Assert.True(field is TextAreaElement a ? a.Undo() : ((TextInputElement)field).Undo());
    }

    // ── Pointer ──────────────────────────────────────────────────────────

    [Fact]
    public void AClickInADisabledGroup_DoesNothing_AndIsNotTheRowsClickBehindIt()
    {
        int saved = 0, rows = 0;
        var save = Button.New("Save").OnClick(_ => saved++);
        var agree = Checkbox.New(label: "Agree");
        var toggle = ToggleSwitch.New();
        var link = Box.New().Width(80f).Height(20f).OnClick(_ => saved++);
        var group = Flex.Column(gap: 4).Children(save, agree, toggle, link);
        var row = Box.New().Padding(10).OnClick(_ => rows++).Children(group);
        var (session, _) = Mount(row);
        using var _1 = session;

        group.Enabled(false);
        session.PumpFrame();
        foreach (var control in (Element[])[save, agree, toggle, link]) session.Window.Click(control);
        Assert.Equal((0, 0, false, false), (saved, rows, agree.IsChecked, toggle.IsOn));

        group.Enabled();
        session.PumpFrame();
        foreach (var control in (Element[])[save, agree, toggle, link]) session.Window.Click(control);
        Assert.Equal((2, 4, true, true), (saved, rows, agree.IsChecked, toggle.IsOn));
    }

    [Fact]
    public void DisabledWhilePressed_ThePressIsCancelled_AndTheReleaseClicksNothing()
    {
        int clicks = 0, cancels = 0;
        var save = Button.New("Save").OnClick(_ => clicks++);
        save.On<PointerCancelEvent>(_ => cancels++);
        var (session, _) = Mount(save);
        using var _1 = session;
        var at = save.Layout.AbsoluteBorderBox;
        session.Window.MouseDown(at.X + 5, at.Y + 5);

        save.Enabled(false);
        session.PumpFrame();
        Assert.Equal(1, cancels);
        session.Window.MouseUp(at.X + 5, at.Y + 5);
        Assert.Equal((0, 1), (clicks, cancels));

        // Nor does a press begun while it was off click once it is on.
        session.Window.MouseDown(at.X + 5, at.Y + 5);
        save.Enabled();
        session.PumpFrame();
        session.Window.MouseUp(at.X + 5, at.Y + 5);
        Assert.Equal(0, clicks);
        session.Window.Click(save);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void ASlider_DisabledMidDrag_StaysWhereItWas()
    {
        var slider = Slider.New(50).Width(200f);
        var (session, _) = Mount(slider);
        using var _1 = session;
        var at = slider.Layout.AbsoluteBorderBox;
        session.Window.MouseDown(at.X + 100, at.Y + at.Height / 2);
        session.Window.MoveMouse(at.X + 120, at.Y + at.Height / 2);
        session.PumpFrame();   // a drag is followed once a frame
        double value = slider.Value;
        Assert.InRange(value, 55, 65);

        slider.Enabled(false);
        session.PumpFrame();
        session.Window.MoveMouse(at.X + 180, at.Y + at.Height / 2);
        session.Window.MouseUp(at.X + 180, at.Y + at.Height / 2);
        Assert.Equal(value, slider.Value);
    }

    [Fact]
    public void TheWheel_StillScrolls_OverADisabledControl_AndInADisabledList()
    {
        var count = NumericUpDown.New(5);
        var page = ScrollView.New().Width(300f).Height(100f)
            .Children(Flex.Column().Children(count, Box.New().Height(600f).FlexShrink(0)));
        var (session, _) = Mount(page);
        using var _1 = session;
        count.Focus();   // it steps on the wheel only when focused
        page.Enabled(false);
        session.PumpFrame();

        var at = count.Layout.AbsoluteBorderBox;
        session.Window.Wheel(at.X + 5, at.Y + 5, 0, -1);
        session.PumpFrame();
        Assert.Equal(5, count.Value);
        Assert.True(page.ScrollOffsetY > 0, "the disabled page did not scroll");
    }

    [Fact]
    public void ADisabledControl_ShowsTheArrow_AndNoHoverLook()
    {
        var save = Button.New("Save");
        var field = TextInput.New("text").Width(120f);
        var group = Flex.Column(gap: 4).Children(save, field);
        var (session, _) = Mount(group);
        using var _1 = session;
        var background = save.BackgroundColor;
        void Hover(Element e)
        {
            var box = e.Layout.AbsoluteBorderBox;
            session.Window.MoveMouse(box.X + 6, box.Y + 6);
            session.PumpFrame();
        }

        Hover(save);
        Assert.Equal(CursorType.Pointer, session.Window.LastCursor);
        group.Enabled(false);   // under a pointer that does not move
        session.PumpFrame();
        Assert.Equal(CursorType.Default, session.Window.LastCursor);
        Assert.Equal(background, save.BackgroundColor);
        Hover(field);
        Assert.Equal(CursorType.Default, session.Window.LastCursor);
        group.Enabled();
        session.PumpFrame();
        Assert.Equal(CursorType.Text, session.Window.LastCursor);
    }

    [Fact]
    public void ADisabledControlsTooltip_StillSaysWhy()
    {
        var save = Button.New("Save").Tooltip("Nothing to save").Enabled(false);
        var (session, _) = Mount(save);
        using var _1 = session;
        var box = save.Layout.AbsoluteBorderBox;
        session.Window.MoveMouse(box.X + 6, box.Y + 6);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.Single(session.Window.OverlayContents);
    }

    [Fact]
    public void InputSentToADisabledElementAlone_DoesNotReachIt()
    {
        int clicks = 0, left = 0;
        var card = Box.New().Width(100f).Height(40f);
        card.On<ClickEvent>(_ => clicks++);
        card.On<PointerLeaveEvent>(_ => left++);
        EventDispatcher.DispatchDirect(new ClickEvent(), card);
        card.Enabled(false);
        EventDispatcher.DispatchDirect(new ClickEvent(), card);
        EventDispatcher.DispatchDirect(new PointerLeaveEvent(), card);
        Assert.Equal((1, 1), (clicks, left));
    }

    [Fact]
    public void ADisabledDropTarget_LeavesTheDropToWhatHoldsIt()
    {
        var drops = new List<string>();
        var card = Box.New().Width(100f).Height(40f).OnDragOver(e => e.Accepted = true).OnDrop(_ => drops.Add("card"));
        var board = Box.New().Padding(10).OnDragOver(e => e.Accepted = true).OnDrop(_ => drops.Add("board")).Children(card);
        var (session, _) = Mount(board);
        using var _1 = session;
        var box = card.Layout.AbsoluteBorderBox;
        card.Enabled(false);
        session.Window.DropFiles(new Point(box.X + 5, box.Y + 5), ["a.txt"]);
        Assert.Equal(["board"], drops);

        board.Enabled(false);
        session.Window.DropFiles(new Point(box.X + 5, box.Y + 5), ["a.txt"]);
        Assert.Equal(["board"], drops);
    }

    [Fact]
    public void ADisabledDragSource_StartsNoDrag()
    {
        int starts = 0;
        var card = Box.New().Width(100f).Height(40f).Draggable();
        card.On<DragStartEvent>(_ => starts++);
        var (session, _) = Mount(card);
        using var _1 = session;
        var box = card.Layout.AbsoluteBorderBox;
        card.Enabled(false);
        session.Window.Drag(new Point(box.X + 5, box.Y + 5), new Point(box.X + 60, box.Y + 60));
        Assert.Equal(0, starts);
        card.Enabled();
        session.Window.Drag(new Point(box.X + 5, box.Y + 5), new Point(box.X + 60, box.Y + 60));
        Assert.Equal(1, starts);
    }

    [Fact]
    public void ARightClickOnADisabledField_OpensTheMenuOfWhatHoldsIt()
    {
        var field = TextInput.New("text").Width(120f);
        int asked = 0;
        var page = Box.New().Padding(10).ContextMenu(() => { asked++; return [new ContextMenuItem { Label = "Page" }]; }).Children(field);
        var (session, _) = Mount(page);
        using var _1 = session;
        field.Enabled(false);
        session.Window.RightClick(field);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void AnOpenDropdown_ClosesAsItIsDisabled()
    {
        var city = Dropdown.New(["Oslo", "Umeå"], 0).Width(120f);
        var (session, _) = Mount(city);
        using var _1 = session;
        session.Window.Click(city);
        session.PumpFrame();
        Assert.Single(session.Window.OverlayContents);

        city.Enabled(false);
        session.PumpFrame();
        Assert.Empty(session.Window.OverlayContents);
        Assert.False(city.IsOpen);
        session.Window.Click(city);
        session.PumpFrame();
        Assert.Empty(session.Window.OverlayContents);
    }

    // ── Look ─────────────────────────────────────────────────────────────

    [Fact]
    public void ADisabledGroup_IsDimmedOnce_WhateverIsDisabledInsideIt()
    {
        var save = Button.New("Save");
        var group = Flex.Column().Children(save);
        var (session, _) = Mount(group);
        using var _1 = session;
        save.Enabled(false);
        float dim = save.RenderOpacity;
        Assert.InRange(dim, 0.1f, 0.9f);

        group.Enabled(false);
        Assert.Equal((dim, 1f), (group.RenderOpacity, save.RenderOpacity));
        group.Enabled();
        Assert.Equal((1f, dim), (group.RenderOpacity, save.RenderOpacity));
    }

    [Fact]
    public void AHoverHighlight_IsNotDrawnInADisabledList_NorOnADisabledRow()
    {
        var tint = new Color(1, 2, 3);
        var off = Box.New().Height(20f);
        var list = VirtualListElement<string>.New().ItemHeight(20).Width(200f).Height(100f)
            .RenderWith(t => t == "b" ? off : Box.New().Height(20f)).Items(["a", "b", "c"]);
        list.HoverHighlight = new RowHighlight(tint);
        using var session = HeadlessSession.Create(300, 200, options: HeadlessOptions.DeterministicRecording());
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(list));
        session.PumpFrame();
        bool Tinted(float y)
        {
            session.Window.MoveMouse(20, y);
            session.PumpFrame();
            session.Window.RenderLog.Clear();
            list.MarkPaintDirty();
            session.PumpFrame();
            return session.Window.RenderLog.ToString().Contains("#010203");
        }

        Assert.True(Tinted(10));
        Assert.True(Tinted(30));
        off.IsEnabled = false;
        Assert.False(Tinted(30));
        Assert.True(Tinted(10));
        list.Enabled(false);
        Assert.False(Tinted(10));
    }

    // ── Nesting and rebuilds ─────────────────────────────────────────────

    [Fact]
    public void AnElement_IsOffWhileAnythingAboveItIs_AndKeepsItsOwnSetting()
    {
        var inner = Button.New("Inner").Enabled(false);
        var other = Button.New("Other");
        var group = Flex.Column().Children(inner, other);
        var outer = Flex.Column().Children(group);
        Assert.Equal((false, true), (inner.IsEffectivelyEnabled, other.IsEffectivelyEnabled));

        outer.Enabled(false);
        Assert.Equal((true, false), (other.IsEnabled, other.IsEffectivelyEnabled));
        inner.Enabled();
        Assert.False(inner.IsEffectivelyEnabled);
        group.Enabled(false);
        outer.Enabled();
        Assert.False(other.IsEffectivelyEnabled);
        group.Enabled();
        Assert.Equal((true, true), (inner.IsEffectivelyEnabled, other.IsEffectivelyEnabled));

        // What moves out of a disabled parent, and into one.
        outer.Enabled(false);
        group.RemoveChild(other);
        Assert.True(other.IsEffectivelyEnabled);
        group.AddChild(other);
        Assert.False(other.IsEffectivelyEnabled);
    }

    private sealed class Form : Component
    {
        public bool Busy;
        public int Fields = 1;

        public void Set(bool busy, int fields)
        {
            (Busy, Fields) = (busy, fields);
            MarkDirty();
        }

        public override Element Build() =>
            Flex.Column(gap: 4).Enabled(!Busy)
                .Children([.. Enumerable.Range(0, Fields).Select(i => TextInput.New($"field {i}").Width(100f))]);
    }

    [Fact]
    public void ARebuild_SwitchesTheKeptElements_AndWhatItAddsInsideIsOffToo()
    {
        using var session = HeadlessSession.Create(500, 400);
        var form = new Form();
        var host = form.Mount();
        session.Window.SetRoot(host);
        session.PumpFrame();
        IReadOnlyList<Element> Fields() => host.Children[0].Children;
        var first = Fields()[0];
        Assert.True(first.IsFocusable);

        form.Set(busy: true, fields: 1);
        session.PumpFrame();
        Assert.Same(first, Fields()[0]);
        Assert.False(first.IsFocusable);
        form.Set(busy: true, fields: 2);
        session.PumpFrame();
        Assert.Equal(2, Fields().Count);
        Assert.False(Fields()[1].IsEffectivelyEnabled);
        form.Set(busy: false, fields: 2);
        session.PumpFrame();
        Assert.All(Fields(), f => Assert.True(f.IsFocusable));
    }

    // ── Readers ──────────────────────────────────────────────────────────

    [Fact]
    public void AReader_IsToldEachControlIsUnavailable_AndItsActionsDoNothing()
    {
        int saved = 0;
        var save = Button.New("Save").OnClick(_ => saved++);
        var agree = Checkbox.New(label: "Agree");
        var name = TextInput.New("Ada").Width(120f);
        var volume = Slider.New(30).Width(120f);
        var city = Dropdown.New(["Oslo", "Umeå"], 0).Width(120f);
        var group = Flex.Column(gap: 4).Children(save, agree, name, volume, city);
        var (session, _) = Mount(group);
        using var _1 = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        session.PumpFrame();
        bridge.ClearDiffs();

        group.Enabled(false);
        session.PumpFrame();
        foreach (var control in (Element[])[save, agree, name, volume, city])
        {
            Assert.False(NodeOf(session, control).IsEnabled);
            Assert.Contains(bridge.Diffs.SelectMany(d => d.PropertyChanged),
                c => c.PropertyName == AccessibilityProperties.IsEnabled && c.Node.ElementId == control.Id);
        }

        router.InvokeElement(save.Id);
        router.ToggleElement(agree.Id);
        router.SetValue(name.Id, "Bo");
        router.SetRangeValue(volume.Id, 90);
        router.ExpandCollapseElement(city.Id, true);
        router.FocusElement(name.Id);
        session.PumpFrame();
        Assert.Equal((0, false, "Ada", 30d, false, false),
            (saved, agree.IsChecked, name.Text, volume.Value, city.IsOpen, name.IsFocused));

        group.Enabled();
        session.PumpFrame();
        Assert.True(NodeOf(session, save).IsEnabled);
        router.InvokeElement(save.Id);
        session.PumpFrame();
        Assert.Equal(1, saved);
    }

    [Fact]
    public void TheItemsOfADisabledList_AreUnavailable()
    {
        var list = VirtualListElement<string>.New().ItemHeight(20).Width(200f).Height(100f)
            .RenderWith(t => Text.New(t)).Items(["a", "b", "c"]);
        var (session, _) = Mount(list);
        using var _1 = session;
        Assert.All(NodeOf(session, list).Children, n => Assert.True(n.IsEnabled));

        list.Enabled(false);
        session.PumpFrame();
        var items = NodeOf(session, list).Children;
        Assert.Equal(3, items.Count);
        Assert.All(items, n => Assert.False(n.IsEnabled));
    }
}
