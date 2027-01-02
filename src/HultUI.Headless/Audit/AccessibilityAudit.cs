using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Headless;

public sealed partial class HeadlessWindow
{
    /// <summary>
    /// Checks what the window shows now against the parts of WCAG 2.2 AA that can be measured
    /// (<see cref="AccessibilityRule"/>), for a test to assert that nothing is wrong:
    /// <code>Assert.Empty(session.Window.AuditAccessibility());</code>
    ///
    /// <para>It looks at one state of the window: open the menu, focus the field or hover the row first,
    /// and audit again. While a dialog is open only the dialog is checked. Disabled controls are checked
    /// for a name only, as WCAG leaves them out of the rest. docs/HEADLESS.md says what it cannot see.</para>
    /// </summary>
    /// <param name="exemptions">What to leave out, each with its reason.</param>
    public IReadOnlyList<AccessibilityFinding> AuditAccessibility(params ReadOnlySpan<AuditExemption> exemptions)
    {
        _session.RenderNow();
        var found = new AccessibilityAudit(this, new AuditPixels(Window, _platform)).Run();
        foreach (var exemption in exemptions) found.RemoveAll(exemption.Covers);
        return found;
    }
}

/// <summary>One run of <see cref="HeadlessWindow.AuditAccessibility"/>.</summary>
internal sealed class AccessibilityAudit(HeadlessWindow headless, AuditPixels pixels)
{
    private const float MinTarget = 24;   // WCAG 2.5.8

    /// <summary>A node of the accessibility tree with its element, or its owner's for a list's row or a
    /// part of a drawing, and where it is in the window.</summary>
    private sealed record Item(AccessibilityNode Node, Element Element, bool Own, Rect Box, bool Enabled)
    {
        public AccessibilityRole Role => Node.Role;
        public bool Shown => !Node.IsOffscreen && Box is { Width: > 0, Height: > 0 };
    }

    private readonly Window _window = headless.Window;
    private readonly List<Item> _items = [];
    private readonly List<AccessibilityFinding> _found = [];
    private readonly HashSet<Element> _stops = [];   // what Tab stops at, as Tab itself collects it

    public List<AccessibilityFinding> Run()
    {
        Collect(headless.AccessibilityTree, null, null);
        foreach (var layer in _items.Select(i => TopOf(i.Element)).Distinct()) _stops.UnionWith(FocusTraversal.Stops(layer));
        if (string.IsNullOrWhiteSpace(_window.Title) || _window.Title == "HultUI Application")
            Add(AccessibilityRule.WindowTitle, _items[0].Element, $"The window's title is \"{_window.Title}\". Give it one that says what it shows.");
        foreach (var item in _items)
        {
            Name(item);
            LabelInName(item);
            if (!item.Enabled || !item.Shown) continue;
            Keyboard(item);
            ControlContrast(item);
        }
        TextContrast();
        TargetSize();
        return _found;
    }

    private void Collect(AccessibilityNode node, Element? owner, AccessibilityNode? ownerNode)
    {
        var own = _window.FindElement(node.ElementId);
        if (own is not null) (owner, ownerNode) = (own, node);
        if (owner is null) return;
        if (!_window.IsUnderModal(owner))
        {
            var at = own is not null ? new HeadlessElement(headless, node, own) : new HeadlessElement(headless, node, owner, ownerNode!);
            _items.Add(new Item(node, owner, own is not null, at.WindowBox, node.IsEnabled && IsEnabled(owner)));
        }
        foreach (var child in node.Children) Collect(child, owner, ownerNode);
    }

    private void Add(AccessibilityRule rule, Element element, string message, double? measured = null, double? limit = null) =>
        _found.Add(new AccessibilityFinding(rule, element, message, measured, limit));

    private static string Describe(Item item)
    {
        string what = item.Role == AccessibilityRole.None ? item.Element.GetType().Name : item.Role.ToString();
        if (!string.IsNullOrWhiteSpace(item.Node.Name)) what += $" \"{Short(item.Node.Name)}\"";
        if (item.Node.AutomationId is { } id) what += $" (id {id})";
        return FormattableString.Invariant($"{what} at ({item.Box.X:0.#}, {item.Box.Y:0.#}, {item.Box.Width:0.#} x {item.Box.Height:0.#})");
    }

    private static string Short(string text)
    {
        text = Locator.Normalize(text);
        return text.Length <= 40 ? text : text[..40] + "…";
    }

