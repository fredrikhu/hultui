using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

public static class ElementExtensions
{
    // ──── Size ────
    public static T Width<T>(this T el, Dimension w) where T : Element { el.Box.Width = w; return el; }
    public static T Height<T>(this T el, Dimension h) where T : Element { el.Box.Height = h; return el; }
    public static T MinWidth<T>(this T el, Dimension w) where T : Element { el.Box.MinWidth = w; return el; }
    public static T MinHeight<T>(this T el, Dimension h) where T : Element { el.Box.MinHeight = h; return el; }
    public static T MaxWidth<T>(this T el, Dimension w) where T : Element { el.Box.MaxWidth = w; return el; }
    public static T MaxHeight<T>(this T el, Dimension h) where T : Element { el.Box.MaxHeight = h; return el; }

    /// <summary>
    /// Holds the element <paramref name="top"/> from the top of the nearest scroll view while it
    /// is scrolled past, within its parent's box — a section header that stays in sight while its
    /// section scrolls under it. Give it a background, or what scrolls under shows through.
    /// <paramref name="bottom"/> holds it to the bottom edge instead (pass <c>top: null</c>);
    /// <paramref name="left"/> and <paramref name="right"/> do the same sideways.
    /// See <see cref="Layout.PositionType.Sticky"/>.
    /// </summary>
    public static T Sticky<T>(this T el, float? top = 0f, float? bottom = null, float? left = null, float? right = null)
        where T : Element
    {
        el.Position.Type = Layout.PositionType.Sticky;
        el.Position.Top = top is { } t ? Dimension.Px(t) : Dimension.None;
        el.Position.Bottom = bottom is { } b ? Dimension.Px(b) : Dimension.None;
        el.Position.Left = left is { } l ? Dimension.Px(l) : Dimension.None;
        el.Position.Right = right is { } r ? Dimension.Px(r) : Dimension.None;
        return el;
    }

    /// <summary>Keeps the box at <paramref name="ratio"/>, width over height: the side left auto
    /// follows the one that is set, stretched or flexed. See <see cref="Layout.BoxStyle.AspectRatio"/>.</summary>
    public static T AspectRatio<T>(this T el, float ratio) where T : Element { el.Box.AspectRatio = ratio; return el; }
    /// <summary>Keeps the box at <paramref name="width"/>:<paramref name="height"/> — <c>AspectRatio(16, 9)</c>.</summary>
    public static T AspectRatio<T>(this T el, float width, float height) where T : Element { el.Box.AspectRatio = width / height; return el; }
    public static T Size<T>(this T el, Dimension w, Dimension h) where T : Element { el.Box.Width = w; el.Box.Height = h; return el; }

    // ──── Spacing ────
    public static T Padding<T>(this T el, Thickness p) where T : Element { el.Box.Padding = p; return el; }
    public static T Padding<T>(this T el, float uniform) where T : Element { el.Box.Padding = new Thickness(uniform); return el; }
    public static T Margin<T>(this T el, Thickness m) where T : Element { el.Box.Margin = m; return el; }
    public static T Margin<T>(this T el, float uniform) where T : Element { el.Box.Margin = new Thickness(uniform); return el; }

    // ──── Flex properties ────
    public static T FlexDirection<T>(this T el, FlexDirection dir) where T : Element { el.Flex.Direction = dir; return el; }
    public static T FlexWrap<T>(this T el, FlexWrap wrap) where T : Element { el.Flex.Wrap = wrap; return el; }
    public static T FlexGrow<T>(this T el, float grow) where T : Element { el.Flex.FlexGrow = grow; return el; }
    public static T FlexShrink<T>(this T el, float shrink) where T : Element { el.Flex.FlexShrink = shrink; return el; }
    public static T FlexBasis<T>(this T el, Dimension basis) where T : Element { el.Flex.FlexBasis = basis; return el; }
    public static T Gap<T>(this T el, float gap) where T : Element { el.Flex.Gap = gap; return el; }
    public static T JustifyContent<T>(this T el, JustifyContent jc) where T : Element { el.Flex.JustifyContent = jc; return el; }
    public static T AlignItems<T>(this T el, AlignItems ai) where T : Element { el.Flex.AlignItems = ai; el.Grid.AlignItems = ai; return el; }
    public static T AlignSelf<T>(this T el, AlignSelf a) where T : Element { el.Flex.AlignSelf = a; el.GridItem.AlignSelf = a; return el; }
    public static T AlignContent<T>(this T el, AlignContent ac) where T : Element { el.Flex.AlignContent = ac; return el; }

    // ──── Box visual properties ────
    public static T Background<T>(this T el, Color c) where T : BoxElement { el.BackgroundColor = c; return el; }
    public static T Background<T>(this T el, Gradient gradient) where T : BoxElement { el.BackgroundGradient = gradient; return el; }
    public static T BorderColor<T>(this T el, Color c) where T : BoxElement { el.BorderColor = c; return el; }
    public static T BorderWidth<T>(this T el, Thickness w) where T : BoxElement { el.Box.BorderWidth = w; return el; }
    public static T BorderWidth<T>(this T el, float uniform) where T : BoxElement { el.Box.BorderWidth = new Thickness(uniform); return el; }
    public static T BorderStyle<T>(this T el, BorderStyle style) where T : BoxElement { el.BorderStyle = style; return el; }
    /// <summary>Sets a single-sided border via its edge widths, e.g. a bottom rule or a left accent.</summary>
    public static T Border<T>(this T el, Thickness widths, Color color, BorderStyle style = Layout.BorderStyle.Solid) where T : BoxElement
    {
        el.Box.BorderWidth = widths;
        el.BorderColor = color;
        el.BorderStyle = style;
        return el;
    }
    /// <summary>
    /// A ring outside the border box that takes no space — for a selected or active state on
    /// an element that sizes to its content. A border there would grow the element by twice
    /// its width and shove every sibling along; this cannot, because layout never reads it.
    /// </summary>
    /// <param name="el">The box to ring.</param>
    /// <param name="width">Ring thickness. Zero draws nothing, so a caller can switch it off
    /// without branching.</param>
    /// <param name="color">Ring colour.</param>
    /// <param name="offset">Distance outward from the border edge. Negative pulls the ring
    /// inward, so <c>-width</c> puts it exactly where a border would have been.</param>
    public static T Outline<T>(this T el, float width, Color color, float offset = 0f) where T : BoxElement
    { el.Outline = new Outline(width, color, offset); return el; }

