using HultUI.Core.Accessibility;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A form's field, <see cref="Builders.Field.New(string, Element, string?, int)"/>: a label over a control,
/// and under it what is wrong and a hint. What it draws and what a screen reader is told come from the same
/// call, so they cannot differ.
/// </summary>
/// <remarks>
/// <para>The label is the control's accessible name, and a click on it focuses the control (a check box, radio
/// button or switch is clicked). <see cref="Required"/> draws a star and says "required".
/// <see cref="Error"/> draws an outline, a sign and the message, and makes the control invalid with that
/// message. <see cref="Hint"/> is the control's description, unless it has one of its own.</para>
/// <para>An error that is new while the focus is elsewhere, on a control the user has been in, is announced.
/// While the control has the focus the reader says it itself.</para>
/// <para>The look is <see cref="FieldTheme"/>.</para>
/// </remarks>
public sealed class FieldElement : BoxElement
{
    private readonly FieldLink _link = new();
    private readonly Element _control;
    private readonly TextElement? _label;
    private readonly BoxElement _head = new();
    private readonly TextElement _star = TextElement.New("*");
    private readonly BoxElement _errorRow = new();
    private readonly ToastMarkElement _errorMark = new();
    private readonly TextElement _errorText = TextElement.New("");
    private readonly TextElement _hintText = TextElement.New("");
    private string? _error, _hint;
    private bool _required;
    private Color _errorColor = Theme.Light.ErrorColor;
    private float _outlineWidth;
    private CornerRadius _dropdownCorners;

    /// <param name="label">The label, or null for a control that says its own, as a check box does.</param>
    /// <param name="content">What stands under the label.</param>
    /// <param name="control">The control in <paramref name="content"/>, or the content itself.</param>
    internal FieldElement(string? label, Element content, Element control)
    {
        _control = control;
        _control.SetFieldLink(_link);
        // Several controls under one label, such as radio buttons, are a group with that name.
        if (label is not null && AccessibilityTreeBuilder.ResolveRole(control) == AccessibilityRole.None)
            control.Role = AccessibilityRole.Group;

        Flex.Direction = FlexDirection.Column;
        _head.Flex.Direction = FlexDirection.Row;
        _head.Flex.ColumnGap = StarGap;
        _head.Key = "field-head";
        // A reader hears "required" from the control.
        _star.AccessibilityHidden = true;
        _star.Key = "field-star";
        if (label is null)
        {
            _head.Flex.AlignItems = AlignItems.Center;
            _head.AddChild(content);
            AddChild(_head);
        }
        else
        {
            _label = TextElement.New(label).LabelFor(_link);
            _head.AddChild(_label);
            AddChild(_head);
            AddChild(content);
        }

        _errorRow.Flex.Direction = FlexDirection.Row;
        _errorRow.Flex.ColumnGap = StarGap;
        _errorRow.Key = "field-error";
        _errorText.Flex.FlexShrink = 1;
        _errorRow.AddChild(_errorMark);
        _errorRow.AddChild(_errorText);
        _hintText.Key = "field-hint";
    }

    private const float StarGap = 4f;

    // Its gap is the theme's (compared on a themed twin); what else it shows is in its children.
    private protected override bool PatchMarksOwnLayout => true;
    private protected override bool PatchThemesTwin => true;

    // In a field on screen, the one there: a rebuild may have put another kind of control in.
    private Element Control => _link.Target as Element ?? _control;

    /// <summary>The control has to be filled in: a star after the label, which readers hear as "required".</summary>
    public FieldElement Required(bool required = true)
    {
        Control.AccessibleRequired = required;
        if (_required == required) return this;
        _required = required;
        Drop(_head, "field-star");
        if (required) _head.AddChild(_star);
        return this;
    }

    /// <summary>What is wrong with the value, shown under the control and told to readers; null or an empty
    /// text for nothing. Say what to do: "Enter five digits."</summary>
    public FieldElement Error(string? message)
    {
        if (message is { Length: 0 }) message = null;
        Control.AccessibleError = message;
        if (_error == message) return this;
        _error = message;
        _errorText.Content = message ?? "";
        ArrangeBelow();
        TellNewError(Control, Control);
        return this;
    }

    /// <summary>Help with the value, always shown, under the control: "Used only to sign in."</summary>
    public FieldElement Hint(string? text)
    {
        if (text is { Length: 0 }) text = null;
        if (_hint == text) return this;
        if (Control.AccessibleDescription is null || Control.AccessibleDescription == _hint)
            Control.AccessibleDescription = text;
        _hint = text;
        _hintText.Content = text ?? "";
        ArrangeBelow();
        return this;
    }

