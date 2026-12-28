using Xunit;

namespace Junction.Tests;

/// <summary>
/// A clock that stands still, as a headless session's highlighter has, and can hold a walk part-way:
/// a walk reads its clock before every line. Set it as <see cref="JunctionApp.HighlightClock"/>,
/// <see cref="Hold"/> before the walk starts, <see cref="WaitHeld"/> until it is there, cancel it,
/// and <see cref="Release"/>. A wait of 300 ms used to stand for "part-way", until a faster regex
/// engine (TextMateSharp 3) finished the 9,000 lines within it.
/// </summary>
internal sealed class HeldWalkClock : TimeProvider
{
    /// <summary>Readings before a held walk stops: a small part of a big file, and more than a
    /// small file's whole walk takes.</summary>
    private const int Readings = 1_000;

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);   // ends a hang, no more

    private readonly ManualResetEventSlim _held = new(false), _go = new(true);
    private int _left = int.MaxValue;

    /// <summary>Holds the next walk that gets that far.</summary>
    public void Hold()
    {
        _held.Reset();
        _go.Reset();
        Volatile.Write(ref _left, Readings);
    }

    /// <summary>Waits until a walk is held.</summary>
    public void WaitHeld() => Assert.True(_held.Wait(Longest), "no walk got as far as the hold");

    /// <summary>Lets the held walk go on, and holds no other.</summary>
    public void Release()
    {
        Volatile.Write(ref _left, int.MaxValue);
        _go.Set();
    }

    public override long GetTimestamp()
    {
        if (Volatile.Read(ref _left) != int.MaxValue && Interlocked.Decrement(ref _left) == 0)
        {
            _held.Set();
            _go.Wait(Longest);
        }
        return 0;
    }
}