    public static T CornerRadius<T>(this T el, CornerRadius r) where T : BoxElement { el.CornerRadius = r; return el; }
    public static T CornerRadius<T>(this T el, float uniform) where T : BoxElement { el.CornerRadius = new CornerRadius(uniform); return el; }
    // Re-read el.BoxShadows after the null-init so Add goes through the
    // DirtyList the getter exposes (a compound `??=` would hand back the raw
    // right-hand list instead).
    public static T BoxShadow<T>(this T el, BoxShadow shadow) where T : BoxElement { if (el.BoxShadows is null) el.BoxShadows = new List<BoxShadow>(); el.BoxShadows!.Add(shadow); return el; }
    public static T BoxShadow<T>(this T el, float offsetX, float offsetY, float blur, Color color) where T : BoxElement => el.BoxShadow(new BoxShadow(offsetX, offsetY, blur, color));
    public static T BoxShadow<T>(this T el, float offsetX, float offsetY, float blur, float spread, Color color) where T : BoxElement => el.BoxShadow(new BoxShadow(offsetX, offsetY, blur, spread, color));

    // ──── Overflow ────
    public static T Overflow<T>(this T el, Overflow overflow) where T : Element { el.Box.OverflowX = overflow; el.Box.OverflowY = overflow; return el; }
    public static T OverflowX<T>(this T el, Overflow overflow) where T : Element { el.Box.OverflowX = overflow; return el; }
    public static T OverflowY<T>(this T el, Overflow overflow) where T : Element { el.Box.OverflowY = overflow; return el; }

    // ──── Inherited style ────
    public static T FontFamily<T>(this T el, string family) where T : Element { el.Inherited.FontFamily = family; return el; }
    public static T FontSize<T>(this T el, float size) where T : Element { el.Inherited.FontSize = size; return el; }
    public static T FontWeight<T>(this T el, FontWeight weight) where T : Element { el.Inherited.FontWeight = weight; return el; }
    public static T FontStyle<T>(this T el, FontSlant slant) where T : Element { el.Inherited.FontSlant = slant; return el; }
    public static T Italic<T>(this T el, bool italic = true) where T : Element { el.Inherited.FontSlant = italic ? FontSlant.Italic : FontSlant.Normal; return el; }
    public static T TextColor<T>(this T el, Color color) where T : Element { el.Inherited.TextColor = color; return el; }
    public static T TextAlign<T>(this T el, TextAlign align) where T : Element { el.Inherited.TextAlign = align; return el; }
    /// <summary>Absolute line-box height in pixels (0 = derive from font metrics).</summary>
    public static T LineHeight<T>(this T el, float px) where T : Element { el.Inherited.LineHeight = px; return el; }
    /// <summary>Extra spacing in pixels inserted after each glyph.</summary>
    public static T LetterSpacing<T>(this T el, float px) where T : Element { el.Inherited.LetterSpacing = px; return el; }
    public static T TextDecoration<T>(this T el, TextDecoration decoration) where T : Element { el.Inherited.Decoration = decoration; return el; }
    public static T Underline<T>(this T el, bool on = true) where T : Element
    {
        var current = el.Inherited.Decoration ?? Styling.TextDecoration.None;
        el.Inherited.Decoration = on ? current | Styling.TextDecoration.Underline : current & ~Styling.TextDecoration.Underline;
        return el;
    }
    public static T Strikethrough<T>(this T el, bool on = true) where T : Element
    {
        var current = el.Inherited.Decoration ?? Styling.TextDecoration.None;
        el.Inherited.Decoration = on ? current | Styling.TextDecoration.LineThrough : current & ~Styling.TextDecoration.LineThrough;
        return el;
    }
    public static T Cursor<T>(this T el, CursorType cursor) where T : Element { el.Inherited.Cursor = cursor; return el; }
    /// <summary>A cursor of the app's own drawing over this element and its children. On a live
    /// element, call <see cref="Element.MarkStyleDirty"/> after changing it.</summary>
    public static T Cursor<T>(this T el, CursorImage image) where T : Element
    {
        ArgumentNullException.ThrowIfNull(image);
        el.Inherited.Cursor = CursorType.Image;
        el.Inherited.CursorImage = image;
        return el;
    }
    /// <summary>Lets a small target take the pointer up to 24 × 24 round its centre, drawn and laid out as it
    /// is. See <see cref="Element.ExtendsHitArea"/>.</summary>
    public static T ExtendsHitArea<T>(this T el, bool value = true) where T : Element { el.ExtendsHitArea = value; return el; }

    // ──── Text properties ────
    public static T TextOverflow<T>(this T el, TextOverflow overflow) where T : TextElement { el.Overflow = overflow; return el; }
    public static T MaxLines<T>(this T el, int lines) where T : TextElement { el.MaxLines = lines; return el; }

    /// <summary>Lets the user select and copy this label's text with the mouse
    /// (drag to select, double/triple-click, Ctrl+C, right-click Copy).</summary>
    public static T Selectable<T>(this T el, bool value = true) where T : TextElement { el.Selectable = value; return el; }

    /// <summary>Lets a mouse drag select across every label sharing the same <paramref name="group"/>
    /// (e.g. a diff's code lines); Ctrl+C copies the whole span. <paramref name="index"/> is the
    /// label's line number in the group's model, which is what the selection is anchored to — so it
    /// survives the label being rebuilt or recycled. See <see cref="TextSelectionGroup"/>.</summary>
    public static T SelectionGroup<T>(this T el, TextSelectionGroup? group, int index) where T : TextElement
    { el.SelectionGroup = group; el.SelectionIndex = index; return el; }

    /// <summary>Per-range text colors (syntax highlighting); see <see cref="TextElement.Spans"/>.</summary>
    public static T Spans<T>(this T el, IReadOnlyList<Rendering.TextSpan>? spans) where T : TextElement { el.Spans = spans; return el; }

    /// <summary>The links in the text, and what to do when one is followed: by a click, by Enter with the
    /// keyboard on it, or by a screen reader. Underlined, unless <see cref="TextElement.Spans"/> gives them
    /// a look; see <see cref="TextElement.Links"/>.</summary>
    public static T Links<T>(this T el, IReadOnlyList<TextLink>? links, Action<string> onActivate) where T : TextElement
    { el.Links = links; el.LinkActivated = onActivate; return el; }

    // ──── Image properties ────
    public static T ImageFit<T>(this T el, ImageFit fit) where T : ImageElement { el.Fit = fit; return el; }
    public static T ImageSource<T>(this T el, IImageSource source) where T : ImageElement { el.Source = source; return el; }

