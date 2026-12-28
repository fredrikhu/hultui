using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Headless;
using Junction.Git;
using SkiaSharp;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// A diff row's line numbers and sign are labels of the row itself, and a missing number (an added
/// line's old one, a removed line's new one) only a margin. The numbers are right-aligned in their
/// columns and they and the sign sit on the code's first line, as most diff viewers place them,
/// wrapped or not (wrapped since plan 17 round 21, unwrapped since round 22; until then each number
/// sat at its column's left edge and the row's foot, and an unwrapped row's sign was centred in it).
/// A tall wrapped row in Changes has its staging box on its first line, where a row of one line has
/// it (round 22; it sat at the row's middle). Until plan 17 round 18 each number and the sign was a
/// label in a box: a row was 9 elements unified and 11 split (8 and 9 wrapped).
/// </summary>
[Collection("JunctionDiff")]
public class DiffRowCellTests
{
    /// <summary>Every code row on screen is its numbers, its sign (none for a wrapped context line),
    /// its code cell and nothing else: no box around a number or the sign, no label for a missing
    /// number.</summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void ARow_IsItsNumbersSignAndCode(bool commitView, bool split, bool wrap)
    {
        Hosted(commitView, split, wrap, 1400, (session, app) =>
        {
            var list = List(app);
            var items = (IReadOnlyList<object>)list.GetType().GetProperty("Items")!.GetValue(list)!;
            int checkedRows = 0, changed = 0;
            foreach (var row in Rows(app))
            {
                var code = Descendants(row).OfType<TextElement>().FirstOrDefault(t => t.Selectable && t.SelectionIndex >= 0);
                if (code is null) continue;   // a hunk header
                var model = items[code.SelectionIndex]!;
                int expected = split
                    ? 1 + Half(Prop<GitDiffLine?>(model, "Left"), left: true) + Half(Prop<GitDiffLine?>(model, "Right"), left: false)
                    : Unified(Prop<GitDiffLine>(model, "Line"));
                int actual = Descendants(row).Count();
                Assert.True(expected == actual,
                    $"row {code.SelectionIndex} ('{code.Content}') is {actual} elements, expected {expected}: "
                    + string.Join(" ", Descendants(row).Select(e => e.GetType().Name)));
                checkedRows++;
                if (split ? Prop<GitDiffLine?>(model, "Left") is not { Kind: DiffLineKind.Context } : Prop<GitDiffLine>(model, "Line").Kind != DiffLineKind.Context)
                    changed++;
            }
            Assert.True(checkedRows >= 10, $"only {checkedRows} code rows on screen");
            Assert.True(changed >= 2 && changed < checkedRows, $"{changed} changed rows of {checkedRows}: the test needs both kinds");

            int Unified(GitDiffLine line)
            {
                bool isChange = line.Kind is DiffLineKind.Addition or DiffLineKind.Deletion;
                int n = 1;
                if (!commitView) n += isChange ? 2 : 1;                       // the staging box, and its icon
                n += (line.OldLineNumber is null ? 0 : 1) + (line.NewLineNumber is null ? 0 : 1);
                n += wrap && !isChange ? 0 : 1;                               // the sign
                return n + (wrap ? 1 : 2);                                    // the code label, panned in a cell
            }

            int Half(GitDiffLine? line, bool left)
            {
                int? number = left ? line?.OldLineNumber : line?.NewLineNumber;
                return 1 + (number is null ? 0 : 1) + (wrap ? 1 : 2);
            }
        });
    }

