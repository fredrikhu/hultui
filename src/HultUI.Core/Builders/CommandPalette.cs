using System.Buffers;
using HultUI.Core.Accessibility;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

/// <summary>
/// A command palette: a query field over a list of everything the app can do, narrowed as the
/// person types and run with Enter or a click. Shown as a modal dialog near the top of the window.
/// </summary>
/// <remarks>
/// <code>
/// _palette = new CommandPalette(Commands)
/// {
///     ToggleKeys = shortcuts["palette"].Keys,   // the key that opened it closes it
///     GroupStyle = PaletteGroupStyle.Trailing,
/// };
/// if (shortcuts.Matches("palette", e)) _palette.Toggle(window);
///
/// IEnumerable&lt;PaletteCommand&gt; Commands() =>
/// [
///     new("Push", DoPush) { Keys = shortcuts.Keys("push") },
///     new("main", () => Checkout("main")) { Group = "Branch", Detail = "origin/main" },
/// ];
/// </code>
/// <para><b>The list is taken when it opens</b> and filtered as the query changes, so a provider
/// can afford to count things or ask a repository; it is not called per keystroke.</para>
/// <para><b>Matching</b> is <see cref="FuzzyMatch"/> over the title, and then, ranked after every
/// title match, over the group, the detail and the keywords: "gtr" finds "Go to Runner", and a
/// branch is found by its full name in its detail line. Ties go to the shorter title, then to
/// list order.</para>
/// <para><b>Keys:</b> ↑ ↓ and Page Up/Down move, Enter runs, Esc or a click outside closes, and
/// so do <see cref="ToggleKeys"/> — the dialog is modal, so the app's own handler never sees the
/// key that opened it. The chosen row is kept in view. A long list shows its first
/// <see cref="MaxRows"/> and says how many more the query would reveal.</para>
/// <para><b>The list is virtual:</b> only the rows on screen are elements, and only they are in
/// the accessibility tree, as buttons, the chosen one selected. The others join it as they are
/// scrolled to.</para>
/// <para>Its look is the theme's <see cref="CommandPaletteTheme"/>; key chips are
/// <see cref="Kbd"/>s.</para>
/// </remarks>
public sealed class CommandPalette
{
    private readonly Func<IEnumerable<PaletteCommand>> _commands;
    private List<PaletteCommand> _all = [];
    private IReadOnlyList<PaletteCommand> _matches = [];
    // Each command's text past its title, joined the first time a query needs it and kept
    // until the palette closes: the list is fixed while it is open.
    private string?[]? _searchText;
    private string _query = "";
    private int _selected;
    private IDialogController<bool>? _dialog;
    private View? _view;
    private Theme _theme = Theme.Light;
    private CommandPaletteTheme _look = new();