    // ──── ScrollView properties ────
    public static T ScrollSpeed<T>(this T el, float speed) where T : ScrollViewElement { el.ScrollSpeed = speed; return el; }
    /// <summary>Names who scrolls the view's content sideways when the view cannot itself — a
    /// <see cref="HorizontalPan"/> under a virtualized list — so the wheel's sideways motion
    /// and the middle-click autoscroll's reach it. See <see cref="ScrollViewElement.SidewaysScroller"/>.</summary>
    public static T ScrollSidewaysWith<T>(this T el, ISidewaysScroller? scroller) where T : ScrollViewElement { el.SidewaysScroller = scroller; return el; }

    // ──── TextInput properties ────
    public static T PlaceholderText<T>(this T el, string text) where T : TextInputElement { el.Placeholder = text; return el; }

    /// <summary>Hands the box to the caller: no background, border, corner radius or themed
    /// padding of its own, for an input composed into a control that draws its own — a search
    /// box with a magnifier beside the text, a cell editor. Named unlike the property it sets
    /// (<see cref="TextInputElement.DrawsChrome"/>): a same-named extension would be
    /// unreachable, because <c>input.Chromeless()</c> would bind to invoking the bool.</summary>
    public static T Chromeless<T>(this T el, bool value = true) where T : TextInputElement { el.DrawsChrome = !value; return el; }
    public static T OnTextChanged<T>(this T el, Action<string> handler) where T : TextInputElement { el.TextChanged = handler; return el; }

    /// <summary>A password field: the value drawn as bullets, announced as a password, and kept
    /// off the clipboard. Sets <see cref="TextInputElement.Masked"/>, under another name for the
    /// reason <see cref="Chromeless{T}"/> has one.</summary>
    public static T Password<T>(this T el, bool masked = true) where T : TextInputElement { el.Masked = masked; return el; }
    /// <summary>What the field holds, so a phone shows the keyboard for it: digits for
    /// <see cref="TextInputKind.Number"/>, <c>@</c> for <see cref="TextInputKind.Email"/>. Sets
    /// <see cref="TextInputElement.InputKind"/>; <see cref="Password{T}"/> wins over it.</summary>
    public static T Kind<T>(this T el, TextInputKind kind) where T : TextInputElement { el.InputKind = kind; return el; }
    /// <summary>The value can be selected and copied, not changed; see <see cref="TextInputElement.ReadOnly"/>.</summary>
    public static T ReadOnly<T>(this T el, bool value = true) where T : TextInputElement { el.ReadOnly = value; return el; }
    /// <summary>The most characters the user can put in the field; see <see cref="TextInputElement.MaxLength"/>.</summary>
    public static T MaxLength<T>(this T el, int? length) where T : TextInputElement { el.MaxLength = length; return el; }
    /// <summary>Marks misspelled words, but not the <paramref name="right"/> ones; see <see cref="TextInputElement.SpellCheck"/>
    /// and <see cref="TextInputElement.SpellCheckWords"/>.</summary>
    public static T SpellCheck<T>(this T el, IReadOnlySet<string>? right = null) where T : TextInputElement { el.SpellCheck = true; el.SpellCheckWords = right; return el; }
    /// <summary>A reusable look for this field, layered over the theme's; see <see cref="TextInputStyle"/>.</summary>
    public static T Style<T>(this T el, TextInputStyle? style) where T : TextInputElement { el.Style = style; return el; }

    // ──── TextArea properties ────
    public static TextAreaElement PlaceholderText(this TextAreaElement el, string text) { el.Placeholder = text; return el; }
    /// <summary>A reusable look for this area, layered over the theme's; see <see cref="TextInputStyle"/>.</summary>
    public static TextAreaElement Style(this TextAreaElement el, TextInputStyle? style) { el.Style = style; return el; }
    public static TextAreaElement OnTextChanged(this TextAreaElement el, Action<string> handler) { el.TextChanged = handler; return el; }
    public static TextAreaElement ReadOnly(this TextAreaElement el, bool value = true) { el.ReadOnly = value; return el; }
    /// <summary>The most characters the user can put in the area; see <see cref="TextAreaElement.MaxLength"/>.</summary>
    public static TextAreaElement MaxLength(this TextAreaElement el, int? length) { el.MaxLength = length; return el; }
    /// <summary>Marks misspelled words, but not the <paramref name="right"/> ones; see <see cref="TextAreaElement.SpellCheck"/>
    /// and <see cref="TextAreaElement.SpellCheckWords"/>.</summary>
    public static TextAreaElement SpellCheck(this TextAreaElement el, IReadOnlySet<string>? right = null) { el.SpellCheck = true; el.SpellCheckWords = right; return el; }
    public static TextAreaElement Spans(this TextAreaElement el, IReadOnlyList<TextSpan>? spans) { el.Spans = spans; return el; }
    /// <summary>Sets <see cref="TextAreaElement.Highlights"/>: backgrounds over the spans, such as
    /// find matches.</summary>
    public static TextAreaElement Highlights(this TextAreaElement el, IReadOnlyList<TextHighlight>? highlights) { el.Highlights = highlights; return el; }
    /// <summary>Makes the area as tall as its wrapped text; see <see cref="TextAreaElement.GrowsWithContent"/>.</summary>
    public static TextAreaElement GrowsWithContent(this TextAreaElement el, bool value = true) { el.GrowsWithContent = value; return el; }
    public static TextInputElement Spans(this TextInputElement el, IReadOnlyList<TextSpan>? spans) { el.Spans = spans; return el; }
    // Not named AtomicRuns: the property is a delegate, and el.AtomicRuns(fn) would invoke it.
    public static T FindAtomicRuns<T>(this T el, Func<string, IReadOnlyList<AtomicRun>?>? runs) where T : TextInputElement { el.AtomicRuns = runs; return el; }

    // ──── ComboBox ────
    public static ComboBoxElement History(this ComboBoxElement el, IReadOnlyList<string> history) { el.History = history; return el; }
    // Not named CompletionSource: the property is a delegate, and el.CompletionSource(fn) would invoke it.
    public static ComboBoxElement CompleteWith(this ComboBoxElement el, Func<CompletionRequest, CancellationToken, Task<CompletionResult>>? source) { el.CompletionSource = source; return el; }

    // ──── Checkbox properties ────
    public static T OnCheckedChanged<T>(this T el, Action<bool> handler) where T : CheckboxElement { el.OnChanged = handler; return el; }

