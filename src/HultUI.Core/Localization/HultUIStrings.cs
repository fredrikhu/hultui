using HultUI.Core.Builders;
using HultUI.Core.Elements;

namespace HultUI.Core.Localization;

/// <summary>
/// The text HultUI's own controls show, and what they say to a screen reader. English here; a
/// translation derives from this, overrides what it translates and is handed to <see cref="Strings.Use"/>:
/// <code>
/// sealed class Svenska : HultUIStrings
/// {
///     public override string Cut => "Klipp ut";
///     public override string TabMoved(string tab, int place, int count) => $"{tab}, flik {place} av {count}";
/// }
/// </code>
/// A member that is not overridden stays English.
/// </summary>
/// <remarks>
/// An app's own menus and dialogs can take their words from here too, so "Copy" is the same word
/// everywhere. A member may be asked from any thread and often: return a constant, or a string made from
/// the arguments. Numbers come as numbers, so the member says how they are written and which plural goes
/// with them.
/// </remarks>
public class HultUIStrings : StringTable
{
    private static HultUIStrings s_current = new();

    /// <summary>The table in use. Read it each time the text is shown, not once: the app may change it
    /// while it runs.</summary>
    public static HultUIStrings Current => Volatile.Read(ref s_current);

    /// <inheritdoc/>
    protected internal sealed override void Install() => Volatile.Write(ref s_current, this);

    // ── Editing: the menus of text fields and selectable text, and the bar over a finger's selection ──

    /// <summary>Menu item, and the name of the rich text toolbar's button.</summary>
    public virtual string Undo => "Undo";
    /// <summary>Menu item, and the name of the rich text toolbar's button.</summary>
    public virtual string Redo => "Redo";
    /// <summary>Menu item.</summary>
    public virtual string Cut => "Cut";
    /// <summary>Menu item.</summary>
    public virtual string Copy => "Copy";
    /// <summary>Menu item.</summary>
    public virtual string Paste => "Paste";
    /// <summary>Menu item.</summary>
    public virtual string SelectAll => "Select All";
    /// <summary>Menu item on a misspelled word: it is right, and goes to the user's own words.</summary>
    public virtual string AddToDictionary => "Add to dictionary";
    /// <summary>Menu item on a misspelled word: it is not marked any more until the application closes.</summary>
    public virtual string IgnoreSpelling => "Ignore";
    /// <summary>In the menu on a misspelled word, where the spell-checker has no word to suggest for it.</summary>
    public virtual string NoSpellingSuggestions => "No suggestions";
    /// <summary>Menu item with a check mark, in a text area where Tab indents, and announced when it is turned on:
    /// Tab goes to the next control, as elsewhere.</summary>
    public virtual string TabMovesFocus => "Tab moves the focus";
    /// <summary>Announced when <see cref="TabMovesFocus"/> is turned off.</summary>
    public virtual string TabIndents => "Tab indents";
    /// <summary>A screen reader's description of a text area where Tab indents: how the keyboard leaves it.
    /// <paramref name="key"/> is the shortcut of <see cref="TabMovesFocus"/>.</summary>
    public virtual string TabIndentsHelp(string key) => $"Tab indents. {key}, then Tab, leaves the field";
    /// <summary>Spoken name of the "⋯" on the bar over a finger's selection, which opens the whole menu.</summary>
    public virtual string More => "More";

    // ── The keys of a shortcut, in a menu, a tooltip or a key chip: KeyChord.ToDisplayString ──
    // A Mac shows ⌥, ⇧ and ⌘ for the first three, in every language.

