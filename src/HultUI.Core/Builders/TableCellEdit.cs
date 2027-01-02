using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

/// <summary>What starts the edit of a cell in a <see cref="TableView{T}"/>, in a column with a
/// <see cref="TableColumn{T}.SetText"/>.</summary>
public enum TableEditTrigger : byte
{
    /// <summary>A double click on the cell, which the row does not hear then, and F2. The default.</summary>
    DoubleClick,
    /// <summary>A click on the cell, which the row hears too, so that it is selected, and F2: for a table that is
    /// filled in.</summary>
    Click,
    /// <summary>Only the app, with <see cref="TableView{T}.BeginEdit"/>.</summary>
    None,
}

/// <summary>
/// A cell being edited in a <see cref="TableView{T}"/>: which one, and what its editor holds so far. What a
/// column's <see cref="TableColumn{T}.Editor"/> is given, and <see cref="TableView{T}.Editing"/>.
/// </summary>
public sealed class TableCellEdit<T>
{
    private readonly TableView<T> _table;
    private readonly string _original;
    private string _text;
    private TableView<T>.CellTextField? _textField;
    private TableView<T>.EditorHost? _host;

    internal TableCellEdit(TableView<T> table, TableColumn<T> column, T item, int index, Element? focusBefore)
    {
        _table = table;
        Column = column;
        Item = item;
        Index = index;
        FocusBefore = focusBefore;
        _text = _original = (column.EditText ?? column.Text)?.Invoke(item) ?? "";
    }

    /// <summary>The row. When the app puts another object in its place the edit goes on with that one
    /// (<see cref="TableView{T}.RowKey"/>).</summary>
    public T Item { get; internal set; }

    public TableColumn<T> Column { get; }

    /// <summary>What the cell will hold: what the editor was opened with
    /// (<see cref="TableColumn{T}.EditText"/>), then what the user made of it. An editor of the app's own
    /// writes it.</summary>
    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (_text == value) return;
            _text = value;
            if (_textField is { } shown && shown.Text != value) shown.Text = value;
            // Looked at on leaving the cell, and from then on as it is put right.
            if (Error is not null && IsOpen) Check();
        }
    }

    /// <summary>What is wrong with the text, once the user tried to leave the cell with it
    /// (<see cref="TableColumn{T}.Validate"/>); null when nothing is.</summary>
    public string? Error { get; private set; }

    /// <summary>Whether the cell is still being edited.</summary>
    public bool IsOpen => ReferenceEquals(_table.Editing, this);

    /// <summary>Ends the edit with the text as it is: for an editor whose choice is the answer, such as a
    /// dropdown. False when the text was refused (<see cref="Error"/>).</summary>
    public bool Commit() => !IsOpen || _table.CommitEdit();

    /// <summary>Ends the edit and leaves the cell as it was.</summary>
    public void Cancel()
    {
        if (IsOpen) _table.CancelEdit();
    }

    /// <summary>
    /// The editor a column has when it gives none: a text field with the whole <see cref="Text"/> selected,
    /// without a frame, on the same grid as the cells. An <see cref="TableColumn{T}.Editor"/> may set it up
    /// (<see cref="TextInputElement.MaxLength"/>, <see cref="TextInputElement.InputKind"/>,
    /// <see cref="TextInputElement.Placeholder"/>) or put it beside something.
    /// </summary>
    public TextInputElement TextField() => _textField ??= new TableView<T>.CellTextField(this);

    // ──── The table's ────

    /// <summary>Where the row is among those the table shows; -1 while that is not known.</summary>
    internal int Index;

    /// <summary>What had the keyboard before the edit, and gets it back.</summary>
    internal Element? FocusBefore { get; }

    /// <summary>The edit before this one, in the same row, was just written: the row may be another object
    /// at the next build.</summary>
    internal bool RowWritten;

    internal bool IsChanged => _text != _original;

    /// <summary>What the user typed after this edit was asked for and before its editor was there, in the one
    /// before: the whole text, which the new editor has selected.</summary>
    internal void TypeAhead(string typed)
    {
        Text = TypedAhead ? _text + typed : typed;
        TypedAhead = true;
    }

    internal bool TypedAhead { get; private set; }

    /// <summary>The editor in its place in the cell: one element for the whole edit, which each build's row
    /// takes over from the one before, so nothing of it is lost to a rebuild.</summary>
    internal TableView<T>.EditorHost Host => _host ??= new TableView<T>.EditorHost(_table, this);

    /// <summary>The editor, when it is there already.</summary>
    internal TableView<T>.EditorHost? MadeHost => _host;

    /// <summary>Asks the column whether the text will do, and shows what it says.</summary>
    internal bool Check()
    {
        string? error = IsChanged ? Column.Validate?.Invoke(Item, _text) : null;
        if (error is "") error = null;
        bool changed = error != Error;
        Error = error;
        _host?.ShowError(error, changed);
        return error is null;
    }
}