    // ──── ToggleSwitch properties ────
    public static T OnToggled<T>(this T el, Action<bool> handler) where T : ToggleSwitchElement { el.OnChanged = handler; return el; }


    // ──── ProgressBar properties ────
    public static ProgressBarElement Value(this ProgressBarElement el, double value) { el.Value = value; return el; }
    public static ProgressBarElement Range(this ProgressBarElement el, double min, double max) { el.Minimum = min; el.Maximum = max; return el; }
    /// <summary>Show activity without a known fraction: a segment sweeps the track until
    /// <see cref="ProgressBarElement.IsIndeterminate"/> is cleared.</summary>
    public static ProgressBarElement Indeterminate(this ProgressBarElement el, bool indeterminate = true) { el.IsIndeterminate = indeterminate; return el; }

    // ──── NumericUpDown properties ────
    public static NumericUpDownElement Value(this NumericUpDownElement el, double value) { el.Value = value; return el; }
    public static NumericUpDownElement Range(this NumericUpDownElement el, double min, double max) { el.Minimum = min; el.Maximum = max; return el; }
    public static NumericUpDownElement Step(this NumericUpDownElement el, double step) { el.Step = step; return el; }
    public static NumericUpDownElement LargeStep(this NumericUpDownElement el, double step) { el.LargeStep = step; return el; }
    /// <summary>The culture whose decimal separator and minus it uses, in place of the current one.</summary>
    public static NumericUpDownElement Culture(this NumericUpDownElement el, System.Globalization.CultureInfo culture) { el.Culture = culture; return el; }
    /// <summary>How the value is written: <c>.Format(v => $"{v:0.#} pt")</c>. Typing still
    /// parses a plain number.</summary>
    public static NumericUpDownElement Format(this NumericUpDownElement el, Func<double, string> format) { el.Formatter = format; return el; }
    public static NumericUpDownElement OnValueChanged(this NumericUpDownElement el, Action<double> handler) { el.OnChanged = handler; return el; }

    // ──── The dropdown-shaped fields ────
    /// <summary>The value can be read, not changed; see <see cref="NumericUpDownElement.ReadOnly"/>.</summary>
    public static NumericUpDownElement ReadOnly(this NumericUpDownElement el, bool value = true) { el.ReadOnly = value; return el; }
    /// <summary>The date can be read, not changed; see <see cref="DatePickerElement.ReadOnly"/>.</summary>
    public static DatePickerElement ReadOnly(this DatePickerElement el, bool value = true) { el.ReadOnly = value; return el; }
    /// <summary>The time can be read, not changed; see <see cref="TimePickerElement.ReadOnly"/>.</summary>
    public static TimePickerElement ReadOnly(this TimePickerElement el, bool value = true) { el.ReadOnly = value; return el; }
    /// <summary>The colour can be read, not changed; see <see cref="ColorPickerElement.ReadOnly"/>.</summary>
    public static ColorPickerElement ReadOnly(this ColorPickerElement el, bool value = true) { el.ReadOnly = value; return el; }
    /// <summary>A reusable look for this field, laid over the theme's; see <see cref="DropdownStyle"/>.</summary>
    public static DropdownElement Style(this DropdownElement el, DropdownStyle? style) { el.Style = style; return el; }
    /// <inheritdoc cref="Style(DropdownElement, DropdownStyle?)"/>
    public static NumericUpDownElement Style(this NumericUpDownElement el, DropdownStyle? style) { el.Style = style; return el; }
    /// <inheritdoc cref="Style(DropdownElement, DropdownStyle?)"/>
    public static DatePickerElement Style(this DatePickerElement el, DropdownStyle? style) { el.Style = style; return el; }
    /// <inheritdoc cref="Style(DropdownElement, DropdownStyle?)"/>
    public static TimePickerElement Style(this TimePickerElement el, DropdownStyle? style) { el.Style = style; return el; }
    /// <inheritdoc cref="Style(DropdownElement, DropdownStyle?)"/>
    public static ColorPickerElement Style(this ColorPickerElement el, DropdownStyle? style) { el.Style = style; return el; }

    /// <inheritdoc cref="Style(DropdownElement, DropdownStyle?)"/>
    public static MultiSelectElement Style(this MultiSelectElement el, DropdownStyle? style) { el.Style = style; return el; }
    /// <summary>The closed field's words for what is chosen; see <see cref="MultiSelectElement.Summary"/>.</summary>
    public static MultiSelectElement Summarize(this MultiSelectElement el, Func<IReadOnlyList<int>, string>? summary) { el.Summary = summary; return el; }

    // ──── The colour pickers ────
    /// <summary>The colour can be see-through; see <see cref="ColorPanelElement.AllowAlpha"/>.</summary>
    public static ColorPickerElement AllowAlpha(this ColorPickerElement el, bool value = true) { el.AllowAlpha = value; return el; }
    /// <inheritdoc cref="AllowAlpha(ColorPickerElement, bool)"/>
    public static ColorPanelElement AllowAlpha(this ColorPanelElement el, bool value = true) { el.AllowAlpha = value; return el; }

    // ──── Slider properties ────
    public static SliderElement Value(this SliderElement el, double value) { el.Value = value; return el; }
    public static SliderElement Range(this SliderElement el, double min, double max) { el.Minimum = min; el.Maximum = max; return el; }
    public static SliderElement Step(this SliderElement el, double step) { el.Step = step; return el; }
    public static SliderElement OnValueChanged(this SliderElement el, Action<double> handler) { el.OnChanged = handler; return el; }

    // ──── RangeSlider properties ────
    public static RangeSliderElement Range(this RangeSliderElement el, double min, double max) { el.Minimum = min; el.Maximum = max; return el; }
    public static RangeSliderElement Step(this RangeSliderElement el, double step) { el.Step = step; return el; }
    /// <summary>How near the handles come to each other; see <see cref="RangeSliderElement.MinimumGap"/>.</summary>
    public static RangeSliderElement MinimumGap(this RangeSliderElement el, double gap) { el.MinimumGap = gap; return el; }
    /// <summary>What a screen reader calls the handles, in place of "Minimum" and "Maximum".</summary>
    public static RangeSliderElement HandleNames(this RangeSliderElement el, string low, string high) { el.LowName = low; el.HighName = high; return el; }
    public static RangeSliderElement OnValueChanged(this RangeSliderElement el, Action<double, double> handler) { el.OnChanged = handler; return el; }