    /// <summary>A modifier key: "Strg" on a German keyboard.</summary>
    public virtual string KeyCtrl => "Ctrl";
    /// <summary>A modifier key. Also what a screen reader says opens the menu bar.</summary>
    public virtual string KeyAlt => "Alt";
    /// <summary>A modifier key: "Umschalt" on a German keyboard.</summary>
    public virtual string KeyShift => "Shift";
    /// <summary>The key with the Windows logo, or a Linux desktop's Super.</summary>
    public virtual string KeySuper => "Super";
    /// <summary>A key.</summary>
    public virtual string KeyEnter => "Enter";
    /// <summary>A key.</summary>
    public virtual string KeyEscape => "Esc";
    /// <summary>A key.</summary>
    public virtual string KeyTab => "Tab";
    /// <summary>A key.</summary>
    public virtual string KeySpace => "Space";
    /// <summary>A key.</summary>
    public virtual string KeyBackspace => "Backspace";
    /// <summary>A key: "Entf" on a German keyboard.</summary>
    public virtual string KeyDelete => "Delete";
    /// <summary>A key: "Einfg" on a German keyboard.</summary>
    public virtual string KeyInsert => "Insert";
    /// <summary>A key: "Pos1" on a German keyboard.</summary>
    public virtual string KeyHome => "Home";
    /// <summary>A key: "Ende" on a German keyboard.</summary>
    public virtual string KeyEnd => "End";
    /// <summary>A key: "Bild auf" on a German keyboard.</summary>
    public virtual string KeyPageUp => "PgUp";
    /// <summary>A key: "Bild ab" on a German keyboard.</summary>
    public virtual string KeyPageDown => "PgDn";
    /// <summary>A key.</summary>
    public virtual string KeyCapsLock => "CapsLock";
    /// <summary>A key.</summary>
    public virtual string KeyNumLock => "NumLock";
    /// <summary>A key.</summary>
    public virtual string KeyScrollLock => "ScrollLock";
    /// <summary>A key.</summary>
    public virtual string KeyPrintScreen => "PrintScreen";
    /// <summary>A key.</summary>
    public virtual string KeyPause => "Pause";
    /// <summary>The key that opens the context menu.</summary>
    public virtual string KeyMenu => "Menu";
    /// <summary>A keyboard's browser-back key, and Android's Back.</summary>
    public virtual string KeyBack => "Back";
    /// <summary>A key of the numeric keypad, <paramref name="key"/> being what is on it: "Num 5", "Num +",
    /// "Num Enter".</summary>
    public virtual string KeyNumpad(string key) => $"Num {key}";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaPlayPause => "Play/Pause";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaPlay => "Media Play";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaPause => "Media Pause";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaStop => "Media Stop";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaNext => "Next Track";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaPrevious => "Previous Track";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaFastForward => "Fast Forward";
    /// <summary>A keyboard's or a remote's key.</summary>
    public virtual string KeyMediaRewind => "Rewind";

    // ── Buttons several controls have ──

    /// <summary>A dialog's button when the app gives no other word.</summary>
    public virtual string Ok => "OK";
    /// <summary>A confirmation's second button when the app gives no other word.</summary>
    public virtual string Cancel => "Cancel";
    /// <summary>Name of the "×" on a toast and on the find bar.</summary>
    public virtual string Close => "Close";

    // ── Fields and indicators ──

    /// <summary>In a dropdown with nothing chosen.</summary>
    public virtual string DropdownPlaceholder => "Select…";
    /// <summary>In a date field with no date.</summary>
    public virtual string DatePlaceholder => "Select a date…";
    /// <summary>Spoken name of a calendar with no date chosen.</summary>
    public virtual string NoDate => "No date selected";
    /// <summary>Spoken name of the day a calendar marks as today's; <paramref name="date"/> is the date
    /// written out.</summary>
    public virtual string CalendarToday(string date) => $"{date}, today";
    /// <summary>Spoken name of a calendar's "‹".</summary>
    public virtual string PreviousMonth => "Previous month";
    /// <summary>Spoken name of a calendar's "›".</summary>
    public virtual string NextMonth => "Next month";
    /// <summary>Spoken name of a time field with no time.</summary>
    public virtual string NoTime => "No time set";
    /// <summary>Before noon, on a 12-hour clock whose culture has no word of its own.</summary>
    public virtual string Am => "AM";
    /// <summary>After noon, on a 12-hour clock whose culture has no word of its own.</summary>
    public virtual string Pm => "PM";
    /// <summary>Spoken name of what a colour picker's square sets from side to side: from grey to the full
    /// colour.</summary>
    public virtual string ColorSaturation => "Saturation";
    /// <summary>Spoken name of what a colour picker's square sets up and down: from black to the full
    /// colour.</summary>
    public virtual string ColorBrightness => "Brightness";
    /// <summary>Spoken name of a colour picker's strip of the rainbow's colours.</summary>
    public virtual string ColorHue => "Hue";
    /// <summary>Spoken name of a colour picker's strip from see-through to solid.</summary>
    public virtual string ColorOpacity => "Opacity";
    /// <summary>Spoken name of the field in a colour picker where the colour is typed, as "#1E90FF".</summary>
    public virtual string ColorHex => "Hex colour";
    /// <summary>Spoken name of a spinner.</summary>
    public virtual string Loading => "Loading";
    /// <summary>Spoken name of the divider between two panes.</summary>
    public virtual string Resize => "Resize";
    /// <summary>Spoken when a click picks up the divider between two panes, or a column's edge.</summary>
    public virtual string EdgePickedUp => "Picked up. Click to place it, Escape to put it back";
    /// <summary>Spoken when the next click placed it.</summary>
    public virtual string EdgePlaced => "Placed";
    /// <summary>Spoken when Escape, or another window coming to the front, put it back.</summary>
    public virtual string EdgePutBack => "Put back";
    /// <summary>Spoken name of the mark on a toast that says something went well.</summary>
    public virtual string ToastSuccess => "Success";
    /// <summary>Spoken name of the mark on a toast that warns.</summary>
    public virtual string ToastWarning => "Warning";
    /// <summary>Spoken name of the mark on a toast that tells of an error.</summary>
    public virtual string ToastError => "Error";

