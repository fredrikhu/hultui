using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Headless;
using HultUI.Testing;

namespace PerfSuite;

static partial class Scenarios
{
    // With an assistive technology attached (this repo's Windows desk always has one: a
    // background UIA client), every structural or a11y-visible change rebuilds and diffs the
    // accessibility tree in the frame. A recording bridge stands in for UIA / AT-SPI: what
    // is timed is the framework's tree build and diff, not the platform's marshalling.
    private static IEnumerable<Scenario> Accessibility()
    {
        yield return new Scenario("a11y/create 1,000 rows, bridge on",
            "Replace a list with 1,000 fresh rows while an accessibility client listens: tree rebuilt and diffed",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var body = Flex.Column().FlexShrink(0);
                ctx.Mount(ScrollView.New().FlexGrow(1).Children(body));
                int next = 1;
                return new Op
                {
                    Reset = _ => { body.ReplaceChildren(); bridge.ClearDiffs(); },
                    Run = _ =>
                    {
                        var rows = new Element[1_000];
                        for (int i = 0; i < rows.Length; i++) rows[i] = Ui.Row(next++, Ui.Label(ctx.Rng));
                        body.ReplaceChildren(rows);
                    },
                    Check = _ => bridge.Diffs.Count > 0 ? null : "the bridge received no change",
                };
            });