    /// <summary>The numbers' columns are 46 px apart unified and 44 split, each the column less 8 px of
    /// padding, and a missing number leaves its column empty. Wrapped or not, the numbers are
    /// right-aligned in their columns and they and the sign have their baselines on the code's first
    /// line, in a row of one line or of several; the sign is its 16 px column, the row's height is a
    /// line's when unwrapped. Until plan 17 round 22 an unwrapped row's numbers started at their
    /// columns' left edges and sat at the row's foot, 6.2 px below the code's baseline, and its sign
    /// was centred in the row, 2 px below it.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheNumbersAndSign_SitWhereTheirColumnsAre(bool split, bool wrap)
    {
        Hosted(commitView: true, split, wrap, 1000, (session, app) =>
        {
            var list = List(app);
            var items = (IReadOnlyList<object>)list.GetType().GetProperty("Items")!.GetValue(list)!;
            int numbers = 0, signs = 0, tall = 0, skipped = 0;
            foreach (var row in Rows(app))
            {
                var code = Descendants(row).OfType<TextElement>().FirstOrDefault(t => t.Selectable && t.SelectionIndex >= 0);
                if (code is null) continue;
                var model = items[code.SelectionIndex]!;
                // Found by what they say, not by where they are in the tree: the places are what is pinned.
                if (split)
                {
                    foreach (var (half, line, left) in new[] { (row.Children[0], Prop<GitDiffLine?>(model, "Left"), true), (row.Children[1], Prop<GitDiffLine?>(model, "Right"), false) })
                    {
                        float x0 = half.Layout.AbsoluteContentBox.X;
                        var cell = half.Children[^1];
                        int? n = left ? line?.OldLineNumber : line?.NewLineNumber;
                        Assert.Equal(x0 + 44f, cell.Layout.AbsoluteBorderBox.X, 3);
                        var numberLabels = Numbers(half);
                        if (n is null) { Assert.Empty(numberLabels); skipped++; continue; }
                        AssertNumber(Assert.Single(numberLabels), n.Value, x0, 36f, half, Code(half));
                    }
                    continue;
                }

                var l = Prop<GitDiffLine>(model, "Line");
                float rx = row.Layout.AbsoluteContentBox.X;
                var nums = Numbers(row);
                int k = 0;
                if (l.OldLineNumber is { } o) AssertNumber(nums[k++], o, rx, 38f, row, code); else skipped++;
                if (l.NewLineNumber is { } nn) AssertNumber(nums[k++], nn, rx + 46f, 38f, row, code); else skipped++;
                Assert.Equal(k, nums.Count);
                bool isChange = l.Kind is DiffLineKind.Addition or DiffLineKind.Deletion;
                var codeCell = row.Children[^1];
                var sign = Descendants(row).OfType<TextElement>().SingleOrDefault(t => !t.Selectable && t.Content is "+" or "−" or " ");
                Assert.Equal(isChange, sign is { Content: "+" or "−" });
                if (sign is null)
                {
                    Assert.True(wrap && !isChange, "only a wrapped context line draws its blank sign as a margin");
                    Assert.Equal(rx + 108f, codeCell.Layout.AbsoluteBorderBox.X, 3);
                    continue;
                }
                Assert.Equal(l.Kind switch { DiffLineKind.Addition => "+", DiffLineKind.Deletion => "−", _ => " " }, sign.Content);
                var s = sign.Layout.AbsoluteBorderBox;
                var r = row.Layout.AbsoluteBorderBox;
                Assert.Equal(rx + 92f, s.X, 3);
                Assert.Equal(Baseline(code), Baseline(sign), 3);   // on the code's first line
                Assert.True(s.Height < r.Height, $"the sign fills its row ({s.Height} of {r.Height})");
                if (!wrap) Assert.Equal(DiffRowHeight(app), r.Height, 3);
                Assert.Equal(s.X + s.Width, codeCell.Layout.AbsoluteBorderBox.X, 3);
                if (wrap) Assert.Equal(16f, s.Width, 3);
                signs++;
            }
            Assert.True(numbers >= 10 && skipped >= 2, $"{numbers} numbers and {skipped} missing ones checked");
            if (!split) Assert.True(signs >= 3, $"{signs} signs checked");
            if (wrap) Assert.True(tall >= 1, "no row wrapped onto a second line, so the first line says nothing");

            static List<TextElement> Numbers(Element e) =>
                Descendants(e).OfType<TextElement>().Where(t => !t.Selectable && t.Content.Length > 0 && t.Content.All(char.IsAsciiDigit)).ToList();

            static TextElement Code(Element e) => Descendants(e).OfType<TextElement>().First(t => t.Selectable);

            void AssertNumber(TextElement label, int n, float x, float width, Element row, TextElement code)
            {
                var c = label.Layout.AbsoluteContentBox;
                var b = label.Layout.AbsoluteBorderBox;
                var r = row.Layout.AbsoluteBorderBox;
                Assert.Equal(n.ToString(), label.Content);
                Assert.Equal(x, c.X, 3);                     // the column, less its padding on the right
                Assert.Equal(width, c.Width, 3);
                Assert.Equal(TextAlign.Right, label.ResolvedInherited.TextAlign);
                Assert.Equal(Baseline(code), Baseline(label), 3);   // on the code's first line
                float lineBottom = code.Layout.AbsoluteContentBox.Y + LayoutProbe.DrawnLines(code)[0].Height;
                Assert.True(b.Y + b.Height <= lineBottom + 0.01f, $"number {n} reaches below the code's first line");
                if (r.Height > 30f && LayoutProbe.DrawnText(code).LineCount >= 2)
                    tall++;
                numbers++;
            }
        });
    }