    // ── Fields ──

    /// <summary>Spoken when a field the user has left turns out to be wrong: which, and what to do.</summary>
    public virtual string FieldError(string field, string error) => $"{field}: {error}";

    // ── Tabs ──

    /// <summary>Spoken when a tab was moved with the keyboard on it: which, and where it is now, from 1.</summary>
    public virtual string TabMoved(string tab, int place, int count) => $"{tab}, tab {place} of {count}";
    /// <summary>In the menu of a tab the user can move, in a strip along the top or bottom.</summary>
    public virtual string MoveTabLeft => "Move left";
    /// <summary>In the menu of a tab the user can move, in a strip along the top or bottom.</summary>
    public virtual string MoveTabRight => "Move right";
    /// <summary>In the menu of a tab the user can move, in a strip down the side.</summary>
    public virtual string MoveTabUp => "Move up";
    /// <summary>In the menu of a tab the user can move, in a strip down the side.</summary>
    public virtual string MoveTabDown => "Move down";
    /// <summary>In the menu of a tab the user can move to another strip, by that strip's name.</summary>
    public virtual string MoveTabTo(string strip) => $"Move to {strip}";
    /// <summary>The same for a strip with no name, by the tab that is open in it.</summary>
    public virtual string MoveTabBeside(string tab) => $"Move to the tabs with {tab}";
    /// <summary>The same for a strip with neither a name nor a tab.</summary>
    public virtual string MoveTabToEmpty => "Move to the empty tabs";
    /// <summary>Spoken name of the "×" on a tab.</summary>
    public virtual string CloseTab(string tab) => $"Close {tab}";
    /// <summary>Spoken name of the "‹" beside a strip with more tabs than fit.</summary>
    public virtual string ScrollTabsLeft => "Scroll tabs left";
    /// <summary>Spoken name of the "›" beside a strip with more tabs than fit.</summary>
    public virtual string ScrollTabsRight => "Scroll tabs right";
    /// <summary>Spoken name of the "▾" that lists every tab.</summary>
    public virtual string AllTabs => "All tabs";
    /// <summary>Spoken name of the "+" after the tabs.</summary>
    public virtual string NewTab => "New tab";

    // ── The find bar ──

    /// <summary>In the empty search field.</summary>
    public virtual string FindPlaceholder => "Find…";
    /// <summary>Spoken name of the search field.</summary>
    public virtual string Find => "Find";
    /// <summary>Name of the switch for <see cref="FindMatchCaseLetters"/>.</summary>
    public virtual string FindMatchCase => "Match case";
    /// <summary>What that switch shows: a capital and its small letter.</summary>
    public virtual string FindMatchCaseLetters => "Aa";
    /// <summary>Name of the ".*" switch.</summary>
    public virtual string FindRegex => "Regular expression";
    /// <summary>Name of the button to the match before.</summary>
    public virtual string FindPrevious => "Previous match";
    /// <summary>Name of the button to the match after.</summary>
    public virtual string FindNext => "Next match";
    /// <summary>In place of the count when nothing matches.</summary>
    public virtual string FindNoMatches => "no matches";
    /// <summary>Which match is shown, from 1, of how many. <paramref name="more"/>: the search stopped
    /// at <paramref name="count"/> and there may be others.</summary>
    public virtual string FindPlace(int place, int count, bool more) => $"{place:N0} of {count:N0}{(more ? "+" : "")}";
    /// <summary>In place of the count when the regular expression has a mistake in it.</summary>
    public virtual string FindBadPattern => "bad pattern";
    /// <summary>In place of the count when the regular expression took too long.</summary>
    public virtual string FindPatternTooSlow => "pattern too slow";

