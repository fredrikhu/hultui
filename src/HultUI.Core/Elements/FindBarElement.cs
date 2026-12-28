using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// The row <see cref="Builders.FindBar.Build"/> returns. It exists to put
/// <see cref="FindBarTheme"/> on itself and its parts each style pass, the way every themed
/// control takes its theme — a builder runs before any theme is known.
/// </summary>
/// <remarks>
/// The parts are found by their automation ids rather than held: a rebuild patches the live bar
/// from a fresh one, and a reference to a part would go on naming the fresh bar's part, which is
/// thrown away. The state the theme depends on is copied across in <see cref="PatchFrom"/>.
///
/// <para>A bar too narrow for its parts, with the field at its least, puts them on more rows than
/// one: the field and the count, then the buttons. The buttons ran out of the window before, the
/// close button first.</para>
/// </remarks>
public sealed class FindBarElement : BoxElement
{
    internal bool StatusIsBad { get; set; }
    internal bool MatchCase { get; set; }
    internal bool UseRegex { get; set; }

    /// <summary>The empty part between the count and the buttons, which takes the room left over. As
    /// wide as the bar it breaks the row there.</summary>
    internal const string SpacerId = "find-spacer";

    /// <summary>Between the rows; the spacer is a row too, of no height.</summary>
    private const float RowsGap = 2f;

    private float _fieldWidth, _fieldLeast;

    /// <summary>Whether its parts are on more rows than one.</summary>
    internal bool InRows { get; private set; }

    public FindBarElement() => OnOwn<LayoutChangedEvent>(_ => FitRow());

    /// <summary>Has the bar look again when a part takes another width, which need not change the
    /// bar's own box. Called once its parts are in it.</summary>
    internal void WatchParts()
    {
        foreach (var part in Children)
            if (part.AutomationId is "find-status" or "find-close")
                part.OnOwn<LayoutChangedEvent>(_ => (part.Parent as FindBarElement)?.FitRow());
    }

    private void FitRow()
    {
        float room = Layout.ContentBox.Width;
        if (room <= 0f) return;
        float need = Flex.ResolvedColumnGap * (Children.Count - 1);
        foreach (var part in Children)
        {
            float width = part.Layout.Width;
            if (part.AutomationId == SpacerId) width = 0f;
            else if (part.AutomationId == "find-input")
            {
                // In one row with no room to spare it is at its least.
                if (InRows) width = _fieldLeast;
                else _fieldLeast = width;
            }
            need += width + part.BoxRead.Margin.Horizontal;
        }
        if (need > room + 0.5f == InRows) return;
        PutInRows(!InRows);
    }

    private void PutInRows(bool rows)
    {
        InRows = rows;
        Flex.Wrap = rows ? FlexWrap.Wrap : FlexWrap.NoWrap;
        Flex.JustifyContent = rows ? JustifyContent.FlexEnd : JustifyContent.FlexStart;
        Flex.RowGap = rows ? RowsGap : 0f;
        foreach (var part in Children)
        {
            switch (part.AutomationId)
            {
                case SpacerId:
                    part.Box.Width = rows ? Dimension.Percent(100) : Dimension.Auto;
                    break;
                case "find-input":
                    if (rows) _fieldWidth = part.BoxRead.Width.ResolveOr(0f, 0f);
                    // From half its least, so that the count fits beside it, to all the row has.
                    part.Box.Width = Dimension.Px(rows ? _fieldLeast / 2f : _fieldWidth);
                    part.Flex.FlexGrow = rows ? 1f : 0f;
                    break;
                case "find-status":
                    // What is wrong with a pattern can be longer than a row.
                    part.Box.MaxWidth = rows ? Dimension.Percent(100) : Dimension.None;
                    break;
            }
            part.MarkLayoutDirty();
        }
        MarkLayoutDirty();
    }
    protected internal override void ApplyTheme(Theme theme)
    {
        var t = theme.Get<FindBarTheme>();
        BackgroundColor = t.Background ?? theme.Surface;
        BorderColor = t.Divider ?? theme.Border;
        Box.BorderWidth = t.DividerWidth;
        Box.Padding = t.Padding;
        Flex.Gap = t.Gap;

        // The parts are children, and the style pass reaches them after this: what is written
        // into them here is what they resolve.
        foreach (var part in Children)
        {
            switch (part.AutomationId)
            {
                case "find-input" when part is TextInputElement field:
                    field.Style = t.Field;
                    if (t.FieldFontFamily is { } fieldFamily) field.Inherited.FontFamily = fieldFamily;
                    break;
                case "find-status":
                    part.Inherited.FontSize = t.StatusFontSize;
                    part.Inherited.TextColor = StatusIsBad
                        ? t.StatusErrorColor ?? theme.ErrorColor
                        : t.StatusColor ?? theme.Secondary;
                    if (t.StatusFontFamily is { } statusFamily) part.Inherited.FontFamily = statusFamily;
                    break;
                case "find-case" when part is ButtonElement chip:
                    Chip(chip, MatchCase, t);
                    break;
                case "find-regex" when part is ButtonElement chip:
                    Chip(chip, UseRegex, t);
                    break;
                case "find-prev" or "find-next" or "find-close" when part is ButtonElement button:
                    button.Style = t.Button;
                    break;
            }
        }
    }

    private static void Chip(ButtonElement chip, bool on, FindBarTheme t)
    {
        chip.Variant = on ? ButtonVariant.Primary : ButtonVariant.Secondary;
        chip.Style = on ? t.ToggleOn : t.Toggle;
        if (t.ToggleFontFamily is { } family) chip.Inherited.FontFamily = family;
    }

    internal override void PatchFrom(Element source)
    {
        // The fresh bar is in one row, and its parts are patched after this.
        if (InRows && source is FindBarElement { InRows: false } fresh)
        {
            fresh._fieldLeast = _fieldLeast;
            fresh.PutInRows(true);
            _fieldWidth = fresh._fieldWidth;
        }
        base.PatchFrom(source);
        if (source is FindBarElement bar)
        {
            StatusIsBad = bar.StatusIsBad;
            MatchCase = bar.MatchCase;
            UseRegex = bar.UseRegex;
        }
    }
}