    /// <summary>Wrapped or not, each number's ink ends at its column's right edge and lies on the code's
    /// first line: across 9 and 10 and across 99 and 100, old numbers and new, on added, removed and
    /// context rows (wrapped, of one line and of several), unified and split, at 1.0 and 1.5.
    /// Left-aligned, a 9 ends twelve pixels before a 100; at an unwrapped row's foot, a number's ink
    /// reached below the code's line.</summary>
    [Theory]
    [InlineData(false, false, 1f)]
    [InlineData(false, false, 1.5f)]
    [InlineData(true, false, 1f)]
    [InlineData(true, false, 1.5f)]
    [InlineData(false, true, 1f)]
    [InlineData(false, true, 1.5f)]
    [InlineData(true, true, 1f)]
    [InlineData(true, true, 1.5f)]
    public void ARowsNumbers_AreRightAlignedOnItsFirstLine(bool split, bool wrap, float scale)
    {
        Hosted(commitView: true, split, wrap, 1400, (session, app) =>
        {
            Assert.Equal(0f, List(app).ScrollOffsetY);
            using var image = session.Window.CapturePixels();
            using var pixels = image.PeekPixels();
            // Each column's numbers, by its content box's right edge: what they say and where their ink ends.
            var columns = new SortedDictionary<float, List<(string Text, float InkRight)>>();
            int multiLine = 0, added = 0, removed = 0;
            foreach (var row in Rows(app))
            {
                var halves = split ? row.Children.ToList() : [row];
                foreach (var half in halves)
                {
                    var code = Descendants(half).OfType<TextElement>().FirstOrDefault(t => t.Selectable && t.SelectionIndex >= 0);
                    if (code is null) continue;   // a hunk header
                    var first = LayoutProbe.DrawnLines(code)[0];
                    float lineTop = code.Layout.AbsoluteContentBox.Y + first.OffsetY;
                    bool several = LayoutProbe.DrawnLines(code).Count >= 2;
                    foreach (var label in Descendants(half).OfType<TextElement>().Where(t => !t.Selectable && t.Content.Length > 0 && t.Content.All(char.IsAsciiDigit)))
                    {
                        var c = label.Layout.AbsoluteContentBox;
                        var (inkLeft, inkTop, inkRight, inkBottom) = Ink(pixels, c, scale);
                        Assert.True(inkRight > inkLeft, $"number {label.Content} drew nothing");
                        Assert.True(inkTop >= lineTop - 0.5f && inkBottom <= lineTop + first.Height + 0.5f,
                            $"number {label.Content}'s ink spans {inkTop:F1}-{inkBottom:F1}, the code's first line {lineTop:F1}-{lineTop + first.Height:F1}");
                        Assert.True(Math.Abs(c.X + c.Width - inkRight) <= 2.5f,
                            $"number {label.Content}'s ink ends at {inkRight:F1}, its column at {c.X + c.Width:F1}");
                        if (!columns.TryGetValue(c.X + c.Width, out var list)) columns[c.X + c.Width] = list = [];
                        list.Add((label.Content, inkRight));
                        if (several) multiLine++;
                    }
                    if (code.Content.StartsWith("added after", StringComparison.Ordinal)) added++;
                    if (code.Content.StartsWith("line 98:", StringComparison.Ordinal) && (!split || half == row.Children[0])) removed++;
                }
            }
            Assert.Equal(2, columns.Count);   // old and new, unified or split
            foreach (var (right, list) in columns)
            {
                var texts = list.Select(n => n.Text).ToHashSet();
                Assert.Superset(new HashSet<string> { "9", "10", "99", "100" }, texts);
                float spread = list.Max(n => n.InkRight) - list.Min(n => n.InkRight);
                Assert.True(spread <= 1.5f, $"the column ending at {right:F1}: its numbers' ink ends {spread:F1} px apart: "
                    + string.Join(", ", list.Select(n => $"{n.Text} {n.InkRight:F1}")));
            }
            if (wrap) Assert.True(multiLine >= 20, $"{multiLine} numbers on rows of several lines");
            Assert.True(added >= 1 && removed >= 1, $"{added} added and {removed} removed rows");
        }, height: 1500, scale: scale, files: (LongBase(), LongChanged()));
    }