    // ── The command palette ──

    /// <summary>Spoken name of the palette.</summary>
    public virtual string PaletteName => "Command palette";
    /// <summary>In its empty search field.</summary>
    public virtual string PalettePlaceholder => "Search or run a command…";
    /// <summary>In place of the list when there are no commands.</summary>
    public virtual string PaletteEmpty => "Nothing to run here";
    /// <summary>In place of the list when nothing matches what was typed.</summary>
    public virtual string PaletteNoMatches(string query) => $"No matches for \"{query}\"";
    /// <summary>Under the list when it shows only the first matches.</summary>
    public virtual string PaletteMore(int more) => $"{more} more — type to narrow them down";

    // ── Tables ──

    /// <summary>Spoken when a table's sort is taken away.</summary>
    public virtual string TableNotSorted => "Not sorted";
    /// <summary>Spoken when a table was sorted: by one column, or by several, the first first.</summary>
    public virtual string TableSortedBy(IReadOnlyList<ColumnSort> columns)
    {
        var parts = new string[columns.Count];
        for (int i = 0; i < parts.Length; i++) parts[i] = $"{columns[i].Header}, {Order(columns[i].Direction)}";
        return "Sorted by " + string.Join(", then ", parts);
    }
    /// <summary>Spoken name of the header of a column the table is sorted by.</summary>
    public virtual string TableHeaderSorted(string header, SortDirection direction) => $"{header}, sorted {Order(direction)}";
    /// <summary>The same where the table is sorted by several columns: this one is number
    /// <paramref name="place"/>, from 1, of <paramref name="count"/>.</summary>
    public virtual string TableHeaderSorted(string header, SortDirection direction, int place, int count) =>
        $"{header}, sorted {Order(direction)}, sort key {place} of {count}";

    /// <summary>In a column header's menu: makes the column wider.</summary>
    public virtual string ColumnWider => "Wider";
    /// <summary>In a column header's menu: makes the column narrower.</summary>
    public virtual string ColumnNarrower => "Narrower";
    /// <summary>In a column header's menu: makes the column as wide as what it shows.</summary>
    public virtual string ColumnFit => "Fit to content";
    /// <summary>Spoken when a key or the menu made a column wider or narrower: which, and its width now.</summary>
    public virtual string ColumnWidth(string header, int width) => $"{header}, width {width}";

    private static string Order(SortDirection direction) => direction == SortDirection.Ascending ? "ascending" : "descending";

    // ── Rich text: the toolbar's names, which are its tooltips too, and what is spoken ──

