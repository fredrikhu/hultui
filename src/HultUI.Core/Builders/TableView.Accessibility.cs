using HultUI.Core.Accessibility;
using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

public sealed partial class TableView<T>
{
    /// <summary>The columns as a list of the table's rows tells them: the same object until others are shown,
    /// with the widths as they are now.</summary>
    private ToldColumns Told()
    {
        var told = _told ??= new ToldColumns(this);
        told.TakeWidths();
        return told;
    }

    /// <summary>The columns shown, for a reader. Read on a bridge's thread, but for the widths, which are
    /// written here, on the UI thread.</summary>
    private sealed class ToldColumns : AccessibleColumns<T>
    {
        private readonly TableView<T> _table;
        private readonly TableColumn<T>[] _shown;
        private readonly int[] _keys;
        private readonly float[] _widths;
        private readonly float _shares;

        public ToldColumns(TableView<T> table)
        {
            _table = table;
            _shown = [.. table.VisibleColumns];
            // By the order the app gave, which a moved column keeps its number in.
            _keys = Array.ConvertAll(_shown, column => Array.IndexOf(table._declared, column));
            _widths = new float[_shown.Length];
            foreach (var column in _shown) _shares += column.Fill ?? 0f;
        }

        public void TakeWidths()
        {
            for (int i = 0; i < _shown.Length; i++) _widths[i] = _table.WidthOf(_shown[i]);
        }

        public override int Count => _shown.Length;
        public override string HeaderOf(int column) => _shown[column].Header;
        public override int KeyOf(int column) => _keys[column];
        public override bool IsFrozen(int column) => _shown[column].Frozen;
        public override ElementId HeaderCellOf(int column) => _table.HeaderOf(_shown[column].Id)?.Id ?? default;
        public override string? TextOf(T item, int column) => _shown[column].Text?.Invoke(item);

        // Where F2 begins it: an app that only begins edits itself has its own way to (a button, a menu).
        public override bool CanEdit(T item, int column) =>
            _table.EditTrigger != TableEditTrigger.None && TableView<T>.CanEdit(item, _shown[column]);

        public override void Edit(T item, int column)
        {
            if (CanEdit(item, column)) _table.BeginEdit(item, _shown[column].Id);
        }

        // As the grid lays a row on Tracks(): the fill columns share what the fixed ones leave.
        public override (float Left, float Width) SpanOf(int column, float rowWidth)
        {
            float left = rowWidth;
            for (int i = 0; i < _shown.Length; i++)
                if (!_shown[i].IsFill) left -= _widths[i];
            float share = _shares > 0f ? Math.Max(0f, left) / _shares : 0f;
            float at = 0f;
            for (int i = 0; i < column; i++) at += Width(i);
            return (at, Width(column));

            float Width(int i) => _shown[i].Fill is { } fill ? fill * share : _widths[i];
        }
    }
}