    /// <summary>In Changes, a tall wrapped row has its staging box on its first line, where a row of one
    /// line has it, and so does every row unwrapped: the box's icon is the same distance below each
    /// row's top, and its middle is within the code's first line. Stretched to the row and centred in
    /// it, a tall row's box sat at its middle, 49 px below its first line's.</summary>
    [Theory]
    [InlineData(true, 1f)]
    [InlineData(true, 1.5f)]
    [InlineData(false, 1f)]
    public void AChangesRowsStagingBox_IsOnItsFirstLine(bool wrap, float scale)
    {
        Hosted(commitView: false, split: false, wrap, 1000, (session, app) =>
        {
            float? place = null;
            int boxes = 0, tall = 0;
            foreach (var row in Rows(app))
            {
                var code = Descendants(row).OfType<TextElement>().FirstOrDefault(t => t.Selectable && t.SelectionIndex >= 0);
                if (code is null || row.Children[0] is not BoxElement { Children.Count: 1 } mark) continue;   // a hunk header, or a context line's empty column
                var r = row.Layout.AbsoluteBorderBox;
                var icon = mark.Children[0].Layout.AbsoluteBorderBox;
                var lines = LayoutProbe.DrawnLines(code);
                float lineTop = code.Layout.AbsoluteContentBox.Y + lines[0].OffsetY;
                float middle = icon.Y + icon.Height / 2;
                Assert.True(middle >= lineTop && middle <= lineTop + lines[0].Height,
                    $"'{code.Content[..Math.Min(20, code.Content.Length)]}': the box's middle is at {middle - r.Y:0.##} below the row's top, its first line {lineTop - r.Y:0.##}-{lineTop + lines[0].Height - r.Y:0.##}");
                place ??= icon.Y - r.Y;
                Assert.Equal(place.Value, icon.Y - r.Y, 3);
                Assert.Equal(20f, mark.Layout.AbsoluteBorderBox.Width, 3);
                boxes++;
                if (lines.Count >= 2) tall++;
            }
            Assert.True(boxes >= 4, $"{boxes} staging boxes checked");
            if (wrap) Assert.True(tall >= 1, "no changed row wrapped onto a second line");
        }, scale: scale);
    }

    /// <summary>A code selection dragged over four lines copies the four lines and nothing of the
    /// numbers or signs beside them, unified and either side of a split row.</summary>
    [Theory]
    [InlineData(false, false, "alpha 1\nalpha 2\nalpha 3\nbeta 3\nalpha 4")]
    [InlineData(true, false, "alpha 1\nalpha 2\nalpha 3\nalpha 4")]
    [InlineData(true, true, "alpha 1\nalpha 2\nbeta 3\nalpha 4")]
    public void CopyingACodeSelection_CopiesTheCodeOnly(bool split, bool right, string expected)
    {
        Hosted(commitView: true, split, wrap: false, 1400, (session, app) =>
        {
            var lane = Rows(app).Select(r => Descendants(r).OfType<TextElement>().Where(t => t.Selectable && t.SelectionIndex >= 0).ToList())
                .Where(c => c.Count > 0).Select(c => c[split && right ? 1 : 0]).ToList();
            var from = lane.First(t => t.Content == "alpha 1").Layout.AbsoluteContentBox;
            var to = lane.First(t => t.Content == "alpha 4").Layout.AbsoluteContentBox;
            session.Window.Drag(new Point(from.X + 0.5f, from.Y + from.Height / 2), new Point(to.X + to.Width - 2f, to.Y + to.Height / 2), steps: 8);
            session.PumpFrames(2);
            session.Window.KeyDown(KeyCode.C, KeyModifiers.Ctrl);
            session.PumpFrames(1);
            Assert.Equal(expected, session.Window.Clipboard.GetText());
        });
    }