    private void ArrangeBelow()
    {
        Drop(this, "field-error");
        Drop(this, "field-hint");
        if (_error is not null) AddChild(_errorRow);
        if (_hint is not null) AddChild(_hintText);
    }

    /// <summary>Takes a part away, which may be one a rebuild put there and not this one's own.</summary>
    private static void Drop(Element from, string part)
    {
        for (int i = from.Children.Count - 1; i >= 0; i--)
            if (from.Children[i].Key == part) from.RemoveChild(from.Children[i]);
    }

    /// <summary>Announces an error that is new, unless the user is in the control, where a reader says it
    /// itself, or has not been there yet.</summary>
    /// <param name="named">What to name it by: at a rebuild the new build's control.</param>
    private void TellNewError(Element? control, Element named)
    {
        if (_error is not null && _link.Left && control is { IsMounted: true, IsFocused: false })
            Announce(HultUIStrings.Current.FieldError(AccessibilityTreeBuilder.ResolveName(named) ?? "", _error));
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        var t = theme.Field;
        if (FlexRead.RowGap != t.Gap)
        {
            Flex.RowGap = t.Gap;
            MarkLayoutDirty();
        }
        _errorColor = t.Error ?? theme.ErrorColor;
        _outlineWidth = t.OutlineWidth;
        _dropdownCorners = new CornerRadius(theme.Dropdown.CornerRadius);
        // The parts on screen, which after a rebuild are not this build's own.
        foreach (var part in Children)
        {
            if (part.Key is "field-head") foreach (var child in part.Children)
            {
                if (child.Key is "field-star") Style(child, _errorColor, t.LabelFontSize, t.LabelFontWeight);
                else if (child is TextElement && child.Semantics?.LabelFor is FieldLink) Style(child, t.Label ?? theme.TextColor, t.LabelFontSize, t.LabelFontWeight);
            }
            else if (part.Key is "field-error") foreach (var child in part.Children)
            {
                if (child is ToastMarkElement mark) mark.Set(ToastSeverity.Warning, t.MessageFontSize + 2f, _errorColor, ColorContrast.TextOn(_errorColor));
                else Style(child, _errorColor, t.MessageFontSize, FontWeight.Regular);
            }
            else if (part.Key is "field-hint") Style(part, t.Hint ?? theme.Secondary, t.MessageFontSize, FontWeight.Regular);
        }

        static void Style(Element text, Color color, float size, FontWeight weight)
        {
            text.Inherited.TextColor = color;
            text.Inherited.FontSize = size;
            text.Inherited.FontWeight = weight;
            text.MarkStyleDirty();
        }
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not FieldElement s || ReferenceEquals(s, this)) return;
        var live = _link.Target as Element;   // until the children are patched it points at the build's copy
        // The link stays this one's, or a reader is told of a new label at every rebuild.
        s._control.SetFieldLink(_link);
        s._label?.LabelFor(_link);
        _required = s._required;
        _hint = s._hint;
        if (_error == s._error) return;
        _error = s._error;
        MarkPaintDirty();   // the outline
        TellNewError(live, s._control);
    }

    // ──── The outline round a control with an error ────

    /// <summary>The control's own edge, or null for one that has none (a check box, a slider, a group).</summary>
    private (Rect Box, CornerRadius Corners)? Edge() => _error is null || _outlineWidth <= 0 ? null : _link.Target switch
    {
        BoxElement box and (TextInputElement or TextAreaElement or RichTextEditorElement) => (box.Layout.AbsoluteBorderBox, box.CornerRadius),
        Element field and (DropdownElement or NumericUpDownElement or DatePickerElement or TimePickerElement) => (field.Layout.AbsoluteBorderBox, _dropdownCorners),
        _ => null,
    };

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        // Outside the control's own edge, so its border still shows the focus.
        if (Edge() is var (box, corners))
            ctx.DrawRoundedRect(box.Inflate(new Thickness(_outlineWidth)), corners.Inflate(_outlineWidth), Color.Transparent,
                _errorColor, new Thickness(_outlineWidth));
    }

    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var bounds = base.PaintBounds(ctx);
        return Edge() is var (box, _) && bounds is { } b ? b.Union(box.Inflate(new Thickness(_outlineWidth))) : bounds;
    }
}

/// <summary>What ties a <see cref="FieldElement"/>'s label to its control: a ref of the field's own, which
/// stays the same as the app builds the field again.</summary>
internal sealed class FieldLink : IRef
{
    public object? Target { get; private set; }
    public TextElement? Label { get; set; }

    /// <summary>The control has had the focus, and lost it.</summary>
    public bool Left { get; set; }

    public void SetTarget(object target) => Target = target;
}
