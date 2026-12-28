using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI.Core.Components;

/// <summary>
/// What is being made on this thread right now, outermost first: the components whose build runs,
/// the <see cref="ErrorBoundary"/> that asks for its content, and the elements that ask the app for
/// theirs later than a build does (a list's rows, a tab's page, an expander's body). Something that
/// fails while it is made is in no tree yet, so its parents do not say which boundary it is in: this
/// does (<see cref="ErrorBoundary.Of"/>).
/// </summary>
internal sealed class Making
{
    [ThreadStatic] private static Making? t_now;

    // In a struct, or each store would ask what the array may hold: every component build makes one.
    private readonly record struct Maker(Element Element);
    private Maker[] _makers = new Maker[16];
    private int _count;

    // Where the makers of this pass of the frame loop begin (SetAside).
    private int _first;

    // The component hosts made since the outermost of them began, in the order they were.
    private readonly List<ComponentHost> _hosts = [];

    public static Making Now => t_now ??= new Making();

    /// <summary>Whether anything is being made: what is told now could be about an element that has
    /// yet to be put in the tree.</summary>
    public static bool Any => t_now is { } now && now._count > now._first;

    /// <summary>The places of the makers: from <see cref="First"/>, the outermost, up to this.</summary>
    public int Count => _count;
    public int First => _first;

    public Element this[int index] => _makers[index].Element;

    public bool Has(Element maker)
    {
        for (int i = 0; i < _count; i++)
            if (ReferenceEquals(_makers[i].Element, maker)) return true;
        return false;
    }

    /// <summary><paramref name="maker"/> begins. The number is for <see cref="Lose"/>.</summary>
    public int Push(Element maker)
    {
        if (_count == _makers.Length) Array.Resize(ref _makers, _count * 2);
        _makers[_count++] = new Maker(maker);
        return _hosts.Count;
    }

    /// <summary>A component's build begins, the first one in its host's constructor.</summary>
    public int Push(ComponentHost host)
    {
        if (_count > 0 && host.Parent is null) _hosts.Add(host);
        return Push((Element)host);
    }

    public void Pop()
    {
        _makers[--_count] = default;
        if (_count == 0 && _hosts.Count > 0) _hosts.Clear();
    }

    /// <summary>How many hosts were made so far, for <see cref="Lose"/>.</summary>
    public int Mark => _hosts.Count;

    /// <summary>What was being made is lost, it threw: the components made for it since
    /// <paramref name="mark"/> are let go. Nothing will ever take them out of a tree, and they would
    /// go on building off the screen at every change of what they read.</summary>
    public void Lose(int mark)
    {
        for (int i = mark; i < _hosts.Count; i++) _hosts[i].Discard();
        _hosts.RemoveRange(mark, _hosts.Count - mark);
    }

    /// <summary>A pass of the frame loop begins, perhaps inside a loop of its own that a build runs:
    /// what goes wrong in it has nothing to do with what is made outside. The answer is for
    /// <see cref="Restore"/>.</summary>
    public static int SetAside()
    {
        var now = Now;
        int outside = now._first;
        now._first = now._count;
        return outside;
    }

    public static void Restore(int outside) => Now._first = outside;

    /// <summary>
    /// For an element that asks the app for its content outside a build, on a click: dispose it when
    /// the content is in the tree. A component in there that failed is told then, when the boundary
    /// can see that it is inside it.
    /// </summary>
    public static Asking AskedBy(Element element)
    {
        var making = Now;
        making.Push(element);
        return new Asking(making, element);
    }

    public readonly struct Asking(Making making, Element element) : IDisposable
    {
        /// <summary>What <paramref name="content"/> makes. When it throws and there is a boundary to
        /// take that, an empty box, which the boundary's fallback is about to replace.</summary>
        public Element For(Func<Element> content)
        {
            int mark = making.Mark;
            bool made = false;
            try
            {
                var asked = content();
                made = true;
                return asked;
            }
            // Not on screen, it is part of a build, and that build fails.
            catch (Exception e) when (element.IsHosted && ErrorBoundary.Of(element) is not null
                && UnhandledExceptions.Catches(e, element, UnhandledExceptionSource.Build))
            {
                UnhandledExceptions.Hold(e, UnhandledExceptionSource.Build, element);
                return new BoxElement();
            }
            finally
            {
                if (!made) making.Lose(mark);
            }
        }

        public void Dispose()
        {
            making.Pop();
            UnhandledExceptions.Release();
        }
    }
}