        yield return new Scenario("a11y/edit every 10th of 1,000, bridge on",
            "Change the label of every 10th of 1,000 rows while an accessibility client listens: 100 name changes",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var labels = new List<TextElement>();
                var body = Flex.Column().FlexShrink(0);
                var rows = new Element[1_000];
                for (int i = 0; i < rows.Length; i++)
                {
                    var label = Text.New(Ui.Label(ctx.Rng)).FontSize(13f);
                    labels.Add(label);
                    rows[i] = Flex.Row(gap: 12).FlexShrink(0).Padding(4).Children(Text.New($"{i}").FontSize(13f), label);
                }
                body.ReplaceChildren(rows);
                ctx.Mount(ScrollView.New().FlexGrow(1).Children(body));
                return new Op
                {
                    Reset = _ => bridge.ClearDiffs(),
                    Run = step =>
                    {
                        for (int i = step % 10; i < labels.Count; i += 10) labels[i].Content += " !";
                    },
                    Check = _ => bridge.Diffs.Count > 0 ? null : "the bridge received no change",
                };
            });

        yield return new Scenario("a11y/tab through 300 fields, bridge on",
            "Press Tab in a 300-field form while an accessibility client listens: focus events, the view scrolls to follow",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var rows = new Element[300];
                for (int i = 0; i < rows.Length; i++)
                    rows[i] = Flex.Row(gap: 8).FlexShrink(0).Padding(new HultUI.Core.Primitives.Thickness(3, 12)).Children(
                        Text.New($"Field {i}").FontSize(12f).Width(HultUI.Core.Primitives.Dimension.Px(80)),
                        TextInput.New(Ui.Label(ctx.Rng)).Width(HultUI.Core.Primitives.Dimension.Px(260)));
                ctx.Mount(ScrollView.New().FlexGrow(1).Children(Flex.Column().FlexShrink(0).Children(rows)));
                ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab);
                ctx.Pump();
                var focused = bridge.FocusedNode;
                return new Op
                {
                    Reset = _ => bridge.ClearDiffs(),
                    Run = _ => ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab),
                    Check = _ =>
                    {
                        bool moved = bridge.FocusedNode is not null && bridge.FocusedNode != focused;
                        focused = bridge.FocusedNode;
                        return moved ? null : "the bridge was not told the focus moved";
                    },
                };
            });

        yield return new Scenario("a11y/selection walk 1,000 rows, bridge on",
            "virtual/selection walk with an accessibility client listening: every Down rebuilds and diffs the tree, an item node for each of the list's 1,000 rows",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return SelectionWalk(ctx, _ =>
                    bridge.Diffs.Count == 0 ? "the bridge received no change"
                    : !HoldsItems(bridge.CurrentTree, 1_000) ? "the tree does not hold the list's 1,000 items"
                    : null,
                    reset: bridge.ClearDiffs);
            });

        yield return new Scenario("a11y/selection walk 1,000 item rows, bridge on",
            "The same walk with .RenderWith((item, selected) => …): every Down still rebuilds and diffs the tree (the row scrolled in), with an item node for each of the 1,000 rows and each one's label",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return SelectionWalk(ctx, _ =>
                    bridge.Diffs.Count == 0 ? "the bridge received no change"
                    : !HoldsItems(bridge.CurrentTree, 1_000) ? "the tree does not hold the list's 1,000 items"
                    : null,
                    reset: bridge.ClearDiffs, itemRows: true);
            });

        yield return new Scenario("a11y/selection walk 3,000 item rows, bridge on",
            "The item-rows walk over 3,000 commits, past the 2,000 a list publishes a node for each of: its items are served on demand when a reader asks, so the tree holds the list's node and none for its items, whatever the list's length (plan 17, round 5, step 14)",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return SelectionWalk(ctx, _ =>
                    bridge.Diffs.Count == 0 ? "the bridge received no change"
                    : !HoldsItems(bridge.CurrentTree, 3_000) ? "the tree does not hold the list's 3,000 items"
                    // Told on the list's node since step 14: its items have none.
                    : !bridge.Diffs.Any(d => d.PropertyChanged.Any(c => c.PropertyName == AccessibilityProperties.ItemSelection))
                        ? "the bridge was not told the selection moved"
                    : null,
                    reset: bridge.ClearDiffs, itemRows: true, count: 3_000);
            });

        yield return new Scenario("a11y/selection walk 1,000 composite item rows, bridge on",
            "The item-rows walk with each row a keyed button a reader reads as its own (RowsAreComposite), as the command palette's, a key every 120 ms, an accessibility client listening: a move makes the row the selection left and the one it reached, which changes the list's children; the trees a key builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return SelectionWalk(ctx, _ => bridge.Diffs.Count == 0 ? "the bridge received no change" : null,
                    itemRows: true, composite: true, countTrees: true, clear: bridge.ClearDiffs);
            });

        yield return new Scenario("a11y/image grid walk Down, 600 cards, keys 100 ms apart, bridge on",
            "virtual/image grid walk Down at a reader's pace, a key every 100 ms, an accessibility client listening: each key makes rows of cards again, which changes the grid's children, and scrolls a row in now and then; the trees a key builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return ImageGridWalk(ctx, KeyCode.Down, KeyCode.Up, turn: 6,
                    told: _ => bridge.Diffs.Count == 0 ? "the bridge received no change" : null,
                    keyEvery: GridReaderKeys, clear: bridge.ClearDiffs);
            }) { Width = 1440, Height = 900 };

        yield return new Scenario("a11y/cursor walk 1,000 state rows, bridge on",
            "virtual/cursor walk over 1,000 items with an accessibility client listening: the list holds the reader's focus, and each move marks the cursor as its node's current item on the applied tree and tells the bridge, building no tree",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return CursorWalk(ctx, 1_000, (list, current) =>
                    bridge.FocusedNode?.ElementId != list.Id ? $"the reader's focus is on {bridge.FocusedNode?.ElementId}, not the list"
                    : bridge.FocusedNode.CurrentItem != current ? $"the list's current item is {bridge.FocusedNode.CurrentItem}, not {current}"
                    : null);
            });

        yield return new Scenario("a11y/columns 2,000 wheel, bridge on",
            "Wheel 3 notches through 2,000 items in columns, the recording bridge listening, frames 120 ms apart so each rebuilds: 2,000 item nodes with column bounds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var list = VirtualListElement<RowItem>.New().ItemHeight(24)
                    .RenderWith(RenderVirtualRow).AccessibleItemLabel(m => m.Label)
                    .Flow(ListFlow.Columns, 220f).Items(Models(ctx.Rng, 2_000));
                ctx.Mount(list.FlexGrow(1));
                var moved = MovedColumns(list, 3);
                return new Op
                {
                    Run = step => ctx.Window.Wheel(500, 380, 0, ((step / 20) % 2 == 0 ? -1 : 1) * 3),
                    FrameDelta = TimeSpan.FromMilliseconds(120),
                    Check = step => moved(step) ?? (HoldsItems(bridge.CurrentTree, 2_000) ? null
                        : "the tree does not hold the list's 2,000 items"),
                };
            });

        yield return new Scenario("a11y/selection walk beside details, keys 60 ms apart, real loop, bridge on",
            "Down every 60 ms through a 1,000-commit list on item rows beside a details pane the same Build makes again, in Application.Run's own loop on the virtual clock, an accessibility client listening: the trees a key builds (all under build)",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return RealLoopWalk(ctx, index => ToldSelected(bridge.CurrentTree, index));
            });

        yield return new Scenario("a11y/selection walk beside details, keys 500 ms apart, real loop, bridge on",
            "The walk beside details above at a reader's pace, Down every 500 ms: past the 100 ms a scroll's refresh waits, so its leading edge rebuilds the tree on every key and the selection move's patch never runs; the trees a key builds (all under build)",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return RealLoopWalk(ctx, index => ToldSelected(bridge.CurrentTree, index), keyEvery: ReaderPace);
            });

        yield return new Scenario("a11y/selection walk beside details and kept chrome parts, keys 60 ms apart, real loop, bridge on",
            "The walk beside details above inside a window's chrome kept in three child components the Build hands on: a host put back where it was marks no structure, so a key builds no more trees than the walk without the chrome",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return RealLoopWalk(ctx, index => ToldSelected(bridge.CurrentTree, index), WalkChrome.Kept);
            });

        yield return new Scenario("a11y/filter a list below 1,000 rows, keys 500 ms apart, bridge on",
            "A 200-item list below 1,000 rows loses or gains items on each key, as a list filtered while one types does, past the 100 ms a layout refresh waits: the refresh finds the list's items in another number and builds the tree, the case a refresh made in place cannot be (plan 17, round 5, step 13); the trees a key builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                return FilterBelowRows(ctx, (_, items) => FindItems(bridge.CurrentTree, items.Count) is not null
                    ? null : "the bridge's tree does not hold the step's items");
            });

        yield return new Scenario("a11y/type beside a 150-line diff, rows made in Build, bridge on",
            "Type beside a 150-line diff whose rows Build flattens anew, an accessibility client listening: the list has no item label, so every item is named by its record's ToString()",
            ctx =>
            {
                ctx.Window.InstallAccessibilityBridge();
                return TypeBesideDiffOp(ctx, kept: false);
            });

        yield return new Scenario("a11y/type beside a 150-line diff, rows kept and labelled, bridge on",
            "The same with the rows flattened once, on item rows, and named by a label made once per row",
            ctx =>
            {
                ctx.Window.InstallAccessibilityBridge();
                return TypeBesideDiffOp(ctx, kept: true);
            });

        yield return new Scenario("a11y/progress bar ticks over 1,000 rows, bridge on",
            "A progress bar above 1,000 rows moves on every frame while an accessibility client listens, as a download's or a playing video's does",
            ctx =>
            {
                ctx.Window.InstallAccessibilityBridge();
                var (bar, root) = ProgressOverRows(ctx);
                ctx.Mount(root);
                return ProgressTicks(bar);
            });

        yield return new Scenario("a11y/label ticking in a dialog over 1,000 rows, bridge on",
            "A label in an open dialog (Dialog.Show, whose scrim a click closes) changes every 50 ms over 1,000 rows while an accessibility client listens, as a fetch's progress does: the trees a tick builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var tick = MountDialogTick(ctx);
                return LabelTicks(ctx, tick, _ => ToldName(bridge.CurrentTree, tick));
            });

        yield return new Scenario("a11y/label ticking in an in-tree modal over 1,000 rows, bridge on",
            "A label in a modal card the app keeps in its own tree (a Dialog-role card on a backdrop whose click closes it, as Meridian's Options) changes every 50 ms over 1,000 rows while an accessibility client listens: the trees a tick builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var tick = MountInTreeModal(ctx);
                return LabelTicks(ctx, tick, _ => ToldName(bridge.CurrentTree, tick));
            });

        yield return new Scenario("a11y/caret walk in rich text beside 300 rows, bridge on",
            "Right and Left in a 20-block rich text editor beside 300 rows while a reader listens: each caret move told, and the trees a key builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var editor = MountCaretWalk(ctx);
                return CaretWalk(ctx, editor, _ => ToldCaret(bridge.CurrentTree, editor));
            });

        yield return new Scenario("a11y/type in rich text beside 300 rows, bridge on",
            "Type and erase in a 20-block rich text editor beside 300 rows while a reader listens: each change of the text told, and the trees a key builds",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var editor = MountCaretWalk(ctx);
                return TypeBesideRows(ctx, editor, _ => ToldCaret(bridge.CurrentTree, editor));
            });

        yield return new Scenario("a11y/caret walk in 5,000 blocks, a reader reading, bridge on",
            "Right and Left in the 5,000-block document while a reader reads the line at the caret after each move, from its own thread: the text it reads, made for each move",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var editor = MountEditor(ctx, LongDocument(ctx.Rng, 5_000));
                editor.State.Select(HultUI.Core.RichText.RichSelection.Caret(2_501, 3));
                ctx.Pump(2);
                var walk = CaretWalk(ctx, editor, _ => ToldCaret(bridge.CurrentTree, editor));
                return new Op
                {
                    // The reader reads between keys, untimed: on its thread, as UI Automation's
                    // workers and the AT-SPI bus thread do. The key after it pays for what that
                    // read asks of the next version.
                    Reset = _ => ReadLineAtCaret(bridge.CurrentTree, editor),
                    Run = walk.Run,
                    Figure = walk.Figure,
                    FigureUnit = walk.FigureUnit,
                    Check = walk.Check,
                };
            });

        yield return new Scenario("a11y/type in a 2,000-line TextArea, a reader reading, bridge on",
            "Type one character into a 2,000-line text area (121,744 characters) while a reader reads the line at the caret after each key, from its own thread: the text, with where each character on screen is, made from the layout for each key",
            ctx =>
            {
                var bridge = ctx.Window.InstallAccessibilityBridge();
                var area = MountLongTextArea(ctx);
                ReadLineAtCaret(bridge.CurrentTree, area);
                return new Op
                {
                    // Untimed, between keys, on the reader's thread: asking marks the area as read,
                    // so the key after it makes its text from the layout on the UI thread.
                    Reset = _ => ReadLineAtCaret(bridge.CurrentTree, area),
                    Run = step => ctx.Window.TypeText(((char)('a' + step % 26)).ToString()),
                    Check = _ => Find(bridge.CurrentTree, area)?.TextSource?.AccessibleText is { } text
                        && text.Text.Length == area.Text.Length ? null : "the reader's text is not the area's",
                };
            });

        if (OperatingSystem.IsWindows())
            foreach (var scenario in UiaAccessibility())
                yield return scenario;

        foreach (var scenario in AtSpiAccessibility())
            yield return scenario;
    }

    /// <summary>A progress bar over 1,000 benchmark rows in a scroll view.</summary>
    private static (ProgressBarElement Bar, Element Root) ProgressOverRows(Ctx ctx)
    {
        var bar = ProgressBar.New().Width(Dimension.Px(400));
        return (bar, Flex.Column(gap: 8).FlexGrow(1).Padding(16).Children(
            Text.New("Downloading").FontSize(13f), bar,
            ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 1_000))));
    }

    /// <summary>A dialog open over 1,000 rows (<see cref="Dialog.Show{TResult}"/>, whose scrim a click
    /// closes), its second line a label for the steps to change; past its fade-in.</summary>
    private static TextElement MountDialogTick(Ctx ctx)
    {
        ctx.Mount(Busy(ctx, Text.New("Dialogs").FontSize(13f)));
        var tick = Text.New(TickText(-1)).FontSize(13f);
        Dialog.Show<bool>(ctx.Window.Window, c => Flex.Column(gap: 10).Width(Dimension.Px(420)).Padding(20)
            .Background(Color.White).CornerRadius(10f).Children(
                Text.New("Fetching origin").FontSize(18f).FontWeight(FontWeight.Bold), tick,
                Flex.Row(gap: 8).JustifyContent(JustifyContent.FlexEnd).Children(
                    Button.New("Cancel", ButtonVariant.Secondary).OnClick(_ => c.Close(false)))));
        ctx.Pump(10);   // past its 120 ms fade-in
        return tick;
    }

    /// <summary>A modal card the app keeps in its own tree over 1,000 rows, as Meridian's Options: a
    /// card of role Dialog on a backdrop over the whole window, whose click would close it. Its second
    /// line is a label for the steps to change.</summary>
    private static TextElement MountInTreeModal(Ctx ctx)
    {
        var tick = Text.New(TickText(-1)).FontSize(13f);
        var card = Flex.Column(gap: 8).Width(Dimension.Px(420)).Padding(16).Background(Color.White)
            .AccessibleRole(AccessibilityRole.Dialog).AccessibleName("Options")
            .Children(Text.New("Options").FontSize(14f), tick,
                Checkbox.New(false, "Wrap lines"), Checkbox.New(true, "Follow redirects"));
        card.On<HultUI.Core.Events.ClickEvent>(e => e.StopPropagation = true);
        var backdrop = Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Background(new Color(0, 0, 0, 120)).Children(card);
        backdrop.Position.Type = PositionType.Absolute;
        backdrop.Position.Top = Dimension.Px(0);
        backdrop.Position.Left = Dimension.Px(0);
        backdrop.On<HultUI.Core.Events.ClickEvent>(e => e.StopPropagation = true);
        ctx.Mount(Box.New().FlexGrow(1).Children(ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 1_000)), backdrop));
        return tick;
    }

    private static string TickText(int step) => $"Fetching {step % 100 + 1} of 100";

    /// <summary>Each step changes the label, 50 ms apart, as a fetch's progress does; the figure is
    /// the trees a tick builds.</summary>
    private static Op LabelTicks(Ctx ctx, TextElement tick, Func<int, string?> told)
    {
        int treesBefore = 0;
        return new Op
        {
            Run = step =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                tick.Content = TickText(step);
            },
            FrameDelta = TimeSpan.FromMilliseconds(50),
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/tick",
            Check = told,
        };
    }

    /// <summary>Null when the bridge's tree names <paramref name="text"/>'s node by its content.</summary>
    private static string? ToldName(AccessibilityNode? tree, TextElement text)
        => Find(tree, text) is not { } node ? "the bridge's tree has no node for the label"
            : node.Name == text.Content ? null : $"the bridge's tree names the label \"{node.Name}\", not \"{text.Content}\"";

    /// <summary>Each step moves the bar a thousandth, one 60 Hz frame apart.</summary>
    private static Op ProgressTicks(ProgressBarElement bar) => new()
    {
        Run = step => bar.Value = (step % 1_000 + 1) / 1_000.0,
        Check = step => bar.Value == (step % 1_000 + 1) / 1_000.0 ? null : $"the bar reads {bar.Value}",
    };

    /// <summary>A 20-block rich text editor above 300 benchmark rows, focused, the caret at the
    /// start of its first paragraph. The editor keeps its height: the column shrank it to 10 px to
    /// make room for the rows, shorter than a line.</summary>
    private static RichTextEditorElement MountCaretWalk(Ctx ctx)
    {
        var editor = RichTextEditor.New(LongDocument(ctx.Rng, 20)).Width(Dimension.Px(420)).Height(Dimension.Px(300)).FlexShrink(0);
        ctx.Mount(Flex.Column(gap: 8).FlexGrow(1).Padding(8).Children(
            editor, ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 300))));
        ctx.Window.Click(editor);
        ctx.Pump();
        editor.State.Select(HultUI.Core.RichText.RichSelection.Caret(1, 0));
        ctx.Pump();
        return editor;
    }

    /// <summary>
    /// Each step a Right or a Left, twenty of each, so the caret stays on the block's first
    /// lines. A reader listens while the key is handled (<see cref="AccessibilityClients.Force"/>,
    /// put back after it): the editor tells a reader its caret only then, and leaving it on would
    /// change the rows that run after this one. The figure is the accessibility trees a key builds.
    /// </summary>
    private static Op CaretWalk(Ctx ctx, Element editor, Func<int, string?> told)
    {
        int treesBefore = 0;
        return new Op
        {
            Run = step =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                var was = AccessibilityClients.Force;
                AccessibilityClients.Force = true;
                try { ctx.Window.PressKey(step % 40 < 20 ? HultUI.Core.Events.KeyCode.Right : HultUI.Core.Events.KeyCode.Left); }
                finally { AccessibilityClients.Force = was; }
            },
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/key",
            Check = step => editor.Layout.AbsoluteContentBox.Height < 100
                ? $"the editor is {editor.Layout.AbsoluteContentBox.Height:0} px high, shorter than a few lines"
                : told(step),
        };
    }

    /// <summary>A key of <see cref="TypeWalk"/> in an editor that keeps its height, with the caret
    /// at the start of a paragraph it types into.</summary>
    private static Op TypeBesideRows(Ctx ctx, Element editor, Func<int, string?> told)
    {
        int typed = 0;
        var walk = TypeWalk(ctx, () => typed, n => typed = n);
        return new Op
        {
            Run = walk.Run,
            Figure = walk.Figure,
            FigureUnit = walk.FigureUnit,
            Check = step => editor.Layout.AbsoluteContentBox.Height < 100
                ? $"the editor is {editor.Layout.AbsoluteContentBox.Height:0} px high, shorter than a few lines"
                : told(step),
        };
    }

    /// <summary>Null when the bridge's tree has the editor's caret where the editor has it.</summary>
    private static string? ToldCaret(AccessibilityNode? tree, RichTextEditorElement editor)
    {
        if (Find(tree, editor) is not { } node) return "the bridge's tree has no node for the editor";
        int caret = editor.Document.ToOffset(editor.State.Selection.Focus);
        return node.Text?.Caret == caret ? null : $"the bridge's tree has the caret at {node.Text?.Caret}, the editor at {caret}";
    }

    /// <summary>What a screen reader does after a caret move: reads the line at the caret, on its
    /// own thread, through the node's text source. A thread, not a pool task waited for: that wait can run
    /// the task on the thread that waits, and what the UI thread reads itself does not mark the text as read.</summary>
    private static void ReadLineAtCaret(AccessibilityNode? tree, Element editor)
    {
        if (Find(tree, editor)?.TextSource is not { } source) return;
        OtherThread.Run(() =>
        {
            if (source.AccessibleText is not { } text) return;
            int line = text.LineAt(Math.Max(0, text.Caret));
            _ = text.Text.Substring(text.LineStart(line), text.LineEnd(line) - text.LineStart(line));
        });
    }

    private static AccessibilityNode? Find(AccessibilityNode? node, Element element)
    {
        if (node is null) return null;
        if (node.ElementId == element.Id) return node;
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            if (Find(children[i], element) is { } found) return found;
        return null;
    }

    /// <summary>A 2,000-line text area, ten words a line, filling the window, focused.</summary>
    private static TextAreaElement MountLongTextArea(Ctx ctx)
    {
        var text = string.Join('\n', Enumerable.Range(0, 2_000).Select(_ => Ui.Paragraph(ctx.Rng, 10)));
        var area = TextArea.New(text).FlexGrow(1);
        ctx.Mount(Flex.Column().FlexGrow(1).Padding(8).Children(area));
        ctx.Window.Click(area);
        ctx.Pump();
        return area;
    }

    /// <summary>
    /// The selection walk as a person walks a History list, in the application's own loop
    /// (<c>HeadlessSession.RunLoop</c>, on the virtual clock): Down every 60 ms through 1,000
    /// commits on item rows, beside a details pane the same Build makes again, unchanged, on
    /// every move, as an app's whole-window Build does. A step is one key and the loop's frames
    /// until the next. The figure is the accessibility trees a key builds, as the window counts
    /// them (it was the labels made over the 1,000 items until the list kept its labels). A
    /// scroll's refresh of the tree waits 100 ms, so keys 60 ms apart need a build at most every
    /// other key for what moved; a selection move itself needs none. At a reader's pace
    /// (<paramref name="keyEvery"/> = <see cref="ReaderPace"/>) every key is past that wait, so the
    /// refresh's leading edge builds a tree on every key.
    /// <paramref name="told"/> checks the bridge was told the selected item.
    /// </summary>
    private static Op RealLoopWalk(Ctx ctx, Func<int, string?> told, WalkChrome chrome = WalkChrome.None,
        TimeSpan? keyEvery = null)
    {
        var pane = new WalkPane(WalkItems(ctx.Rng, 1_000), itemRows: true, details: true, chrome: chrome);
        var host = pane.Mount();
        host.On<HultUI.Core.Events.KeyDownEvent>(e =>
        {
            if (e.Key == HultUI.Core.Events.KeyCode.Down) { pane.Move(1); e.StopPropagation = true; }
        });
        ctx.Mount(host);
        pane.Select(pane.LastWholeRow());
        pane.Open(pane.Selected);
        ctx.Session.PumpFrame(TimeSpan.FromMilliseconds(120));
        int first = pane.Selected;
        int treesBefore = 0;
        bool nextKey = false;
        var every = keyEvery ?? TimeSpan.FromMilliseconds(60);
        return new Op
        {
            Run = _ =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Down);
                nextKey = false;
                ctx.Session.RunLoop(() => nextKey, eventEvery: every, onEvent: () => nextKey = true);
            },
            Frames = 0,
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/key",
            Check = step => pane.Verify(first + step + 1) ?? pane.VerifyChrome() ?? told(first + step + 1),
        };
    }

    /// <summary>How long a person using a screen reader waits between keys: long enough to hear
    /// the item (plan 17's round 4 measured Junction's History walked this way).</summary>
    private static readonly TimeSpan ReaderPace = TimeSpan.FromMilliseconds(500);

    /// <summary>A key every 100 ms: one a person holding an arrow down at a reader's pace makes, as
    /// Aperture's grid is walked, and the coalesced layout refresh comes due on every one.</summary>
    private static readonly TimeSpan GridReaderKeys = TimeSpan.FromMilliseconds(100);

    /// <summary>Null when the bridge's tree has item <paramref name="index"/> of the 1,000-item
    /// list selected, or what it has instead.</summary>
    private static string? ToldSelected(AccessibilityNode? tree, int index)
    {
        if (FindItems(tree, 1_000) is not { } list) return "the bridge's tree holds no list of 1,000 items";
        return list.Children[index].IsSelected == true ? null : $"the bridge's tree does not have item {index} selected";
    }

    private static AccessibilityNode? FindItems(AccessibilityNode? node, int count)
    {
        if (node is null) return null;
        if (node.Role == AccessibilityRole.List && node.Children.Count == count) return node;
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            if (FindItems(children[i], count) is { } found) return found;
        return null;
    }

    /// <summary>
    /// Whether a node of <paramref name="node"/>'s tree publishes a list of
    /// <paramref name="count"/> items: one node each, or (a longer list) on demand.
    /// </summary>
    private static bool HoldsItems(AccessibilityNode? node, int count)
    {
        if (node is null) return false;
        if (node.IsVirtualItemContainer || node.Children.Count >= count) return true;
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            if (HoldsItems(children[i], count)) return true;
        return false;
    }

    // The same kind of frames with the real UI Automation bridge behind them, on a hidden
    // window (Windows only): what a Windows screen reader adds on top of the build and diff,
    // its wrapper upkeep and the events it raises. "other" holds the whole a11y phase.
    [SupportedOSPlatform("windows")]
    private static IEnumerable<Scenario> UiaAccessibility()
    {
        yield return new Scenario("a11y/click checkbox in 500 rows, UIA",
            "Click a checkbox in a 500-row settings list with the UIA bridge: toggle and focus events over 1,001 nodes",
            ctx => ClickCheckbox(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/type in TextInput, UIA",
            "Type one character into a TextInput above 200 rows with the UIA bridge: value and text events over 603 nodes",
            ctx => TypeInInput(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/edit 1 label of 1,000 rows, UIA",
            "Change one row's label in 1,000 rows with the UIA bridge: one name event over 2,001 nodes",
            ctx => EditOneLabel(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/insert above 1,000 item rows, UIA",
            "Put an item above a list of 1,000 item rows with the UIA bridge, as a commit lands in Junction's History (taken out again between steps, untimed): with item nodes every place's item changed, 1,000 Name changes; served on demand past 200 items (plan 17 round 16), the list's number. Checks 3 Name changes a step at most",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                rig.CountNames();
                return InsertAboveItems(ctx, 1_000, rig, () => rig.NameRaises, least: 0, most: 3);
            });

        yield return new Scenario("a11y/tab through 300 fields, UIA",
            "Press Tab in a 300-field form with the UIA bridge: the focus moves, no rebuild",
            ctx => TabThroughFields(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/tab among 10 fields after 2,000 rows, UIA",
            "Press Tab among 10 fields that come after 2,000 rows in the tree, with the UIA bridge: the focus moves, no rebuild, in a tree of 6,000 nodes",
            ctx => TabPastRows(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/rename a pane over 1,000 rows, UIA",
            "Rename a group named after its folder, as Vesper's pane on a navigation, its 1,000 rows under it, with the UIA bridge: the pane's name and its title's, in a tree of 3,005 nodes",
            ctx => RenamePane(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/wheel 1,000 rows, UIA",
            "Wheel 3 notches through 1,000 rows with the UIA bridge, each frame 120 ms apart so each rebuilds: bounds over ~130 rows on screen",
            ctx => WheelRows(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/table 1,500 rows sort, UIA",
            "table/TableView sort over 1,500 rows of four columns with the UIA bridge: every place's row is another",
            ctx => TableSort(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/table 1M rows wheel, UIA",
            "Wheel 3 notches through a 1,000,000-row TableView with the UIA bridge, each frame 120 ms apart so each refreshes what a reader has: rows served on demand, and no cell among them",
            ctx => TableWheel(ctx, UiaRig.Install(ctx.Window)));

        yield return new Scenario("a11y/selection walk 1,000 rows, UIA",
            "virtual/selection walk with the UIA bridge: every Down a rebuild over the list's 1,000 item nodes, its wrapper upkeep and events",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return SelectionWalk(ctx, Applied(rig));
            });

        yield return new Scenario("a11y/selection walk 3,000 item rows, UIA",
            "The item-rows walk over 3,000 commits with the UIA bridge: items served on demand, the wrapper upkeep and events of a move and the scroll it makes",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return SelectionWalk(ctx, Applied(rig), itemRows: true, count: 3_000);
            });

        yield return new Scenario("a11y/selection walk 1,000 composite item rows, UIA",
            "The item-rows walk with each row a keyed button a reader reads as its own (RowsAreComposite), as the command palette's, drawing its own selection, with the UIA bridge: a move makes the row the selection left and the one it reached, patched into the rows the reader has: the twin of the row below",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return SelectionWalk(ctx, Applied(rig), itemRows: true, composite: true);
            });

        yield return new Scenario("a11y/selection walk 1,000 composite item rows named by their texts, UIA",
            "The composite walk with each row's button named by its two texts, a subject and a line of detail, not by a name of its own, as Junction's Changes rows are: each key's walk of the tree compares every row's name with what its texts make (plan 17 round 8, step 2: it joined them in a new string, every row, every walk)",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return SelectionWalk(ctx, Applied(rig), itemRows: true, composite: true, namedByTexts: true);
            });

        yield return new Scenario("a11y/selection walk 1,000 composite item rows, the list draws the highlight, UIA",
            "The same walk with .SelectionHighlight(…): the list draws the selection under the selected row and its rows are made unselected",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return SelectionWalk(ctx, Applied(rig), itemRows: true, listHighlight: true, composite: true);
            });

        yield return new Scenario("a11y/image grid walk Down, 600 cards, keys 100 ms apart, UIA",
            "The grid walk Down at a reader's pace with the UIA bridge: the trees a key builds, the wrapper upkeep and events of the rows made again",
            ctx => ImageGridWalk(ctx, KeyCode.Down, KeyCode.Up, turn: 6, told: Applied(UiaRig.Install(ctx.Window)),
                keyEvery: GridReaderKeys)) { Width = 1440, Height = 900 };

        yield return new Scenario("a11y/selection walk beside details, keys 60 ms apart, real loop, UIA",
            "The real-loop walk with the UIA bridge: the trees a key builds, the bridge's upkeep and the IsSelected events (all under build)",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                var applied = Applied(rig);
                return RealLoopWalk(ctx, applied);
            });

        yield return new Scenario("a11y/selection walk beside details, keys 500 ms apart, real loop, UIA",
            "The real-loop walk at a reader's pace with the UIA bridge: a tree built on every key by the scroll's refresh, its upkeep and events (all under build)",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                var applied = Applied(rig);
                return RealLoopWalk(ctx, applied, keyEvery: ReaderPace);
            });

        yield return new Scenario("a11y/type in rich text, UIA",
            "Type in a 5,000-block document with the UIA bridge: the text and caret events, and whatever the keystroke's value change carries",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                var editor = MountEditor(ctx, LongDocument(ctx.Rng, 5_000));
                editor.State.Select(HultUI.Core.RichText.RichSelection.Caret(2_501, 3));
                ctx.Pump();
                return new Op
                {
                    Run = step => ctx.Window.TypeText(((char)('a' + step % 26)).ToString()),
                    Check = Applied(rig),
                };
            });

        yield return new Scenario("a11y/progress bar ticks over 1,000 rows, UIA",
            "A progress bar above 1,000 rows moves on every frame with the UIA bridge, as a download's or a playing video's does",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                var (bar, root) = ProgressOverRows(ctx);
                ctx.Mount(root);
                return ProgressTicks(bar);
            });

        yield return new Scenario("a11y/caret walk in rich text beside 300 rows, UIA",
            "Right and Left in a 20-block rich text editor beside 300 rows with the UIA bridge: the caret events, and the trees a key builds",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                var editor = MountCaretWalk(ctx);
                return CaretWalk(ctx, editor, Applied(rig));
            });

        yield return new Scenario("a11y/type in rich text beside 300 rows, UIA",
            "Type and erase in a 20-block rich text editor beside 300 rows with the UIA bridge: the text and caret events, and the trees a key builds",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                var editor = MountCaretWalk(ctx);
                return TypeBesideRows(ctx, editor, Applied(rig));
            });

        yield return new Scenario("a11y/type in a 2,000-line TextArea, UIA",
            "Type one character into a 2,000-line text area (121,744 characters) with the UIA bridge: whatever a keystroke's change carries",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                MountLongTextArea(ctx);
                return new Op
                {
                    Run = step => ctx.Window.TypeText(((char)('a' + step % 26)).ToString()),
                    Check = Applied(rig),
                };
            });

        yield return new Scenario("a11y/caret walk in a 2,000-line TextArea, UIA",
            "Right and Left in a 2,000-line text area with the UIA bridge: what a caret move tells, and the trees a key builds",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                var area = MountLongTextArea(ctx);
                return CaretWalk(ctx, area, _ => null);
            });

        // What a reader is told inside an open overlay, which lies over a busy screen as it does in
        // an app: the trees a key builds count the whole window's.
        yield return new Scenario("a11y/context menu walk over 1,000 rows, UIA",
            "Down through an open 20-item context menu over 1,000 rows with the UIA bridge: what a move of its selection tells, and the trees a key builds",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                return ContextMenuWalk(ctx);
            });

        yield return new Scenario("a11y/menu bar walk over 1,000 rows, UIA",
            "Down through the first of five 20-item menus of a MenuBar, opened from the keyboard over 1,000 rows, with the UIA bridge: what a move of its selection tells, and the trees a key builds",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                return MenuBarWalk(ctx);
            });

        yield return new Scenario("a11y/command palette typing over 2,000 commands, UIA",
            "Type one letter into an open command palette over 2,000 commands and 1,000 rows with the UIA bridge (a Backspace between keys, untimed): the field's value and the new list told, and the trees a key builds",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                return PaletteTyping(ctx);
            });

        yield return new Scenario("a11y/command palette Down over 2,000 commands, UIA",
            "Press Down in an open command palette over 2,000 commands and 1,000 rows with the UIA bridge, each key scrolling one row in: the choice told, and the trees a key builds",
            ctx =>
            {
                UiaRig.Install(ctx.Window);
                return PaletteDown(ctx, trees: true);
            });

        yield return new Scenario("a11y/label ticking in a dialog over 1,000 rows, UIA",
            "A label in an open dialog (Dialog.Show, whose scrim a click closes) changes every 50 ms over 1,000 rows with the UIA bridge, as a fetch's progress does: what a tick tells, and the trees it builds",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return LabelTicks(ctx, MountDialogTick(ctx), Applied(rig));
            });

        yield return new Scenario("a11y/label ticking in an in-tree modal over 1,000 rows, UIA",
            "A label in a modal card the app keeps in its own tree (a Dialog-role card on a backdrop whose click closes it, as Meridian's Options) changes every 50 ms over 1,000 rows with the UIA bridge: what a tick tells, and the trees it builds",
            ctx =>
            {
                var rig = UiaRig.Install(ctx.Window);
                return LabelTicks(ctx, MountInTreeModal(ctx), Applied(rig));
            });
    }

    /// <summary>A check that the bridge applied a diff since the last time it was asked.</summary>
    private static Func<int, string?> Applied(IBridgeRig rig)
    {
        int seen = rig.Applies;
        return _ =>
        {
            bool applied = rig.Applies > seen;
            seen = rig.Applies;
            return applied ? null : $"the {rig.Name} bridge received no change";
        };
    }

    // The steps the rows of a real bridge share, UIA's and AT-SPI's: the rig is installed first.

    private static Op ClickCheckbox(Ctx ctx, IBridgeRig rig)
    {
        var boxes = new CheckboxElement[500];
        var rows = new Element[boxes.Length];
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = Checkbox.New(i % 3 == 0, Ui.Label(ctx.Rng));
            rows[i] = Flex.Row(gap: 8).FlexShrink(0).Padding(new Thickness(4, 12)).Children(
                boxes[i], Text.New(Ui.Paragraph(ctx.Rng, 6)).FontSize(12f).TextColor(Ui.Muted));
        }
        ctx.Mount(ScrollView.New().FlexGrow(1).Children(Flex.Column().FlexShrink(0).Children(rows)));
        return new Op
        {
            Run = step => ctx.Window.Click(boxes[step % 12]),
            Check = Applied(rig),
        };
    }

    private static Op TypeInInput(Ctx ctx, IBridgeRig rig)
    {
        var input = TextInput.New("").Width(Dimension.Px(400));
        ctx.Mount(Flex.Column(gap: 8).Padding(16).Children(
            Text.New("Name").FontSize(13f), input, Ui.Rows(ctx.Rng, 200)));
        ctx.Window.Click(input);
        ctx.Pump();
        return new Op
        {
            Run = step => ctx.Window.TypeText(((char)('a' + step % 26)).ToString()),
            Check = Applied(rig),
        };
    }

    private static Op TableSort(Ctx ctx, IBridgeRig rig)
    {
        var table = new TableBench(Models(ctx.Rng, 1_500));
        ctx.Mount(table.Mount());
        return new Op
        {
            Run = step => table.Table.SortBy("label", step % 2 == 0 ? SortDirection.Ascending : SortDirection.Descending),
            Check = Applied(rig),
        };
    }

    private static Op TableWheel(Ctx ctx, IBridgeRig rig)
    {
        var table = new TableBench(new SyntheticRows(ctx.Rng, 1_000_000), sort: false);
        ctx.Mount(table.Mount());
        return new Op
        {
            FrameDelta = TimeSpan.FromMilliseconds(120),
            Run = step => ctx.Window.Wheel(500, 400, 0, WheelDirection(step) * 3),
            Check = Applied(rig),
        };
    }

    private static Op EditOneLabel(Ctx ctx, IBridgeRig rig)
    {
        var labels = new List<TextElement>();
        var rows = new Element[1_000];
        for (int i = 0; i < rows.Length; i++)
        {
            var label = Text.New(Ui.Label(ctx.Rng)).FontSize(13f);
            labels.Add(label);
            rows[i] = Flex.Row(gap: 12).FlexShrink(0).Padding(4).Children(Text.New($"{i}").FontSize(13f), label);
        }
        ctx.Mount(ScrollView.New().FlexGrow(1).Children(Flex.Column().FlexShrink(0).Children(rows)));
        return new Op
        {
            Run = step => labels[step * 37 % labels.Count].Content += " !",
            Check = Applied(rig),
        };
    }

    /// <summary>
    /// An item put above a list of <paramref name="count"/> item rows, as a commit lands at the top of
    /// Junction's History, and taken out again between steps (untimed). An item's id is its place, so each
    /// place has another item: a list of item nodes tells each one renamed, a list served on demand tells
    /// its number. Checks that the bridge told between <paramref name="least"/> and <paramref name="most"/>
    /// Name changes a step (<paramref name="names"/>, counted since the step began), and reports them.
    /// </summary>
    private static Op InsertAboveItems(Ctx ctx, int count, IBridgeRig rig, Func<int> names, int least, int most)
    {
        var items = Enumerable.Range(0, count).Select(i => $"commit {i}").ToList();
        var list = VirtualListElement<string>.New().ItemHeight(22)
            .Items(items)
            .AccessibleItemLabel(s => s)
            .RenderWith(s => Flex.Row().Padding(new Thickness(2, 8)).Children(Text.New(s).FontSize(12f)))
            .FlexGrow(1);
        list.AccessibleName = "History";
        ctx.Mount(Flex.Column().FlexGrow(1).Children(list));
        int before = 0;
        var applied = Applied(rig);
        return new Op
        {
            Reset = _ => { if (list.Items.Count != count) list.Items = items; },
            Run = step =>
            {
                before = names();
                list.Items = [$"new commit {step}", .. items];
            },
            // The rows are made again as the frame draws, after its accessibility phase: the next frame
            // walks them, 120 ms on, past the 100 ms a layout refresh waits, so all of it is told.
            Frames = 2,
            FrameDelta = TimeSpan.FromMilliseconds(120),
            Figure = () => names() - before,
            FigureUnit = "names/step",
            Check = step =>
            {
                int told = names() - before;
                if (list.Items.Count != count + 1) return $"the list has {list.Items.Count} items";
                if (told < least || told > most) return $"the {rig.Name} bridge told {told} Name changes, not {least}–{most}";
                return applied(step);
            },
        };
    }

    private static Op TabThroughFields(Ctx ctx, IBridgeRig rig)
    {
        var rows = new Element[300];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = Flex.Row(gap: 8).FlexShrink(0).Padding(new Thickness(3, 12)).Children(
                Text.New($"Field {i}").FontSize(12f).Width(Dimension.Px(80)),
                TextInput.New(Ui.Label(ctx.Rng)).Width(Dimension.Px(260)));
        ctx.Mount(ScrollView.New().FlexGrow(1).Children(Flex.Column().FlexShrink(0).Children(rows)));
        ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab);
        ctx.Pump();
        int moves = rig.FocusMoves;
        return new Op
        {
            // Forward 20, back 20, as input/tab does: the focus stays near the top.
            Run = step => ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab,
                (step / 20) % 2 == 0 ? HultUI.Core.Events.KeyModifiers.None : HultUI.Core.Events.KeyModifiers.Shift),
            Check = _ =>
            {
                bool moved = rig.FocusMoves > moves;
                moves = rig.FocusMoves;
                return moved ? null : $"the {rig.Name} bridge was not told the focus moved";
            },
        };
    }

    /// <summary>Ten fields beside 2,000 rows, after them in the tree's order, as Meridian's request
    /// pane comes after its endpoint map: Tab among the fields, in a tree of 6,000 nodes.</summary>
    private static Op TabPastRows(Ctx ctx, IBridgeRig rig)
    {
        var fields = new Element[10];
        for (int i = 0; i < fields.Length; i++)
            fields[i] = TextInput.New(Ui.Label(ctx.Rng)).Width(Dimension.Px(260));
        ctx.Mount(Flex.Row().FlexGrow(1).Children(
            ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 2_000)),
            Flex.Column(gap: 8).FlexShrink(0).Padding(12).Children(fields)));
        ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab);
        ctx.Pump();
        int moves = rig.FocusMoves;
        return new Op
        {
            // Forward 5, back 5: among the fields, past none of the rows.
            Run = step => ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Tab,
                (step / 5) % 2 == 0 ? HultUI.Core.Events.KeyModifiers.None : HultUI.Core.Events.KeyModifiers.Shift),
            Check = _ =>
            {
                bool moved = rig.FocusMoves > moves;
                moves = rig.FocusMoves;
                return !moved ? $"the {rig.Name} bridge was not told the focus moved"
                    : Array.IndexOf(fields, ctx.Window.Window.FocusedElement) < 0 ? "the focus left the fields"
                    : null;
            },
        };
    }

    /// <summary>A group named after its folder, as Vesper's pane is, over 1,000 rows, under a title:
    /// renamed on each step with the folder's name it shows above its rows (a step must draw), the rows
    /// as they were. A node with children whose own name changed built the whole tree until plan 17
    /// round 10 step 10.</summary>
    private static Op RenamePane(Ctx ctx, IBridgeRig rig)
    {
        var folder = Text.New("folder 1").FontSize(13f);
        var pane = Flex.Column().FlexGrow(1).AccessibleRole(AccessibilityRole.Group).AccessibleName("Left pane, folder 1")
            .Children(folder, ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 1_000)));
        ctx.Mount(Flex.Column().FlexGrow(1).Children(Text.New("Files").FontSize(15f), pane));
        return new Op
        {
            Run = step =>
            {
                string name = step % 2 == 0 ? "folder 0" : "folder 1";
                pane.AccessibleName = $"Left pane, {name}";
                folder.Content = name;
            },
            Check = Applied(rig),
        };
    }

    private static Op WheelRows(Ctx ctx, IBridgeRig rig)
    {
        var view = ScrollView.New().FlexGrow(1).Children(Ui.Rows(ctx.Rng, 1_000));
        ctx.Mount(view);
        float offset = view.ScrollOffsetY;
        var applied = Applied(rig);
        return new Op
        {
            Run = step => ctx.Window.Wheel(500, 380, 0, ((step / 20) % 2 == 0 ? -1 : 1) * 3),
            // Past the 100 ms a scroll's accessibility refresh waits for, so every step's
            // frame is a coalesced rebuild, as each one is in a slow wheel turn.
            FrameDelta = TimeSpan.FromMilliseconds(120),
            Check = step =>
            {
                bool moved = view.ScrollOffsetY != offset;
                offset = view.ScrollOffsetY;
                return moved ? applied(step) : $"the view did not scroll (offset {offset})";
            },
        };
    }

    private static Op ContextMenuWalk(Ctx ctx)
    {
        ctx.Mount(Busy(ctx, Text.New("Menus").FontSize(13f)));
        var items = new ContextMenuItem[20];
        for (int i = 0; i < items.Length; i++)
            items[i] = new ContextMenuItem { Label = Ui.Label(ctx.Rng), Action = () => { }, ShortcutHint = $"Ctrl+{i}" };
        ctx.Window.Window.OpenContextMenu(items, new Point(40, 60));
        ctx.Pump(2);
        int treesBefore = 0;
        return new Op
        {
            Run = _ =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Down);
            },
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/key",
            Check = _ => ctx.Window.OverlayContents.Count == 1 ? null : $"{ctx.Window.OverlayContents.Count} overlays open, not the menu alone",
        };
    }

    private static Op MenuBarWalk(Ctx ctx)
    {
        var menus = new MenuBarItem[5];
        for (int m = 0; m < menus.Length; m++)
        {
            var items = new ContextMenuItem[20];
            for (int i = 0; i < items.Length; i++)
                items[i] = new ContextMenuItem { Label = Ui.Label(ctx.Rng), Action = () => { }, ShortcutHint = $"Ctrl+{i}" };
            menus[m] = new MenuBarItem($"&Menu{m}", items);
        }
        var bar = new MenuBar(menus);
        ctx.Mount(Busy(ctx, bar.Mount()));
        bar.Open(0, fromKeyboard: true);
        ctx.Pump(2);
        int treesBefore = 0;
        return new Op
        {
            Run = _ =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Down);
            },
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/key",
            Check = _ => bar.OpenIndex == 0 && ctx.Window.OverlayContents.Count == 1
                ? null : $"menu {bar.OpenIndex} open, {ctx.Window.OverlayContents.Count} overlays, not the first menu alone",
        };
    }

    private static Op PaletteTyping(Ctx ctx)
    {
        var commands = new List<PaletteCommand>(2_000);
        for (int i = 0; i < 2_000; i++) commands.Add(new PaletteCommand($"{Ui.Label(ctx.Rng)} {i}", () => { }));
        var palette = new CommandPalette(() => commands);
        ctx.Mount(Busy(ctx, Text.New("Palette").FontSize(13f)));
        palette.Open(ctx.Window.Window);
        ctx.Pump(2);
        const string letters = "rblpzchgta";
        int treesBefore = 0;
        return new Op
        {
            Reset = _ =>
            {
                if (palette.Query.Length > 0) ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Backspace);
            },
            Run = step =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                ctx.Window.TypeText(letters[step % letters.Length].ToString());
            },
            Figure = () => ctx.Window.AccessibilityTreesBuilt - treesBefore,
            FigureUnit = "a11y trees/key",
            Check = _ => palette.IsOpen && palette.Query.Length == 1 && palette.Matches.Count is > 0 and < 2_000
                ? null : $"the palette's query is \"{palette.Query}\" with {palette.Matches.Count} matches",
        };
    }

    /// <summary>
    /// Down in an open command palette over 2,000 commands. The walk starts on the last row the list
    /// shows whole, so each key also scrolls a row in, and starts over there (untimed) once it passes
    /// row 90: the palette shows 100. Frames come 120 ms apart, as in the selection walks, so with a
    /// reader listening each key's scroll is refreshed in its own frame. With <paramref name="trees"/>
    /// the row reports the accessibility trees a key builds.
    /// </summary>
    private static Op PaletteDown(Ctx ctx, bool trees)
    {
        var commands = new List<PaletteCommand>(2_000);
        for (int i = 0; i < 2_000; i++) commands.Add(new PaletteCommand($"{Ui.Label(ctx.Rng)} {i}", () => { }));
        var palette = new CommandPalette(() => commands);
        ctx.Mount(Busy(ctx, Text.New("Palette").FontSize(13f)));
        palette.Open(ctx.Window.Window);
        ctx.Pump(2);
        var list = FirstScroll(ctx.Window.FindByAutomationId("palette")!.Element)
            ?? throw new InvalidOperationException("the palette has no list");
        while (list.ScrollOffsetY == 0 && palette.SelectedIndex < 50)
        {
            palette.Move(1);
            ctx.Pump(1);
        }
        int first = palette.SelectedIndex - 1;   // the last row shown whole with the list at its top
        void Restart()
        {
            palette.Query = "";
            ctx.Pump(1);
            palette.Move(first);
        }
        Restart();
        ctx.Pump(1);
        int treesBefore = 0;
        return new Op
        {
            Reset = _ =>
            {
                if (palette.SelectedIndex >= 90) Restart();
            },
            Run = _ =>
            {
                treesBefore = ctx.Window.AccessibilityTreesBuilt;
                ctx.Window.PressKey(HultUI.Core.Events.KeyCode.Down);
            },
            FrameDelta = TimeSpan.FromMilliseconds(120),
            Figure = trees ? () => ctx.Window.AccessibilityTreesBuilt - treesBefore : null,
            FigureUnit = trees ? "a11y trees/key" : null,
            Check = _ => palette.IsOpen && palette.SelectedIndex > first && list.ScrollOffsetY > 0 ? null
                : $"the palette chose row {palette.SelectedIndex} (the walk starts after {first}), its list scrolled {list.ScrollOffsetY:0}",
        };

        static ScrollViewElement? FirstScroll(Element element)
        {
            if (element is ScrollViewElement scroll) return scroll;
            foreach (var child in element.Children)
                if (FirstScroll(child) is { } found) return found;
            return null;
        }
    }
}
