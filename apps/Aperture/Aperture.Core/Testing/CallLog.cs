using System.Collections;

namespace Aperture.Core.Testing;

/// <summary>
/// The calls a fake server got, in order, added to from any thread. The app's loads run side by side
/// on pool threads (Home asks for its rows together), and two adds at once to a plain list keep one:
/// a test then missed a call whose answer was on the screen. A test reads it while loads may still add
/// to it, so going through it goes through the calls there were when it began.
/// </summary>
public sealed class CallLog : IReadOnlyList<string>
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];

    public int Count
    {
        get { lock (_gate) return _calls.Count; }
    }

    public string this[int index]
    {
        get { lock (_gate) return _calls[index]; }
    }

    public void Add(string call)
    {
        lock (_gate) _calls.Add(call);
    }

    /// <summary>Forgets the calls so far, for a test that looks at what comes after.</summary>
    public void Clear()
    {
        lock (_gate) _calls.Clear();
    }

    /// <summary>Where the first such call is, or -1.</summary>
    public int IndexOf(string call)
    {
        lock (_gate) return _calls.IndexOf(call);
    }

    public IEnumerator<string> GetEnumerator()
    {
        string[] calls;
        lock (_gate) calls = [.. _calls];
        return ((IEnumerable<string>)calls).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