    public CommandPalette(Func<IEnumerable<PaletteCommand>> commands)
    {
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    /// <summary>In the empty search field. <see cref="HultUIStrings.PalettePlaceholder"/> when not set.</summary>
    public string Placeholder { get => field ?? HultUIStrings.Current.PalettePlaceholder; init; }

    /// <summary>What assistive technology calls the dialog. <see cref="HultUIStrings.PaletteName"/> when
    /// not set.</summary>
    public string AccessibleName { get => field ?? HultUIStrings.Current.PaletteName; init; }

    /// <summary>Keys that close the palette again, typically the ones that opened it. The first
    /// is shown in the query row; with none, Esc is.</summary>
    public IReadOnlyList<KeyChord> ToggleKeys { get; init; } = [];

    /// <summary>Where each command's group is shown.</summary>
    public PaletteGroupStyle GroupStyle { get; init; } = PaletteGroupStyle.Trailing;

    /// <summary>A leading picture in the query row — a magnifying glass.</summary>
    public Func<Element>? SearchIcon { get; init; }

    /// <summary>A line under the list: what can be found here. Null shows none.</summary>
    public string? Footer { get; init; }

    /// <summary>The most rows shown at once; a query narrows the rest.</summary>
    public int MaxRows { get; init; } = 100;

    public bool IsOpen => _dialog is not null;

    /// <summary>Raised when the palette closes, however it closes.</summary>
    public event Action? Closed;

    /// <summary>The query. Setting it filters and goes back to the first match, as typing does.</summary>
    public string Query
    {
        get => _query;
        set
        {
            _query = value ?? "";
            _matches = Filter(_all, _query, _searchText ??= new string?[_all.Count]);
            _selected = 0;
            _view?.Changed(reveal: true);
        }
    }

    /// <summary>The commands the query matches, best first.</summary>
    public IReadOnlyList<PaletteCommand> Matches => _matches;

    /// <summary>The chosen row's index in <see cref="Matches"/>.</summary>
    public int SelectedIndex => _selected;

    /// <summary>Opens the palette over <paramref name="host"/>, taking the list from the provider.</summary>
    public void Open(IOverlayHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (IsOpen) return;
        _all = _commands().ToList();
        _searchText = null;
        _query = "";
        _matches = _all;
        _selected = 0;
        _theme = host.ActiveTheme ?? Theme.Light;
        _look = _theme.Get<CommandPaletteTheme>();
        _cardWidth = _look.Width;

        var shown = Dialog.Show<bool>(host, controller =>
        {
            _dialog = controller;
            _view = new View(this);
            // The dialog's panel is the host, so the name goes there: Dialog.Show makes its panel
            // the dialog, and a role on the card inside as well announced two, the outer unnamed.
            var host = _view.Mount();
            host.AccessibleRole(AccessibilityRole.Dialog).AccessibleName(AccessibleName).AutomationId("palette");
            _view.Panel = host;
            return host;
        }, new DialogOptions { ScrimColor = _look.Scrim, TopOffset = _look.TopOffset });

        // The dialog completes its task inline as it closes — by Esc, a click outside, or
        // Close — so the palette knows at once, not a frame later.
        shown.ContinueWith(_ => OnClosed(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Closes the palette without running anything.</summary>
    public void Close() => _dialog?.Close(false);

    public void Toggle(IOverlayHost host)
    {
        if (IsOpen) Close();
        else Open(host);
    }

    /// <summary>Moves the choice by <paramref name="delta"/> rows, within the list.</summary>
    public void Move(int delta)
    {
        if (_matches.Count == 0) return;
        int was = _selected;
        _selected = Math.Clamp(_selected + delta, 0, Math.Min(_matches.Count, MaxRows) - 1);
        _view?.Moved(again: _selected == was);
    }

    /// <summary>Closes the palette and runs the chosen command.</summary>
    public void RunSelected() => Run(_selected);

    /// <summary>Closes the palette and runs the command at <paramref name="index"/> in
    /// <see cref="Matches"/>.</summary>
    public void Run(int index)
    {
        if (index < 0 || index >= _matches.Count) return;
        var command = _matches[index];
        Close();
        command.Run();
    }

    private void OnClosed()
    {
        _dialog = null;
        _view = null;
        _all = [];
        _searchText = null;
        _matches = [];
        Closed?.Invoke();
    }

    /// <summary>The commands matching <paramref name="query"/>, best first; all of them, in
    /// order, for an empty one. See the type's remarks for the ranking.</summary>
    public static IReadOnlyList<PaletteCommand> Filter(IReadOnlyList<PaletteCommand> commands, string query) =>
        Filter(commands, query, searchText: null);

    /// <summary>
    /// <see cref="Filter(IReadOnlyList{PaletteCommand}, string)"/>, keeping each command's
    /// <see cref="SearchText"/> in <paramref name="searchText"/> (one slot per command, null until
    /// it is first needed) so the next query over the same list does not build it again. An open
    /// palette keeps one for as long as it is open: a keystroke used to join every unmatched
    /// command's text afresh.
    /// </summary>
    internal static IReadOnlyList<PaletteCommand> Filter(IReadOnlyList<PaletteCommand> commands, string query,
        string?[]? searchText)
    {
        query = query.Trim();
        if (query.Length == 0) return commands;
        var ranked = ArrayPool<Ranked>.Shared.Rent(commands.Count);
        try
        {
            int count = 0;
            for (int i = 0; i < commands.Count; i++)
            {
                var command = commands[i];
                int score = FuzzyMatch.Score(command.Title, query);
                if (score < 0)
                {
                    var rest = searchText is null ? SearchText(command) : searchText[i] ??= SearchText(command);
                    // Empty: the row says nothing but its title, which did not match.
                    if (rest.Length == 0) continue;
                    score = FuzzyMatch.Score(rest, query);
                    if (score < 0) continue;
                    score += Elsewhere;
                }
                ranked[count++] = new Ranked(score, command.Title.Length, i);
            }
            Array.Sort(ranked, 0, count);
            var matches = new List<PaletteCommand>(count);
            for (int i = 0; i < count; i++) matches.Add(commands[ranked[i].Index]);
            return matches;
        }
        finally
        {
            ArrayPool<Ranked>.Shared.Return(ranked);
        }
    }

    /// <summary>Everything a title match scores under; a match elsewhere ranks after them all.</summary>
    private const int Elsewhere = 1_000_000;

    /// <summary>What a command is matched against when its title is not: the title, group,
    /// detail and keywords that it has, joined by spaces. Empty when it has none but the title,
    /// since matching the title again can only miss again.</summary>
    private static string SearchText(PaletteCommand command)
    {
        if (string.IsNullOrEmpty(command.Group) && string.IsNullOrEmpty(command.Detail)
            && string.IsNullOrEmpty(command.Keywords))
            return "";
        int length = -1;
        foreach (var part in (ReadOnlySpan<string?>)[command.Title, command.Group, command.Detail, command.Keywords])
            if (!string.IsNullOrEmpty(part)) length += part.Length + 1;
        return string.Create(length, command, static (span, c) =>
        {
            int at = 0;
            foreach (var part in (ReadOnlySpan<string?>)[c.Title, c.Group, c.Detail, c.Keywords])
            {
                if (string.IsNullOrEmpty(part)) continue;
                if (at > 0) span[at++] = ' ';
                part.CopyTo(span[at..]);
                at += part.Length;
            }
        });
    }

    /// <summary>One match's place in the ranking: by score, then — ties are common, "save"
    /// matches "Save" and "Save all" with the same span — the shorter title, the tighter match,
    /// then list order.</summary>
    private readonly struct Ranked(int score, int titleLength, int index) : IComparable<Ranked>
    {
        private readonly int _score = score;
        private readonly int _titleLength = titleLength;
        public readonly int Index = index;

        public int CompareTo(Ranked other) =>
            _score != other._score ? _score.CompareTo(other._score)
            : _titleLength != other._titleLength ? _titleLength.CompareTo(other._titleLength)
            : Index.CompareTo(other.Index);
    }

    // ──── View ────

    private float RowHeight(PaletteCommand command) =>
        string.IsNullOrEmpty(command.Detail) ? _look.RowHeight : _look.DetailRowHeight;

    /// <summary>Brings the chosen row into view. The rows have fixed heights, so its band is
    /// known before layout — a reveal asked for before the list is laid out is held by the
    /// scroll view until it is.</summary>
    private void RevealSelected(ScrollViewElement? scroll, bool again = false)
    {
        if (scroll is null || _selected >= _matches.Count) return;
        float top = _look.ListPadding.Top;
        for (int i = 0; i < _selected; i++) top += RowHeight(_matches[i]);
        float height = RowHeight(_matches[_selected]);
        // The first row takes the list's top padding with it, so going back to it scrolls all
        // the way up rather than stopping a few pixels short.
        if (_selected == 0) { height += top; top = 0; }
        // And the last one the line that says how many more there are, which no key goes to.
        if (_selected == MaxRows - 1 && _matches.Count > MaxRows)
        {
            height += _moreHeight + _look.ListPadding.Bottom;
            // With no room for both, Down once more shows the line.
            float room = scroll.Layout.ContentBox.Height;
            if (again && height > room) { top += height - room; height = room; }
        }
        scroll.ScrollRangeIntoView(top, height);
    }

    private void OnKey(KeyDownEvent e)
    {
        foreach (var chord in ToggleKeys)
            if (chord.Matches(e)) { e.StopPropagation = true; Close(); return; }
        if (e.Modifiers is not (KeyModifiers.None or KeyModifiers.NumLock or KeyModifiers.CapsLock)) return;
        // The list's own height once it is laid out: a low window leaves it less than the theme does.
        float room = _view?.ListHeight is > 0f and var laidOut ? laidOut : _look.MaxHeight - _look.HeaderHeight;
        int page = Math.Max(1, (int)(Math.Min(room, _look.MaxHeight - _look.HeaderHeight) / _look.RowHeight) - 1);
        switch (e.Key)
        {
            case KeyCode.Down: Move(1); break;
            case KeyCode.Up: Move(-1); break;
            case KeyCode.PageDown: Move(page); break;
            case KeyCode.PageUp: Move(-page); break;
            case KeyCode.Enter or KeyCode.NumpadEnter: RunSelected(); break;
            default: return;
        }
        e.StopPropagation = true;
    }

    private Element BuildCard(Ref<ScrollViewElement> scrollRef)
    {
        var t = _look;
        var divider = t.Divider ?? _theme.Border;
        var muted = t.Muted ?? _theme.Secondary;

        var card = Flex.Column(gap: 0)
            .Width(t.Width).MaxHeight(t.MaxHeight)
            .Background(t.Background ?? _theme.Surface)
            .BorderColor(t.Border ?? _theme.Border).BorderWidth(1f)
            .CornerRadius(t.CornerRadius)
            .AutomationId("palette-card");
        card.On<KeyDownEvent>(OnKey);
        // A window narrower than the theme's card: the rows are made for the width there is.
        card.OnLayoutChanged(e =>
        {
            if (Math.Abs(e.Box.Width - _cardWidth) < 0.5f) return;
            _cardWidth = e.Box.Width;
            _view?.Changed(reveal: true);
        });

        // The query row. The height is pinned so the row does not collapse to the empty field's
        // measured height; FlexBasis(0) lets the field take the rest of the width.
        var header = Flex.Row(gap: 10).AlignItems(AlignItems.Center)
            .Height(t.HeaderHeight).FlexShrink(0)
            .Padding(new Thickness(0, 14, 0, 14))
            .BorderColor(divider).BorderWidth(new Thickness(0, 0, 1, 0));
        if (SearchIcon is { } icon) header.AddChild(icon().FlexShrink(0));
        var field = TextInput.New(_query)
            .PlaceholderText(Placeholder)
            .OnTextChanged(q => Query = q)
            .FontSize(t.FieldFontSize)
            .Height(Dimension.Px(30))
            .FlexGrow(1).FlexShrink(1).FlexBasis(Dimension.Px(0))
            .AutomationId("palette-input");
        if (t.Field is { } fieldStyle) field.Style(fieldStyle);
        header.AddChild(field);
        header.AddChild(Kbd.New((ToggleKeys.Count > 0 ? ToggleKeys[0] : new KeyChord(KeyCode.Escape)).ToDisplayString()).FlexShrink(0));
        card.AddChild(header);

        // Sized to its rows, and shrinking once the card reaches its height: growing it filled the
        // card to its full height for a list of one.
        if (_matches.Count == 0)
        {
            var nothing = Text.New(_query.Length == 0 ? HultUIStrings.Current.PaletteEmpty : HultUIStrings.Current.PaletteNoMatches(_query))
                .FontSize(t.MutedFontSize).TextColor(muted)
                .Padding(new Thickness(12))
                .AutomationId("palette-no-match");
            card.AddChild(ScrollView.New().FlexShrink(1).WithRef(scrollRef)
                .Children(Flex.Column(gap: 0).Padding(t.ListPadding).Children(nothing)));
        }
        else
        {
            card.AddChild(BuildList(scrollRef));
        }

        if (Footer is { } footer)
            card.AddChild(Flex.Row(gap: 0).FlexShrink(0)
                .Padding(new Thickness(8, 14, 8, 14))
                .BorderColor(divider).BorderWidth(new Thickness(1, 0, 0, 0))
                .Children(Text.New(footer).FontSize(t.MutedFontSize).TextColor(muted)));
        return card;
    }

    /// <summary>
    /// The result list. Only the rows on screen are elements: a keystroke over a long list built
    /// all <see cref="MaxRows"/> of them, 282 elements a key in Junction, for the 8 to 11 that fit
    /// in the card, and a reader was told each key's whole list removed and added. Those off screen
    /// join the reader's tree as they are scrolled to, as in any other virtual list. The list knows
    /// each row's height, so it reaches every place, and the chosen row is always on screen.
    /// </summary>
    private VirtualListElement<ListRow> BuildList(Ref<ScrollViewElement> scrollRef)
    {
        int shown = Math.Min(_matches.Count, MaxRows);
        var padding = _look.ListPadding;
        float height = padding.Top + padding.Bottom;
        for (int i = 0; i < shown; i++) height += RowHeight(_matches[i]);
        if (_matches.Count > shown)
        {
            _moreHeight = MoreLineHeight(MoreLine(_matches.Count - shown));
            height += _moreHeight;
        }

        // The list draws the choice and the tint under the pointer, the fill and corners the rows
        // drew, and its rows are made unselected: a move of the choice makes no row, and moves the
        // list's selection without building the card again (View.Moved).
        var t = _look;
        var list = VirtualListElement<ListRow>.New()
            .Items(new ListRows(_matches, shown, IsNarrow))
            .RowHeights(_listRowHeight ??= (row, _) => ListRowHeight(row))
            .RenderWith(_listRow ??= (row, _) => BuildListRow(row))
            .SelectedIndex(_selected)
            .SelectionHighlight(t.SelectedBackground ?? _theme.ChosenRow, t.RowCornerRadius,
                t.SelectedBorder ?? _theme.FocusRing, t.SelectedBorderWidth)
            .HoverHighlight(t.HoverBackground ?? _theme.SurfaceVariant, t.RowCornerRadius)
            .Height(height).FlexShrink(1);
        // Rows that are buttons, in a container that says it is a scroll view, as they were; the
        // list tells the chosen one it is selected, as the rows said themselves.
        list.RowsAreComposite = true;
        list.Role = AccessibilityRole.ScrollView;
        list.WithRef(scrollRef);
        return list;
    }

    /// <summary>The card's width: the theme's, or less in a narrow window.</summary>
    private float _cardWidth;

    /// <summary>A card this narrow has no room for a command's group beside its title and keys.</summary>
    private bool IsNarrow => _cardWidth < 260f;

    private Func<ListRow, int, float>? _listRowHeight;
    private Func<ListRow, bool, Element>? _listRow;

    /// <summary>The "n more" line's height, for the list to place it before it is made: the height
    /// of its text, as it wraps at the width it gets in the card.</summary>
    private float _moreHeight;

    private static readonly Thickness MoreLinePadding = new(8, 10, 8, 10);

    private static string MoreLine(int more) => HultUIStrings.Current.PaletteMore(more);

    private float MoreLineHeight(string line)
    {
        var t = _look;
        const float cardBorders = 2f;
        float width = _cardWidth - cardBorders - t.ListPadding.Left - t.ListPadding.Right
            - MoreLinePadding.Left - MoreLinePadding.Right;
        var style = _theme.ToResolvedStyle() with { FontSize = t.MutedFontSize };
        return TextMeasure.MeasureWrapped(line, style, width).Height + MoreLinePadding.Top + MoreLinePadding.Bottom;
    }

    /// <summary>A row's height in the list: the first takes the list's top padding, and the last
    /// its bottom padding, with them.</summary>
    private float ListRowHeight(ListRow row)
    {
        float height = row.Command is { } command ? RowHeight(command) : _moreHeight;
        if (row.Index == 0) height += _look.ListPadding.Top;
        if (row.Last) height += _look.ListPadding.Bottom;
        return height;
    }

    /// <summary>
    /// One place in the list: the row, or the line under the rows, with the list's padding as its
    /// margins, which the list lays out inside the place. On the list itself the padding would
    /// clip the rows short of the list's edges and draw its scrollbar inside them; a box around
    /// each row to hold it cost a box and its style a row. Kept as it stands while its
    /// <see cref="ListRow"/> is equal. A keyed row that comes back (it became the last, or no
    /// longer is) is patched, so a reader is told the change on the row they had.
    /// </summary>
    private Element BuildListRow(ListRow row)
    {
        var padding = _look.ListPadding;
        var margin = new Thickness(row.Index == 0 ? padding.Top : 0, padding.Right, row.Last ? padding.Bottom : 0, padding.Left);
        if (row.Command is { } command)
        {
            var element = BuildRow(command, row.Index).Margin(margin);
            // Matched by identity, not position, so a narrowed list does not hand a row the click
            // handler of the one that used to be in its place.
            element.Key = $"{command.Group}|{command.Title}|{row.Index}";
            return element;
        }
        var more = Text.New(MoreLine(row.More)).FontSize(_look.MutedFontSize)
            .TextColor(_look.Muted ?? _theme.Secondary).Padding(MoreLinePadding).Margin(margin);
        more.Key = "more";
        return more;
    }

    /// <summary>A row, made unselected: the list draws the choice and the tint under the pointer
    /// (<see cref="BuildList"/>), and tells the chosen row it is selected.</summary>
    private Element BuildRow(PaletteCommand command, int index)
    {
        var t = _look;
        var row = Flex.Row(gap: t.RowGap).AlignItems(AlignItems.Center)
            .Height(RowHeight(command)).FlexShrink(0)
            .Padding(t.RowPadding).CornerRadius(t.RowCornerRadius)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName(command.Group is { Length: > 0 } g ? $"{command.Title} ({g})" : command.Title)
            .AccessibleSelected(false)
            .AutomationId($"palette-row-{index}");

        var groupColor = t.Group ?? _theme.Secondary;
        if (GroupStyle == PaletteGroupStyle.Leading && command.Group is { } leading && !IsNarrow)
        {
            var column = Ellipsis(Text.New(leading).FontSize(t.GroupFontSize).TextColor(groupColor)
                .Width(t.GroupWidth).FlexShrink(0));
            if (t.GroupFontFamily is { } family) column.FontFamily(family);
            row.AddChild(column);
        }
        if (command.Icon is { } icon) row.AddChild(icon().FlexShrink(0));

        // Centred by the row. The column is as tall as its lines, so JustifyContent on it would
        // have no free space to centre in (see docs/LAYOUT.md §3).
        var text = Flex.Column(gap: 1).FlexGrow(1).FlexShrink(1);
        var title = Ellipsis(Text.New(command.Title).FontSize(t.TitleFontSize));
        if (t.Title is { } titleColor) title.TextColor(titleColor);
        text.AddChild(title);
        if (command.Detail is { Length: > 0 } detail)
            text.AddChild(Ellipsis(Text.New(detail).FontSize(t.DetailFontSize).TextColor(t.Detail ?? _theme.Secondary)));
        row.AddChild(text);

        if (GroupStyle == PaletteGroupStyle.Trailing && command.Group is { } trailing && !IsNarrow)
        {
            var tag = Text.New(trailing).FontSize(t.GroupFontSize).TextColor(groupColor);
            if (t.GroupFontFamily is { } family) tag.FontFamily(family);
            row.AddChild(Box.New().FlexShrink(0).Padding(new Thickness(1, 6, 1, 6)).CornerRadius(4f)
                .Background(t.GroupBackground ?? _theme.SurfaceVariant).Children(tag));
        }
        if (command.Keys is { Length: > 0 } keys) row.AddChild(Kbd.New(keys).FlexShrink(0));

        row.OnClick(_ => Run(index));
        return row;
    }

    /// <summary>One line, cut with an ellipsis: a row's height is fixed, so a label must not wrap.</summary>
    private static TextElement Ellipsis(TextElement text)
    {
        text.MaxLines(1);
        text.Overflow = TextOverflow.Ellipsis;
        return text;
    }

    /// <summary>
    /// One place in the result list: the row of <paramref name="Command"/>, or with none the line
    /// that ends a long list and says how many <paramref name="More"/> there are. Everything a row
    /// shows beside the theme, so that the list keeps a row while this is equal: a move of the
    /// choice makes none (the list draws it), and a keystroke the rows whose command changed.
    /// Compared by place, so kept rows never move among the others: moving them cost a reader more
    /// than making them.
    /// </summary>
    private readonly record struct ListRow(PaletteCommand? Command, int Index, bool Last, int More, bool Narrow);

    /// <summary>The first <paramref name="shown"/> matches and, when there are others, the line
    /// that counts them, each made when the list asks for it. Its own snapshot of the matches: a
    /// list holds this until it is rebuilt, and the query may have moved on by then.</summary>
    private sealed class ListRows(IReadOnlyList<PaletteCommand> matches, int shown, bool narrow) : IReadOnlyList<ListRow>
    {
        public int Count => matches.Count > shown ? shown + 1 : shown;

        public ListRow this[int index] => index < shown
            ? new ListRow(matches[index], index, index == Count - 1, 0, narrow)
            : new ListRow(null, index, true, matches.Count - shown, narrow);

        public IEnumerator<ListRow> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The palette's content: rebuilt from the palette's state whenever it changes.</summary>
    private sealed class View(CommandPalette palette) : Component
    {
        private readonly Ref<ScrollViewElement> _scroll = new();
        private bool _reveal;

        public void Changed(bool reveal)
        {
            _reveal |= reveal;
            MarkDirty();
        }

        /// <summary>The choice moved. Only the list shows it, so the list on screen is told and
        /// the chosen row brought into view; the card is not built again. With no list on screen
        /// (nothing matched) it is.</summary>
        public void Moved(bool again)
        {
            if (_scroll.Current is VirtualListElement<ListRow> list)
            {
                list.SelectedIndex = palette._selected;
                palette.RevealSelected(list, again);
            }
            else Changed(reveal: true);
        }

        /// <summary>The height the list shows its rows in; 0 before it is laid out.</summary>
        public float ListHeight => _scroll.Current?.Layout.ContentBox.Height ?? 0f;

        /// <summary>The dialog's panel, which has the palette's name.</summary>
        public Element? Panel;

        public override Element Build()
        {
            Panel?.AccessibleName(palette.AccessibleName);   // again: the app may have changed its language
            return palette.BuildCard(_scroll);
        }

        protected internal override void OnAfterBuild()
        {
            if (!_reveal) return;
            _reveal = false;
            palette.RevealSelected(_scroll.Current);
        }
    }
}