    /// <summary>Tab from the diff's list, its last control, leaves the diff: no code label and no path label
    /// is a Tab stop (plan 17 round 22). Each was, so Tab walked the code a line a Tab and, since Tab reveals
    /// what it focuses, scrolled the diff to each. A click on a code label still focuses it, and a drag from
    /// it and Ctrl+C copy the code.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabFromTheDiffsList_LeavesTheDiff_AndAClickStillFocusesACodeLabel(bool split)
    {
        Hosted(commitView: true, split, wrap: false, 1400, (session, app) =>
        {
            var list = List(app);
            var labels = Descendants(list).OfType<TextElement>().Where(t => t.Selectable).ToList();
            var path = LayoutProbe.Descendants<Element>(app.Mount(), e => e.Key == "diff-path").Single();
            Assert.True(labels.Count >= 10, $"{labels.Count} code labels");
            Assert.All(labels.Append(path), e => Assert.Equal(-1, e.TabIndex));

            list.Focus();
            session.PumpFrames(1);
            for (int i = 0; i < 60; i++)
            {
                session.Window.PressKey(KeyCode.Tab);
                session.PumpFrames(1);
                var stop = session.Window.Window.FocusedElement!;
                if (ReferenceEquals(stop, list)) break;
                Assert.False(Descendants(list).Contains(stop), $"Tab {i + 1} stopped in the diff, on {stop}");
                Assert.NotSame(path, stop);
            }
            Assert.Same(list, session.Window.Window.FocusedElement);

            var lane = Rows(app).Select(r => Descendants(r).OfType<TextElement>().Where(t => t.Selectable && t.SelectionIndex >= 0).ToList())
                .Where(c => c.Count > 0).Select(c => c[0]).ToList();
            var first = lane.First(t => t.Content == "alpha 1");
            // A click at the centre of the label's accessible rectangle, as a reader's is: what is drawn
            // of it, its box cut to its cell (plan 17 round 22). Its row has nodes while it holds the
            // focus, so the rectangle is read with the focus there, then the focus goes back to the list.
            first.Focus();
            session.PumpFrames(1);
            var rect = (session.Window.Find(n => n.ElementId == first.Id)
                ?? throw new Xunit.Sdk.XunitException("the code label has no node in its open row")).Bounds;
            list.Focus();
            session.PumpFrames(1);
            session.Window.Click(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            session.PumpFrames(2);
            Assert.Same(first, session.Window.Window.FocusedElement);
            var from = first.Layout.AbsoluteContentBox;
            var second = lane.First(t => t.Content == "alpha 2");
            var to = second.Layout.AbsoluteContentBox;
            float toRight = MathF.Min(to.Right, second.Parent!.Layout.AbsoluteContentBox.Right);
            session.Window.Drag(new Point(from.X + 0.5f, from.Y + from.Height / 2), new Point(toRight - 2f, to.Y + to.Height / 2), steps: 8);
            session.PumpFrames(2);
            session.Window.KeyDown(KeyCode.C, KeyModifiers.Ctrl);
            session.PumpFrames(1);
            Assert.Equal("alpha 1\nalpha 2", session.Window.Clipboard.GetText());
        });
    }

    /// <summary>A code label's accessible rectangle is what is drawn of it, its box cut to its cell, at every
    /// pan offset (plan 17 round 22). The box is the cell's width plus what there is to pan, and runs on past
    /// the cell's left edge by the offset and past its right edge by what is left: so did the rectangle, and
    /// with it a reader's highlight and the point a client clicks.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACodeLabelsAccessibleRectangle_IsItsCell_AtEveryPanOffset(bool split)
    {
        Hosted(commitView: true, split, wrap: false, 1000, (session, app) =>
        {
            var pan = Field<HorizontalPan>(app, "_diffPan");
            Assert.True(pan.MaxOffset > 100f, $"MaxOffset {pan.MaxOffset}");
            var label = Rows(app).SelectMany(r => Descendants(r).OfType<TextElement>())
                .First(t => t.Selectable && t.Content.StartsWith("alpha 12 word", StringComparison.Ordinal));
            // Its row has nodes while it holds the focus.
            label.Focus();
            session.PumpFrames(2);
            foreach (float offset in new[] { 0f, MathF.Round(pan.MaxOffset / 2), pan.MaxOffset })
            {
                pan.PanTo(offset);
                session.PumpFrames(2);
                var cell = label.Parent!.WindowBorderBox;
                Assert.True(label.WindowBorderBox.Width > cell.Width + 100f, "the label runs on past its cell");
                var node = session.Window.Find(n => n.ElementId == label.Id)
                    ?? throw new Xunit.Sdk.XunitException("the code label has no node in its open row");
                var rect = node.Bounds;
                Assert.True(MathF.Abs(rect.X - cell.X) < 0.01f && MathF.Abs(rect.Right - cell.Right) < 0.01f
                    && MathF.Abs(rect.Y - cell.Y) < 0.01f && MathF.Abs(rect.Bottom - cell.Bottom) < 0.01f,
                    $"at {offset}: the rectangle {rect}, the cell {cell}");
                Assert.False(node.Node.IsOffscreen);
            }
        });
    }

    /// <summary>A press on a line number begins no selection, as it did when the number was in a
    /// box; in Changes a click on a changed line's number, or on the empty column of the number it
    /// lacks, picks the line for staging as a click anywhere else on the row does.</summary>
    [Fact]
    public void ANumberCell_TakesAClickAsTheRowDoes()
    {
        Hosted(commitView: true, split: false, wrap: false, 1400, (session, app) =>
        {
            var row = RowOf(app, "alpha 2");
            var number = Descendants(row).OfType<TextElement>().First(t => !t.Selectable && t.Content == "2");
            var at = LayoutProbe.Middle(number.Layout.AbsoluteBorderBox);
            session.Window.MouseDown(at.X, at.Y);
            session.PumpFrame();
            Assert.DoesNotContain(Descendants(List(app)).OfType<TextElement>(), t => t.IsDragging);
            session.Window.MouseUp(at.X, at.Y);
            session.PumpFrame();
        });

        Hosted(commitView: false, split: false, wrap: false, 1400, (session, app) =>
        {
            var picked = Field<HashSet<GitDiffLine>>(app, "_stageSel");
            var changed = RowOf(app, "beta 3");
            var number = Descendants(changed).OfType<TextElement>().First(t => !t.Selectable && t.Content == "3");
            session.Window.Click(number);
            session.PumpFrames(2);
            Assert.Equal(1, picked.Count);

            // The added line has no old number: the click lands in that empty column, on the row.
            var added = RowOf(app, "gamma");
            var r = added.Layout.AbsoluteBorderBox;
            session.Window.Click(r.X + 20f + 23f, r.Y + r.Height / 2);
            session.PumpFrames(2);
            Assert.Equal(2, picked.Count);
        });
    }

    // ── harness ──────────────────────────────────────────────────────

    private static string File(Func<int, string> line) =>
        string.Concat(Enumerable.Range(1, 30).Select(i => line(i) + "\n"));

    private static readonly string[] Filler =
    [
        "amber", "basil", "cedar", "delta", "ember", "fjord", "garnet", "harbor", "indigo", "juniper", "kelp",
        "lumen", "maple", "nectar", "onyx", "pebble", "quartz", "ripple", "sorrel", "tundra", "umber", "velvet",
        "willow", "xenon", "yarrow", "zephyr",
    ];

    // Lines 7-13 and 95-104 are long enough to wrap, all but 11 and 102.
    private static string LongLine(int i, string tag = "") =>
        i is (>= 7 and <= 13 and not 11) or (>= 95 and <= 104 and not 102)
            ? $"line {i}{tag}: " + Words(i + tag.Length, 18 + i % 3 * 7)
            : $"line {i}{tag}";

    private static string Words(int seed, int n) =>
        string.Join(" ", Enumerable.Range(0, n).Select(k => Filler[(seed * 7 + k * 3) % Filler.Length]));

    private static string LongBase() => string.Concat(Enumerable.Range(1, 112).Select(i => LongLine(i) + "\n"));

    /// <summary>Line 10 changed, line 98 removed and a line added after line 100: the numbers cross from
    /// one digit to two and from two to three in both columns, on rows of one line and of several.</summary>
    private static string LongChanged() => string.Concat(Enumerable.Range(1, 112).Select(i => i switch
    {
        10 => LongLine(10, " changed") + "\n",
        98 => "",
        100 => LongLine(100) + "\nadded after 100: " + Words(5, 30) + "\n",
        _ => LongLine(i) + "\n",
    }));

    /// <summary>A file of thirty lines, "alpha 3" changed to "beta 3", "gamma" added after line 5 and
    /// "delta" after line 10, line 8 removed and line 12 long enough to wrap, or the two
    /// <paramref name="files"/>; the change committed for the Commit view (the newest commit) or left in
    /// the working tree for Changes.</summary>
    private static void Hosted(bool commitView, bool split, bool wrap, int width, Action<HeadlessSession, JunctionApp> body,
        int height = 900, float scale = 1f, (string Before, string After)? files = null)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Write("notes.txt", files?.Before ?? File(i => $"alpha {i}"));
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "add notes");
        repo.Write("notes.txt", files?.After ?? string.Concat(Enumerable.Range(1, 30).Select(i => i switch
        {
            3 => "beta 3\n",
            5 => "alpha 5\ngamma\n",
            8 => "",
            10 => "alpha 10\ndelta\n",
            12 => "alpha 12 " + string.Join(" ", Enumerable.Range(0, 40).Select(w => "word" + w)) + "\n",
            _ => $"alpha {i}\n",
        })));
        if (commitView) repo.Git("commit", "-am", "change notes");