    /// <summary>Spoken name of the toolbar.</summary>
    public virtual string FormattingToolbar => "Formatting";
    /// <summary>Toolbar button; also spoken when the keyboard turns it on or off.</summary>
    public virtual string Bold => "Bold";
    /// <summary>Toolbar button; also spoken when the keyboard turns it on or off.</summary>
    public virtual string Italic => "Italic";
    /// <summary>Toolbar button; also spoken when the keyboard turns it on or off.</summary>
    public virtual string Underline => "Underline";
    /// <summary>Toolbar button; also spoken when the keyboard turns it on or off.</summary>
    public virtual string Strikethrough => "Strikethrough";
    /// <summary>Toolbar button: letters set as code, in a line of other text.</summary>
    public virtual string InlineCode => "Inline code";
    /// <summary>Spoken when the keyboard turns <see cref="InlineCode"/> on or off (<see cref="StyleOn"/>).</summary>
    public virtual string Code => "Code";
    /// <summary>Spoken when the keyboard turned a style on: "Bold on".</summary>
    public virtual string StyleOn(string style) => $"{style} on";
    /// <summary>Spoken when the keyboard turned a style off: "Bold off".</summary>
    public virtual string StyleOff(string style) => $"{style} off";
    /// <summary>Toolbar button, and the name of the box it opens.</summary>
    public virtual string Link => "Link";
    /// <summary>Toolbar button.</summary>
    public virtual string ClearFormatting => "Clear formatting";
    /// <summary>Ordinary text, as against a heading or a list.</summary>
    public virtual string Paragraph => "Paragraph";
    /// <summary>Toolbar button; also spoken when the keyboard makes one, and on Linux the name of the
    /// paragraph's style, which a screen reader says. <paramref name="level"/> is 1 to 6.</summary>
    public virtual string Heading(int level) => $"Heading {level}";
    /// <summary>Toolbar button; also spoken when the keyboard makes one.</summary>
    public virtual string BulletedList => "Bulleted list";
    /// <summary>Toolbar button; also spoken when the keyboard makes one.</summary>
    public virtual string NumberedList => "Numbered list";
    /// <summary>Toolbar button; also spoken when the keyboard makes one.</summary>
    public virtual string TaskList => "Task list";
    /// <summary>Toolbar button; also spoken when the keyboard makes one.</summary>
    public virtual string Quote => "Quote";
    /// <summary>Toolbar button; also spoken when the keyboard makes one.</summary>
    public virtual string CodeBlock => "Code block";
    /// <summary>Toolbar button: a line across the text.</summary>
    public virtual string HorizontalRule => "Horizontal rule";
    /// <summary>Toolbar button.</summary>
    public virtual string AlignLeft => "Align left";
    /// <summary>Toolbar button.</summary>
    public virtual string AlignCenter => "Centre";
    /// <summary>Toolbar button.</summary>
    public virtual string AlignRight => "Align right";
    /// <summary>Toolbar button.</summary>
    public virtual string Outdent => "Outdent";
    /// <summary>Toolbar button.</summary>
    public virtual string Indent => "Indent";
    /// <summary>Toolbar button, the name of the box it opens, and what a picture with no words of its own
    /// is read as.</summary>
    public virtual string Picture => "Picture";
    /// <summary>Toolbar button.</summary>
    public virtual string Table => "Table";

    /// <summary>On the toolbar's button for <see cref="Bold"/>, when the app gives no icon.</summary>
    public virtual string BoldLetter => "B";
    /// <summary>On the toolbar's button for <see cref="Italic"/>, when the app gives no icon.</summary>
    public virtual string ItalicLetter => "I";
    /// <summary>On the toolbar's button for <see cref="Underline"/>, when the app gives no icon.</summary>
    public virtual string UnderlineLetter => "U";
    /// <summary>On the toolbar's button for <see cref="Strikethrough"/>, when the app gives no icon.</summary>
    public virtual string StrikethroughLetter => "S";
    /// <summary>On the toolbar's button for <see cref="ClearFormatting"/>, when the app gives no icon.</summary>
    public virtual string ClearFormattingLetters => "Tx";
    /// <summary>On the toolbar's button for <see cref="Heading"/>, when the app gives no icon.</summary>
    public virtual string HeadingLetters(int level) => $"H{level}";
    /// <summary>On the toolbar's button for <see cref="Picture"/>, when the app gives no icon.</summary>
    public virtual string PictureLetters => "Pic";
    /// <summary>On the toolbar's button for <see cref="Table"/>, when the app gives no icon.</summary>
    public virtual string TableLetters => "Tbl";

    /// <summary>Spoken after the toolbar's undo.</summary>
    public virtual string Undone => "Undone";
    /// <summary>Spoken after the toolbar's redo.</summary>
    public virtual string Redone => "Redone";
    /// <summary>Spoken after the toolbar put in a horizontal rule.</summary>
    public virtual string RuleInserted => "Horizontal rule inserted";
    /// <summary>Spoken after the toolbar put in a table.</summary>
    public virtual string TableInserted => "Table inserted";
    /// <summary>Spoken after the toolbar's indent.</summary>
    public virtual string Indented => "Indented";
    /// <summary>Spoken after the toolbar's outdent.</summary>
    public virtual string Outdented => "Outdented";
    /// <summary>Spoken after the toolbar's clear formatting.</summary>
    public virtual string FormattingCleared => "Formatting cleared";