    private static bool IsEnabled(Element element)
    {
        for (Element? e = element; e is not null; e = e.Parent)
            if (!e.IsEnabledForAccessibility) return false;
        return true;
    }

    // ── Names ──

    /// <summary>What a person operates, whatever it is made of.</summary>
    private static bool IsControl(AccessibilityRole role) => role is AccessibilityRole.Button or AccessibilityRole.Link
        or AccessibilityRole.TextInput or AccessibilityRole.ComboBox or AccessibilityRole.SpinButton or AccessibilityRole.Slider
        or AccessibilityRole.Checkbox or AccessibilityRole.RadioButton or AccessibilityRole.Switch or AccessibilityRole.Tab
        or AccessibilityRole.MenuItem or AccessibilityRole.ColumnHeader;

    private void Name(Item item)
    {
        // What only catches the focus, as the ground of a dialog does, is met by nobody until it has it.
        // A menu bar is there once in a window, and what is read in it are its menus.
        bool met = (item.Node.IsFocusable && (!item.Own || item.Element.TabIndex >= 0 || item.Node.IsFocused) && item.Role != AccessibilityRole.MenuBar)
            || (item.Own && IsTabStop(item.Element));
        if (!met && !IsControl(item.Role)
            && item.Role is not (AccessibilityRole.Image or AccessibilityRole.Dialog or AccessibilityRole.ProgressBar)) return;
        // A picture in a control is its icon, and the control has the name.
        if (item.Role == AccessibilityRole.Image && _items.Any(i => i.Own && !ReferenceEquals(i, item) && IsControl(i.Role) && Holds(i.Element, item.Element))) return;
        if (string.IsNullOrWhiteSpace(item.Node.Name))
            Add(AccessibilityRule.Name, item.Element, $"{Describe(item)} has no name, so a screen reader says only what kind of thing it is. "
                + "Set AccessibleName" + (item.Role == AccessibilityRole.Image ? ", or AccessibilityHidden if it only decorates."
                    : ", or LabelFor on the text that labels it."));
        else if (item.Own && AccessibilityTreeBuilder.GivenName(item.Element) is null
            && item.Element is DropdownFieldElement or DatePickerElement or TimePickerElement or ColorPickerElement or CalendarElement { Parent: not CalendarPopupElement })
            Add(AccessibilityRule.Name, item.Element, $"{Describe(item)} is named by what is chosen in it. "
                + "Set AccessibleName to what the choice is for, or LabelFor on the text that labels it.");
    }

    private void LabelInName(Item item)
    {
        if (!item.Own || item.Element.AccessibleName is not { } name || !IsControl(item.Role)) return;
        string? shown = item.Element switch
        {
            CheckboxElement checkbox => checkbox.DisplayLabel,
            RadioButtonElement radio => radio.Label,
            ToggleSwitchElement toggle => toggle.Label,
            _ => FirstText(item.Element),
        };
        if (shown is null || !shown.Any(char.IsLetter)) return;
        if (!Spoken(name).Contains(Spoken(shown), StringComparison.OrdinalIgnoreCase))
            Add(AccessibilityRule.LabelInName, item.Element, $"{Describe(item)} shows \"{Short(shown)}\", which its name leaves out: someone who "
                + "speaks to the computer says what they see. Put the text in AccessibleName.");
    }

