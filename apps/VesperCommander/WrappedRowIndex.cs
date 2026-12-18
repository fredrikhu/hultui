namespace VesperCommander;

/// <summary>
/// The row index of a virtualized body of wrapped lines (the reader's): each row's height at the
/// column's width and the running total the list places its rows from, with only the rows near the
/// screen measured.
/// </summary>
/// <remarks>
/// <para>Measuring a wrapped line lays it out at the column's width through the text pipeline. Measuring
/// every line at every width a resize passes through cost a 1 MB markdown file of 6,021 lines 2.6 MB a
/// width step on the UI thread, and the W toggle 13.5 MB (plan 17 round 22). The list forces each row to
/// the height it is given, so a row on screen must have its measured height; a row off screen only moves
/// where the rows below it start and how long the body is, which is the scrollbar's thumb. So a new width
/// guesses every row from its line's length (<see cref="Refit"/>), which is arithmetic, and the owner
/// measures the rows the list is about to make (<see cref="Measure"/>, <see cref="MeasureDown"/>,
/// <see cref="MeasureUp"/>), keeping the line at the top of the body where it is as the guesses above it
/// are replaced. A guess that is certainly right (a line that certainly fits on one line) counts as
/// measured.</para>
/// <para>The arrays are kept from width to width while the number of rows holds: <see cref="Tops"/> is
/// the same array, written in place, so a step allocates nothing for the rows off screen.</para>
/// </remarks>
internal sealed class WrappedRowIndex
{
    /// <summary>A row's height from its line alone, and whether it is certainly the measured one.</summary>
    public delegate float GuessHeight(int row, out bool exact);

    private readonly Func<int, float> _measure;
    private readonly GuessHeight _guess;
    private float[] _heights = [];
    // The generation each row was measured in; a row is measured when it holds the current one.
    private int[] _measuredIn = [];
    private int _generation;
    // The first row whose top is out of date (a height before it moved), or int.MaxValue.
    private int _staleFrom = int.MaxValue;

    public WrappedRowIndex(Func<int, float> measure, GuessHeight guess)
    {
        _measure = measure;
        _guess = guess;
    }

    /// <summary><c>Tops[i]</c> is the Y of row i, <c>Tops[Count]</c> the body's height. Current after
    /// <see cref="Refit"/> and <see cref="FixTops"/>.</summary>
    public float[] Tops { get; private set; } = [0f];

    public int Count => _heights.Length;

    /// <summary>Rows measured through the measure function since the index was made, for tests and
    /// probes: the rows a guess could not settle.</summary>
    public int Measures { get; private set; }

    /// <summary>Whether a height moved since the tops were last worked out.</summary>
    public bool HasStaleTops => _staleFrom < Count;

    /// <summary>Forgets every measurement and guesses all <paramref name="count"/> rows again: a new
    /// text, width or wrap mode. The tops are current afterwards.</summary>
    public void Refit(int count)
    {
        if (_heights.Length != count)
        {
            _heights = new float[count];
            _measuredIn = new int[count];
            Tops = new float[count + 1];
        }
        // A wrap past int.MaxValue would make an old generation current again: start the marks over.
        if (++_generation == int.MaxValue)
        {
            Array.Clear(_measuredIn);
            _generation = 1;
        }
        for (int i = 0; i < count; i++)
        {
            _heights[i] = _guess(i, out bool exact);
            if (exact) _measuredIn[i] = _generation;
        }
        _staleFrom = 0;
        FixTops();
    }

    public bool IsMeasured(int row) => _measuredIn[row] == _generation;

    /// <summary>The height row <paramref name="row"/> has now: measured, or guessed.</summary>
    public float HeightOf(int row) => _heights[row];

    /// <summary>Measures <paramref name="row"/> unless it is. True when its height moved; the tops
    /// below it are then out of date until <see cref="FixTops"/>.</summary>
    public bool Measure(int row)
    {
        if (_measuredIn[row] == _generation) return false;
        _measuredIn[row] = _generation;
        Measures++;
        float height = _measure(row);
        if (height == _heights[row]) return false;
        _heights[row] = height;
        if (row < _staleFrom) _staleFrom = row;
        return true;
    }

    /// <summary>Measures from <paramref name="row"/> down until the rows measured reach
    /// <paramref name="reach"/> pixels, then <paramref name="extra"/> rows more. True when a height
    /// moved.</summary>
    public bool MeasureDown(int row, float reach, int extra)
    {
        bool moved = false;
        float sum = 0f;
        int i = Math.Max(0, row);
        for (; i < Count && sum < reach; i++)
        {
            moved |= Measure(i);
            sum += _heights[i];
        }
        for (int end = Math.Min(Count, i + extra); i < end; i++) moved |= Measure(i);
        return moved;
    }

    /// <summary>Measures the rows above <paramref name="row"/>, nearest first, until they reach
    /// <paramref name="reach"/> pixels, then <paramref name="extra"/> rows more. True when a height
    /// moved.</summary>
    public bool MeasureUp(int row, float reach, int extra)
    {
        bool moved = false;
        float sum = 0f;
        int i = Math.Min(Count, row) - 1;
        for (; i >= 0 && sum < reach; i--)
        {
            moved |= Measure(i);
            sum += _heights[i];
        }
        for (int end = Math.Max(-1, i - extra); i > end; i--) moved |= Measure(i);
        return moved;
    }

    /// <summary>Works the tops out again from the first row whose height moved.</summary>
    public void FixTops()
    {
        if (_staleFrom >= Count)
        {
            _staleFrom = int.MaxValue;
            return;
        }
        var tops = Tops;
        int from = _staleFrom;
        float y = from == 0 ? 0f : tops[from];
        for (int i = from; i < Count; i++)
        {
            tops[i] = y;
            y += _heights[i];
        }
        tops[Count] = y;
        _staleFrom = int.MaxValue;
    }

    /// <summary>The row whose band holds <paramref name="y"/>, by the tops as last worked out.</summary>
    public int RowAt(float y)
    {
        var tops = Tops;
        int lo = 0, hi = Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (tops[mid] <= y) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}