    /// <summary>The field for where a link goes, or where a picture is.</summary>
    public virtual string Address => "Address";
    /// <summary>In the empty field for a picture's description.</summary>
    public virtual string PictureDescriptionPlaceholder => "What it shows";
    /// <summary>Spoken name of the field for a picture's description.</summary>
    public virtual string PictureDescription => "Description";
    /// <summary>Button: change the link or the picture as filled in.</summary>
    public virtual string Apply => "Apply";
    /// <summary>Button: take the link away, keep its text.</summary>
    public virtual string Remove => "Remove";
    /// <summary>Button: put the picture in.</summary>
    public virtual string Insert => "Insert";
    /// <summary>In a picture's place while it loads: its description, or its file's name.</summary>
    public virtual string PictureLoading(string picture) => $"{picture} — loading…";
    /// <summary>Where a pasted picture is to be, until the app has stored it, and said to a screen reader
    /// then.</summary>
    public virtual string AddingPicture => "Adding picture…";

    // ── The rich text editor's menu ──

    /// <summary>Menu item.</summary>
    public virtual string OpenLink => "Open link";
    /// <summary>Menu item.</summary>
    public virtual string RemoveLink => "Remove link";
    /// <summary>Menu item.</summary>
    public virtual string InsertRowAbove => "Insert row above";
    /// <summary>Menu item.</summary>
    public virtual string InsertRowBelow => "Insert row below";
    /// <summary>Menu item.</summary>
    public virtual string InsertColumnLeft => "Insert column left";
    /// <summary>Menu item.</summary>
    public virtual string InsertColumnRight => "Insert column right";
    /// <summary>Menu item that opens <see cref="ColumnLeft"/>, <see cref="ColumnCenter"/> and <see cref="ColumnRight"/>.</summary>
    public virtual string AlignColumn => "Align column";
    /// <summary>Menu item under <see cref="AlignColumn"/>.</summary>
    public virtual string ColumnLeft => "Left";
    /// <summary>Menu item under <see cref="AlignColumn"/>.</summary>
    public virtual string ColumnCenter => "Centre";
    /// <summary>Menu item under <see cref="AlignColumn"/>.</summary>
    public virtual string ColumnRight => "Right";
    /// <summary>Menu item.</summary>
    public virtual string DeleteRow => "Delete row";
    /// <summary>Menu item.</summary>
    public virtual string DeleteColumn => "Delete column";
    /// <summary>Menu item.</summary>
    public virtual string DeleteTable => "Delete table";
    /// <summary>Menu item.</summary>
    public virtual string ChangePicture => "Change picture…";

    /// <summary>Menu item of a terminal, and what its keys are listed under: the keyboard selects text on
    /// its screen.</summary>
    public virtual string SelectionMode => "Selection mode";
    /// <summary>Shown over a terminal while <see cref="SelectionMode"/> is on, and announced as it starts.</summary>
    public virtual string SelectionModeKeys => "Selection mode: arrows move, Shift selects, Enter copies, Esc ends";
    /// <summary>Menu item of a terminal, and what its keys are listed under: moves the focus to the control after
    /// it.</summary>
    public virtual string LeaveTerminal => "Leave the terminal";
    /// <summary>Menu item of a terminal, checked while its cursor and its text may blink.</summary>
    public virtual string Blinking => "Blinking";
    /// <summary>What a key of a terminal does.</summary>
    public virtual string ScrollPageUp => "Scroll up a page";
    /// <summary>What a key of a terminal does.</summary>
    public virtual string ScrollPageDown => "Scroll down a page";

    // ── Only a screen reader's ──

    /// <summary>Announced as a terminal's <see cref="SelectionMode"/> ends.</summary>
    public virtual string SelectionModeOff => "Selection mode off";
    /// <summary>Name of a terminal while neither the app nor the program in it gives one.</summary>
    public virtual string Terminal => "Terminal";
    /// <summary>Name of a menu bar the app gave none, on Windows, where a reader adds "menu bar": the word a
    /// Win32 menu bar has.</summary>
    public virtual string MenuBarName => "Application";