    // ──── Segmented properties ────
    /// <summary>This switch's own look, laid over the theme's; see <see cref="SegmentedStyle"/>.</summary>
    public static SegmentedElement Style(this SegmentedElement el, SegmentedStyle? style) { el.Style = style; return el; }

    // ──── RadioButton properties ────
    public static T OnRadioChanged<T>(this T el, Action<bool> handler) where T : RadioButtonElement { el.OnChanged = handler; return el; }

    // ButtonElement
    public static T Variant<T>(this T el, ButtonVariant variant) where T : ButtonElement { el.Variant = variant; return el; }
    /// <summary>A reusable look for this button, layered over its variant's; see <see cref="ButtonStyle"/>.</summary>
    public static T Style<T>(this T el, ButtonStyle? style) where T : ButtonElement { el.Style = style; return el; }

    // ──── ToggleButton properties ────
    public static ToggleButtonElement OnToggled(this ToggleButtonElement el, Action<bool> handler) { el.OnChanged = handler; return el; }
    /// <summary>The variant the button is drawn in while it is on; see <see cref="ToggleButtonElement.VariantWhenOn"/>.</summary>
    public static ToggleButtonElement WhenOn(this ToggleButtonElement el, ButtonVariant variant) { el.VariantWhenOn = variant; return el; }
    /// <summary>What is different while the button is on; see <see cref="ToggleButtonElement.StyleWhenOn"/>.</summary>
    public static ToggleButtonElement WhenOn(this ToggleButtonElement el, ButtonStyle? style) { el.StyleWhenOn = style; return el; }


    // ──── Enabled ────
    /// <summary>Off (false): the element and everything in it takes no input, is passed by Tab, dimmed and
    /// told to readers as unavailable; its tooltip still shows. See <see cref="Element.IsEnabled"/>.</summary>
    public static T Enabled<T>(this T el, bool enabled = true) where T : Element { el.IsEnabled = enabled; return el; }

    // ──── Identity ────
    /// <summary>
    /// A developer-facing label for this element. It shows in the inspector as
    /// <c>#name</c>, in frame traces, and — only when nothing better exists — as the
    /// element's accessible name. Nothing looks elements up by it, so duplicates are
    /// fine; a repeated construct naming every instance the same reads correctly.
    /// Use <see cref="AutomationId"/> instead for something selectors resolve.
    /// </summary>
    public static T Name<T>(this T el, string name) where T : Element { el.Name = name; return el; }

    // ──── Accessibility ────
    public static T AccessibleRole<T>(this T el, AccessibilityRole role) where T : Element { el.Role = role; return el; }
    public static T AccessibleName<T>(this T el, string name) where T : Element { el.AccessibleName = name; return el; }
    public static T AccessibleDescription<T>(this T el, string desc) where T : Element { el.AccessibleDescription = desc; return el; }
    /// <summary>
    /// Makes the element a heading of <paramref name="level"/>, 1 for the page's title down to 9: a
    /// screen reader says so and moves between headings. It changes nothing drawn. See
    /// <see cref="Element.HeadingLevel"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is less than 0 or more than
    /// 9; 0 is no heading.</exception>
    public static T Heading<T>(this T el, int level) where T : Element { el.HeadingLevel = level; return el; }
    /// <summary>The language of the element's words and of everything inside it, as a tag ("fr", "pt-BR"),
    /// where it is not the app's: a screen reader can then speak it as it is spoken. See
    /// <see cref="Element.Language"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is no language tag ("fr_FR").</exception>
    public static T Language<T>(this T el, string? tag) where T : Element { el.Language = tag; return el; }
    public static T AutomationId<T>(this T el, string id) where T : Element { el.AutomationId = id; return el; }
    public static T AccessibleExpanded<T>(this T el, bool expanded) where T : Element { el.AccessibleExpanded = expanded; return el; }
    /// <summary>Selected or not, for one of a set — a tab; see <see cref="Element.AccessibleSelected"/>.</summary>
    public static T AccessibleSelected<T>(this T el, bool selected) where T : Element { el.AccessibleSelected = selected; return el; }
    /// <summary>Enabled or not, as assistive technology reads it — a custom button drawn disabled;
    /// see <see cref="Element.AccessibleEnabled"/>. It changes only what a reader reads and can do.</summary>
    public static T AccessibleEnabled<T>(this T el, bool enabled) where T : Element { el.AccessibleEnabled = enabled; return el; }
    /// <summary>A field that has to be filled in, as a screen reader says it; see
    /// <see cref="Element.AccessibleRequired"/>. It checks nothing and draws nothing.</summary>
    public static T AccessibleRequired<T>(this T el, bool required = true) where T : Element { el.AccessibleRequired = required; return el; }
    /// <summary>What is wrong with what the field holds, as a screen reader says it, or null when nothing
    /// is; see <see cref="Element.AccessibleError"/>. It draws nothing.</summary>
    public static T AccessibleError<T>(this T el, string? error) where T : Element { el.AccessibleError = error; return el; }

    // ──── Events ────
    /// <summary>Hears the clicks that reach this element, its descendants' too. On a box it is the mouse's
    /// alone, though a screen reader is told of a button: for a box that acts as one use
    /// <see cref="Pressable{T}(T, Action)"/>.</summary>
    public static T OnClick<T>(this T el, Action<ClickEvent> handler) where T : Element { el.On(handler); return el; }

    /// <summary>
    /// Makes a box a button: a click, Enter or Space on it runs <paramref name="action"/>, Tab stops at
    /// it, it wears the focus ring and the hand cursor, and a screen reader is told it is a button, named
    /// by the text in it. For a card, a chip or a row that <see cref="ButtonElement"/>'s look does not
    /// fit; with nothing but a glyph in it, give it an <c>AccessibleName</c>.
    /// <para>In a list that takes the arrow keys itself, leave the rows to <c>OnClick</c>, or each is a Tab
    /// stop of its own. docs/FOCUS.md, "A box that is a button".</para>
    /// </summary>
    public static T Pressable<T>(this T el, Action action) where T : BoxElement => el.Pressable(_ => action());

    /// <summary><see cref="Pressable{T}(T, Action)"/>, with the click: its modifiers, and its place, which for a key is
    /// just under the box's bottom left corner, where a menu it opens belongs.</summary>
    public static T Pressable<T>(this T el, Action<ClickEvent> action) where T : BoxElement
    {
        el.On(action);
        el.IsFocusable = true;
        el.Inherited.Cursor ??= CursorType.Pointer;
        el.OnPassive(PressOnKey);
        return el;
    }