    /// <summary>The words of <paramref name="text"/>: nobody says the dots of "Open…".</summary>
    private static string Spoken(string text) => Locator.Normalize(string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? c : ' ')));

    private static string? FirstText(Element element)
    {
        foreach (var child in element.Children)
        {
            if (child.AccessibilityHidden) continue;
            if (child is TextElement { Content.Length: > 0 } text) return text.Content;
            if (FirstText(child) is { } inner) return inner;
        }
        return null;
    }

    // ── The keyboard ──

    private bool IsTabStop(Element e) => _stops.Contains(e);

    private static Element TopOf(Element e) => e.Parent is { } parent ? TopOf(parent) : e;

    private static bool Any(Element element, Func<Element, bool> test) => element.Children.Any(c => test(c) || Any(c, test));

    /// <summary>Whether <paramref name="element"/> is in something that takes the focus and moves among its
    /// parts by the arrow keys. A dialog or a card that can be focused is not that.</summary>
    private static bool IsInComposite(Element element)
    {
        for (var e = element.Parent; e is not null; e = e.Parent)
            if (e.IsFocusable && AccessibilityTreeBuilder.ResolveRole(e) is not (AccessibilityRole.None or AccessibilityRole.Dialog
                or AccessibilityRole.Group or AccessibilityRole.Label or AccessibilityRole.Button)) return true;
        return false;
    }

    /// <summary>Whether <paramref name="list"/> has a chosen row and keys above it that move the choice: a
    /// palette's rows, which the arrow keys go through while the focus stays in its field. The audit
    /// takes the handler's word for it.</summary>
    private bool IsMovedThrough(Element list)
    {
        if (list is not IAccessibleItemSource || !_items.Any(i => i.Node.IsSelected == true && Holds(list, i.Element))) return false;
        for (var e = list.Parent; e is not null; e = e.Parent)
            if (e.HasAppHandler<KeyDownEvent>()) return true;
        return false;
    }

    private bool IsRowMovedThrough(Item row)
    {
        if (row.Node.IsSelected is null) return false;
        for (var e = row.Element.Parent; e is not null; e = e.Parent)
            if (IsMovedThrough(e)) return true;
        return false;
    }

    /// <summary>Whether a press on it does something: a control, or an element with a click handler that is
    /// not there to swallow clicks on a dialog's or a menu's own ground. A column header is a control
    /// only where it sorts.</summary>
    private static bool TakesPress(Item item) =>
        (IsControl(item.Role) && item.Role != AccessibilityRole.ColumnHeader)
        || (item.Own && item.Element is not TextElement && item.Element.HasEventHandler<ClickEvent>()
            && item.Role is not (AccessibilityRole.None or AccessibilityRole.Dialog or AccessibilityRole.Menu or AccessibilityRole.Alert));

    private void Keyboard(Item item)
    {
        if (!item.Own) return;   // its owner has the keys
        var element = item.Element;
        // What comes up over a finger's selection; for a keyboard's there are its shortcuts.
        if (_window.TouchEditBar is { } bar && Holds(bar, element)) return;
        // The buttons of a title bar the app draws: the system's menu and shortcuts do the same.
        if (element.Parent?.Children.Any(c => c.IsWindowMaximizeButton) == true) return;
        if (element is TextElement { Links.Count: > 0 } && !IsTabStop(element) && !IsInComposite(element))
            Add(AccessibilityRule.Keyboard, element, $"The links in {Describe(item)} open only by the mouse.");
        else if (element is ScrollViewElement view && !IsTabStop(view) && !Any(view, IsTabStop) && !IsInComposite(view) && !IsMovedThrough(view)
            && view.Layout.AbsoluteContentBox is var port && (view.ContentHeight > port.Height + 1 || view.ContentWidth > port.Width + 1))
            Add(AccessibilityRule.Keyboard, element, $"{Describe(item)} has more than it shows and nothing in it takes the focus, so the "
                + "keyboard cannot scroll it. Tab would stop at it but for its negative TabIndex.");
        else if (TakesPress(item) && !IsTabStop(element) && !IsInComposite(element) && !IsRowMovedThrough(item)
            // One of a set shares the set's Tab stop: the arrow keys go to the others.
            && !(element.IsFocusable && element.Parent!.Children.Any(IsTabStop)))
            Add(AccessibilityRule.Keyboard, element, $"{Describe(item)} takes a click but not the keyboard focus. "
                + "Use a Button, or Pressable(...) in place of OnClick.");
    }

    // ── Contrast ──

    private void TextContrast()
    {
        var worst = new Dictionary<Element, (AuditPixels.Contrast Contrast, double Limit, DrawnText Text)>();
        var contrasts = pixels.TextContrasts();
        for (int i = 0; i < contrasts.Length; i++)
        {
            var text = pixels.Texts[i];
            if (contrasts[i] is not { } contrast || text.Element is not { } element || string.IsNullOrWhiteSpace(text.Text)
                || _window.IsUnderModal(element)
                // By place too: a menu draws all its rows itself, and one of them may be disabled.
                || _items.Any(d => !d.Enabled && d.Box.Contains(text.Middle) && Holds(d.Element, element))) continue;
            double limit = text.IsIcon || text.Size >= 24 || text.Bold && text.Size >= 18.66f ? ColorContrast.Graphic : ColorContrast.Text;
            if (contrast.Ratio < limit && (!worst.TryGetValue(element, out var other) || contrast.Ratio / limit < other.Contrast.Ratio / other.Limit))
                worst[element] = (contrast, limit, text);
        }
        foreach (var (element, (contrast, limit, text)) in worst)
        {
            var on = _items.LastOrDefault(i => i.Own && Holds(i.Element, element));
            Add(AccessibilityRule.TextContrast, element, FormattableString.Invariant(
                $"The text \"{Short(text.Text)}\"{(on is null ? "" : " in " + Describe(on))} has {contrast}. At {text.Size:0.#} px it needs {limit} to 1."),
                contrast.Ratio, limit);
        }
    }

    private static bool Holds(Element outer, Element inner)
    {
        for (Element? e = inner; e is not null; e = e.Parent)
            if (ReferenceEquals(e, outer)) return true;
        return false;
    }

    private void ControlContrast(Item item)
    {
        if (!item.Own || !IsWhole(item)) return;
        (AuditPixels.Contrast? Contrast, string What) measured = item.Role switch
        {
            // Where a field is: its outline, underline or fill, along half its width at least.
            AccessibilityRole.TextInput or AccessibilityRole.ComboBox or AccessibilityRole.SpinButton => (Field(item), "outline or fill"),
            AccessibilityRole.RadioButton when item.Element.Parent is SegmentedElement => Segment(item),
            AccessibilityRole.Checkbox or AccessibilityRole.RadioButton or AccessibilityRole.Switch => Toggle(item),
            // A spinner's dots fade as it turns, so one moment of it says little: its colour does.
            _ when item.Element is SpinnerElement spinner => (pixels.OnGround(item.Box, spinner.Color), "colour"),
            AccessibilityRole.Slider or AccessibilityRole.ScrollBar or AccessibilityRole.ProgressBar => (pixels.StandsOut(item.Box, 1, false), "track or thumb"),
            // Text shows where the others are. One without any has an icon.
            AccessibilityRole.Button or AccessibilityRole.Tab or AccessibilityRole.MenuItem or AccessibilityRole.ColumnHeader
                when !HasText(item) => (IconOf(item), "icon"),
            _ => (null, ""),
        };
        if (measured.Contrast is { } contrast && contrast.Ratio < ColorContrast.Graphic)
            Add(AccessibilityRule.ControlContrast, item.Element,
                $"The {measured.What} of {Describe(item)} has {contrast}. It needs 3 to 1.", contrast.Ratio, ColorContrast.Graphic);
    }

    private bool HasText(Item item) => pixels.Texts.Any(t => t.Element is { } e && Holds(item.Element, e));

    /// <summary>What is drawn in it, or of a plain fill, a colour to pick or a bar to drag, the fill itself.</summary>
    private AuditPixels.Contrast? IconOf(Item item) =>
        pixels.MarkInside(item.Box, 4) is { Ratio: > 1.05 } mark ? mark : pixels.StandsOut(item.Box, 4, acrossOnly: false);

    /// <summary>The field's own look, or that of a box drawn round it: an app frames a field with an icon.</summary>
    private AuditPixels.Contrast? Field(Item item)
    {
        AuditPixels.Contrast? best = null;
        for (Element? e = item.Element; e is not null && e.WindowBorderBox is var box && box.Height <= item.Box.Height + 24; e = e.Parent)
        {
            if (pixels.StandsOut(box, box.Width / 2, acrossOnly: true) is not { } contrast) break;
            if (best is null || contrast.Ratio > best.Value.Ratio) best = contrast;
            if (contrast.Ratio >= ColorContrast.Graphic) break;
        }
        return best;
    }

    /// <summary>The box, ring or track; then, when it is on, what in it says so.</summary>
    private (AuditPixels.Contrast?, string) Toggle(Item item)
    {
        var box = pixels.StandsOut(item.Box, 5, acrossOnly: false);
        if (box is not { Ratio: >= ColorContrast.Graphic } || (item.Node.IsToggled ?? item.Node.IsSelected) != true
            || pixels.Extent(item.Box) is not { } mark) return (box, "box");
        float x = mark.Width / 5, y = mark.Height / 5;   // inside its corners and its rim
        return (pixels.MarkInside(new Rect(mark.X + x, mark.Y + y, mark.Width - 2 * x, mark.Height - 2 * y), 3), "mark that says it is on");
    }

    /// <summary>Its label or its icon shows where a segment is, and an outline or a fill that it is the chosen one.</summary>
    private (AuditPixels.Contrast?, string) Segment(Item item)
    {
        if (!HasText(item) && IconOf(item) is { Ratio: < ColorContrast.Graphic } icon) return (icon, "icon");
        return item.Node.IsSelected == true
            ? (pixels.StandsOut(item.Box, 5, acrossOnly: false), "outline or fill that says it is chosen")
            : (null, "");
    }

    /// <summary>Whether all of it can be seen: nothing is measured of a control half scrolled away or under a popup.</summary>
    private bool IsWhole(Item item)
    {
        var seen = item.Box.Intersect(new Rect(0, 0, _window.PlatformWindow.LayoutWidth, _window.PlatformWindow.LayoutHeight));
        for (var e = item.Element.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement || e.BoxRead.OverflowX == Overflow.Hidden || e.BoxRead.OverflowY == Overflow.Hidden)
                seen = seen.Intersect(e.WindowContentBox);
        return seen.Width >= item.Box.Width - 0.5f && seen.Height >= item.Box.Height - 0.5f
            && !pixels.IsCovered(item.Box, _window.LayerOf(item.Element));
    }

    // ── Target size ──

    private void TargetSize()
    {
        // A splitter has no click but is dragged; a scroll bar too.
        var targets = _items.Where(i => i.Enabled && i.Shown && !IsInText(i) && (TakesPress(i) || i.Role == AccessibilityRole.ScrollBar
            || i.Role is AccessibilityRole.ListItem or AccessibilityRole.Row && !i.Own || i.Role == AccessibilityRole.Separator && i.Node.IsFocusable)).ToList();
        var owners = targets.Where(t => t.Own).Select(t => t.Element).ToHashSet();
        var small = new List<(Item Item, float Side)>();
        foreach (var t in targets)
        {
            float side = Math.Min(t.Box.Width, t.Box.Height);
            if (side < MinTarget && t.Own) side = PressSide(t, owners);
            if (side < MinTarget) small.Add((t, side));
        }
        var told = new HashSet<Element>();
        foreach (var (item, side) in small)
        {
            // WCAG's exception: a circle of 24 px on its centre that touches neither another target nor
            // the circle of another small one.
            var at = Centre(item.Box);
            var near = targets.FirstOrDefault(t => !ReferenceEquals(t, item)
                && (small.Any(s => ReferenceEquals(s.Item, t)) ? Distance(at, Centre(t.Box)) < MinTarget : Distance(at, t.Box) < MinTarget / 2));
            // One finding for all the rows of a list.
            if (near is null || !item.Own && !told.Add(item.Element)) continue;
            Add(AccessibilityRule.TargetSize, item.Element, FormattableString.Invariant(
                $"{Describe(item)} takes a press on {side:0.#} px, less than {MinTarget}, and {Describe(near)} is too close to make up for it. Make it larger, or move them apart."),
                side, MinTarget);
        }
    }

    /// <summary>WCAG's other exception: a link in a text, which is as tall as its line.</summary>
    private static bool IsInText(Item item) =>
        item is { Own: false, Role: AccessibilityRole.Link } && LinkNodes.Of(item.Element) is not null;

    /// <summary>The shorter side of where a press goes to the target, by asking the window: a control may
    /// take presses round it. <see cref="MinTarget"/> for one that is covered.</summary>
    private float PressSide(Item item, HashSet<Element> targets)
    {
        var at = Centre(item.Box);
        if (!Hits(0, 0)) return MinTarget;
        return Math.Min(
            Math.Max(item.Box.Width, Reach(-1, 0) + Reach(1, 0)),
            Math.Max(item.Box.Height, Reach(0, -1) + Reach(0, 1)));

        // In half pixels, asked in the middle of each: whose the edge itself is does not matter then.
        float Reach(int dx, int dy)
        {
            float n = 0;
            while (n < MinTarget && Hits(dx * (n + 0.25f), dy * (n + 0.25f))) n += 0.5f;
            return n;
        }

        bool Hits(float dx, float dy)
        {
            var hit = _window.ElementAt(new Point(at.X + dx, at.Y + dy));
            while (hit is not null && !targets.Contains(hit)) hit = hit.Parent;
            return ReferenceEquals(hit, item.Element);
        }
    }

    private static Point Centre(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static float Distance(Point a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static float Distance(Point p, Rect r) =>
        Distance(p, new Point(Math.Clamp(p.X, r.X, Math.Max(r.X, r.Right)), Math.Clamp(p.Y, r.Y, Math.Max(r.Y, r.Bottom))));
}