    /// <summary>On Android: a switch that is on.</summary>
    public virtual string StateOn => "On";
    /// <summary>On Android: a switch that is off.</summary>
    public virtual string StateOff => "Off";
    /// <summary>On Android: a check box or a radio button.</summary>
    public virtual string StateChecked => "Checked";
    /// <summary>On Android: a check box or a radio button.</summary>
    public virtual string StateNotChecked => "Not checked";
    /// <summary>On Android: what the reader is on was opened.</summary>
    public virtual string StateExpanded => "Expanded";
    /// <summary>On Android: what the reader is on was closed.</summary>
    public virtual string StateCollapsed => "Collapsed";
    /// <summary>On Android: what the reader is on was picked.</summary>
    public virtual string StateSelected => "Selected";
    /// <summary>On Android before 16: a field that has to be filled in. TalkBack has its own word from 16.</summary>
    public virtual string StateRequired => "Required";

    /// <summary>On Android, after a name: what it is. TalkBack has its own words for a button, a check box
    /// and the other kinds Android knows.</summary>
    public virtual string RoleLink => "Link";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleTab => "Tab";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleMenuItem => "Menu item";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleMenu => "Menu";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleMenuBar => "Menu bar";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleTreeItem => "Tree item";
    /// <summary>On Android, after a name: what it is.</summary>
    public virtual string RoleSpinButton => "Spin button";

    /// <summary>In a Godot game, after a name: what it is, where Godot has no such kind of control.</summary>
    public virtual string RoleComboBox => "combo box";
    /// <summary>In a Godot game, after a name: what it is.</summary>
    public virtual string RoleTable => "table";
    /// <summary>In a Godot game, after its words: what it is.</summary>
    /// <param name="level">From 1, the largest.</param>
    public virtual string RoleHeading(int level) => $"heading level {level}";

    /// <summary>On Linux: what a reader can do to a button, a link or a menu item.</summary>
    public virtual string ActionClick => "click";
    /// <summary>On Linux: what a reader can do to a check box or a switch.</summary>
    public virtual string ActionToggle => "toggle";
    /// <summary>On Linux: what a reader can do to an item of a list.</summary>
    public virtual string ActionSelect => "select";

    // ── The system: notifications, secrets, other programs ──

    /// <summary>What a click on a notification does, where a Linux desktop shows it as a button.</summary>
    public virtual string OpenNotification => "Open";
    /// <summary>The one switch in Android's settings for the app's notifications, when the app gives no
    /// other word.</summary>
    public virtual string NotificationChannel => "Notifications";
    /// <summary>Where Windows keeps secrets, inside a sentence of the app's: "Saved in …".</summary>
    public virtual string WindowsCredentialManager => "the Windows Credential Manager";
    /// <summary>Where a Linux desktop keeps secrets, inside a sentence of the app's.</summary>
    public virtual string DesktopKeyring => "your desktop's keyring";
    /// <summary>Where another device keeps secrets, inside a sentence of the app's.</summary>
    public virtual string DeviceSecureStorage => "this device's secure storage";

    /// <summary>Why a program was not made the default: there is none with that id.</summary>
    public virtual string ProgramNotInstalled(string id) => $"{id} is not installed";
    /// <summary>Why a program was not made the default for these file types.</summary>
    public virtual string OtherSettingWins(IReadOnlyList<string> types) =>
        $"Another setting still chooses a different program for {string.Join(", ", types)}";
    /// <summary>Why a program is still the default for these file types.</summary>
    public virtual string SystemSettingWins(IReadOnlyList<string> types) =>
        $"A setting for everyone on this computer still chooses it for {string.Join(", ", types)}";
    /// <summary>Why the default program did not change. <paramref name="reason"/> is the system's own words.</summary>
    public virtual string DefaultNotSaved(string reason) => $"Couldn't save the choice: {reason}";
    /// <summary>Why a program did not start.</summary>
    public virtual string ProgramHasNoCommand(string program) => $"{program} has no command to run";
    /// <summary>Why a program did not start.</summary>
    public virtual string ProgramNeedsTerminal(string program) => $"{program} runs in a terminal, and no terminal was found";
    /// <summary>Why a program did not start. <paramref name="reason"/> is the system's own words.</summary>
    public virtual string ProgramNotStarted(string program, string reason) => $"Couldn't start {program}: {reason}";
    /// <summary>Why a file did not open.</summary>
    public virtual string NothingOpensFiles => "Nothing on this computer opens files (xdg-open is missing)";
}

/// <summary>A column a table is sorted by, as <see cref="HultUIStrings.TableSortedBy"/> is told it.</summary>
public readonly record struct ColumnSort(string Header, SortDirection Direction);