    /// <summary>One handler for every pressable box, which reads the box it is on from the event: one that
    /// closed over the box would press the build's copy, not the one on screen. Passive, as an arrow on a
    /// focused chip that moves nothing would draw a frame of the same pixels.</summary>
    private static readonly Action<KeyDownEvent> PressOnKey = static e =>
    {
        // Its own keys: one pressed on a button inside it is that button's.
        if (e.Handled || !ReferenceEquals(e.Target, e.CurrentTarget) || e.CurrentTarget is not BoxElement box
            || e.Key is not (KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Space)
            || (e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return;
        var bounds = box.WindowBorderBox;
        EventDispatcher.DispatchDirect(new ClickEvent { Position = new Point(bounds.X, bounds.Bottom) }, box);
        e.Handled = true;
        e.StopPropagation = true;
        // The frame that a handler's click gets, which may have changed something without marking it.
        box.MarkPaintDirty();
    };
    public static T OnPointerDown<T>(this T el, Action<PointerDownEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnPointerUp<T>(this T el, Action<PointerUpEvent> handler) where T : Element { el.On(handler); return el; }
    /// <summary>The press ended without a release (the system took the touch, or a gesture
    /// claimed it): undo what the press started. No PointerUp or Click follows.</summary>
    public static T OnPointerCancel<T>(this T el, Action<PointerCancelEvent> handler) where T : Element { el.On(handler); return el; }

    /// <summary>A finger held still on this element, or inside it, for the long-press time. No
    /// click follows, and the window opens no context menu and shows no tooltip for it: the
    /// handler is the long press's meaning (docs/design/GESTURES.md §4).</summary>
    public static T OnLongPress<T>(this T el, Action<LongPressEvent> handler) where T : Element { el.On(handler); return el; }

    /// <summary>
    /// Lets a finger that lands on this element, or inside it, drag it along <paramref name="axis"/>:
    /// once the finger moves past the touch slop mostly along that axis, and no element inside this
    /// one took it first, the press is cancelled and the finger's moves come here as
    /// <paramref name="update"/>s until it lifts (<paramref name="end"/>, with the velocity). For
    /// swipe-to-dismiss, a carousel, pull-to-refresh. The mouse is unaffected.
    /// </summary>
    public static T OnPan<T>(this T el, PanAxis axis,
        Action<PanStartEvent>? start, Action<PanUpdateEvent> update, Action<PanEndEvent>? end) where T : Element
    {
        el.On(PanAxisAnswers[(int)axis]);
        if (start is not null) el.On(start);
        el.On(update);
        if (end is not null) el.On(end);
        return el;
    }
    // OnPan's answer to the window's question, one for each axis: a lambda that captured the axis
    // made a closure and a delegate at every call, which a build makes again each time.
    private static readonly Action<PanAxisQuery>[] PanAxisAnswers =
    [
        static q => q.Axis ??= PanAxis.Horizontal,
        static q => q.Axis ??= PanAxis.Vertical,
        static q => q.Axis ??= PanAxis.Both,
    ];

    public static T OnPointerEnter<T>(this T el, Action<PointerEnterEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnPointerLeave<T>(this T el, Action<PointerLeaveEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnScroll<T>(this T el, Action<ScrollEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnKeyDown<T>(this T el, Action<KeyDownEvent> handler) where T : Element { el.On(handler); return el; }
    /// <summary>Typed text, bubbling from the focused element; it arrives only while text input is
    /// armed (<see cref="Element.AcceptsTextInput"/>).</summary>
    public static T OnTextInput<T>(this T el, Action<TextInputEvent> handler) where T : Element { el.On(handler); return el; }
    /// <summary>The input method's composition so far, bubbling from the focused element; "" when it ends.</summary>
    public static T OnTextEditing<T>(this T el, Action<TextEditingEvent> handler) where T : Element { el.On(handler); return el; }
    /// <summary>Runs <paramref name="handler"/> after a frame's layout when this element's box changed,
    /// and after its first layout; what it changes is laid out in the same frame. See
    /// <see cref="LayoutChangedEvent"/>.</summary>
    public static T OnLayoutChanged<T>(this T el, Action<LayoutChangedEvent> handler) where T : Element { el.On(handler); return el; }

    // ──── Text input ────
    /// <summary>Asks for the platform's text input while the keys go to this element or anything
    /// inside it; see <see cref="Element.AcceptsTextInput"/>. Null asks for nothing.</summary>
    public static T AcceptsTextInput<T>(this T el, TextInputKind? kind = TextInputKind.Text) where T : Element { el.AcceptsTextInput = kind; return el; }
    /// <summary>Where the input method's candidate window goes; see <see cref="Element.TextInputArea"/>.</summary>
    public static T TextInputArea<T>(this T el, Rect? area) where T : Element { el.TextInputArea = area; return el; }

    // ──── Visual ────
    public static T Opacity<T>(this T el, float opacity) where T : Element { el.Opacity = opacity; return el; }
    public static T ZIndex<T>(this T el, int zIndex) where T : Element { el.Position.ZIndex = zIndex; return el; }

    // ──── Interaction states ──── (declarative overrides re-applied on hover/press/focus)
    public static T OnHover<T>(this T el, Action<T> style) where T : Element { el.AddHoverStyle(e => style((T)e)); return el; }
    public static T OnPressed<T>(this T el, Action<T> style) where T : Element { el.AddPressedStyle(e => style((T)e)); return el; }
    public static T OnFocus<T>(this T el, Action<T> style) where T : Element { el.AddFocusStyle(e => style((T)e)); return el; }
    /// <summary>Animates changes to <paramref name="property"/> (e.g. from a hover override) over <paramref name="ms"/> milliseconds.</summary>
    public static T Transition<T>(this T el, Animation.TransitionProperty property, float ms = 150f, Func<float, float>? easing = null) where T : Element
    {
        el.AddTransition(property, ms / 1000f, easing ?? Animation.Easing.EaseOutCubic);
        return el;
    }
    /// <summary>The animation the element comes with, <c>Motion.Fade(0.12f)</c>; see <see cref="Element.Enter"/>.</summary>
    public static T Enter<T>(this T el, Animation.Motion motion) where T : Element { el.Enter = motion; return el; }
    /// <summary>The animation the element goes with, once it is out of the tree; see <see cref="Element.Exit"/>.</summary>
    public static T Exit<T>(this T el, Animation.Motion motion) where T : Element { el.Exit = motion; return el; }

    // ──── Transform ──── (rotate/scale/translate pivot on the element's center; helpers merge)
    public static T Transform<T>(this T el, Transform2D transform) where T : Element { el.Transform = transform; return el; }
    public static T Rotate<T>(this T el, float degrees) where T : Element { el.Transform = (el.Transform ?? Transform2D.Identity) with { RotationDegrees = degrees }; return el; }
    public static T Scale<T>(this T el, float scale) where T : Element { el.Transform = (el.Transform ?? Transform2D.Identity) with { ScaleX = scale, ScaleY = scale }; return el; }
    public static T Scale<T>(this T el, float scaleX, float scaleY) where T : Element { el.Transform = (el.Transform ?? Transform2D.Identity) with { ScaleX = scaleX, ScaleY = scaleY }; return el; }
    public static T TranslateBy<T>(this T el, float dx, float dy) where T : Element { el.Transform = (el.Transform ?? Transform2D.Identity) with { TranslateX = dx, TranslateY = dy }; return el; }

    // ──── Drag & Drop ────
    public static T Draggable<T>(this T el, bool draggable = true) where T : Element { el.Draggable = draggable; return el; }
    public static T WindowDrag<T>(this T el, bool isDragRegion = true) where T : Element { el.IsWindowDragRegion = isDragRegion; return el; }

    /// <summary>Marks this element as the window's maximize/restore button so the
    /// Windows custom frame reports HTMAXBUTTON there — enabling the Windows 11
    /// Snap Layouts flyout on hover. No effect off Windows.</summary>
    public static T WindowMaximizeButton<T>(this T el, bool isMaximizeButton = true) where T : Element { el.IsWindowMaximizeButton = isMaximizeButton; return el; }
    public static T OnDragStart<T>(this T el, Action<DragStartEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnDragEnter<T>(this T el, Action<DragEnterEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnDragLeave<T>(this T el, Action<DragLeaveEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnDragOver<T>(this T el, Action<DragOverEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnDrop<T>(this T el, Action<DropEvent> handler) where T : Element { el.On(handler); return el; }
    public static T OnDragEnd<T>(this T el, Action<DragEndEvent> handler) where T : Element { el.On(handler); return el; }

    // ──── Grid container ────
    public static T RowGap<T>(this T el, float gap) where T : Element { el.Grid.RowGap = gap; el.Flex.RowGap = gap; return el; }
    public static T ColumnGap<T>(this T el, float gap) where T : Element { el.Grid.ColumnGap = gap; el.Flex.ColumnGap = gap; return el; }
    public static T JustifyItems<T>(this T el, JustifyItems items) where T : Element { el.Grid.JustifyItems = items; return el; }

    // ──── Grid item placement ────
    public static T GridRow<T>(this T el, int row) where T : Element { el.GridItem.Row = row; return el; }
    public static T GridColumn<T>(this T el, int col) where T : Element { el.GridItem.Column = col; return el; }
    public static T GridCell<T>(this T el, int row, int col) where T : Element { el.GridItem.Row = row; el.GridItem.Column = col; return el; }
    public static T JustifySelf<T>(this T el, JustifySelf self) where T : Element { el.GridItem.JustifySelf = self; return el; }

    // ──── VirtualList properties ────
    public static VirtualListElement<T> ItemHeight<T>(this VirtualListElement<T> el, float height) { el.ItemHeight = height; return el; }

    /// <summary>Per-row height for a list whose rows differ in size; see <see cref="VirtualListElement{T}.ItemHeightFor"/>.
    /// Named unlike the property it sets: a same-named extension would be unreachable, because
    /// <c>list.ItemHeightFor(f)</c> binds to invoking the delegate property instead.</summary>
    public static VirtualListElement<T> RowHeights<T>(this VirtualListElement<T> el, Func<T, int, float>? height) { el.ItemHeightFor = height; return el; }

    /// <summary>The rows the list holds at the top while their section scrolls under them, each until
    /// the next pushes it off; see <see cref="VirtualListElement{T}.StickyRowFor"/>.</summary>
    public static VirtualListElement<T> StickyRows<T>(this VirtualListElement<T> el, Func<T, int, bool>? sticky) { el.StickyRowFor = sticky; return el; }
    public static VirtualListElement<T> Items<T>(this VirtualListElement<T> el, IReadOnlyList<T> items) { el.Items = items; return el; }

    /// <summary>Sets <see cref="VirtualListElement{T}.Flow"/> and <see cref="VirtualListElement{T}.ColumnWidth"/>. In
    /// columns it also shows the horizontal bar, hides the vertical one and turns the vertical wheel sideways, as
    /// <c>ScrollView.Horizontal()</c> does; in rows it sets those back. Size the list from its parent: its cells never size it.</summary>
    public static VirtualListElement<T> Flow<T>(this VirtualListElement<T> el, ListFlow flow, float columnWidth = 200f)
    {
        el.Flow = flow;
        el.ColumnWidth = columnWidth;
        bool columns = flow == ListFlow.Columns;
        el.ShowScrollbarX = columns;
        el.ShowScrollbarY = !columns;
        el.VerticalWheelScrollsSideways = columns;
        return el;
    }

    /// <summary>Sets <see cref="VirtualListElement{T}.RowWidth"/>, and shows the horizontal bar when it is above 0.</summary>
    public static VirtualListElement<T> RowWidth<T>(this VirtualListElement<T> el, float width) { el.RowWidth = width; el.ShowScrollbarX = width > 0; return el; }

    /// <summary>Sets <see cref="VirtualListElement{T}.Header"/>: a header held above the rows, as wide as
    /// a row, scrolled sideways with them and never down. Rows only.</summary>
    public static VirtualListElement<T> Header<T>(this VirtualListElement<T> el, Element? header) { el.Header = header; return el; }
    public static VirtualListElement<T> RenderWith<T>(this VirtualListElement<T> el, Func<T, Element> template) { el.ItemTemplate = template; return el; }

    /// <summary>Rows made from their item and whether it is selected, and from nothing else: a
    /// rebuild keeps every realized row whose item and selected state are unchanged, and each
    /// unchanged item's accessible label. Anything else a row or a label shows needs
    /// <see cref="VirtualListElement{T}.InvalidateRows"/> when it changes; see
    /// <see cref="VirtualListElement{T}.ItemRowTemplate"/>.</summary>
    public static VirtualListElement<T> RenderWith<T>(this VirtualListElement<T> el, Func<T, bool, Element> template) { el.ItemRowTemplate = template; return el; }

    /// <summary>Names each item for assistive technology, off-screen ones included. On item rows
    /// (<c>.RenderWith((item, selected) => …)</c>) the list keeps each item's label while the
    /// item is equal and this is the same delegate (a lambda that captures nothing, or one kept
    /// in a field); see <see cref="VirtualListElement{T}.AccessibleLabel"/>.</summary>
    public static VirtualListElement<T> AccessibleItemLabel<T>(this VirtualListElement<T> el, Func<T, string?> label) { el.AccessibleLabel = label; return el; }
    public static VirtualListElement<T> OnActivateItem<T>(this VirtualListElement<T> el, Action<T> handler) { el.OnItemActivate = handler; return el; }
    public static VirtualListElement<T> SelectedIndex<T>(this VirtualListElement<T> el, int index) { el.SelectedIndex = index; return el; }

    /// <summary>The list draws the selection itself, under each selected row on screen: this
    /// fill, corner radius and (optional) uniform border, at the row's box, as a box would draw
    /// them. Rows are then made unselected (<c>selected = false</c>), so a selection move makes no
    /// row again; see <see cref="VirtualListElement{T}.SelectionHighlight"/>. For a border whose
    /// width differs by side, pass a <see cref="RowHighlight"/> with
    /// <see cref="RowHighlight.BorderThickness"/> set.</summary>
    public static VirtualListElement<T> SelectionHighlight<T>(this VirtualListElement<T> el, Color background,
        float cornerRadius = 0f, Color borderColor = default, float borderWidth = 0f)
    {
        el.SelectionHighlight = new RowHighlight(background, new CornerRadius(cornerRadius), borderColor, borderWidth);
        return el;
    }

    /// <summary>The list draws the selection as <paramref name="highlight"/> says, or leaves it to
    /// the rows when it is null; see <see cref="VirtualListElement{T}.SelectionHighlight"/>.</summary>
    public static VirtualListElement<T> SelectionHighlight<T>(this VirtualListElement<T> el, RowHighlight? highlight) { el.SelectionHighlight = highlight; return el; }

    /// <summary>The list draws a tint under the unselected row the pointer is on, as
    /// <see cref="SelectionHighlight{T}(VirtualListElement{T}, Color, float, Color, float)"/> draws
    /// the selection; see <see cref="VirtualListElement{T}.HoverHighlight"/>. With
    /// <paramref name="rows"/>, only under the rows it is true for
    /// (<see cref="VirtualListElement{T}.HoverRowFor"/>).</summary>
    public static VirtualListElement<T> HoverHighlight<T>(this VirtualListElement<T> el, Color background, float cornerRadius = 0f,
        Func<T, int, bool>? rows = null)
    {
        el.HoverHighlight = new RowHighlight(background, new CornerRadius(cornerRadius));
        el.HoverRowFor = rows;
        return el;
    }

    /// <summary>The list holds <paramref name="overlay"/> over the selected row, against its end,
    /// so what only that row shows moves with the selection and no row is made for it; see
    /// <see cref="VirtualListElement{T}.SelectionOverlay"/>.</summary>
    public static VirtualListElement<T> SelectionOverlay<T>(this VirtualListElement<T> el, Element? overlay) { el.SelectionOverlay = overlay; return el; }
    /// <summary>Sets <see cref="VirtualListElement{T}.CurrentIndex"/>: the item the keyboard is on, apart from the selection.</summary>
    public static VirtualListElement<T> CurrentIndex<T>(this VirtualListElement<T> el, int index) { el.CurrentIndex = index; return el; }

    /// <summary>Sets <see cref="VirtualListElement{T}.ItemStateTemplate"/>: rows made from their item and whether it is
    /// selected and current, and from nothing else, so the list keeps them and a cursor move makes two.</summary>
    public static VirtualListElement<T> RenderWithState<T>(this VirtualListElement<T> el, Func<T, ListItemState, Element> template) { el.ItemStateTemplate = template; return el; }
    public static VirtualListElement<T> CanSelectMultiple<T>(this VirtualListElement<T> el, bool value = true) { el.CanSelectMultiple = value; return el; }
    /// <summary>A reader is told the focus is on the current item (<see cref="VirtualListElement{T}.CurrentIndex"/>,
    /// else the selected one) while the nearest focusable element
    /// above the list holds it (a pane that walks the list's cursor); see
    /// <see cref="VirtualListElement{T}.TakesAncestorFocus"/>.</summary>
    public static VirtualListElement<T> TakesAncestorFocus<T>(this VirtualListElement<T> el, bool value = true) { el.TakesAncestorFocus = value; return el; }
    public static VirtualListElement<T> OnSelectionChanged<T>(this VirtualListElement<T> el, Action<IReadOnlyList<int>> handler) { el.OnSelectionChanged = handler; return el; }
    /// <summary>Let the focused list scroll itself with Up/Down/Page/Home/End.
    /// Chorded keys (Shift/Ctrl/Alt/Super) still bubble to the app.</summary>
    public static VirtualListElement<T> KeyboardScroll<T>(this VirtualListElement<T> el, bool enabled = true) { el.KeyboardScrollEnabled = enabled; return el; }
    /// <summary>Sets <see cref="VirtualListElement{T}.SidewaysKeys"/>: the keys that move wide rows
    /// sideways, Left/Right or Shift+Left/Right.</summary>
    public static VirtualListElement<T> SidewaysKeys<T>(this VirtualListElement<T> el, SidewaysKeys keys) { el.SidewaysKeys = keys; return el; }
    /// <summary>Sets <see cref="VirtualListElement{T}.PansSideways"/>: a finger moves wide rows
    /// sideways, one way per swipe.</summary>
    public static VirtualListElement<T> PansSideways<T>(this VirtualListElement<T> el, bool value = true) { el.PansSideways = value; return el; }

    // ──── Tooltip ────
    public static T Tooltip<T>(this T el, string text) where T : Element { el.TooltipText = text; return el; }

    // ──── Context Menu ────
    public static T ContextMenu<T>(this T el, Func<IReadOnlyList<ContextMenuItem>> itemsProvider) where T : Element { el.ContextMenuItems = itemsProvider; return el; }
    public static T ContextMenu<T>(this T el, IReadOnlyList<ContextMenuItem> items) where T : Element { el.ContextMenuItems = () => items; return el; }

    // ──── Children ────
    public static T Children<T>(this T el, params Element[] children) where T : Element
    {
        el.ReplaceChildren(children);
        return el;
    }
}