        using var session = HeadlessSession.Create(width, height, scale);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [repo.Path],
                ActiveRepoPath = repo.Path,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
                ActiveWorkspaceId = "w1",
                DiffSplit = split,
                DiffWrap = wrap,
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);
            if (commitView)
            {
                session.Window.PressKey(KeyCode.Digit2);   // History selects the newest commit
                session.PumpUntil(() => Field<string?>(app!, "_selectedCommitHash") != null, TimeSpan.FromSeconds(30));
                session.Window.PressKey(KeyCode.Digit3);   // Commit
            }
            else
                session.Window.PressKey(KeyCode.Digit4);   // Changes
            session.PumpUntil(() => ListOrNull(app!) is { } l && l.Children.Count > 1, TimeSpan.FromSeconds(30));
            session.PumpUntil(() => app!.HighlightsPending == 0, TimeSpan.FromSeconds(30));
            DiffScrollTests.Quiet(session, app);
            session.PumpFrames(2);
            body(session, app);
        }
        finally { app?.Dispose(); }
    }

    /// <summary>Where a label's ink is, in layout units: the pixels of its content box that differ from the
    /// colour most of them have.</summary>
    private static (float Left, float Top, float Right, float Bottom) Ink(SKPixmap pixels, Rect box, float scale)
    {
        int x0 = (int)MathF.Floor(box.X * scale), y0 = (int)MathF.Floor(box.Y * scale);
        int x1 = Math.Min(pixels.Width, (int)MathF.Ceiling((box.X + box.Width) * scale));
        int y1 = Math.Min(pixels.Height, (int)MathF.Ceiling((box.Y + box.Height) * scale));
        var counts = new Dictionary<SKColor, int>();
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var p = pixels.GetPixelColor(x, y);
                counts[p] = counts.GetValueOrDefault(p) + 1;
            }
        var bg = counts.MaxBy(kv => kv.Value).Key;
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var p = pixels.GetPixelColor(x, y);
                if (Math.Abs(p.Red - bg.Red) + Math.Abs(p.Green - bg.Green) + Math.Abs(p.Blue - bg.Blue) <= 90) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        return right < 0 ? (0f, 0f, 0f, 0f) : (left / scale, top / scale, (right + 1) / scale, (bottom + 1) / scale);
    }

    /// <summary>A label's first baseline, from the top of the window.</summary>
    private static float Baseline(TextElement label)
    {
        var c = label.Layout.AbsoluteContentBox;
        return c.Y + TextMeasure.Context!.MeasureFirstBaseline(label.Content, label.ResolvedInherited, c.Width, null);
    }

    /// <summary>The height of an unwrapped row, as the app works it out from the code size.</summary>
    private static float DiffRowHeight(JunctionApp app) =>
        (float)typeof(JunctionApp).GetProperty("DiffRowHeight", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    private static T Field<T>(JunctionApp app, string name) =>
        (T)typeof(JunctionApp).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    private static T Prop<T>(object model, string name) =>
        (T)model.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.GetValue(model)!;

    private static ScrollViewElement? ListOrNull(JunctionApp app) =>
        Field<Ref<Element>>(app, "_diffBodyRef").Current as ScrollViewElement;

    private static ScrollViewElement List(JunctionApp app) =>
        ListOrNull(app) ?? throw new Xunit.Sdk.XunitException("the diff list is not on screen");

    /// <summary>The realized rows, top to bottom (the list's first child is its spacer).</summary>
    private static List<Element> Rows(JunctionApp app) => List(app).Children.Skip(1).ToList();

    private static Element RowOf(JunctionApp app, string code) =>
        Rows(app).First(r => Descendants(r).OfType<TextElement>().Any(t => t.Selectable && t.Content == code));

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }
}
